using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

public sealed class V4GovernanceTests(World w) : IClassFixture<World>
{
    private async Task<ActorContext> Staff(PlatformRole role = PlatformRole.Moderator)
    {
        var user = await w.Db.CreateUserAsync($"staff{Guid.NewGuid():N}@test.example");
        Assert.True((await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(user, role, null))).Succeeded);
        return ActorContext.WithoutWorkspace(user, role, null) with { Reauthenticated = true };
    }
    [Fact]
    public async Task Workspace_suspension_blocks_only_that_workspace_and_keeps_counterparty_history()
    {
        var deal = await w.NewDealAsync(DealStage.Accepted);
        var staff = await Staff();
        var revision = await w.Db.Data(d => d.Workspaces.Where(x => x.Id == w.Brand.Workspace).Select(x => x.GovernanceRevision).SingleAsync());
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<GovernanceService, Result>(s => s.SuspendWorkspaceAsync(w.Brand, w.Creator.Workspace, true, "Policy breach confirmed.", 0))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<GovernanceService, Result>(s => s.SuspendWorkspaceAsync(staff with { Reauthenticated = false }, w.Brand.Workspace, true, "Policy breach confirmed.", revision))).Status);
        Assert.True((await w.Call<GovernanceService, Result>(s => s.SuspendWorkspaceAsync(staff, w.Brand.Workspace, true, "Policy breach confirmed.", revision))).Succeeded);
        Assert.False((await w.Db.ActorAsync(w.Brand.UserId, w.Brand.Workspace)).HasWorkspace);
        var other = (await w.Call<OnboardingService, Result<Guid>>(s => s.CreateWorkspaceAsync(w.Brand.UserId, new NewWorkspaceRequest("Other workspace", WorkspaceType.Brand), null))).Value;
        Assert.True((await w.Db.ActorAsync(w.Brand.UserId, other)).HasWorkspace);
        Assert.Equal(deal, (await w.Collaboration(deal, w.Creator)).Id);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<DirectoryService, Result<DirectoryProfileDetails>>(s => s.GetAsync(w.Brand.Workspace))).Status);
        Assert.True((await w.Call<GovernanceService, Result>(s => s.SuspendWorkspaceAsync(staff, w.Brand.Workspace, false, "Review completed and access restored.", revision + 1))).Succeeded);
        Assert.True((await w.Db.ActorAsync(w.Brand.UserId, w.Brand.Workspace)).HasWorkspace);
    }
    [Fact]
    public async Task User_suspension_blocks_every_membership_and_self_and_last_admin_are_protected()
    {
        var staff = await Staff();
        var (user, ws) = await w.Db.CreateOwnerAsync($"user{Guid.NewGuid():N}@test.example", WorkspaceType.Brand);
        await w.Db.AddMemberAsync(user, w.Agency.Workspace, WorkspaceType.Agency, "viewer");
        Assert.True((await w.Call<GovernanceService, Result>(s => s.SuspendUserAsync(staff, user, true, "Account policy violation confirmed.", 0))).Succeeded);
        Assert.False((await w.Db.ActorAsync(user, ws)).HasWorkspace);
        Assert.False((await w.Db.ActorAsync(user, w.Agency.Workspace)).HasWorkspace);
        Assert.True((await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace)).HasWorkspace);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<GovernanceService, Result>(s => s.SuspendUserAsync(staff, staff.UserId, true, "Cannot suspend myself here.", 0))).Status);
        var admin = await Staff(PlatformRole.Admin);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<GovernanceService, Result>(s => s.SuspendUserAsync(staff, admin.UserId, true, "Cannot suspend last administrator.", 0))).Status);
        Assert.True((await w.Call<GovernanceService, Result>(s => s.SuspendUserAsync(staff, user, false, "Account review completed successfully.", 1))).Succeeded);
        Assert.True((await w.Db.ActorAsync(user, ws)).HasWorkspace);
    }
    [Fact]
    public async Task Verification_is_evidence_based_private_and_decisions_append_only()
    {
        var staff = await Staff();
        var bytes = V2aFileTests.Png();
        var request = await w.Call<GovernanceService, Result<Guid>>(s => s.RequestVerificationAsync(w.Creator, "Professional identity documentation.", [new UploadInput("identity.png", bytes.Length, () => new MemoryStream(bytes))]));
        Assert.True(request.Succeeded, request.Message);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<GovernanceService, Result>(s => s.VerifyAsync(w.Brand, request.Value, CaseOutcome.Verified, "Identity checked and confirmed.", 0))).Status);
        Assert.True((await w.Call<GovernanceService, Result>(s => s.VerifyAsync(staff, request.Value, CaseOutcome.MoreInformation, "Please provide a current document.", 0))).Succeeded);
        Assert.True((await w.Call<GovernanceService, Result>(s => s.VerifyAsync(staff, request.Value, CaseOutcome.Verified, "Identity checked against documents.", 1))).Succeeded);
        Assert.Equal(VerificationStatus.Verified, await w.Db.Data(d => d.Workspaces.Where(x => x.Id == w.Creator.Workspace).Select(x => x.Verification).SingleAsync()));
        var file = await w.Db.Data(d => d.ModerationEvidence.SingleAsync(x => x.CaseId == request.Value));
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result<FileDownload>>(s => s.EvidenceAsync(w.Creator, request.Value, file.FileId))).Status);
        Assert.Equal(2, await w.Db.Data(d => d.ModerationDecisions.CountAsync(x => x.CaseId == request.Value)));
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Creator))).Value!, n => n.Kind == NotificationKinds.VerificationDecided);
    }
    [Fact]
    public async Task Audit_reader_requires_staff_filters_records_and_audits_itself()
    {
        var staff = await Staff();
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<GovernanceService, Result<IReadOnlyList<AuditRow>>>(s => s.AuditAsync(w.Brand, new()))).Status);
        Assert.True((await w.Call<GovernanceService, Result<IReadOnlyList<AuditRow>>>(s => s.AuditAsync(staff, new(Actor: w.Creator.UserId)))).Succeeded);
        var rows = (await w.Call<GovernanceService, Result<IReadOnlyList<AuditRow>>>(s => s.AuditAsync(staff, new(Actor: staff.UserId, Action: "audit.viewed")))).Value!;
        Assert.NotEmpty(rows); Assert.All(rows, r => Assert.Equal(staff.UserId, r.Actor));
    }
    [Fact]
    public async Task Governance_migration_up_down_up_preserves_existing_memberships_and_agreements()
    {
        var legacy = new World();
        await legacy.InitializeAsync();
        try
        {
        var deal = await legacy.NewDealAsync(DealStage.Accepted);
        await using var scope = legacy.Db.Scope();
        var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrations = db.GetService<IMigrator>();
        var previous = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_GovernanceControls")).Last();
        await migrations.MigrateAsync(previous);
        await migrations.MigrateAsync();
        Assert.Equal(deal, (await legacy.Collaboration(deal)).Id);
        Assert.True((await legacy.Db.ActorAsync(legacy.Creator.UserId, legacy.Creator.Workspace)).HasWorkspace);
        Assert.Equal(VerificationStatus.Unverified, await legacy.Db.Data(d => d.Workspaces.Where(x => x.Id == legacy.Creator.Workspace).Select(x => x.Verification).SingleAsync()));
        }
        finally { await legacy.DisposeAsync(); }
    }

    [Fact]
    public async Task Downgrade_refuses_to_erase_access_decisions()
    {
        var staff = await Staff();
        var user = await w.Db.CreateUserAsync($"protected{Guid.NewGuid():N}@test.example");
        Assert.True((await w.Call<GovernanceService, Result>(s => s.SuspendUserAsync(staff, user, true, "Preserve this access decision.", 0))).Succeeded);
        await using var scope = w.Db.Scope();
        var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var previous = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_GovernanceControls")).Last();
        await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(previous));
        Assert.True(await w.Db.Data(d => d.UserAccessStates.AnyAsync(s => s.UserId == user && s.Suspended)));
    }
}
