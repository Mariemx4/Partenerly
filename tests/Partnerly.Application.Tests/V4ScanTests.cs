using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V4b E4: uploads stay pending until the virus scan says clean; infected files are quarantined, never served.</summary>
public sealed class V4ScanTests(World w) : IClassFixture<World>
{
    /// <summary>A real PNG signature followed by the EICAR test string (the allow-list and signature checks pass).</summary>
    public static byte[] EicarPng() => [.. new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, .. Encoding.ASCII.GetBytes(EicarScanner.Eicar)];

    private static UploadInput Input(string name, byte[] bytes) => new(name, bytes.Length, () => new MemoryStream(bytes));

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<(Guid Collab, StoredFile File)> ShareAsync(string name, byte[] bytes)
    {
        var collab = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await w.Call<FileService, Result>(s => s.ShareAsync(w.Creator, collab, [Input(name, bytes)]))).Succeeded);
        var file = await w.Db.Data(d => d.Files.AsNoTracking().Where(f => f.FileName == name).OrderByDescending(f => f.CreatedUtc).FirstAsync());
        return (collab, file);
    }

    [Fact]
    public async Task Clean_files_are_served_and_an_eicar_file_is_quarantined_reported_and_never_served()
    {
        var (collab, clean) = await ShareAsync("clean.png", V2aFileTests.Png());
        Assert.Equal(FileRules.Clean, clean.ScanStatus);
        var ok = await w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(w.Brand, collab, clean.Id));
        Assert.True(ok.Succeeded);
        await ok.Value!.Content.DisposeAsync();

        var (collab2, infected) = await ShareAsync("invoice.png", EicarPng());
        Assert.Equal(FileRules.Infected, infected.ScanStatus);
        foreach (var actor in new[] { w.Brand, w.Creator })
        {
            var refused = await w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(actor, collab2, infected.Id));
            Assert.Equal((ResultStatus.Conflict, FileService.BlockedMessage), (refused.Status, refused.Message));
        }
        // The blob left the store (quarantine folder), the uploader is told, the event is audited.
        Assert.False(File.Exists(Path.Combine(w.Db.FilesRoot, infected.StorageKey[..2], infected.StorageKey)));
        Assert.True(File.Exists(Path.Combine(w.Db.FilesRoot, "quarantine", infected.StorageKey)));
        var notes = (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Creator))).Value!;
        Assert.Contains(notes, n => n.Kind == NotificationKinds.FileQuarantined && n.Text.Contains("invoice.png"));
        Assert.DoesNotContain((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Brand))).Value!, n => n.Kind == NotificationKinds.FileQuarantined);
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.FileQuarantined && a.EntityId == infected.Id.ToString() && a.Details!.Contains("Eicar"))));
    }

    [Fact]
    public async Task Files_stay_pending_and_unservable_while_the_scanner_is_down_and_are_cleared_later()
    {
        w.Db.Scanner.Available = false;
        try
        {
            var (collab, pending) = await ShareAsync("later.png", V2aFileTests.Png());
            Assert.Equal(FileRules.Pending, pending.ScanStatus);
            var refused = await w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(w.Brand, collab, pending.Id));
            Assert.Equal((ResultStatus.Conflict, FileService.ScanningMessage), (refused.Status, refused.Message));
            Assert.Equal(0, await w.Call<FileScanService, int>(s => s.ScanPendingAsync()));
            w.Db.Scanner.Available = true;
            Assert.True(await w.Call<FileScanService, int>(s => s.ScanPendingAsync()) >= 1);
            var served = await w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(w.Brand, collab, pending.Id));
            Assert.True(served.Succeeded);
            await served.Value!.Content.DisposeAsync();
        }
        finally { w.Db.Scanner.Available = true; }
    }

    [Fact]
    public async Task A_scan_verdict_is_final_in_the_database()
    {
        var (_, clean) = await ShareAsync("final.png", V2aFileTests.Png());
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "Files" SET "ScanStatus" = 'pending' WHERE "Id" = '{clean.Id}'"""));
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "Files" SET "ScanStatus" = 'infected' WHERE "Id" = '{clean.Id}'"""));
        var (_, infected) = await ShareAsync("bad.png", EicarPng());
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "Files" SET "ScanStatus" = 'clean' WHERE "Id" = '{infected.Id}'"""));
    }

    [Theory]
    [InlineData("stream: OK\0", ScanVerdict.Clean, null)]
    [InlineData("stream: Win.Test.EICAR_HDB-1 FOUND\0", ScanVerdict.Infected, "Win.Test.EICAR_HDB-1")]
    [InlineData("INSTREAM size limit exceeded. ERROR\0", ScanVerdict.Unavailable, null)]
    public void Clamd_replies_are_parsed_safely(string reply, ScanVerdict verdict, string? signature)
    {
        var parsed = ClamAvScanner.Parse(reply);
        Assert.Equal((verdict, signature), (parsed.Verdict, parsed.Signature));
    }

    [Fact]
    public async Task The_clamd_client_speaks_instream_and_treats_a_dead_server_as_unavailable()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new MemoryStream();
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var command = new byte[10];
            await stream.ReadExactlyAsync(command);
            Assert.Equal("zINSTREAM\0", Encoding.ASCII.GetString(command));
            var size = new byte[4];
            while (true)
            {
                await stream.ReadExactlyAsync(size);
                var length = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(size);
                if (length == 0) break;
                var chunk = new byte[length];
                await stream.ReadExactlyAsync(chunk);
                received.Write(chunk);
            }
            await stream.WriteAsync("stream: Eicar-Signature FOUND\0"u8.ToArray());
        });
        var scanner = new ClamAvScanner("127.0.0.1", port, TimeSpan.FromSeconds(5));
        var result = await scanner.ScanAsync(new MemoryStream(EicarPng()));
        await server;
        listener.Stop();
        Assert.Equal((ScanVerdict.Infected, "Eicar-Signature"), (result.Verdict, result.Signature));
        Assert.Equal(EicarPng(), received.ToArray());
        // Nothing listening: unavailable, never clean.
        Assert.Equal(ScanVerdict.Unavailable, (await new ClamAvScanner("127.0.0.1", port, TimeSpan.FromSeconds(2)).ScanAsync(new MemoryStream([1, 2, 3]))).Verdict);
    }

    /// <summary>
    /// Against the real compose ClamAV when it runs on 127.0.0.1:3310 (`docker compose up -d clamav`); without it the test
    /// only checks that an unreachable engine is "unavailable". Real ClamAV recognises the EICAR file at the start of a
    /// file only, which is why the HTTP test uses the EICAR test scanner for an image that passes the upload checks.
    /// </summary>
    [Fact]
    public async Task The_real_clamd_flags_eicar_and_passes_a_clean_image_when_it_is_running()
    {
        var scanner = new ClamAvScanner("127.0.0.1", 3310, TimeSpan.FromSeconds(20));
        var eicar = await scanner.ScanAsync(new MemoryStream(Encoding.ASCII.GetBytes(EicarScanner.Eicar)));
        // PARTNERLY_REQUIRE_CLAMAV=1 (e.g. in CI with a ClamAV service) turns a missing engine into a failure.
        if (eicar.Verdict == ScanVerdict.Unavailable && Environment.GetEnvironmentVariable("PARTNERLY_REQUIRE_CLAMAV") != "1") return;
        Assert.Equal(ScanVerdict.Infected, eicar.Verdict);
        Assert.Contains("Eicar", eicar.Signature);
        Assert.Equal(ScanVerdict.Clean, (await scanner.ScanAsync(new MemoryStream(V2aFileTests.Png()))).Verdict);
    }

    [Fact]
    public async Task Migration_keeps_files_across_up_down_up()
    {
        await ShareAsync("kept.png", V2aFileTests.Png());
        var files = await w.Db.Data(d => d.Files.CountAsync());
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_MalwareScanning")).Last());
        await migrator.MigrateAsync();
        Assert.Equal(files, await w.Db.Data(d => d.Files.CountAsync()));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }
}
