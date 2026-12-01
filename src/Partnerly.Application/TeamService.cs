using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record AssignedClient(Guid MandateId, string Name);
public sealed record MemberDto(Guid MembershipId, Guid UserId, string Email, Guid RoleId, string RoleName, bool IsOwner, DateTime JoinedUtc, bool IsYou,
    IReadOnlyList<AssignedClient> Clients, bool CanManage);
public sealed record RoleOption(Guid Id, string Code, string Name);
public sealed record PendingInvitationDto(Guid Id, string Email, string RoleName, DateTime ExpiresUtc, IReadOnlyList<AssignedClient> Clients);
public sealed record PermissionRow(string Function, IReadOnlyList<string> Cells);
/// <summary>The read-only "Permission model": one row per function, one cell per role ("Yes", "View" or "—").</summary>
public sealed record PermissionModel(IReadOnlyList<string> Roles, IReadOnlyList<PermissionRow> Rows);
public sealed record TeamPage(string WorkspaceName, bool IsAgency, IReadOnlyList<MemberDto> Members, IReadOnlyList<PendingInvitationDto> Invitations,
    IReadOnlyList<RoleOption> InvitableRoles, IReadOnlyList<RoleOption> AssignableRoles, IReadOnlyList<AssignedClient> AssignableClients,
    bool CanInvite, bool CanManage, bool CanAssign, PermissionModel Model);
/// <summary><paramref name="MandateIds"/>: agencies only, the client mandates the new member is assigned to on acceptance.</summary>
public sealed record InviteMemberRequest(string Email, Guid RoleId, IReadOnlyList<Guid>? MandateIds = null);
/// <summary>The raw token is only for the emailed link. Never log or display it.</summary>
public sealed record InvitationIssued(string Email, string Token);

/// <summary>
/// Team memberships, invitations and (agencies) client assignments of the member's own workspace. Team management never
/// follows a client scope: an agency member acting for a client still manages the agency's team with the agency role
/// (the Home* members of <see cref="ActorContext"/>), and a client's team is never reachable through a mandate.
/// </summary>
public sealed class TeamService
{
    public const string InviteSentMessage = "If this address can join the workspace, an invitation is on its way.";
    private const int MaxClients = 200;

    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    private readonly Entitlements plans;

    internal TeamService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, Entitlements plans)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.plans = plans;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<TeamPage>> GetAsync(ActorContext actor)
    {
        if (!actor.HasHome(Permissions.TeamInvite) && !actor.HasHome(Permissions.TeamManage)) return Result.Forbidden();
        var ws = actor.Home;
        var type = actor.HomeWorkspaceType!.Value;
        var agency = type == WorkspaceType.Agency;
        var now = Now;
        var name = await data.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).SingleAsync();
        var memberships = await data.Memberships.AsNoTracking()
            .Where(m => m.WorkspaceId == ws && m.Status == MembershipStatus.Active).OrderBy(m => m.JoinedUtc)
            .Select(m => new
            {
                m.Id, m.UserId, m.RoleId, RoleName = m.Role.Name, RoleCode = m.Role.Code, m.JoinedUtc,
                Perms = m.Role.Permissions.Select(p => p.PermissionCode).ToList()
            }).ToListAsync();
        var userIds = memberships.Select(m => m.UserId).ToList();
        var emails = await data.Accounts.Where(a => userIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Email ?? "");

        // Assignments are listed only for mandates the viewer may hand out itself (owners: every active one).
        var visible = agency
            ? await Assignable(actor).OrderBy(m => m.Client.Name).Select(m => new AssignedClient(m.Id, m.Client.Name)).ToListAsync()
            : [];
        var visibleIds = visible.Select(c => c.MandateId).ToList();
        var assignments = agency
            ? await data.ClientAssignments.AsNoTracking().Where(a => a.AgencyId == ws && a.Active && visibleIds.Contains(a.MandateId))
                .Select(a => new { a.MembershipId, a.MandateId }).ToListAsync()
            : [];
        var canManage = actor.HasHome(Permissions.TeamManage);
        var canAssign = agency && actor.HasHome(Permissions.ClientAssign);
        var members = memberships.Select(m => new MemberDto(m.Id, m.UserId, emails.GetValueOrDefault(m.UserId, ""), m.RoleId, m.RoleName,
            m.RoleCode == RoleCatalog.OwnerCode, m.JoinedUtc, m.UserId == actor.UserId,
            visible.Where(c => assignments.Any(a => a.MembershipId == m.Id && a.MandateId == c.MandateId)).ToList(),
            (canManage || canAssign) && m.RoleCode != RoleCatalog.OwnerCode && RoleRules.CanGrant(actor.HomePermissions, m.Perms))).ToList();

        var pending = await data.Invitations.AsNoTracking()
            .Where(i => i.WorkspaceId == ws && i.Status == InvitationStatus.Pending && i.ExpiresUtc > now)
            .OrderBy(i => i.CreatedUtc).Select(i => new { i.Id, i.Email, RoleName = i.Role.Name, i.ExpiresUtc }).ToListAsync();
        var pendingIds = pending.Select(i => i.Id).ToList();
        var carried = agency
            ? await data.InvitationMandates.AsNoTracking().Where(x => pendingIds.Contains(x.InvitationId) && visibleIds.Contains(x.MandateId)).ToListAsync()
            : [];
        var invitations = pending.Select(i => new PendingInvitationDto(i.Id, i.Email, i.RoleName, i.ExpiresUtc,
            visible.Where(c => carried.Any(x => x.InvitationId == i.Id && x.MandateId == c.MandateId)).ToList())).ToList();

        var roles = await data.Roles.AsNoTracking().Include(r => r.Permissions)
            .Where(r => r.WorkspaceType == type).OrderBy(r => r.Name).ToListAsync();
        var grantable = roles.Where(r => RoleRules.CanGrant(actor.HomePermissions, r.Permissions.Select(p => p.PermissionCode)))
            .Select(r => new RoleOption(r.Id, r.Code, r.Name)).ToList();
        var nonOwner = grantable.Where(r => r.Code != RoleCatalog.OwnerCode).ToList();
        return new TeamPage(name, agency, members, invitations, nonOwner, nonOwner, canAssign ? visible : [],
            actor.HasHome(Permissions.TeamInvite), canManage, canAssign, Model(type));
    }

    /// <summary>The "Permission model" table, computed from <see cref="RoleCatalog"/> (no hard-coded copy).</summary>
    public static PermissionModel Model(WorkspaceType type)
    {
        var roles = RoleCatalog.Roles.Where(r => r.WorkspaceType == type).ToList();
        var rows = RoleCatalog.Functions.Where(f => f.Only == null || f.Only == type)
            .Select(f => new PermissionRow(f.Label, roles.Select(r => RoleCatalog.Grants(r, f) switch
            {
                RoleCatalog.Access.Yes => "Yes",
                RoleCatalog.Access.View => "View",
                _ => "—"
            }).ToList())).ToList();
        return new PermissionModel(roles.Select(r => r.Name).ToList(), rows);
    }

    /// <summary>
    /// Active client mandates of the actor's agency it may assign: every one for an owner, otherwise only those the assigner
    /// is assigned to itself. A mandate of another agency, a revoked or an ended one is never in this set.
    /// </summary>
    private IQueryable<Mandate> Assignable(ActorContext actor) => Assignable(actor.Home, actor.MembershipId, actor.IsAgencyOwner);

    private IQueryable<Mandate> Assignable(Guid agency, Guid? membership, bool owner)
    {
        var now = Now;
        var q = data.Mandates.Where(m => m.AgencyId == agency && m.Status == MandateStatus.Active
            && data.MandateVersions.Any(v => v.Id == m.ActiveVersionId && (v.EndsUtc == null || v.EndsUtc > now)));
        return owner ? q : q.Where(m => data.ClientAssignments.Any(a => a.MandateId == m.Id && a.MembershipId == membership && a.Active));
    }

    /// <summary>
    /// Replaces a member's client assignments within what the actor may assign (client.assign). Assignments to mandates the
    /// actor cannot see stay untouched. Removing one ends that member's access to the client on the next request, because
    /// <see cref="ActorResolver"/> re-reads assignments on every request.
    /// </summary>
    public async Task<Result> SetAssignmentsAsync(ActorContext actor, Guid membershipId, IReadOnlyList<Guid>? mandateIds)
    {
        if (actor.HomeWorkspaceType != WorkspaceType.Agency || !actor.HasHome(Permissions.ClientAssign)) return Result.Forbidden();
        var ws = actor.Home;
        var wanted = (mandateIds ?? []).Distinct().ToList();
        if (wanted.Count > MaxClients) return Result.Invalid("Choose fewer clients.");
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(ws);
        var member = await data.Memberships.Include(m => m.Role).ThenInclude(r => r.Permissions)
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.WorkspaceId == ws && m.Status == MembershipStatus.Active);
        if (member == null) return Result.NotFound();
        if (member.Role.IsOwner) return Result.Invalid("Owners act for every client; they need no assignment.");
        if (!RoleRules.CanGrant(actor.HomePermissions, member.Role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot change a member whose role has more permissions than your own.");
        var allowed = await Assignable(actor).Select(m => m.Id).ToListAsync();
        // A mandate of another agency, a revoked one or one the assigner does not hold is not visible here: 404.
        if (wanted.Any(id => !allowed.Contains(id))) return Result.NotFound();
        var existing = await data.ClientAssignments.Where(a => a.MembershipId == member.Id && allowed.Contains(a.MandateId)).ToListAsync();
        var now = Now;
        foreach (var id in wanted)
        {
            var row = existing.SingleOrDefault(a => a.MandateId == id);
            if (row is { Active: true }) continue;
            if (row == null)
                data.ClientAssignments.Add(new ClientAssignment
                    { MembershipId = member.Id, MandateId = id, AgencyId = ws, AssignedByUserId = actor.UserId, AssignedUtc = now });
            else (row.Active, row.AssignedByUserId, row.AssignedUtc, row.RemovedUtc) = (true, actor.UserId, now, null);
            audit.Record(actor, AuditActions.ClientAssigned, nameof(Membership), member.Id, $"mandate={id}");
            NotificationService.Workspace(data, ws, NotificationKinds.AssignmentAdded, "You were assigned to a client workspace.", id, Now, member.UserId);
        }
        foreach (var row in existing.Where(a => a.Active && !wanted.Contains(a.MandateId)))
        {
            (row.Active, row.RemovedUtc) = (false, now);
            audit.Record(actor, AuditActions.ClientUnassigned, nameof(Membership), member.Id, $"mandate={row.MandateId}");
            NotificationService.Workspace(data, ws, NotificationKinds.AssignmentRemoved, "Your client workspace assignment was removed.", row.MandateId, Now, member.UserId);
        }
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result.Ok("Client assignments were updated.");
    }

    public async Task<Result<InvitationIssued>> InviteAsync(ActorContext actor, InviteMemberRequest request)
    {
        if (!actor.HasHome(Permissions.TeamInvite)) return Result.Forbidden();
        var ws = actor.Home;
        var email = request.Email?.Trim() ?? "";
        if (email.Length is 0 or > 254 || !MailAddress.TryCreate(email, out _)) return Result.Invalid("Enter a valid email address.");
        var role = await data.Roles.Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == request.RoleId);
        // The owner role is never given by invitation.
        if (role == null || role.WorkspaceType != actor.HomeWorkspaceType || role.IsOwner)
            return Result.Invalid("Choose a role available for this workspace.");
        if (!RoleRules.CanGrant(actor.HomePermissions, role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot grant a role with more permissions than your own.");
        var mandates = (request.MandateIds ?? []).Distinct().ToList();
        if (mandates.Count > 0)
        {
            if (actor.HomeWorkspaceType != WorkspaceType.Agency || !actor.HasHome(Permissions.ClientAssign)) return Result.Forbidden();
            if (mandates.Count > MaxClients) return Result.Invalid("Choose fewer clients.");
            if (await Assignable(actor).CountAsync(m => mandates.Contains(m.Id)) != mandates.Count) return Result.NotFound();
        }

        var normalized = Invitation.NormalizeEmail(email);
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(ws);
        // A newer invitation replaces any pending one for the same address. Whether an account exists is never checked here.
        var replaced = await data.Invitations.Where(i => i.WorkspaceId == ws && i.Email == normalized
                     && i.Status == InvitationStatus.Pending && i.ExpiresUtc > Now).CountAsync();
        // V4b E2: active members + pending invitations must fit the plan's seats (checked under the workspace lock).
        if (await plans.CheckAsync(ws, PlanFeatures.TeamSeats, 1 - replaced) is { } full) return full;
        foreach (var old in await data.Invitations.Where(i => i.WorkspaceId == ws && i.Email == normalized
                     && i.Status == InvitationStatus.Pending).ToListAsync())
            old.Status = InvitationStatus.Revoked;
        var token = InvitationTokens.Create();
        var invitation = new Invitation
        {
            Id = Guid.NewGuid(), WorkspaceId = ws, RoleId = role.Id, Email = normalized,
            TokenHash = InvitationTokens.Hash(token), InvitedByUserId = actor.UserId, CreatedUtc = Now, ExpiresUtc = Now + Invitation.Lifetime
        };
        data.Invitations.Add(invitation);
        foreach (var mandate in mandates) data.InvitationMandates.Add(new InvitationMandate { InvitationId = invitation.Id, MandateId = mandate });
        audit.Record(actor, AuditActions.InvitationCreated, nameof(Invitation), invitation.Id,
            mandates.Count == 0 ? $"role={role.Code}" : $"role={role.Code};mandates={string.Join(',', mandates)}");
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
        if (invitation.Workspace.Type == WorkspaceType.Agency) await CopyAssignmentsAsync(invitation, membership, ip);
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return invitation.WorkspaceId;
    }

    /// <summary>
    /// Turns the invitation's client mandates into assignments, re-checked at acceptance: only mandates that are still active
    /// and that the inviter may still assign (an active member with client.assign; non-owners only their own clients) are copied.
    /// </summary>
    private async Task CopyAssignmentsAsync(Invitation invitation, Membership membership, string? ip)
    {
        var carried = await data.InvitationMandates.Where(x => x.InvitationId == invitation.Id).Select(x => x.MandateId).ToListAsync();
        if (carried.Count == 0) return;
        var inviter = await data.Memberships.AsNoTracking()
            .Where(m => m.WorkspaceId == invitation.WorkspaceId && m.UserId == invitation.InvitedByUserId && m.Status == MembershipStatus.Active)
            .Select(m => new
            {
                m.Id, Owner = m.Role.Code == RoleCatalog.OwnerCode,
                CanAssign = m.Role.Permissions.Any(p => p.PermissionCode == Permissions.ClientAssign)
            }).SingleOrDefaultAsync();
        if (inviter is not { CanAssign: true }) return;
        var copy = await Assignable(invitation.WorkspaceId, inviter.Id, inviter.Owner).Where(m => carried.Contains(m.Id)).Select(m => m.Id).ToListAsync();
        foreach (var mandate in copy)
        {
            data.ClientAssignments.Add(new ClientAssignment
            {
                MembershipId = membership.Id, MandateId = mandate, AgencyId = invitation.WorkspaceId,
                AssignedByUserId = invitation.InvitedByUserId, AssignedUtc = Now
            });
            audit.Record(membership.UserId, invitation.WorkspaceId, ip, AuditActions.ClientAssigned, nameof(Membership), membership.Id,
                $"mandate={mandate};invitation={invitation.Id}");
            NotificationService.Workspace(data, invitation.WorkspaceId, NotificationKinds.AssignmentAdded, "You were assigned to a client workspace.", mandate, Now, membership.UserId);
        }
    }

    public async Task<Result> ChangeRoleAsync(ActorContext actor, Guid membershipId, Guid roleId)
    {
        if (!actor.HasHome(Permissions.TeamManage)) return Result.Forbidden();
        var ws = actor.Home;
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(ws);
        var member = await data.Memberships.Include(m => m.Role).ThenInclude(r => r.Permissions)
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.WorkspaceId == ws && m.Status == MembershipStatus.Active);
        if (member == null) return Result.NotFound();
        var role = await data.Roles.Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == roleId);
        if (role == null || role.WorkspaceType != actor.HomeWorkspaceType) return Result.Invalid("Choose a role available for this workspace.");
        if (!RoleRules.CanGrant(actor.HomePermissions, role.Permissions.Select(p => p.PermissionCode))
            || !RoleRules.CanGrant(actor.HomePermissions, member.Role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot grant or change a role with more permissions than your own.");
        if (member.RoleId == role.Id) return Result.Ok();
        if (member.Role.IsOwner && !role.IsOwner)
        {
            try { RoleRules.EnsureOwnerRemains(await ActiveOwners(ws) - 1); }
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
        if (!actor.HasHome(Permissions.TeamManage)) return Result.Forbidden();
        var ws = actor.Home;
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(ws);
        var member = await data.Memberships.Include(m => m.Role).ThenInclude(r => r.Permissions)
            .SingleOrDefaultAsync(m => m.Id == membershipId && m.WorkspaceId == ws && m.Status == MembershipStatus.Active);
        if (member == null) return Result.NotFound();
        if (member.UserId != actor.UserId && !RoleRules.CanGrant(actor.HomePermissions, member.Role.Permissions.Select(p => p.PermissionCode)))
            return Result.Forbidden("You cannot remove a member whose role has more permissions than your own.");
        if (member.Role.IsOwner)
        {
            try { RoleRules.EnsureOwnerRemains(await ActiveOwners(ws) - 1); }
            catch (WorkflowException ex) { return Result.Conflict(ex.Message); }
        }
        member.Revoke(Now);
        audit.Record(actor, AuditActions.MembershipRevoked, nameof(Membership), member.Id, $"role={member.Role.Code}");
        // The resolver already ignores a revoked membership; ending its assignments too keeps the Team page honest.
        foreach (var a in await data.ClientAssignments.Where(a => a.MembershipId == member.Id && a.Active).ToListAsync())
            (a.Active, a.RemovedUtc) = (false, Now);
        // Access ends on the next request because ActorResolver re-reads the membership. The security stamp is NOT rotated:
        // that would also sign the user out of their other workspaces. Password changes still rotate it (Identity).
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result.Ok("The member was removed from the workspace.");
    }

    public async Task<Result> RevokeInvitationAsync(ActorContext actor, Guid invitationId)
    {
        if (!actor.HasHome(Permissions.TeamInvite)) return Result.Forbidden();
        var ws = actor.Home;
        var invitation = await data.Invitations.SingleOrDefaultAsync(i => i.Id == invitationId && i.WorkspaceId == ws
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
