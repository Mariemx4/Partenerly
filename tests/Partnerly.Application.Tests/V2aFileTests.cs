using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step A4: uploads are allow-listed by extension AND signature, size-capped, stored under random names, and only
/// the two parties can download them.</summary>
public sealed class V2aFileTests(World w) : IClassFixture<World>
{
    public static byte[] Png(int size = 256) => Pad([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], size);
    public static byte[] Jpeg(int size = 256) => Pad([0xFF, 0xD8, 0xFF, 0xE0], size);
    public static byte[] Pdf(int size = 256) => Pad(Encoding.ASCII.GetBytes("%PDF-1.7\n"), size);
    public static byte[] Mp4(int size = 256) => Pad([0, 0, 0, 0x18, .. Encoding.ASCII.GetBytes("ftypisom")], size);
    public static byte[] Mov(int size = 256) => Pad([0, 0, 0, 0x14, .. Encoding.ASCII.GetBytes("ftypqt  ")], size);
    public static byte[] Webp(int size = 256) => Pad([.. Encoding.ASCII.GetBytes("RIFF"), 0, 0, 0, 0, .. Encoding.ASCII.GetBytes("WEBP")], size);
    private static byte[] Pad(byte[] head, int size) { var b = new byte[size]; head.CopyTo(b, 0); for (var i = head.Length; i < size; i++) b[i] = (byte)(i % 251); return b; }

    private static UploadInput Input(string name, byte[] bytes, long? claimed = null) => new(name, claimed ?? bytes.Length, () => new MemoryStream(bytes));

    private Task<Result> Share(Guid id, ActorContext actor, params UploadInput[] files) => w.Call<FileService, Result>(s => s.ShareAsync(actor, id, files));
    private Task<Result<FileDownload>> Download(Guid id, ActorContext actor, Guid file) => w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(actor, id, file));

    private IEnumerable<string> StoredBlobs() => Directory.Exists(w.Db.FilesRoot)
        ? Directory.EnumerateFiles(w.Db.FilesRoot, "*", SearchOption.AllDirectories)
        : [];

    [Theory]
    [InlineData("photo.png")]
    [InlineData("photo.jpg")]
    [InlineData("brief.pdf")]
    [InlineData("cut.mp4")]
    [InlineData("cut.mov")]
    [InlineData("still.webp")]
    public async Task Allowed_types_upload_and_both_parties_download_with_the_verified_type(string name)
    {
        var bytes = Path.GetExtension(name) switch { ".png" => Png(), ".jpg" => Jpeg(), ".pdf" => Pdf(), ".mp4" => Mp4(), ".mov" => Mov(), _ => Webp() };
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await Share(id, w.Brand, Input(name, bytes))).Succeeded);
        var file = Assert.Single((await w.Collaboration(id)).Files);
        Assert.Equal((name, bytes.LongLength), (file.FileName, file.SizeBytes));
        foreach (var actor in new[] { w.Brand, w.Creator, w.BrandContent })
        {
            var download = await Download(id, actor, file.Id);
            Assert.True(download.Succeeded);
            await using var content = download.Value!.Content;
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy);
            Assert.Equal(bytes, copy.ToArray());
            Assert.Equal(FileRules.ContentType(file.Kind), download.Value.ContentType);
            Assert.Equal(file.IsImage, download.Value.Inline);
        }
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("vector.svg")]
    [InlineData("page.html")]
    [InlineData("script.js")]
    [InlineData("archive.zip")]
    [InlineData("noextension")]
    public async Task Other_types_are_rejected(string name)
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var result = await Share(id, w.Brand, Input(name, Encoding.UTF8.GetBytes("<svg onload=alert(1)>")));
        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Contains("Only JPG, PNG, WEBP, PDF, MP4 or MOV", result.Message);
        Assert.Empty((await w.Collaboration(id)).Files);
    }

    [Theory]
    [InlineData("photo.png", "pdf")]
    [InlineData("brief.pdf", "html")]
    [InlineData("photo.jpg", "png")]
    [InlineData("cut.mp4", "html")]
    [InlineData("still.webp", "svg")]
    public async Task Renamed_files_with_the_wrong_signature_are_rejected(string name, string actual)
    {
        var bytes = actual switch
        {
            "pdf" => Pdf(), "png" => Png(),
            "svg" => Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"),
            _ => Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>")
        };
        var id = await w.NewDealAsync(DealStage.Accepted);
        var result = await Share(id, w.Brand, Input(name, bytes));
        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Contains("does not match its type", result.Message);
    }

    [Fact]
    public async Task Oversize_files_are_rejected_even_when_the_declared_length_lies()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var before = StoredBlobs().Count();
        var big = Png((int)TestDb.Limits.MaxOtherBytes + 1);
        Assert.Contains("larger than", (await Share(id, w.Brand, Input("big.png", big))).Message);
        // The client claims 100 bytes, the stream carries more than the cap: the count while writing catches it.
        Assert.Contains("larger than", (await Share(id, w.Brand, Input("liar.png", big, claimed: 100))).Message);
        // Videos have their own (larger) cap.
        Assert.True((await Share(id, w.Brand, Input("ok.mp4", Mp4((int)TestDb.Limits.MaxOtherBytes + 1)))).Succeeded);
        Assert.Contains("larger than", (await Share(id, w.Brand, Input("big.mp4", Mp4((int)TestDb.Limits.MaxVideoBytes + 1)))).Message);
        Assert.Equal(before + 1, StoredBlobs().Count()); // nothing left behind by the refused uploads
    }

    [Theory]
    [InlineData("../../etc/passwd.png")]
    [InlineData("..\\..\\windows\\evil.png")]
    [InlineData("folder/photo.png")]
    [InlineData("C:\\temp\\photo.png")]
    [InlineData("..png")]
    [InlineData(".hidden.png")]
    [InlineData("photo\u0000.png")]
    public async Task Path_traversal_and_tampered_names_are_rejected(string name)
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var result = await Share(id, w.Brand, Input(name, Png()));
        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Empty((await w.Collaboration(id)).Files);
    }

    [Fact]
    public async Task Stored_files_use_random_names_under_the_root()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await Share(id, w.Brand, Input("Holiday photo.png", Png()))).Succeeded);
        var root = Path.GetFullPath(w.Db.FilesRoot);
        Assert.All(StoredBlobs(), path =>
        {
            Assert.StartsWith(root, Path.GetFullPath(path));
            Assert.Matches("^[0-9a-f]{32}$", Path.GetFileName(path));
        });
        Assert.DoesNotContain(StoredBlobs(), p => p.Contains("Holiday", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_the_two_parties_download_and_a_file_never_opens_through_another_collaboration()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var other = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await Share(id, w.Creator, Input("cut.pdf", Pdf()))).Succeeded);
        var file = (await w.Collaboration(id)).Files.Single().Id;
        Assert.Equal(ResultStatus.NotFound, (await Download(id, w.Outsider, file)).Status);
        Assert.Equal(ResultStatus.NotFound, (await Download(id, w.Agency, file)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Download(id, w.BrandFinance, file)).Status);  // no collaboration.read
        Assert.Equal(ResultStatus.NotFound, (await Download(other, w.Brand, file)).Status);       // not attached to that one
        Assert.Equal(ResultStatus.NotFound, (await Download(id, w.Brand, Guid.NewGuid())).Status);
        // Sharing needs file.share and a party.
        Assert.Equal(ResultStatus.Forbidden, (await Share(id, w.BrandViewer, Input("a.png", Png()))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Share(id, w.Outsider, Input("a.png", Png()))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Share(id, w.Brand, Input("1.png", Png()), Input("2.png", Png()), Input("3.png", Png()), Input("4.png", Png()))).Status);
    }

    [Fact]
    public async Task Submission_files_are_checked_downloadable_by_the_brand_and_audited()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var reel = (await w.Collaboration(id)).Deliverables.Single(d => d.Type == "Reel");
        var bad = await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, reel.Id, reel.Revision, new SubmitContentRequest(null, "Cut"), [Input("cut.mp4", Pdf())]));
        Assert.Equal(ResultStatus.ValidationFailed, bad.Status);
        var ok = await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, reel.Id, reel.Revision, new SubmitContentRequest(null, "File only"), [Input("cut.mp4", Mp4())]));
        Assert.True(ok.Succeeded, ok.Message);
        var submission = (await w.Collaboration(id)).Deliverables.Single(d => d.Id == reel.Id).Latest!;
        var file = Assert.Single(submission.Files);
        Assert.Null(submission.Link);
        var opened = await Download(id, w.BrandContent, file.Id);
        Assert.True(opened.Succeeded);
        await opened.Value!.Content.DisposeAsync();
        Assert.Equal(ResultStatus.NotFound, (await Download(id, w.Outsider, file.Id)).Status);
        var audit = await w.Db.Data(d => d.AuditEntries.Where(a => a.EntityId == file.Id.ToString()).Select(a => new { a.Action, a.UserId }).ToListAsync());
        Assert.Contains(audit, a => a.Action == AuditActions.FileUploaded && a.UserId == w.Creator.UserId);
        Assert.Contains(audit, a => a.Action == AuditActions.FileDownloaded && a.UserId == w.BrandContent.UserId);
    }

    [Fact]
    public async Task File_records_are_append_only()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await Share(id, w.Brand, Input("a.png", Png()))).Succeeded);
        var file = (await w.Collaboration(id)).Files.Single().Id;
        foreach (var sql in new[]
        {
            $"""UPDATE "Files" SET "StorageKey" = '../../../etc/passwd' WHERE "Id" = '{file}'""",
            $"""DELETE FROM "CollaborationFiles" WHERE "FileId" = '{file}'""",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.MessageText);
        }
    }
}
