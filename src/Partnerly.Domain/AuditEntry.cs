namespace Partnerly.Domain;

/// <summary>Who (user, workspace) did what to which record, when, and from which IP. Never updated or deleted.</summary>
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime OccurredUtc { get; set; }
    public Guid? UserId { get; set; }
    /// <summary>The workspace acted for (the client when an agency acts under a mandate).</summary>
    public Guid? WorkspaceId { get; set; }
    /// <summary>The workspace the user is a member of (the agency when delegated, else the same as <see cref="WorkspaceId"/>).</summary>
    public Guid? ActingWorkspaceId { get; set; }
    public Guid? MembershipId { get; set; }
    /// <summary>The exact accepted mandate version a delegated action relied on (null for direct actions).</summary>
    public Guid? MandateVersionId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    public string? IpAddress { get; set; }
    public string? Details { get; set; }
}
