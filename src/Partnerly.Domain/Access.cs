namespace Partnerly.Domain;

public sealed class Permission
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
}

/// <summary>A predefined role, valid for exactly one workspace type.</summary>
public sealed class WorkspaceRole
{
    public Guid Id { get; set; }
    public WorkspaceType WorkspaceType { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public List<RolePermission> Permissions { get; set; } = [];
    public bool IsOwner => Code == RoleCatalog.OwnerCode;
}

public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public string PermissionCode { get; set; } = "";
}

public enum MembershipStatus { Invited, Active, Revoked }

/// <summary>User ↔ workspace with one role. At most one non-revoked membership per (user, workspace).</summary>
public sealed class Membership
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid WorkspaceId { get; set; }
    public Workspace Workspace { get; set; } = null!;
    public Guid RoleId { get; set; }
    public WorkspaceRole Role { get; set; } = null!;
    public MembershipStatus Status { get; set; } = MembershipStatus.Active;
    public Guid? InvitedBy { get; set; }
    public DateTime JoinedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedUtc { get; set; }

    public void Revoke(DateTime nowUtc)
    {
        if (Status == MembershipStatus.Revoked) throw new WorkflowException("This membership is already revoked.");
        Status = MembershipStatus.Revoked;
        RevokedUtc = nowUtc;
    }
}

public enum InvitationStatus { Pending, Accepted, Declined, Expired, Revoked }

/// <summary>Email-bound, single-use, expiring invitation. Only a SHA-256 hash of the token is stored.</summary>
public sealed class Invitation
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public Guid Id { get; set; }
    public Guid WorkspaceId { get; set; }
    public Workspace Workspace { get; set; } = null!;
    public Guid RoleId { get; set; }
    public WorkspaceRole Role { get; set; } = null!;
    /// <summary>Normalized (trimmed, upper-invariant) email address.</summary>
    public string Email { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public InvitationStatus Status { get; set; } = InvitationStatus.Pending;
    public Guid InvitedByUserId { get; set; }
    public Guid? AcceptedBy { get; set; }
    public DateTime? AcceptedUtc { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; }

    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();

    /// <summary>Consumes the invitation. Every failure uses the same message so callers cannot probe tokens.</summary>
    public void Accept(Guid userId, string userEmail, DateTime nowUtc)
    {
        if (Status == InvitationStatus.Pending && nowUtc >= ExpiresUtc) Status = InvitationStatus.Expired;
        if (Status != InvitationStatus.Pending || NormalizeEmail(userEmail) != Email)
            throw new WorkflowException(InvalidMessage);
        Status = InvitationStatus.Accepted;
        AcceptedBy = userId;
        AcceptedUtc = nowUtc;
    }

    public const string InvalidMessage = "This invitation is invalid, already used or expired.";
}

public enum PlatformRole { Admin, Moderator }

/// <summary>Platform-level privilege, separate from workspace memberships. Never granted through registration.</summary>
public sealed class PlatformAdmin
{
    public Guid UserId { get; set; }
    public PlatformRole Role { get; set; } = PlatformRole.Moderator;
    public Guid? GrantedBy { get; set; }
    public bool Active { get; set; } = true;
    public DateTime GrantedUtc { get; set; } = DateTime.UtcNow;
}

public static class RoleRules
{
    /// <summary>An actor may grant (or modify a member holding) a role only when every permission of that role is one they hold.</summary>
    public static bool CanGrant(IReadOnlySet<string> actorPermissions, IEnumerable<string> rolePermissions) =>
        rolePermissions.All(actorPermissions.Contains);

    /// <summary>The last active owner cannot leave the owner role.</summary>
    public static void EnsureOwnerRemains(int activeOwnersAfterChange)
    {
        if (activeOwnersAfterChange < 1)
            throw new WorkflowException("A workspace needs at least one active owner. Promote another owner first.");
    }
}
