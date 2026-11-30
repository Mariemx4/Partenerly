using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V3 C1: agency publishing grants become mandates; team grants stay; Up → Down → Up keeps the relationships.</summary>
public sealed class V3MandateMigrationTests(World w) : IClassFixture<World>
{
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
    public async Task Agency_grants_become_mandates_and_survive_up_down_up()
    {
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_MandatesFromGrants")).Last();
        // Created through the current model before the schema moves back (onboarding writes audit columns added later).
        var (_, second) = await w.Db.CreateOwnerAsync($"ag{Guid.NewGuid():N}@example.test", WorkspaceType.Agency, "Second Agency");
        await migrator.MigrateAsync(previous);
        // Brand accepted both agencies (only one may stay active); creator invited the agency (pending); the outsider has a team grant.
        await Exec($"""
            INSERT INTO "Grants" ("Id","OwnerId","DelegateId","Kind","Accepted") VALUES
              (gen_random_uuid(),'{w.Brand.Workspace}','{w.Agency.Workspace}','Agency',true),
              (gen_random_uuid(),'{w.Brand.Workspace}','{second}','Agency',true),
              (gen_random_uuid(),'{w.Creator.Workspace}','{w.Agency.Workspace}','Agency',false),
              (gen_random_uuid(),'{w.Outsider.Workspace}','{w.Brand.Workspace}','Team',true);
            """);

        await migrator.MigrateAsync();
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "Mandates" WHERE "ClientId" = '{w.Brand.Workspace}' AND "Status" = 'active'"""));
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "Mandates" WHERE "ClientId" = '{w.Brand.Workspace}' AND "Status" = 'pending'"""));
        Assert.Equal("pending", await Scalar<string>($"""SELECT "Status" FROM "Mandates" WHERE "ClientId" = '{w.Creator.Workspace}'"""));
        Assert.Equal("creator", await Scalar<string>($"""SELECT "ClientType" FROM "Mandates" WHERE "ClientId" = '{w.Creator.Workspace}'"""));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM "Grants" WHERE "Kind" = 'Agency'"""));
        Assert.Equal(1L, await Scalar<long>("""SELECT count(*) FROM "Grants" WHERE "Kind" = 'Team'"""));
        Assert.True(await Scalar<bool>($"""SELECT v."RequiresApproval" FROM "Mandates" m JOIN "MandateVersions" v ON v."Id" = m."ActiveVersionId" WHERE m."ClientId" = '{w.Brand.Workspace}'"""));
        // The migrated mandates are normal ones: the brand sees them and can answer the pending one.
        var page = (await w.Call<MandateService, Result<ClientAccessPage>>(s => s.ClientPageAsync(w.Brand))).Value!;
        Assert.Equal(["campaigns"], page.Mandates.Single(m => m.Status == MandateStatus.Active).Active!.Capabilities);
        Assert.True(page.Mandates.Single(m => m.Status == MandateStatus.Pending).CanAnswer);

        await migrator.MigrateAsync(previous);
        Assert.Equal(2L, await Scalar<long>($"""SELECT count(*) FROM "Grants" WHERE "OwnerId" = '{w.Brand.Workspace}' AND "Kind" = 'Agency'"""));
        Assert.Equal(1L, await Scalar<long>($"""SELECT count(*) FROM "Grants" WHERE "OwnerId" = '{w.Brand.Workspace}' AND "Kind" = 'Agency' AND "Accepted" """));
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.tables WHERE table_name = 'Mandates'"""));

        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(3L, await Scalar<long>("""SELECT count(*) FROM "Mandates" """));
        Assert.Equal(1L, await Scalar<long>("""SELECT count(*) FROM "Mandates" WHERE "Status" = 'active'"""));
    }
}

public sealed class V3ActingMigrationTests(World w) : IClassFixture<World>
{
    private async Task<T> Scalar<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Approval_columns_and_audit_attribution_survive_up_down_up()
    {
        var sent = await w.NewDealAsync(); // a direct application: 900 TND
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_ActingForClients")).Last();
        await migrator.MigrateAsync(previous);
        Assert.Equal(0L, await Scalar<long>("""SELECT count(*) FROM information_schema.columns WHERE table_name = 'AuditEntries' AND column_name = 'MandateVersionId'"""));
        Assert.Equal("Proposed", await Scalar<string>($"""SELECT "Stage" FROM "Proposals" WHERE "Id" = '{sent}'"""));
        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(900m, await Scalar<decimal>($"""SELECT "ReleasedFee" FROM "Proposals" WHERE "Id" = '{sent}'"""));
        Assert.Equal(1L, await Scalar<long>("""SELECT count(DISTINCT trigger_name) FROM information_schema.triggers WHERE trigger_name = 'TR_OfferApprovals_AppendOnly'"""));
    }
}

public sealed class V3ClientDetailsMigrationTests(World w) : IClassFixture<World>
{
    private async Task<long> Count(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Client_details_and_network_tables_are_added_up_down_up_keeping_mandates()
    {
        Assert.True((await w.Call<MandateService, Result>(s => s.InviteAsync(w.Agency, w.BrandEmail,
            new MandateTerms(["campaigns"], true, null, null, w.Today, null, null)))).Succeeded);
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_ClientDetailsAndNetwork")).Last();
        await migrator.MigrateAsync(previous);
        Assert.Equal(1L, await Count("""SELECT count(*) FROM "Mandates" """));
        Assert.Equal(0L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name IN ('ClientDetails','CreatorNetwork')"""));
        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(1L, await Count("""SELECT count(*) FROM "Mandates" """));
        Assert.Equal(2L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name IN ('ClientDetails','CreatorNetwork')"""));
    }
}
