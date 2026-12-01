using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record WorkspaceChoice(Guid WorkspaceId, string Name, WorkspaceType Type, string RoleName);

/// <summary>A client workspace an agency member may act for right now (the scope selector's options).</summary>
public sealed record ScopeChoice(Guid ClientId, string Name, WorkspaceType Type, Guid MandateId);

/// <summary>
/// How the current session signed in, as far as platform staff powers are concerned. Only <see cref="Mfa"/> (password plus
/// authenticator or recovery code, the "amr=mfa" claim) unlocks a PlatformAdmins grant, and only while the account still
/// has two-factor enabled. <see cref="DemoBypass"/> is computed by the web layer only when Demo:Enabled in Development.
/// </summary>
public enum StaffSignIn { Password, Mfa, DemoBypass }

/// <summary>Builds the <see cref="ActorContext"/> for a request by re-reading membership, role and platform grants.</summary>
public sealed class ActorResolver
{
    private readonly IPartnerlyData data;
    private readonly IAuditLog audit;
    private readonly TimeProvider clock;

    internal ActorResolver(IPartnerlyData data, IAuditLog audit, TimeProvider clock)
    {
        this.data = data;
        this.audit = audit;
        this.clock = clock;
    }

    public Task<ActorContext> ResolveAsync(Guid userId, Guid? workspaceId, string? ip) => ResolveAsync(userId, workspaceId, null, ip);

    /// <summary>
    /// Resolves the request's actor. With <paramref name="clientId"/> (the agency's selected client scope) the mandate is
    /// re-read every time: active, accepted version covering today, client workspace active, and for non-owners an active
    /// assignment. Anything else drops the scope (the agency's own workspace), so client records then answer 404.
    /// </summary>
    public async Task<ActorContext> ResolveAsync(Guid userId, Guid? workspaceId, Guid? clientId, string? ip,
        StaffSignIn staff = StaffSignIn.Password, bool reauthenticated = false)
    {
        var actor = await ResolveCoreAsync(userId, workspaceId, clientId, ip);
        actor = actor with { Reauthenticated = reauthenticated };
        if (actor.PlatformRole == null) return actor;
        // Staff powers come only from PlatformAdmins AND a sign-in that used the authenticator (checked on every request).
        var mfa = staff == StaffSignIn.DemoBypass
            || (staff == StaffSignIn.Mfa && await data.Accounts.AnyAsync(a => a.Id == userId && a.TwoFactorEnabled));
        return mfa ? actor : actor with { PlatformRole = null, StaffMfaRequired = true };
    }

    private async Task<ActorContext> ResolveCoreAsync(Guid userId, Guid? workspaceId, Guid? clientId, string? ip)
    {
        if (await data.UserAccessStates.AnyAsync(u => u.UserId == userId && (u.Suspended || u.DeletedUtc != null)))
            return ActorContext.WithoutWorkspace(userId, null, ip);
        var platform = await data.PlatformAdmins.AsNoTracking().Where(a => a.UserId == userId && a.Active)
            .Select(a => (PlatformRole?)a.Role).FirstOrDefaultAsync();
        if (workspaceId == null) return ActorContext.WithoutWorkspace(userId, platform, ip);
        var membership = await ActiveMemberships(userId).Where(m => m.WorkspaceId == workspaceId)
            .Select(m => new { m.Id, m.Workspace.Type, m.Workspace.Name, m.Role.Code, Permissions = m.Role.Permissions.Select(p => p.PermissionCode).ToList() })
            .SingleOrDefaultAsync();
        if (membership == null) return ActorContext.WithoutWorkspace(userId, platform, ip);
        var home = new ActorContext(userId, workspaceId, membership.Type, membership.Id, membership.Code,
            membership.Permissions.ToHashSet(StringComparer.Ordinal), platform, ip);
        if (clientId == null || membership.Type != WorkspaceType.Agency) return home;
        var grant = await UsableMandates(workspaceId.Value, membership.Id, membership.Code == RoleCatalog.OwnerCode)
            .Where(x => x.Mandate.ClientId == clientId)
            .Select(x => new { MandateId = x.Mandate.Id, x.Mandate.ClientId, x.Mandate.ClientType, VersionId = x.Version.Id, x.Version.VersionNo,
                x.Version.RequiresApproval, Codes = x.Version.Permissions.Select(p => p.PermissionCode).ToList() })
            .SingleOrDefaultAsync();
        if (grant == null) return home;
        return home with
        {
            WorkspaceId = grant.ClientId,
            WorkspaceType = grant.ClientType,
            Permissions = MandateRules.Effective(membership.Permissions, grant.Codes),
            Delegation = new Delegation(workspaceId.Value, membership.Name, grant.MandateId, grant.VersionId, grant.VersionNo, grant.RequiresApproval,
                home.Permissions)
        };
    }

    /// <summary>The scope selector's options: clients whose mandate this member may use now (owners: all; others: assigned).</summary>
    public async Task<IReadOnlyList<ScopeChoice>> ScopesAsync(ActorContext actor)
    {
        if (actor.HomeWorkspaceType != WorkspaceType.Agency || actor.MembershipId is not { } membership) return [];
        return await UsableMandates(actor.Home, membership, actor.RoleCode == RoleCatalog.OwnerCode)
            .OrderBy(x => x.Mandate.ClientType).ThenBy(x => x.Mandate.Client.Name)
            .Select(x => new ScopeChoice(x.Mandate.ClientId, x.Mandate.Client.Name, x.Mandate.ClientType, x.Mandate.Id)).ToListAsync();
    }

    /// <summary>Validates a scope switch; a client the member may not act for is denied and audited.</summary>
    public async Task<Result<Guid?>> SwitchScopeAsync(ActorContext actor, Guid? clientId)
    {
        if (actor.HomeWorkspaceType != WorkspaceType.Agency) return Result.NotFound();
        if (clientId == null) return Result<Guid?>.Ok(null);
        if ((await ScopesAsync(actor)).Any(s => s.ClientId == clientId)) return clientId;
        await audit.RecordNowAsync(actor.UserId, actor.HomeWorkspaceId, actor.IpAddress, AuditActions.ScopeSwitchDenied, nameof(Workspace), clientId);
        return Result.NotFound();
    }

    private sealed class UsableMandate
    {
        public Mandate Mandate { get; init; } = null!;
        public MandateVersion Version { get; init; } = null!;
    }

    /// <summary>Active mandates of the agency whose accepted version covers now, for an active client; non-owners need an active assignment.</summary>
    private IQueryable<UsableMandate> UsableMandates(Guid agency, Guid membership, bool owner)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var q = from m in data.Mandates.AsNoTracking()
                join v in data.MandateVersions on m.ActiveVersionId equals v.Id
                where m.AgencyId == agency && m.Status == MandateStatus.Active && m.Client.Status == WorkspaceStatus.Active
                    && v.StartsUtc <= now && (v.EndsUtc == null || v.EndsUtc > now)
                select new UsableMandate { Mandate = m, Version = v };
        return owner ? q : q.Where(x => data.ClientAssignments.Any(a => a.MandateId == x.Mandate.Id && a.MembershipId == membership && a.Active));
    }

    public async Task<IReadOnlyList<WorkspaceChoice>> ListWorkspacesAsync(Guid userId) =>
        await ActiveMemberships(userId).OrderBy(m => m.JoinedUtc).ThenBy(m => m.Workspace.Name)
            .Select(m => new WorkspaceChoice(m.WorkspaceId, m.Workspace.Name, m.Workspace.Type, m.Role.Name)).ToListAsync();

    /// <summary>The workspace opened after sign-in: the oldest active membership.</summary>
    public async Task<Guid?> DefaultWorkspaceAsync(Guid userId) =>
        await ActiveMemberships(userId).OrderBy(m => m.JoinedUtc).Select(m => (Guid?)m.WorkspaceId).FirstOrDefaultAsync();

    /// <summary>Validates a switch request. A workspace the user is not an active member of is denied and audited.</summary>
    public async Task<Result<Guid>> SwitchAsync(Guid userId, Guid workspaceId, string? ip)
    {
        if (await ActiveMemberships(userId).AnyAsync(m => m.WorkspaceId == workspaceId)) return workspaceId;
        await audit.RecordNowAsync(userId, workspaceId, ip, AuditActions.WorkspaceSwitchDenied, nameof(Workspace), workspaceId);
        return Result.NotFound();
    }

    private IQueryable<Membership> ActiveMemberships(Guid userId) => data.Memberships.AsNoTracking()
        .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active && m.Workspace.Status == WorkspaceStatus.Active
            && !data.UserAccessStates.Any(u => u.UserId == userId && (u.Suspended || u.DeletedUtc != null)));
}
