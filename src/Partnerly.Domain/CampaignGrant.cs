namespace Partnerly.Domain;

public enum GrantKind { Team, Agency }

// A grant delegates campaign publishing only. Each profile keeps its own login, finances and correspondence.
public sealed class CampaignGrant
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Workspace Owner { get; set; } = null!;
    public Guid DelegateId { get; set; }
    public Workspace Delegate { get; set; } = null!;
    public GrantKind Kind { get; set; }
    public bool Accepted { get; set; }
}
