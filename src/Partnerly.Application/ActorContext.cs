using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>
/// An agency member acting for a client: the agency (home) workspace, the mandate and the exact accepted version, and the
/// member's own role permissions in the agency. Built only by <see cref="ActorResolver"/> after re-reading the mandate,
/// its active version, its dates and (for non-owners) the member's client assignment from the database.
/// </summary>
public sealed record Delegation(Guid AgencyId, string AgencyName, Guid MandateId, Guid MandateVersionId, int MandateVersionNo, bool RequiresApproval,
    IReadOnlySet<string> HomePermissions);

/// <summary>
/// Who is acting, for which workspace and with which permissions. Resolved on the server for every request
/// from the authenticated user id and the current-workspace claim, after re-validating the membership.
/// Never built from client-supplied ids or roles.
/// </summary>
/// <remarks>
/// When <see cref="Delegation"/> is set, <see cref="WorkspaceId"/>/<see cref="WorkspaceType"/> are the CLIENT (the party
/// whose records are read and written, so everything created belongs to the client) and <see cref="Permissions"/> are the
/// effective permissions: agency role ∩ mandate version ∩ delegable codes. The agency itself is <see cref="HomeWorkspaceId"/>.
/// </remarks>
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
    public Delegation? Delegation { get; init; }

    /// <summary>
    /// The user holds a PlatformAdmins grant but this request does not carry staff powers: the account has no authenticator
    /// set up or the current sign-in did not use it (<see cref="StaffSignIn"/>). <see cref="PlatformRole"/> is null then.
    /// </summary>
    public bool StaffMfaRequired { get; init; }

    /// <summary>The user confirmed their password within the last 5 minutes (re-authentication for high-risk actions).</summary>
    public bool Reauthenticated { get; init; }

    public bool HasWorkspace => WorkspaceId.HasValue;
    public Guid Workspace => WorkspaceId ?? throw new InvalidOperationException("No current workspace.");
    public bool Has(string permission) => WorkspaceId.HasValue && Permissions.Contains(permission);
    public bool IsModerator => PlatformRole is Domain.PlatformRole.Admin or Domain.PlatformRole.Moderator;

    /// <summary>True when an agency member acts for a client under a mandate.</summary>
    public bool IsDelegated => Delegation != null;

    /// <summary>The workspace the user is a member of (the agency when delegated).</summary>
    public Guid? HomeWorkspaceId => Delegation?.AgencyId ?? WorkspaceId;
    public Guid Home => HomeWorkspaceId ?? throw new InvalidOperationException("No current workspace.");
    public WorkspaceType? HomeWorkspaceType => IsDelegated ? Domain.WorkspaceType.Agency : WorkspaceType;
    public IReadOnlySet<string> HomePermissions => Delegation?.HomePermissions ?? Permissions;

    /// <summary>A permission of the member's own role in the home workspace (agency pages: team, clients, agency fees).</summary>
    public bool HasHome(string permission) => HomeWorkspaceId.HasValue && HomePermissions.Contains(permission);

    /// <summary>A direct member of the current workspace (not an agency acting for it).</summary>
    public bool IsDirect => HasWorkspace && !IsDelegated;

    public bool IsAgencyOwner => HomeWorkspaceType == Domain.WorkspaceType.Agency && RoleCode == RoleCatalog.OwnerCode;

    public static ActorContext WithoutWorkspace(Guid userId, PlatformRole? platformRole, string? ip) =>
        new(userId, null, null, null, null, new HashSet<string>(), platformRole, ip);
}
