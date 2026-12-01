using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>
/// A throwaway PostgreSQL database per test class, created on the development server from compose.yaml
/// (override with PARTNERLY_TEST_POSTGRES). Run `docker compose up -d db` before the tests.
/// </summary>
public sealed class TestDb : IAsyncLifetime
{
    public static string ServerConnection =>
        Environment.GetEnvironmentVariable("PARTNERLY_TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5434;Username=partnerly;Password=local-partnerly;Database=postgres";

    private readonly string name = "partnerly_test_" + Guid.NewGuid().ToString("N")[..12];
    public string ConnectionString => new NpgsqlConnectionStringBuilder(ServerConnection) { Database = name }.ConnectionString;
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 11, 27, 9, 0, 0, TimeSpan.Zero));
    /// <summary>Upload storage for this database (deleted with it). Small caps keep the size tests fast.</summary>
    public string FilesRoot { get; } = Path.Combine(Path.GetTempPath(), "partnerly-files-" + Guid.NewGuid().ToString("N")[..12]);
    public static readonly FileLimits Limits = new(MaxVideoBytes: 64 * 1024, MaxOtherBytes: 32 * 1024, MaxFilesPerUpload: 3);
    public ServiceProvider Services { get; private set; } = null!;

    /// <summary>Set to false to create the database empty (for migration tests).</summary>
    public bool Migrate { get; init; } = true;

    /// <summary>Plan enforcement for this database (V4b E2). Default: off, as in production.</summary>
    public PlanSettings Plans { get; init; } = new();

    /// <summary>The antivirus used by this database's services (V4b E4).</summary>
    public EicarScanner Scanner { get; } = new();

    public async Task InitializeAsync()
    {
        await using (var conn = new NpgsqlConnection(ServerConnection))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddPartnerlyInfrastructure(ConnectionString);
        services.AddPartnerlyFileStore(FilesRoot);
        services.AddSingleton(Limits);
        services.AddSingleton(Plans);
        services.AddSingleton<IMalwareScanner>(Scanner);
        services.AddPartnerlyApplication();
        Services = services.BuildServiceProvider();
        if (Migrate)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>().Database.MigrateAsync();
        }
    }

    public async Task DisposeAsync()
    {
        await Services.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(ServerConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
        try { if (Directory.Exists(FilesRoot)) Directory.Delete(FilesRoot, recursive: true); }
        catch (IOException) { /* a temp folder left behind must not fail the run */ }
    }

    public AsyncServiceScope Scope() => Services.CreateAsyncScope();

    public async Task<T> Run<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Scope();
        return await action(scope.ServiceProvider);
    }

    public Task Run(Func<IServiceProvider, Task> action) => Run<bool>(async sp => { await action(sp); return true; });

    public Task<Guid> CreateUserAsync(string email, bool confirmed = true) => Run(async sp =>
    {
        var db = sp.GetRequiredService<PartnerlyDbContext>();
        var user = new IdentityUser<Guid>
        {
            Id = Guid.NewGuid(), Email = email, UserName = email, NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(), EmailConfirmed = confirmed, SecurityStamp = Guid.NewGuid().ToString("N")
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    });

    /// <summary>Creates a user and a workspace they own.</summary>
    public async Task<(Guid User, Guid Workspace)> CreateOwnerAsync(string email, WorkspaceType type, string? name = null)
    {
        var user = await CreateUserAsync(email);
        var result = await Run(sp => sp.GetRequiredService<OnboardingService>()
            .CreateWorkspaceAsync(user, new NewWorkspaceRequest(name ?? email.Split('@')[0], type), "127.0.0.1"));
        Assert.True(result.Succeeded, result.Message);
        return (user, result.Value);
    }

    public Task<ActorContext> ActorAsync(Guid user, Guid? workspace) =>
        Run(sp => sp.GetRequiredService<ActorResolver>().ResolveAsync(user, workspace, "127.0.0.1"));

    /// <summary>An agency member's actor with a client scope requested (the resolver decides whether it applies).</summary>
    public Task<ActorContext> ActorAsync(Guid user, Guid workspace, Guid? clientScope) =>
        Run(sp => sp.GetRequiredService<ActorResolver>().ResolveAsync(user, workspace, clientScope, "127.0.0.1"));

    /// <summary>Adds an active membership directly (bypassing invitations) for test setup.</summary>
    public Task AddMemberAsync(Guid user, Guid workspace, WorkspaceType type, string roleCode) => Run(async sp =>
    {
        var data = sp.GetRequiredService<IPartnerlyData>();
        var role = RoleCatalog.Roles.Single(r => r.WorkspaceType == type && r.Code == roleCode);
        data.Memberships.Add(new Membership { Id = Guid.NewGuid(), UserId = user, WorkspaceId = workspace, RoleId = role.Id, JoinedUtc = Clock.GetUtcNow().UtcDateTime });
        await data.SaveChangesAsync();
    });

    internal Task<T> Data<T>(Func<IPartnerlyData, Task<T>> query) => Run(sp => query(sp.GetRequiredService<IPartnerlyData>()));
}
