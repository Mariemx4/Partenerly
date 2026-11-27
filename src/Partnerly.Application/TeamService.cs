using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record MemberDto(Guid MembershipId, Guid UserId, string Email, Guid RoleId, string RoleName, bool IsOwner, DateTime JoinedUtc, bool IsYou);
public sealed record RoleOption(Guid Id, string Code, string Name);
public sealed record PendingInvitationDto(Guid Id, string Email, string RoleName, DateTime ExpiresUtc);
public sealed record TeamPage(string WorkspaceName, IReadOnlyList<MemberDto> Members, IReadOnlyList<PendingInvitationDto> Invitations,
    IReadOnlyList<RoleOption> InvitableRoles, IReadOnlyList<RoleOption> AssignableRoles, bool CanInvite, bool CanManage);
public sealed record InviteMemberRequest(string Email, Guid RoleId);
/// <summary>The raw token is only for the emailed link. Never log or display it.</summary>
public sealed record InvitationIssued(string Email, string Token);

/// <summary>Team memberships and invitations for the actor's current workspace.</summary>
public sealed class TeamService
{
    public const string InviteSentMessage = "If this address can join the workspace, an invitation is on its way.";

    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal TeamService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<TeamPage>> GetAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.TeamInvite) && !actor.Has(Permissions.TeamManage)) return Result.Forbidden();
        var ws = actor.Workspace;
        var now = Now;
        var name = await data.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).SingleAsync();
        var memberships = await data.Memberships.AsNoTracking()
            .Where(m => m.WorkspaceId == ws && m.Status == MembershipStatus.Active).OrderBy(m => m.JoinedUtc)
            .Select(m => new { m.Id, m.UserId, m.RoleId, RoleName = m.Role.Name, RoleCode = m.Role.Code, m.JoinedUtc }).ToListAsync();
        var userIds = memberships.Select(m => m.UserId).ToList();
        var emails = await data.Accounts.Where(a => userIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Email ?? "");
        var members = memberships.Select(m => new MemberDto(m.Id, m.UserId, emails.GetValueOrDefault(m.UserId, ""), m.RoleId, m.RoleName,
            m.RoleCode == RoleCatalog.OwnerCode, m.JoinedUtc, m.UserId == actor.UserId)).ToList();
        var invitations = await data.Invitations.AsNoTracking()
            .Where(i => i.WorkspaceId == ws && i.Status == InvitationStatus.Pending && i.ExpiresUtc > now)
            .OrderBy(i => i.CreatedUtc).Select(i => new PendingInvitationDto(i.Id, i.Email, i.Role.Name, i.ExpiresUtc)).ToListAsync();
        var roles = await data.Roles.AsNoTracking().Include(r => r.Permissions)
            .Where(r => r.WorkspaceType == actor.WorkspaceType).OrderBy(r => r.Name).ToListAsync();
        var assignable = roles.Where(r => RoleRules.CanGrant(actor.Permissions, r.Permissions.Select(p => p.PermissionCode)))
            .Select(r => new RoleOption(r.Id, r.Code, r.Name)).ToList();
        return new TeamPage(name, members, invitations, assignable.Where(r => r.Code != RoleCatalog.OwnerCode).ToList(), assignable,
            actor.Has(Permissions.TeamInvite), actor.Has(Permissions.TeamManage));
    }

    public async Task<Result<InvitationIssued>> InviteAsync(ActorContext actor, InviteMemberRequest request)
    {
        if (!actor.Has(Permissions.TeamInvite)) return Result.Forbidden();
        var email = request.Email?.Trim() ?? "";
        if (email.Length is 0 or > 254 || !MailAddress.TryCreate(email, out _)) return Result.Invalid("Enter a valid email address.");
        var role = await data.Roles.Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == request.RoleId);
        if (role == null || role.WorkspaceType != actor.WorkspaceType || role.IsOwner)
            return Result.Invalid("Choose a role available for this workspace.");
        if (!RoleRules.CanGrant(actor.Permissions, role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot grant a role with more permissions than your own.");

        var normalized = Invitation.NormalizeEmail(email);
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(actor.Workspace);
        // A newer invitation replaces any pending one for the same address. Whether an account exists is never checked here.
        foreach (var old in await data.Invitations.Where(i => i.WorkspaceId == actor.Workspace && i.Email == normalized
                     && i.Status == InvitationStatus.Pending).ToListAsync())
            old.Status = InvitationStatus.Revoked;
        var token = InvitationTokens.Create();
        var invitation = new Invitation
        {
            Id = Guid.NewGuid(), WorkspaceId = actor.Workspace, RoleId = role.Id, Email = normalized,
            TokenHash = InvitationTokens.Hash(token), InvitedByUserId = actor.UserId, CreatedUtc = Now, ExpiresUtc = Now + Invitation.Lifetime
        };
        data.Invitations.Add(invitation);
        audit.Record(actor, AuditActions.InvitationCreated, nameof(Invitation), invitation.Id, $"role={role.Code}");
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result<InvitationIssued>.Ok(new InvitationIssued(email, token), InviteSentMessage);
    }

    /// <summary>Accepts an invitation for the signed-in user. Every failure returns the same message.</summary>
    public async Task<Result<Guid>> AcceptAsync(Guid userId, string token, string? ip)
    {
        var invalid = Result.Invalid(Invitation.InvalidMessage);
        if (string.IsNullOrWhiteSpace(token) || token.Length > 200) return invalid;
        var account = await data.Accounts.SingleOrDefaultAsync(a => a.Id == userId);
        if (account is not { EmailConfirmed: true, Email: not null }) return invalid;
        var hash = InvitationTokens.Hash(token);
        var workspaceId = await data.Invitations.Where(i => i.TokenHash == hash).Select(i => (Guid?)i.WorkspaceId).SingleOrDefaultAsync();
        if (workspaceId == null) return invalid;

        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(workspaceId.Value);
        // Re-read under the lock so two concurrent acceptances cannot both succeed.
        var invitation = await data.Invitations.Include(i => i.Workspace).SingleAsync(i => i.TokenHash == hash);
        try { invitation.Accept(userId, account.Email, Now); }
        catch (WorkflowException)
        {
            if (invitation.Status == InvitationStatus.Expired) { await data.SaveChangesAsync(); await tx.CommitAsync(); }
            return invalid;
        }
        if (invitation.Workspace.Status != WorkspaceStatus.Active) return invalid;
        if (await data.Memberships.AnyAsync(m => m.UserId == userId && m.WorkspaceId == workspaceId && m.Status != MembershipStatus.Revoked))
            return Result.Conflict("You are already a member of this workspace.");
        var membership = new Membership
        {
            Id = Guid.NewGuid(), UserId = userId, WorkspaceId = invitation.WorkspaceId, RoleId = invitation.RoleId,
            Status = MembershipStatus.Active, InvitedBy = invitation.InvitedByUserId, JoinedUtc = Now
        };
        data.Memberships.Add(membership);
        audit.Record(userId, invitation.WorkspaceId, ip, AuditActions.InvitationAccepted, nameof(Membership), membership.Id, $"invitation={invitation.Id}");
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return invitation.WorkspaceId;
    }

    public async Task<Result> ChangeRoleAsync(ActorContext actor, Guid membershipId, Guid roleId)
    {
        if (!actor.Has(Permissions.TeamManage)) return Result.Forbidden();
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(actor.Workspace);
        var member = await data.Memberships.Include(m => m.Role).ThenInclude(r => r.Permissions)
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.WorkspaceId == actor.Workspace && m.Status == MembershipStatus.Active);
        if (member == null) return Result.NotFound();
        var role = await data.Roles.Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == roleId);
        if (role == null || role.WorkspaceType != actor.WorkspaceType) return Result.Invalid("Choose a role available for this workspace.");
        if (!RoleRules.CanGrant(actor.Permissions, role.Permissions.Select(p => p.PermissionCode))
            || !RoleRules.CanGrant(actor.Permissions, member.Role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot grant or change a role with more permissions than your own.");
        if (member.RoleId == role.Id) return Result.Ok();
        if (member.Role.IsOwner && !role.IsOwner)
        {
            try { RoleRules.EnsureOwnerRemains(await ActiveOwners(actor.Workspace) - 1); }
            catch (WorkflowException ex) { return Result.Conflict(ex.Message); }
        }
        var from = member.Role.Code;
        member.RoleId = role.Id;
        audit.Record(actor, AuditActions.MembershipRoleChanged, nameof(Membership), member.Id, $"from={from};to={role.Code}");
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result.Ok("The member's role was updated.");
    }

    public async Task<Result> RevokeAsync(ActorContext actor, Guid membershipId)
    {
        if (!actor.Has(Permissions.TeamManage)) return Result.Forbidden();
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(actor.Workspace);
        var member = await data.Memberships.Include(m => m.Role).ThenInclude(r => r.Permissions)
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.WorkspaceId == actor.Workspace && m.Status == MembershipStatus.Active);
        if (member == null) return Result.NotFound();
        if (member.UserId != actor.UserId && !RoleRules.CanGrant(actor.Permissions, member.Role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot remove a member whose role has more permissions than your own.");
        if (member.Role.IsOwner)
        {
            try { RoleRules.EnsureOwnerRemains(await ActiveOwners(actor.Workspace) - 1); }
            catch (WorkflowException ex) { return Result.Conflict(ex.Message); }
        }
        member.Revoke(Now);
        audit.Record(actor, AuditActions.MembershipRevoked, nameof(Membership), member.Id, $"role={member.Role.Code}");
        // Access ends on the next request because ActorResolver re-reads the membership. The security stamp is NOT rotated:
        // that would also sign the user out of their other workspaces. Password changes still rotate it (Identity).
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result.Ok("The member was removed from the workspace.");
    }

    public async Task<Result> RevokeInvitationAsync(ActorContext actor, Guid invitationId)
    {
        if (!actor.Has(Permissions.TeamInvite)) return Result.Forbidden();
        var invitation = await data.Invitations.SingleOrDefaultAsync(i => i.Id == invitationId && i.WorkspaceId == actor.Workspace
            && i.Status == InvitationStatus.Pending);
        if (invitation == null) return Result.NotFound();
        invitation.Status = InvitationStatus.Revoked;
        audit.Record(actor, AuditActions.InvitationRevoked, nameof(Invitation), invitation.Id);
        await data.SaveChangesAsync();
        return Result.Ok("The invitation was withdrawn.");
    }

    private Task<int> ActiveOwners(Guid workspaceId) => data.Memberships.CountAsync(m => m.WorkspaceId == workspaceId
        && m.Status == MembershipStatus.Active && m.Role.Code == RoleCatalog.OwnerCode);
}
