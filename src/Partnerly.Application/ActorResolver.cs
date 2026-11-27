using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record WorkspaceChoice(Guid WorkspaceId, string Name, WorkspaceType Type, string RoleName);

/// <summary>Builds the <see cref="ActorContext"/> for a request by re-reading membership, role and platform grants.</summary>
public sealed class ActorResolver
{
    private readonly IPartnerlyData data;
    private readonly IAuditLog audit;

    internal ActorResolver(IPartnerlyData data, IAuditLog audit)
    {
        this.data = data;
        this.audit = audit;
    }

    public async Task<ActorContext> ResolveAsync(Guid userId, Guid? workspaceId, string? ip)
    {
        var platform = await data.PlatformAdmins.AsNoTracking().Where(a => a.UserId == userId && a.Active)
            .Select(a => (PlatformRole?)a.Role).FirstOrDefaultAsync();
        if (workspaceId == null) return ActorContext.WithoutWorkspace(userId, platform, ip);
        var membership = await ActiveMemberships(userId).Where(m => m.WorkspaceId == workspaceId)
            .Select(m => new { m.Id, m.Workspace.Type, m.Role.Code, Permissions = m.Role.Permissions.Select(p => p.PermissionCode).ToList() })
            .SingleOrDefaultAsync();
        return membership == null
            ? ActorContext.WithoutWorkspace(userId, platform, ip)
            : new ActorContext(userId, workspaceId, membership.Type, membership.Id, membership.Code,
                membership.Permissions.ToHashSet(StringComparer.Ordinal), platform, ip);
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
        .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active && m.Workspace.Status == WorkspaceStatus.Active);
}
