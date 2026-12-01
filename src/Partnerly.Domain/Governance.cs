namespace Partnerly.Domain;

public enum VerificationStatus { Unverified, Pending, Verified, MoreInformation }

/// <summary>Per-user access switch, separate from workspace suspension and Identity lockout.</summary>
public sealed class UserAccessState
{
    public Guid UserId { get; init; }
    public bool Suspended { get; set; }
    /// <summary>V4b E1: the person deleted their account. Like a suspension, it removes access on the next request; it is never undone.</summary>
    public DateTime? DeletedUtc { get; set; }
    public int Revision { get; set; }
}

/// <summary>Immutable staff action. Restoring access is another decision.</summary>
public sealed class GovernanceDecision
{
    public Guid Id { get; init; }
    public Guid StaffUserId { get; init; }
    public Guid? WorkspaceId { get; init; }
    public Guid? SubjectUserId { get; init; }
    public string Action { get; init; } = "";
    public string Reason { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
}
