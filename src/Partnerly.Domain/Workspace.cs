namespace Partnerly.Domain;

public enum WorkspaceType { Creator, Brand, Agency }

public enum WorkspaceStatus { Active, Suspended, Archived }

/// <summary>
/// A brand, creator or agency. Users reach a workspace only through an active <see cref="Membership"/>.
/// Business records (campaigns, proposals, messages, notifications, reviews, grants) point at the workspace, not at a user.
/// </summary>
public sealed class Workspace
{
    public const int NameMax = 80, CityMax = 80, SpecialtyMax = 100, BioMax = 1500, EmailMax = 254;

    public Guid Id { get; set; }
    public WorkspaceType Type { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Bio { get; set; } = "";
    /// <summary>Seeded illustration path (wwwroot) for demo profiles; uploaded images use <see cref="AvatarFileId"/>/<see cref="CoverFileId"/>.</summary>
    public string? Photo { get; set; }
    public Guid? AvatarFileId { get; set; }
    public Guid? CoverFileId { get; set; }
    /// <summary>Show the rate card on the public profile (creators). Rates stay private when off.</summary>
    public bool ShowRates { get; set; } = true;
    /// <summary>Business contact email for partners; private (never in the public directory).</summary>
    public string? ContactEmail { get; set; }
    public bool HiddenByModerator { get; set; }
    public bool Listed { get; set; } = true;
    public WorkspaceStatus Status { get; set; } = WorkspaceStatus.Active;
    public VerificationStatus Verification { get; set; }
    public int GovernanceRevision { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public bool IsPublic => Listed && !HiddenByModerator && Status == WorkspaceStatus.Active;
}
