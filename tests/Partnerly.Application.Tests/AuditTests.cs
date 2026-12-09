using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Every sensitive action listed in the brief writes an audit entry (who, workspace, what, which record, when, IP).</summary>
public sealed class AuditTests(World w) : IClassFixture<World>
{
    private Task<List<AuditEntry>> Entries(string action) =>
        w.Db.Data(d => d.AuditEntries.Where(a => a.Action == action).ToListAsync());

    [Fact]
    public async Task Membership_role_and_invitation_changes_are_audited()
    {
        var viewer = RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Brand && r.Code == "viewer").Id;
        var finance = RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Brand && r.Code == "finance").Id;
        var email = $"m{Guid.NewGuid():N}@example.test";
        var user = await w.Db.CreateUserAsync(email);
        var issued = await w.Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(w.Brand, new InviteMemberRequest(email, viewer)));
        await w.Call<TeamService, Result<Guid>>(s => s.AcceptAsync(user, issued.Value!.Token, "198.51.100.7"));
        var member = await w.Db.ActorAsync(user, w.Brand.Workspace);
        await w.Call<TeamService, Result>(s => s.ChangeRoleAsync(w.Brand, member.MembershipId!.Value, finance));
        await w.Call<TeamService, Result>(s => s.RevokeAsync(w.Brand, member.MembershipId!.Value));
        var second = await w.Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(w.Brand, new InviteMemberRequest(email, viewer)));
        var invitationId = await w.Db.Data(d => d.Invitations.Where(i => i.TokenHash == InvitationTokens.Hash(second.Value!.Token)).Select(i => i.Id).SingleAsync());
        await w.Call<TeamService, Result>(s => s.RevokeInvitationAsync(w.Brand, invitationId));

        var created = (await Entries(AuditActions.InvitationCreated)).Where(a => a.WorkspaceId == w.Brand.WorkspaceId).ToList();
        Assert.True(created.Count >= 2);
        Assert.All(created, a => Assert.Equal(w.Brand.UserId, a.UserId));
        var accepted = Assert.Single(await Entries(AuditActions.InvitationAccepted), a => a.UserId == user);
        Assert.Equal("198.51.100.7", accepted.IpAddress);
        Assert.Equal(member.MembershipId.ToString(), accepted.EntityId);
        var changed = Assert.Single(await Entries(AuditActions.MembershipRoleChanged), a => a.EntityId == member.MembershipId.ToString());
        Assert.Equal("from=viewer;to=finance", changed.Details);
        Assert.Single(await Entries(AuditActions.MembershipRevoked), a => a.EntityId == member.MembershipId.ToString());
        Assert.Single(await Entries(AuditActions.InvitationRevoked), a => a.EntityId == invitationId.ToString());
    }

    [Fact]
    public async Task Publishing_grant_changes_are_audited()
    {
        await w.Call<AccessService, Result>(s => s.InviteAsync(w.Outsider, w.AgencyEmail, GrantKind.Team));
        var grant = (await w.Call<AccessService, Result<AccessPage>>(s => s.GetAsync(w.Agency))).Value!.Grants.Single(g => g.OwnerId == w.Outsider.WorkspaceId);
        await w.Call<AccessService, Result>(s => s.AcceptAsync(w.Agency, grant.Id));
        await w.Call<AccessService, Result>(s => s.RemoveAsync(w.Outsider, grant.Id));
        Assert.Single(await Entries(AuditActions.GrantCreated), a => a.EntityId == grant.Id.ToString() && a.WorkspaceId == w.Outsider.WorkspaceId);
        Assert.Single(await Entries(AuditActions.GrantAccepted), a => a.EntityId == grant.Id.ToString() && a.WorkspaceId == w.Agency.WorkspaceId);
        Assert.Single(await Entries(AuditActions.GrantRemoved), a => a.EntityId == grant.Id.ToString());
    }

    [Fact]
    public async Task Stage_changes_payments_switch_denials_moderation_and_admin_grants_are_audited()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var deposit = (await w.Collaboration(id)).Obligations.First();
        Assert.True((await w.Report(w.BrandFinance, deposit.Id, deposit.Revision)).Succeeded);
        var stage = (await Entries(AuditActions.ProposalStageChanged)).Single(a => a.EntityId == id.ToString() && a.Details == "from=Proposed;to=Accepted;version=1");
        Assert.Equal((w.Brand.UserId, w.Brand.WorkspaceId), (stage.UserId!.Value, stage.WorkspaceId!.Value));
        var payment = (await Entries(AuditActions.PaymentReported)).Single(a => a.EntityId == deposit.Id.ToString());
        Assert.Equal(w.BrandFinance.UserId, payment.UserId);
        Assert.Contains("method=BankTransfer", payment.Details);

        await w.Call<ActorResolver, Result<Guid>>(r => r.SwitchAsync(w.Agency.UserId, w.Outsider.Workspace, "192.0.2.1"));
        Assert.Contains(await Entries(AuditActions.WorkspaceSwitchDenied), a => a.UserId == w.Agency.UserId && a.IpAddress == "192.0.2.1");

        await w.Call<ModerationService, Result>(s => s.SetVisibilityAsync(w.Outsider with { PlatformRole = PlatformRole.Admin }, w.Agency.Workspace, true));
        Assert.Contains(await Entries(AuditActions.ModerationVisibility), a => a.WorkspaceId == w.Agency.WorkspaceId && a.UserId == w.Outsider.UserId);

        var granted = await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(w.Creator.UserId, PlatformRole.Moderator, w.Outsider.UserId));
        Assert.True(granted.Succeeded);
        Assert.Contains(await Entries(AuditActions.PlatformAdminGranted), a => a.EntityId == w.Creator.UserId.ToString() && a.UserId == w.Outsider.UserId);
        // V4a D1: the grant alone gives no staff powers; the sign-in must use an authenticator.
        var actor = await w.Db.ActorAsync(w.Creator.UserId, w.Creator.Workspace);
        Assert.False(actor.IsModerator);
        Assert.True(actor.StaffMfaRequired);
    }

    [Fact]
    public void Audit_log_exposes_no_update_or_delete_operation()
    {
        var methods = typeof(IAuditLog).GetMethods().Select(m => m.Name).ToList();
        Assert.All(methods, name => Assert.True(name.StartsWith("Record", StringComparison.Ordinal), name));
    }

    [Fact]
    public async Task Security_events_are_also_logged_as_warnings_for_alerting()
    {
        await using var scope = w.Db.Scope();
        var logger = new CapturingLogger();
        var audit = new AuditLog(w.Service<IPartnerlyData>(scope), TimeProvider.System, logger);
        audit.Record(w.Brand.UserId, w.Brand.WorkspaceId, "203.0.113.9", AuditActions.WorkspaceSwitchDenied, nameof(Workspace), w.Outsider.WorkspaceId);
        audit.Record(w.Brand, AuditActions.ProfileUpdated, nameof(Workspace), w.Brand.WorkspaceId);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(AuditActions.WorkspaceSwitchDenied, entry.Message);
        Assert.DoesNotContain("203.0.113.9", entry.Message); // IPs stay in the audit table
    }

    private sealed class CapturingLogger : ILogger<AuditLog>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
