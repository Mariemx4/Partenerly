using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

public sealed class TeamServiceTests(TestDb db) : IClassFixture<TestDb>
{
    private static string Email() => $"u{Guid.NewGuid():N}@example.test";
    private static Guid Role(WorkspaceType type, string code) => RoleCatalog.Roles.Single(r => r.WorkspaceType == type && r.Code == code).Id;

    private Task<Result<InvitationIssued>> Invite(ActorContext actor, string email, Guid role) =>
        db.Run(sp => sp.GetRequiredService<TeamService>().InviteAsync(actor, new InviteMemberRequest(email, role)));

    private Task<Result<Guid>> Accept(Guid user, string token) =>
        db.Run(sp => sp.GetRequiredService<TeamService>().AcceptAsync(user, token, "127.0.0.1"));

    [Fact]
    public async Task Owner_invites_member_who_accepts_once()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var memberEmail = Email();
        var member = await db.CreateUserAsync(memberEmail);
        var issued = await Invite(await db.ActorAsync(owner, ws), memberEmail, Role(WorkspaceType.Brand, "marketing_manager"));
        Assert.True(issued.Succeeded);
        Assert.Equal(TeamService.InviteSentMessage, issued.Message);

        var accepted = await Accept(member, issued.Value!.Token);
        Assert.True(accepted.Succeeded);
        Assert.Equal(ws, accepted.Value);
        var actor = await db.ActorAsync(member, ws);
        Assert.True(actor.Has(Permissions.CampaignCreate));
        Assert.False(actor.Has(Permissions.TeamManage));

        // Single use: the same token cannot be used again, even by the same person.
        var again = await Accept(member, issued.Value.Token);
        Assert.Equal(ResultStatus.ValidationFailed, again.Status);
        Assert.Equal(Invitation.InvalidMessage, again.Message);
    }

    [Fact]
    public async Task Only_the_token_hash_is_stored()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Agency);
        var issued = await Invite(await db.ActorAsync(owner, ws), Email(), Role(WorkspaceType.Agency, "viewer"));
        var stored = await db.Data(d => d.Invitations.Where(i => i.WorkspaceId == ws).Select(i => i.TokenHash).SingleAsync());
        Assert.NotEqual(issued.Value!.Token, stored);
        Assert.Equal(InvitationTokens.Hash(issued.Value.Token), stored);
        Assert.Equal(64, stored.Length);
    }

    [Fact]
    public async Task Expired_invitation_is_denied()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var email = Email();
        var member = await db.CreateUserAsync(email);
        var issued = await Invite(await db.ActorAsync(owner, ws), email, Role(WorkspaceType.Brand, "viewer"));
        db.Clock.Advance(Invitation.Lifetime + TimeSpan.FromMinutes(1));
        // The class-wide clock only moves forward; other tests in this class only use relative times.
        var result = await Accept(member, issued.Value!.Token);
        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Equal(Invitation.InvalidMessage, result.Message);
        Assert.Equal(InvitationStatus.Expired, await db.Data(d => d.Invitations.Where(i => i.WorkspaceId == ws).Select(i => i.Status).SingleAsync()));
        Assert.False((await db.ActorAsync(member, ws)).HasWorkspace);
    }

    [Fact]
    public async Task Invitation_for_another_email_is_denied_with_the_same_message()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var stranger = await db.CreateUserAsync(Email());
        var issued = await Invite(await db.ActorAsync(owner, ws), Email(), Role(WorkspaceType.Brand, "viewer"));
        var result = await Accept(stranger, issued.Value!.Token);
        Assert.Equal(Invitation.InvalidMessage, result.Message);
        var unknown = await Accept(stranger, InvitationTokens.Create());
        Assert.Equal(Invitation.InvalidMessage, unknown.Message);
    }

    [Fact]
    public async Task Cannot_grant_a_role_with_more_permissions_than_held()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var manager = await db.CreateUserAsync(Email());
        await db.AddMemberAsync(manager, ws, WorkspaceType.Brand, "marketing_manager");
        // Marketing managers have no team.invite: denied outright.
        var denied = await Invite(await db.ActorAsync(manager, ws), Email(), Role(WorkspaceType.Brand, "viewer"));
        Assert.Equal(ResultStatus.Forbidden, denied.Status);

        // A role-changer without payment permissions cannot hand out the finance role.
        var actor = await db.ActorAsync(owner, ws);
        var limited = actor with { Permissions = actor.Permissions.Where(p => p != Permissions.PaymentConfirm).ToHashSet() };
        var escalation = await Invite(limited, Email(), Role(WorkspaceType.Brand, "finance"));
        Assert.Equal(ResultStatus.Forbidden, escalation.Status);
        var allowed = await Invite(limited, Email(), Role(WorkspaceType.Brand, "viewer"));
        Assert.True(allowed.Succeeded);
    }

    [Fact]
    public async Task Owner_role_and_foreign_roles_cannot_be_invited()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var actor = await db.ActorAsync(owner, ws);
        Assert.Equal(ResultStatus.ValidationFailed, (await Invite(actor, Email(), Role(WorkspaceType.Brand, "owner"))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Invite(actor, Email(), Role(WorkspaceType.Agency, "viewer"))).Status);
    }

    [Fact]
    public async Task Last_active_owner_cannot_be_removed_or_demoted()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var actor = await db.ActorAsync(owner, ws);
        var revoke = await db.Run(sp => sp.GetRequiredService<TeamService>().RevokeAsync(actor, actor.MembershipId!.Value));
        Assert.Equal(ResultStatus.Conflict, revoke.Status);
        var demote = await db.Run(sp => sp.GetRequiredService<TeamService>().ChangeRoleAsync(actor, actor.MembershipId!.Value, Role(WorkspaceType.Brand, "viewer")));
        Assert.Equal(ResultStatus.Conflict, demote.Status);
        Assert.True((await db.ActorAsync(owner, ws)).Has(Permissions.TeamManage));

        // With a second owner the first one may step down.
        var second = await db.CreateUserAsync(Email());
        await db.AddMemberAsync(second, ws, WorkspaceType.Brand, "owner");
        var allowed = await db.Run(sp => sp.GetRequiredService<TeamService>().ChangeRoleAsync(actor, actor.MembershipId!.Value, Role(WorkspaceType.Brand, "viewer")));
        Assert.True(allowed.Succeeded, allowed.Message);
        Assert.False((await db.ActorAsync(owner, ws)).Has(Permissions.TeamManage));
    }

    [Fact]
    public async Task Revoked_membership_blocks_only_that_workspace_and_keeps_the_security_stamp()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Agency);
        var (member, own) = await db.CreateOwnerAsync(Email(), WorkspaceType.Creator);
        await db.AddMemberAsync(member, ws, WorkspaceType.Agency, "viewer");
        var memberActor = await db.ActorAsync(member, ws);
        Assert.True(memberActor.HasWorkspace);
        var stampBefore = await db.Run(sp => sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Users.Where(u => u.Id == member).Select(u => u.SecurityStamp).SingleAsync());

        var ownerActor = await db.ActorAsync(owner, ws);
        var result = await db.Run(sp => sp.GetRequiredService<TeamService>().RevokeAsync(ownerActor, memberActor.MembershipId!.Value));
        Assert.True(result.Succeeded);
        Assert.False((await db.ActorAsync(member, ws)).HasWorkspace);
        // The member's own creator workspace keeps working, and their other sessions are not signed out.
        Assert.True((await db.ActorAsync(member, own)).Has(Permissions.ProposalRead));
        var stampAfter = await db.Run(sp => sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Users.Where(u => u.Id == member).Select(u => u.SecurityStamp).SingleAsync());
        Assert.Equal(stampBefore, stampAfter);
    }

    [Fact]
    public async Task Members_of_another_workspace_are_not_found()
    {
        var (ownerA, wsA) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var (ownerB, wsB) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var b = await db.ActorAsync(ownerB, wsB);
        var a = await db.ActorAsync(ownerA, wsA);
        var result = await db.Run(sp => sp.GetRequiredService<TeamService>().RevokeAsync(a, b.MembershipId!.Value));
        Assert.Equal(ResultStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task One_live_membership_per_user_and_workspace_is_enforced_by_the_database()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Creator);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.AddMemberAsync(owner, ws, WorkspaceType.Creator, "owner"));
    }

    [Fact]
    public async Task Already_a_member_cannot_accept_a_second_membership()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var email = Email();
        var member = await db.CreateUserAsync(email);
        await db.AddMemberAsync(member, ws, WorkspaceType.Brand, "viewer");
        var issued = await Invite(await db.ActorAsync(owner, ws), email, Role(WorkspaceType.Brand, "finance"));
        var result = await Accept(member, issued.Value!.Token);
        Assert.Equal(ResultStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task Audit_log_rejects_updates_and_deletes()
    {
        var (owner, ws) = await db.CreateOwnerAsync(Email(), WorkspaceType.Brand);
        var count = await db.Data(d => d.AuditEntries.CountAsync(a => a.WorkspaceId == ws));
        Assert.True(count >= 1);
        await Assert.ThrowsAnyAsync<Exception>(() => db.Data(d => d.AuditEntries.Where(a => a.WorkspaceId == ws).ExecuteDeleteAsync()));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Data(d => d.AuditEntries.Where(a => a.WorkspaceId == ws)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Action, "tampered"))));
    }
}
