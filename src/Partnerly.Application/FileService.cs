using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Upload limits from configuration ("Files" section). Video and other files have separate caps.</summary>
public sealed record FileLimits(long MaxVideoBytes = 50L * 1024 * 1024, long MaxOtherBytes = 10L * 1024 * 1024, int MaxFilesPerUpload = 5)
{
    public long For(FileKind kind) => FileRules.IsVideo(kind) ? MaxVideoBytes : MaxOtherBytes;
}

/// <summary>One uploaded file as received by a front door. The length and name are claims; the content is checked.</summary>
public sealed record UploadInput(string FileName, long Length, Func<Stream> OpenReadStream);

public sealed record FileDto(Guid Id, string FileName, FileKind Kind, long SizeBytes, string UploadedBy, DateTime CreatedUtc)
{
    public bool IsImage => FileRules.IsImage(Kind);
}

/// <summary>An authorized download: the content type comes from the verified kind, never from the client.</summary>
public sealed record FileDownload(Stream Content, string ContentType, string FileName, bool Inline, long Length);

/// <summary>Private blob storage outside the web root, addressed only by random keys.</summary>
internal interface IFileStore
{
    Task SaveAsync(string key, Stream content, CancellationToken cancellationToken = default);
    Task<Stream?> OpenAsync(string key);
    Task DeleteAsync(string key);
    /// <summary>Moves the blob out of the served store (V4b E4: infected uploads). It is never opened again.</summary>
    Task QuarantineAsync(string key);
}

/// <summary>
/// Collaboration files. Uploads are checked against the allow-list (extension AND magic bytes), the size caps and the
/// name rules, then stored under a random key. Downloads re-check that the actor's workspace is a party to the
/// collaboration and that the file belongs to it (otherwise 404). Uploads and downloads are audited.
/// </summary>
public sealed class FileService
{
    private readonly IPartnerlyData data;
    private readonly IFileStore store;
    private readonly FileLimits limits;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileScanService scans;

    internal FileService(IPartnerlyData data, IFileStore store, FileLimits limits, TimeProvider clock, IAuditLog audit, FileScanService scans)
    {
        this.data = data;
        this.store = store;
        this.limits = limits;
        this.clock = clock;
        this.audit = audit;
        this.scans = scans;
    }

    public const string ScanningMessage = "This file is still being checked for viruses. Try again in a minute.";
    public const string BlockedMessage = "This file was blocked by the virus scan.";

    /// <summary>Shares files on the Files tab (file.share; either party while the collaboration is in progress).</summary>
    public async Task<Result> ShareAsync(ActorContext actor, Guid collaborationId, IReadOnlyList<UploadInput> files)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await CollaborationQueries.VisibleTo(data, actor.Workspace).Include(x => x.Proposal).ThenInclude(p => p.Campaign)
            .SingleOrDefaultAsync(x => x.Id == collaborationId);
        if (c == null) return Result.NotFound();
        if (!actor.Has(Permissions.FileShare)) return Result.Forbidden();
        if (c.Status != CollaborationStatus.InProgress) return Result.Invalid("This collaboration is no longer in progress.");
        if (files.Count == 0) return Result.Invalid("Choose at least one file.");
        var (stored, error) = await StoreAllAsync(actor, files);
        if (error != null) return Result.Invalid(error);
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var file in stored)
        {
            data.Files.Add(file);
            data.CollaborationFiles.Add(new CollaborationFile { CollaborationId = c.Id, FileId = file.Id, SharedByWorkspaceId = actor.Workspace, SharedUtc = now });
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id, $"collaboration={c.Id};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        PartnershipQueries.Notify(data, c.OtherParty(actor.Workspace), c.Id, NotificationKinds.FilesShared, $"{c.Proposal.Campaign.Title}: {stored.Count} file(s) shared.");
        if (!await SaveOrDiscardAsync(stored)) return Result.Conflict("The files could not be saved. Try again.");
        return Result.Ok(stored.Count == 1 ? "File shared." : $"{stored.Count} files shared.");
    }

    /// <summary>
    /// Validates and writes every file; on the first problem, deletes what was already written and returns the reason.
    /// The caller adds the returned records to its unit of work and calls <see cref="SaveOrDiscardAsync"/>.
    /// </summary>
    internal async Task<(IReadOnlyList<StoredFile> Files, string? Error)> StoreAllAsync(ActorContext actor, IReadOnlyList<UploadInput> files)
    {
        if (files.Count > limits.MaxFilesPerUpload) return ([], $"Upload at most {limits.MaxFilesPerUpload} files at a time.");
        var stored = new List<StoredFile>();
        foreach (var input in files)
        {
            var (file, error) = await StoreAsync(actor, input);
            if (error != null)
            {
                await DiscardAsync(stored);
                return ([], $"{Display(input.FileName)}: {error}");
            }
            stored.Add(file!);
        }
        return (stored, null);
    }

    /// <summary>Saves the unit of work; if that fails, the blobs written for it are deleted so nothing is orphaned.</summary>
    internal async Task<bool> SaveOrDiscardAsync(IReadOnlyList<StoredFile> stored)
    {
        try
        {
            await data.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            await DiscardAsync(stored);
            return false;
        }
        // V4b E4: scan right away when the scanner answers; otherwise the files stay pending for the background worker.
        if (stored.Count > 0 && !data.HasOpenTransaction)
        {
            try { await scans.ScanAsync(stored.Select(f => f.Id).ToList()); }
            catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException) { /* the worker retries */ }
        }
        return true;
    }

    internal async Task DiscardAsync(IEnumerable<StoredFile> stored)
    {
        foreach (var file in stored) await store.DeleteAsync(file.StorageKey);
    }

    private async Task<(StoredFile? File, string? Error)> StoreAsync(ActorContext actor, UploadInput input)
    {
        if (FileRules.NameError(input.FileName) is { } nameError) return (null, nameError);
        if (FileRules.KindFromName(input.FileName) is not { } claimed) return (null, $"Only {FileRules.AllowedText} files are accepted.");
        if (input.Length <= 0) return (null, "The file is empty.");
        if (input.Length > limits.For(claimed)) return (null, TooLarge(claimed));

        await using var source = input.OpenReadStream();
        var header = new byte[FileRules.HeaderBytes];
        var read = await ReadAtLeastAsync(source, header);
        if (FileRules.ContentError(input.FileName, header.AsSpan(0, read)) is { } contentError) return (null, contentError);
        var kind = FileRules.Detect(header.AsSpan(0, read))!.Value;
        var limit = limits.For(kind);

        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var counting = new LimitedStream(source, header.AsMemory(0, read), limit, hash);
        try { await store.SaveAsync(key, counting); }
        catch (FileTooLargeException)
        {
            await store.DeleteAsync(key);
            return (null, TooLarge(kind));
        }
        if (counting.Total == 0)
        {
            await store.DeleteAsync(key);
            return (null, "The file is empty.");
        }
        return (new StoredFile
        {
            Id = Guid.NewGuid(), OwnerWorkspaceId = actor.Workspace, UploadedByUserId = actor.UserId, StorageKey = key, FileName = input.FileName,
            Kind = kind, ContentType = FileRules.ContentType(kind), SizeBytes = counting.Total, ScanStatus = FileRules.Pending, Sha256 = Convert.ToHexStringLower(hash.GetHashAndReset()),
            CreatedUtc = clock.GetUtcNow().UtcDateTime
        }, null);
    }

    private string TooLarge(FileKind kind) => $"The file is larger than {limits.For(kind) / (1024 * 1024)} MB.";

    private static string Display(string? name) => string.IsNullOrWhiteSpace(name) ? "File" : name.Length > 60 ? name[..60] + "…" : name;

    private static async Task<int> ReadAtLeastAsync(Stream source, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await source.ReadAsync(buffer.AsMemory(total));
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>
    /// Opens a file of a collaboration the actor's workspace is a party to: shared on its Files tab or attached to a
    /// submission of one of its deliverables. Anything else (or another collaboration's file) is 404.
    /// </summary>
    public async Task<Result<FileDownload>> DownloadAsync(ActorContext actor, Guid collaborationId, Guid fileId)
    {
        if (!actor.Has(Permissions.CollaborationRead)) return Result.Forbidden();
        if (!await CollaborationQueries.VisibleTo(data, actor.Workspace).AnyAsync(c => c.Id == collaborationId)) return Result.NotFound();
        var shared = await data.CollaborationFiles.AnyAsync(f => f.CollaborationId == collaborationId && f.FileId == fileId);
        var submitted = !shared && await data.SubmissionFiles.AnyAsync(f => f.FileId == fileId
            && data.Submissions.Any(s => s.Id == f.SubmissionId && data.Deliverables.Any(d => d.Id == s.DeliverableId && d.CollaborationId == collaborationId)));
        if (!shared && !submitted) return Result.NotFound();
        return await OpenAsync(actor, fileId, $"collaboration={collaborationId};source={(shared ? "shared" : "submission")}");
    }

    /// <summary>A public profile image (the caller checked that the profile is public). Not audited: anyone may view it.</summary>
    internal async Task<Result<FileDownload>> OpenPublicAsync(Guid fileId)
    {
        var file = await data.Files.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId);
        // Only scanned, clean images are ever shown publicly.
        if (file == null || !FileRules.IsImage(file.Kind) || file.ScanStatus != FileRules.Clean) return Result.NotFound();
        var stream = await store.OpenAsync(file.StorageKey);
        return stream == null ? Result.NotFound() : new FileDownload(stream, file.ContentType, file.FileName, true, file.SizeBytes);
    }

    /// <summary>
    /// Opens a file the caller has already authorized (its sharing record was checked) and audits the download.
    /// Only images are shown inline; PDFs and videos always download.
    /// </summary>
    internal async Task<Result<FileDownload>> OpenAsync(ActorContext actor, Guid fileId, string auditDetails)
    {
        var file = await data.Files.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId);
        if (file == null) return Result.NotFound();
        // V4b E4: nothing leaves the store before the virus scan said clean.
        if (file.ScanStatus == FileRules.Infected) return Result.Conflict(BlockedMessage);
        if (file.ScanStatus != FileRules.Clean) return Result.Conflict(ScanningMessage);
        var stream = await store.OpenAsync(file.StorageKey);
        if (stream == null) return Result.NotFound();
        await audit.RecordNowAsync(actor.UserId, actor.WorkspaceId, actor.IpAddress, AuditActions.FileDownloaded, nameof(StoredFile), file.Id, auditDetails);
        return new FileDownload(stream, file.ContentType, file.FileName, FileRules.IsImage(file.Kind), file.SizeBytes);
    }
}

internal sealed class FileTooLargeException() : IOException("The upload exceeds its size limit.");

/// <summary>Replays the already-read header, then the rest of the source; hashes and counts, and stops past the limit.</summary>
internal sealed class LimitedStream(Stream source, ReadOnlyMemory<byte> header, long limit, IncrementalHash hash) : Stream
{
    private int headerOffset;
    public long Total { get; private set; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int n;
        if (headerOffset < header.Length)
        {
            n = Math.Min(buffer.Length, header.Length - headerOffset);
            header.Slice(headerOffset, n).CopyTo(buffer);
            headerOffset += n;
        }
        else n = await source.ReadAsync(buffer, cancellationToken);
        Total += n;
        if (Total > limit) throw new FileTooLargeException();
        hash.AppendData(buffer.Span[..n]);
        return n;
    }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => Total; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
