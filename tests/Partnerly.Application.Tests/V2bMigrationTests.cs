using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>
/// V2b migrations go Up → Down → Up with existing data kept. Each test class owns its database, so a test that moves the
/// schema back and forth never disturbs another.
/// </summary>
public sealed class V2bPaymentMigrationTests(World w) : IClassFixture<World>
{
    private const string V2a = "20261127163309_CompletionAndCancellation";

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<T> Scalar<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Interim_reports_become_payment_records_and_survive_up_down_up()
    {
        // V2b data: deposit reported then confirmed, balance reported then rejected (pending again).
        var id = await w.NewDealAsync(DealStage.Accepted);
        var c = await w.Collaboration(id);
        var deposit = c.Obligations.Single(o => o.Kind == ObligationKind.Deposit);
        var balance = c.Obligations.Single(o => o.Kind == ObligationKind.Balance);
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision, "DEP")).Succeeded);
        Assert.True((await w.ConfirmReceipt(id, deposit.Id)).Succeeded);
        Assert.True((await w.Report(w.Brand, balance.Id, balance.Revision, "BAL")).Succeeded);
        var b = await w.Obligation(id, balance.Id, w.Creator);
        Assert.True((await w.Call<PaymentService, Result>(s => s.RejectAsync(w.Creator, balance.Id, b.OpenReport!.Id, b.Revision, "Not received"))).Succeeded);

        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(V2a);
        // Down keeps the obligation states and restores the interim columns from the records.
        Assert.Equal("paid", await Scalar<string>($"""SELECT "Status" FROM "PaymentObligations" WHERE "Id" = '{deposit.Id}'"""));
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "PaymentObligations" WHERE "Id" = '{deposit.Id}' AND "ReportedUtc" IS NOT NULL AND "PaidUtc" IS NOT NULL"""));
        Assert.Equal("pending", await Scalar<string>($"""SELECT "Status" FROM "PaymentObligations" WHERE "Id" = '{balance.Id}'"""));
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "PaymentObligations" WHERE "Id" = '{balance.Id}' AND "ReportedUtc" IS NULL"""));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'PaymentReports'"""));
        // An interim V2a report made while the schema was old.
        await Exec($"""UPDATE "PaymentObligations" SET "Status" = 'reported', "ReportedUtc" = '2026-11-27 10:00', "ReportedByUserId" = '{w.Brand.UserId}' WHERE "Id" = '{balance.Id}'""");

        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal("reported", await Scalar<string>($"""SELECT "Status" FROM "PaymentObligations" WHERE "Id" = '{balance.Id}'"""));
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "PaymentReports" WHERE "ObligationId" = '{balance.Id}' AND "Method" = 'other' AND "ReportedByUserId" = '{w.Brand.UserId}'"""));
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "PaymentReports" r JOIN "PaymentReportDecisions" d ON d."ReportId" = r."Id" WHERE r."ObligationId" = '{deposit.Id}' AND d."Decision" = 'confirmed'"""));
        Assert.Equal(450m, await Scalar<decimal>($"""SELECT "Amount" FROM "PaymentObligations" WHERE "Id" = '{deposit.Id}'"""));
        // The migrated report is a normal open report: the creator can confirm it, and completion sees both paid.
        Assert.True((await w.ConfirmReceipt(id, balance.Id)).Succeeded);
        Assert.All((await w.Collaboration(id)).Obligations, o => Assert.Equal(ObligationStatus.Paid, o.Status));
        // Triggers are back after Up.
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""DELETE FROM "PaymentReports" WHERE "ObligationId" = '{deposit.Id}'"""));
    }
}

public sealed class V2bMeetingMigrationTests(World w) : IClassFixture<World>
{
    private const string PaymentReports = "20261127172838_PaymentReports";

    private async Task<T> Scalar<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Meetings_become_versioned_and_survive_up_down_up()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var kept = await w.ScheduleAsync(w.Brand, id, w.Meeting("Kick-off", daysAhead: 2));
        var dropped = await w.ScheduleAsync(w.Brand, id, w.Meeting("Dropped", daysAhead: 3));
        var m = (await w.Collaboration(id)).Meetings.Single(x => x.Id == dropped);
        Assert.True((await w.Call<CalendarService, Result<Guid>>(s => s.CancelAsync(w.Brand, dropped, m.Revision, null))).Succeeded);

        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PaymentReports);
        // Down: one V2a row per scheduled meeting.
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "Meetings" WHERE "ProposalId" = '{id}' AND "Subject" = 'Kick-off'"""));
        Assert.Equal(0L, await Scalar<long>($"""SELECT count(*) FROM "Meetings" WHERE "Subject" = 'Dropped'"""));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.tables WHERE table_name IN ('MeetingVersions','MeetingRsvps','LegacyMeetings')"""));

        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "Meetings" m JOIN "MeetingVersions" v ON v."MeetingId" = m."Id" WHERE m."CollaborationId" = '{id}' AND v."VersionNo" = 1 AND v."Title" = 'Kick-off'"""));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'LegacyMeetings'"""));
        // The migrated meeting works like any other: the creator can answer it.
        var migrated = (await w.Collaboration(id, w.Creator)).Meetings.Single();
        Assert.Equal(("Kick-off", true), (migrated.Current.Title, migrated.CanRespond));
        Assert.True((await w.Call<CalendarService, Result<Guid>>(s => s.RespondAsync(w.Creator, migrated.Id, 1, RsvpResponse.Accepted))).Succeeded);
        _ = kept;
    }
}

public sealed class V2bNotificationMigrationTests(World w) : IClassFixture<World>
{
    private const string Meetings = "20261128104955_VersionedMeetings";

    private async Task<T> Scalar<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Read_flags_become_per_member_reads_and_survive_up_down_up()
    {
        var id = await w.NewDealAsync(); // a proposal.received notification for the brand (owner + 4 staff)
        var note = (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Brand))).Value!.Single(n => n.ResourceId == id);
        Assert.True((await w.Call<NotificationService, Result<NotificationDto>>(s => s.OpenAsync(w.Brand, note.Id))).Succeeded);

        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(Meetings);
        Assert.True(await Scalar<bool>($"""SELECT "IsRead" FROM "Notifications" WHERE "Id" = {note.Id}"""));
        // A V2a-era notification, read, with a long text.
        await Exec($"""INSERT INTO "Notifications" ("RecipientId","ProposalId","Text","IsRead","CreatedUtc") VALUES ('{w.Brand.Workspace}','{id}','{new string('x', 400)}',true,now())""");

        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        var legacy = await Scalar<long>($"""SELECT "Id" FROM "Notifications" WHERE "Kind" = 'legacy' AND "ProposalId" = '{id}' ORDER BY "Id" DESC LIMIT 1""");
        Assert.Equal(300, await Scalar<int>($"""SELECT length("Text") FROM "Notifications" WHERE "Id" = {legacy}"""));
        // Read for every active member of the brand (owner, viewer, finance, marketing, content = 5).
        Assert.Equal(5L, await Scalar<long>($"""SELECT count(*) FROM "NotificationReads" WHERE "NotificationId" = {legacy}"""));
        Assert.Equal(5L, await Scalar<long>($"""SELECT count(*) FROM "NotificationReads" WHERE "NotificationId" = {note.Id}"""));
        // Legacy notifications are shown only to roles that may see money; the content manager does not see it.
        var content = (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.BrandContent))).Value!;
        Assert.DoesNotContain(content, n => n.Id == legacy);
        var owner = (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Brand))).Value!;
        Assert.True(owner.Single(n => n.Id == legacy).IsRead);
    }
}

public sealed class V2bProfileMigrationTests(World w) : IClassFixture<World>
{
    private const string Notifications = "20261128";

    private async Task<long> Count(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Profile_tables_are_added_without_touching_existing_workspaces_up_down_up()
    {
        Assert.True((await w.Call<ProfileService, Result>(s => s.AddSocialAsync(w.Creator,
            new AddSocialRequest("Instagram", "lina", "https://instagram.example/lina", 10, null)))).Succeeded);
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_ProfilesAndRelationships")).Last();
        Assert.StartsWith(Notifications, previous);
        var workspaces = await Count("""SELECT count(*) FROM "Workspaces" """);
        await migrator.MigrateAsync(previous);
        Assert.Equal(workspaces, await Count("""SELECT count(*) FROM "Workspaces" """));
        Assert.Equal(0L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name IN ('SocialAccounts','SavedProfiles','RateCardItems')"""));
        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(workspaces, await Count("""SELECT count(*) FROM "Workspaces" WHERE "ShowRates" """));
    }
}
