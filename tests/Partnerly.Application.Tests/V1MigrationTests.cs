using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V1 schema change (campaign drafts + revision) migrates Up → Down → Up with existing rows kept.</summary>
public sealed class V1MigrationTests : IAsyncLifetime
{
    private const string Before = "20261127104450_WorkspacesAndMemberships";
    private readonly TestDb db = new() { Migrate = false };

    public Task InitializeAsync() => db.InitializeAsync();
    public Task DisposeAsync() => db.DisposeAsync();

    private async Task<bool> ColumnExists(string column)
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM information_schema.columns WHERE table_name = 'Campaigns' AND column_name = @c", conn);
        cmd.Parameters.AddWithValue("c", column);
        return (long)(await cmd.ExecuteScalarAsync())! == 1;
    }

    [Fact]
    public async Task Campaign_drafts_and_revision_migrate_up_down_up()
    {
        await using var scope = db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(Before);
        Assert.False(await ColumnExists("IsDraft"));
        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync();
            var sql = """
                INSERT INTO "AspNetUsers" ("Id","UserName","NormalizedUserName","Email","NormalizedEmail","EmailConfirmed","PhoneNumberConfirmed","TwoFactorEnabled","LockoutEnabled","AccessFailedCount")
                VALUES ('20000000-0000-4000-8000-000000000001','k@x.test','K@X.TEST','k@x.test','K@X.TEST',true,false,false,true,0);
                INSERT INTO "Workspaces" ("Id","Type","Name","City","Specialty","Bio","Listed","HiddenByModerator","Status","CreatedBy","CreatedUtc")
                VALUES ('20000000-0000-4000-8000-000000000001','brand','Kept','Tunis','S','B',true,false,'active','20000000-0000-4000-8000-000000000001',now());
                INSERT INTO "Campaigns" ("Id","OwnerId","Title","Brief","Budget","Currency","Deadline","IsOpen")
                VALUES ('20000000-0000-4000-8000-000000000002','20000000-0000-4000-8000-000000000001','Kept brief','B',10,'TND','2030-01-01',true);
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync();
        }

        await migrator.MigrateAsync();
        Assert.True(await ColumnExists("IsDraft"));
        Assert.True(await ColumnExists("Revision"));
        var kept = await context.Database.SqlQueryRaw<bool>("""SELECT "IsDraft" AS "Value" FROM "Campaigns" WHERE "Title" = 'Kept brief'""").SingleAsync();
        Assert.False(kept); // existing campaigns stay published

        await migrator.MigrateAsync(Before);
        Assert.False(await ColumnExists("IsDraft"));
        Assert.False(await ColumnExists("Revision"));

        await migrator.MigrateAsync();
        Assert.True(await ColumnExists("IsDraft"));
        Assert.Equal(1, await context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM "Campaigns" WHERE "Title" = 'Kept brief'""").SingleAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }
}
