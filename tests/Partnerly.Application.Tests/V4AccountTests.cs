using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V4b E1: terms acceptance, the own-data export and account deletion.</summary>
public sealed class V4AccountTests(World w) : IClassFixture<World>
{
    private static UploadInput Png(string name)
    {
        var bytes = V2aFileTests.Png();
        return new UploadInput(name, bytes.Length, () => new MemoryStream(bytes));
    }

    private Task<T> A<T>(Func<AccountService, Task<T>> f) => w.Call(f);

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static Dictionary<string, JsonElement> Unzip(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        return archive.Entries.Where(e => e.Name.EndsWith(".json")).ToDictionary(e => e.Name, e =>
        {
            using var s = e.Open();
            return JsonDocument.Parse(s).RootElement.Clone();
        });
    }

    [Fact]
    public async Task Terms_acceptance_is_recorded_per_version()
    {
        var user = await w.Db.CreateUserAsync($"t{Guid.NewGuid():N}@example.test");
        Assert.False(await A(s => s.AcceptedCurrentAsync(user)));
        await A(async s => { await s.AcceptCurrentAsync(user, "192.0.2.4"); return 0; });
        await A(async s => { await s.AcceptCurrentAsync(user, "192.0.2.4"); return 0; }); // idempotent
        Assert.True(await A(s => s.AcceptedCurrentAsync(user)));
        Assert.Equal(2, await w.Db.Data(d => d.TermsAcceptances.CountAsync(t => t.UserId == user)));
        // A newer version is not covered by the old acceptance; acceptances are append-only.
        await using (var scope = w.Db.Scope())
        {
            var data = scope.ServiceProvider.GetRequiredService<IPartnerlyData>();
            var newer = new AccountService(data, w.Db.Clock, scope.ServiceProvider.GetRequiredService<IAuditLog>(), scope.ServiceProvider.GetRequiredService<IFileStore>(),
                scope.ServiceProvider.GetRequiredService<IStaffAccountSecurity>(), new LegalVersions("2027-01-01", "2026-12-01"));
            Assert.False(await newer.AcceptedCurrentAsync(user));
        }
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "TermsAcceptances" SET "Version" = 'x' WHERE "UserId" = '{user}'"""));
    }

    [Fact]
    public async Task Export_contains_only_the_persons_own_data_across_workspaces_and_the_link_works_once()
    {
        // A brand marketing manager who is also an agency account manager: two workspaces.
        var person = w.BrandMarketing;
        await w.Db.AddMemberAsync(person.UserId, w.Agency.Workspace, WorkspaceType.Agency, "account_manager");
        var deal = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await w.Call<PartnershipService, Result>(s => s.SendMessageAsync(person, deal, "Mine: shot list attached"))).Succeeded);
        Assert.True((await w.Call<PartnershipService, Result>(s => s.SendMessageAsync(w.Brand, deal, "Colleague: budget is private"))).Succeeded);
        Assert.True((await w.Call<PartnershipService, Result>(s => s.SendMessageAsync(w.Creator, deal, "Creator: thanks"))).Succeeded);
        Assert.True((await w.Call<FileService, Result>(s => s.ShareAsync(person, deal, [Png("mine.png")]))).Succeeded);
        Assert.True((await w.Call<FileService, Result>(s => s.ShareAsync(w.Brand, deal, [Png("colleague.png")]))).Succeeded);

        // Without a recent password confirmation: refused.
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.CreateExportAsync(person))).Status);
        var me = person with { Reauthenticated = true };
        var link = (await A(s => s.CreateExportAsync(me))).Value!;
        Assert.True(link.SizeBytes > 0);
        // Another person, a wrong token: 404. The right one works once.
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.DownloadExportAsync(w.Brand, link.Id, link.Token))).Status);
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.DownloadExportAsync(person, link.Id, link.Token + "x"))).Status);
        var zip = (await A(s => s.DownloadExportAsync(person, link.Id, link.Token))).Value!;
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.DownloadExportAsync(person, link.Id, link.Token))).Status);

        var files = Unzip(zip.Content);
        Assert.Equal(person.UserId.ToString(), files["account.json"].GetProperty("userId").GetString());
        var messages = files["messages.json"].EnumerateArray().Select(m => m.GetProperty("body").GetString()).ToList();
        Assert.Equal(["Mine: shot list attached"], messages);
        var uploads = files["uploads.json"].EnumerateArray().Select(m => m.GetProperty("fileName").GetString()).ToList();
        Assert.Equal(["mine.png"], uploads);
        Assert.Equal(2, files["memberships.json"].GetArrayLength());
        var whole = System.Text.Encoding.UTF8.GetString(zip.Content);
        Assert.All(files["audit.json"].EnumerateArray(), a => Assert.False(a.TryGetProperty("details", out _)));
        Assert.DoesNotContain(w.BrandEmail, string.Join("", files.Values.Select(v => v.GetRawText())));
        Assert.DoesNotContain("Colleague", string.Join("", files.Values.Select(v => v.GetRawText())));
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.DataExported && a.UserId == person.UserId)));
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.DataExportDownloaded && a.UserId == person.UserId)));
    }

    [Fact]
    public async Task Export_links_expire_and_are_capped_per_day()
    {
        var (user, ws) = await w.Db.CreateOwnerAsync($"x{Guid.NewGuid():N}@example.test", WorkspaceType.Creator);
        var me = (await w.Db.ActorAsync(user, ws)) with { Reauthenticated = true };
        var first = (await A(s => s.CreateExportAsync(me))).Value!;
        w.Db.Clock.Advance(DataExport.Lifetime + TimeSpan.FromSeconds(1));
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.DownloadExportAsync(me, first.Id, first.Token))).Status);
        Assert.True((await A(s => s.CreateExportAsync(me))).Succeeded);
        Assert.True((await A(s => s.CreateExportAsync(me))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await A(s => s.CreateExportAsync(me))).Status);
    }

    [Fact]
    public async Task Deletion_is_blocked_for_the_last_owner_with_open_work_and_keeps_history_otherwise()
    {
        var deal = await w.NewDealAsync(DealStage.Accepted);
        // The creator owns its workspace alone and has an open collaboration: blocked with a clear message.
        var check = await A(s => s.CheckDeletionAsync(w.Creator.UserId));
        Assert.False(check.Allowed);
        Assert.Contains("last owner of Lina Test", check.Blockers.Single());
        Assert.Equal(ResultStatus.Conflict, (await A(s => s.DeleteAsync(w.Creator with { Reauthenticated = true }, "DELETE"))).Status);

        // A brand finance member reported a payment; deleting them keeps the payment for both parties.
        var finance = w.BrandFinance;
        var deposit = (await w.Collaboration(deal)).Obligations.Single(o => o.Kind == ObligationKind.Deposit);
        Assert.True((await w.Report(finance, deposit.Id, deposit.Revision, "VIR-DEL")).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.DeleteAsync(finance, "DELETE"))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await A(s => s.DeleteAsync(finance with { Reauthenticated = true }, "delete"))).Status);
        Assert.True((await A(s => s.DeleteAsync(finance with { Reauthenticated = true }, "DELETE"))).Succeeded);

        var account = await w.Db.Data(d => d.Accounts.SingleAsync(a => a.Id == finance.UserId));
        Assert.Equal(AccountDeletionRules.DeletedEmail(finance.UserId), account.Email);
        Assert.False(account.EmailConfirmed);
        Assert.False(await w.Db.Data(d => d.Memberships.AnyAsync(m => m.UserId == finance.UserId && m.Status == MembershipStatus.Active)));
        Assert.True(await w.Db.Data(d => d.UserAccessStates.AnyAsync(u => u.UserId == finance.UserId && u.DeletedUtc != null)));
        var again = await w.Db.ActorAsync(finance.UserId, w.Brand.Workspace);
        Assert.False(again.HasWorkspace);
        // The counterparty still sees the transfer report; the audit trail is kept.
        Assert.Equal("VIR-DEL", (await w.Obligation(deal, deposit.Id, w.Creator)).Reports.Single().Reference);
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.PaymentReported && a.UserId == finance.UserId)));
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.AccountDeleted && a.UserId == finance.UserId)));
    }

    [Fact]
    public async Task A_sole_owner_without_open_work_archives_the_workspace_and_erases_files_only_they_relied_on()
    {
        var (user, ws) = await w.Db.CreateOwnerAsync($"solo{Guid.NewGuid():N}@example.test", WorkspaceType.Creator, "Solo Studio");
        var me = await w.Db.ActorAsync(user, ws);
        Assert.True((await w.Call<ProfileService, Result>(s => s.SetImageAsync(me, ProfileImage.Avatar, Png("me.png")))).Succeeded);
        var file = await w.Db.Data(d => d.Files.SingleAsync(f => f.UploadedByUserId == user));
        Assert.True((await A(s => s.DeleteAsync(me with { Reauthenticated = true }, "DELETE"))).Succeeded);
        var erased = await w.Db.Data(d => d.Files.AsNoTracking().SingleAsync(f => f.Id == file.Id));
        Assert.Equal((StoredFile.ErasedName, true), (erased.FileName, erased.ErasedUtc != null));
        Assert.Equal(WorkspaceStatus.Archived, (await w.Db.Data(d => d.Workspaces.SingleAsync(x => x.Id == ws))).Status);
        // The erasure is the only permitted change to a file row, and it is final.
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "Files" SET "FileName" = 'back.png' WHERE "Id" = '{file.Id}'"""));
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""DELETE FROM "Files" WHERE "Id" = '{file.Id}'"""));
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "Files" SET "SizeBytes" = 1 WHERE "Id" = '{file.Id}'"""));
    }

    [Fact]
    public async Task Migration_keeps_messages_and_files_across_up_down_up()
    {
        var deal = await w.NewDealAsync();
        Assert.True((await w.Call<PartnershipService, Result>(s => s.SendMessageAsync(w.Creator, deal, "Before the round trip"))).Succeeded);
        var messages = await w.Db.Data(d => d.Messages.CountAsync());
        var files = await w.Db.Data(d => d.Files.CountAsync());
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_AccountsAndTerms")).Last());
        await migrator.MigrateAsync();
        Assert.Equal(messages, await w.Db.Data(d => d.Messages.CountAsync()));
        Assert.Equal(files, await w.Db.Data(d => d.Files.CountAsync()));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }
}
