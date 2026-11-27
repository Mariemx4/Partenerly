using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>
/// Who is acting, for which workspace and with which permissions. Resolved on the server for every request
/// from the authenticated user id and the current-workspace claim, after re-validating the membership.
/// Never built from client-supplied ids or roles.
/// </summary>
public sealed record ActorContext(
    Guid UserId,
    Guid? WorkspaceId,
    WorkspaceType? WorkspaceType,
    Guid? MembershipId,
    string? RoleCode,
    IReadOnlySet<string> Permissions,
    PlatformRole? PlatformRole,
    string? IpAddress)
{
    public bool HasWorkspace => WorkspaceId.HasValue;
    public Guid Workspace => WorkspaceId ?? throw new InvalidOperationException("No current workspace.");
    public bool Has(string permission) => WorkspaceId.HasValue && Permissions.Contains(permission);
    public bool IsModerator => PlatformRole is Domain.PlatformRole.Admin or Domain.PlatformRole.Moderator;

    public static ActorContext WithoutWorkspace(Guid userId, PlatformRole? platformRole, string? ip) =>
        new(userId, null, null, null, null, new HashSet<string>(), platformRole, ip);
}
