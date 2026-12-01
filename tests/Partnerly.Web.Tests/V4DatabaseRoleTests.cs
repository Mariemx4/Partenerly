using System.Net;
using System.Security.Cryptography;
using Npgsql;
using Partnerly.Application.Tests;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Web.Tests;

/// <summary>
/// The app as deployed (V4b E4): the database is migrated by the one-off migrate step with the owner connection, and the
/// web host runs as the runtime role (rows only, no DDL), without migrating at startup.
/// </summary>
public sealed class RuntimeRoleApp : WebApp
{
    public string Role { get; } = "app_" + Guid.NewGuid().ToString("N")[..10];
    private readonly string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    public string RuntimeConnection { get; private set; } = "";

    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["ConnectionStrings:Partnerly"] = RuntimeConnection, ["Database:MigrateOnStartup"] = "false"
    };

    protected override async Task BeforeStartAsync()
    {
        Assert.Equal(0, await DatabaseRoles.MigrateAsync(Db.ConnectionString, Role, password, TextWriter.Null));
        RuntimeConnection = new NpgsqlConnectionStringBuilder(Db.ConnectionString) { Username = Role, Password = password }.ConnectionString;
    }

    protected override async Task AfterStopAsync()
    {
        await using var conn = new NpgsqlConnection(TestDb.ServerConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP ROLE IF EXISTS \"{Role}\"", conn);
        await cmd.ExecuteNonQueryAsync();
    }
}

public sealed class V4DatabaseRoleTests(RuntimeRoleApp app) : IClassFixture<RuntimeRoleApp>
{
    private async Task<object?> AsRuntime(string sql)
    {
        await using var conn = new NpgsqlConnection(app.RuntimeConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return await cmd.ExecuteScalarAsync();
    }

    [Fact]
    public async Task The_app_works_as_the_runtime_role()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = await app.SignInAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Workspace")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Settings?tab=plan")).StatusCode);
        Assert.True((long)(await AsRuntime("""SELECT count(*) FROM "Workspaces" """))! >= 1);
    }

    [Theory]
    [InlineData("CREATE TABLE intruder (id int)")]
    [InlineData("""ALTER TABLE "Workspaces" ADD COLUMN intruder int""")]
    [InlineData("""DROP TABLE "AuditEntries" """)]
    [InlineData("""TRUNCATE "Notifications" """)]
    [InlineData("""DROP TRIGGER "TR_Files_Guard" ON "Files" """)]
    [InlineData("""INSERT INTO "__EFMigrationsHistory" ("MigrationId","ProductVersion") VALUES ('x','y')""")]
    [InlineData("""DELETE FROM "AuditEntries" """)]
    [InlineData("CREATE TEMP TABLE scratch (id int)")]
    public async Task The_runtime_role_has_no_ddl_and_cannot_touch_history(string sql)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => AsRuntime(sql));
        Assert.Contains(error.SqlState, new[] { "42501", "42P01" }); // insufficient privilege (or object hidden)
    }
}
