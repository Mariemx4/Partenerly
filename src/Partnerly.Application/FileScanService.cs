using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public enum ScanVerdict { Clean, Infected, Unavailable }

public sealed record ScanResult(ScanVerdict Verdict, string? Signature = null);

/// <summary>An antivirus engine (ClamAV in compose). Unavailable means "try again later", never "clean".</summary>
public interface IMalwareScanner
{
    Task<ScanResult> ScanAsync(Stream content, CancellationToken cancellationToken = default);
}

/// <summary>
/// Malware scanning of uploads (V4b E4). Every new file is stored as <see cref="FileRules.Pending"/>; it is scanned right
/// after the upload when the scanner answers, otherwise by the background worker. Only <see cref="FileRules.Clean"/>
/// files are ever served (<see cref="FileService"/>). An infected file is quarantined (its blob moves out of the store),
/// marked <see cref="FileRules.Infected"/>, its uploader is notified and the event is audited. Files uploaded before
/// scanning existed (<see cref="FileRules.NotScanned"/>) are scanned the same way.
/// </summary>
public sealed class FileScanService
{
    private readonly IPartnerlyData data;
    private readonly IFileStore store;
    private readonly IMalwareScanner scanner;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal FileScanService(IPartnerlyData data, IFileStore store, IMalwareScanner scanner, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.store = store;
        this.scanner = scanner;
        this.clock = clock;
        this.audit = audit;
    }

    /// <summary>Scans files waiting for a verdict (oldest first); returns how many got one.</summary>
    public async Task<int> ScanPendingAsync(int batch = 20, CancellationToken cancellationToken = default)
    {
        var ids = await data.Files.AsNoTracking().Where(f => (f.ScanStatus == FileRules.Pending || f.ScanStatus == FileRules.NotScanned) && f.ErasedUtc == null)
            .OrderBy(f => f.CreatedUtc).Select(f => f.Id).Take(batch).ToListAsync(cancellationToken);
        return await ScanAsync(ids, cancellationToken);
    }

    internal async Task<int> ScanAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var decided = 0;
        foreach (var id in ids)
        {
            var file = await data.Files.SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
            if (file == null || file.ScanStatus is not (FileRules.Pending or FileRules.NotScanned)) continue;
            ScanResult result;
            await using (var content = await store.OpenAsync(file.StorageKey))
            {
                if (content == null) continue;
                try { result = await scanner.ScanAsync(content, cancellationToken); }
                catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or TimeoutException) { result = new ScanResult(ScanVerdict.Unavailable); }
            }
            if (result.Verdict == ScanVerdict.Unavailable) continue;
            var now = clock.GetUtcNow().UtcDateTime;
            if (result.Verdict == ScanVerdict.Clean) file.ScanStatus = FileRules.Clean;
            else
            {
                file.ScanStatus = FileRules.Infected;
                await store.QuarantineAsync(file.StorageKey);
                var signature = (result.Signature ?? "unknown").Length > 80 ? result.Signature![..80] : result.Signature ?? "unknown";
                audit.Record(file.UploadedByUserId, file.OwnerWorkspaceId, null, AuditActions.FileQuarantined, nameof(StoredFile), file.Id, $"signature={signature}");
                if (file.UploadedByUserId is { } uploader)
                    NotificationService.Workspace(data, file.OwnerWorkspaceId, NotificationKinds.FileQuarantined,
                        $"A file you uploaded (“{(file.FileName.Length > 60 ? file.FileName[..60] + "…" : file.FileName)}”) was blocked by the virus scan and removed.",
                        file.Id, now, uploader);
            }
            await data.SaveChangesAsync(cancellationToken);
            decided++;
        }
        return decided;
    }
}
