using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Partnerly.Infrastructure;

/// <summary>
/// Least-privilege database access (V4b E4). Migrations run as a one-off step with the OWNER connection
/// (`dotnet Partnerly.Web.dll migrate`); the web app runs as a separate RUNTIME role that can read and write rows but owns
/// nothing and has no DDL rights (no CREATE on the schema, not the owner of any table, so no ALTER/DROP/TRUNCATE), and
/// cannot rewrite the migration history or the audit log.
/// </summary>
public static partial class DatabaseRoles
{
    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex RoleName();

    /// <summary>Applies pending migrations as the owner, then (re)grants the runtime role. Returns the process exit code.</summary>
    public static async Task<int> MigrateAsync(string ownerConnection, string? runtimeRole, string? runtimePassword, TextWriter output)
    {
        var options = new DbContextOptionsBuilder<PartnerlyDbContext>().UseNpgsql(ownerConnection).Options;
        await using (var db = new PartnerlyDbContext(options)) await db.Database.MigrateAsync();
        output.WriteLine("Migrations applied.");
        if (!string.IsNullOrWhiteSpace(runtimeRole))
        {
            await GrantRuntimeAsync(ownerConnection, runtimeRole, runtimePassword);
            output.WriteLine($"Runtime role {runtimeRole} has row access only.");
        }
        return 0;
    }

    public static async Task GrantRuntimeAsync(string ownerConnection, string role, string? password)
    {
        if (!RoleName().IsMatch(role)) throw new ArgumentException("The runtime role name must be lower-case letters, digits or underscores.", nameof(role));
        var database = new NpgsqlConnectionStringBuilder(ownerConnection).Database ?? throw new ArgumentException("The connection string names no database.");
        static string Literal(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
        var create = password is { Length: > 0 }
            ? $"""
              DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = {Literal(role)}) THEN
                  CREATE ROLE "{role}" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD {Literal(password)};
                ELSE
                  ALTER ROLE "{role}" LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD {Literal(password)};
                END IF;
              END $$;
              """
            : "";
        var sql = $"""
            {create}
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
            REVOKE CREATE, TEMPORARY ON DATABASE "{database}" FROM PUBLIC;
            GRANT CONNECT ON DATABASE "{database}" TO "{role}";
            GRANT USAGE ON SCHEMA public TO "{role}";
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO "{role}";
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO "{role}";
            ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO "{role}";
            ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO "{role}";
            REVOKE INSERT, UPDATE, DELETE ON "__EFMigrationsHistory" FROM "{role}";
            REVOKE UPDATE, DELETE, TRUNCATE ON "AuditEntries" FROM "{role}";
            """;
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
