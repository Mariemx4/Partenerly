namespace Partnerly.Domain;

/// <summary>
/// A versioned plan of the catalog (erd-subscriptions). Prices are proposals until the business approves them
/// (<see cref="IsPublished"/> false). <see cref="IsInternal"/> marks the "Launch" plans every workspace uses until then:
/// no limits, never sold.
/// </summary>
public sealed class Plan
{
    public Guid Id { get; init; }
    public WorkspaceType WorkspaceType { get; init; }
    public string Code { get; init; } = "";
    public int VersionNo { get; init; } = 1;
    public string Name { get; init; } = "";
    public decimal MonthlyPrice { get; init; }
    public decimal AnnualPrice { get; init; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public bool IsPublished { get; init; }
    public bool IsInternal { get; init; }
    public List<PlanEntitlement> Entitlements { get; init; } = [];
}

/// <summary>A limit of a plan. No row, or a null limit, means not limited.</summary>
public sealed class PlanEntitlement
{
    public Guid PlanId { get; init; }
    public string FeatureCode { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public int? LimitValue { get; init; }
}

public enum SubscriptionStatus { Trial, Active, PastDue, Cancelled, Expired }
public enum BillingCycle { Monthly, Yearly }

/// <summary>A workspace's plan for a period. No live billing provider: rows are written by platform admins only.</summary>
public sealed class Subscription
{
    public Guid Id { get; init; }
    public Guid WorkspaceId { get; init; }
    public Guid PlanId { get; init; }
    public BillingCycle BillingCycle { get; init; }
    public SubscriptionStatus Status { get; set; }
    public DateTime StartsUtc { get; init; }
    public DateTime? EndsUtc { get; set; }
    public DateTime CreatedUtc { get; init; }
    public Guid? CreatedByUserId { get; init; }
}

/// <summary>The capacity-consuming features a plan may limit.</summary>
public static class PlanFeatures
{
    public const string TeamSeats = "team_seats", ActiveCampaigns = "active_campaigns", ActiveCollaborations = "active_collaborations",
        ProposalsPerMonth = "proposals_per_month", AgencyClients = "agency_clients";

    public static readonly string[] All = [TeamSeats, ActiveCampaigns, ActiveCollaborations, ProposalsPerMonth, AgencyClients];

    public static string Label(string feature) => feature switch
    {
        TeamSeats => "Team seats (incl. pending invitations)",
        ActiveCampaigns => "Active campaigns",
        ActiveCollaborations => "Active collaborations",
        ProposalsPerMonth => "Proposals this month",
        AgencyClients => "Client workspaces",
        _ => feature
    };

    public static string Full(string feature) => feature switch
    {
        TeamSeats => "Your plan has no free team seat (pending invitations count). Remove a member or an invitation first.",
        ActiveCampaigns => "Your plan's active campaign limit is reached. Close a campaign first.",
        ActiveCollaborations => "The plan's active collaboration limit is reached. Finish a collaboration first.",
        ProposalsPerMonth => "Your plan's proposals for this month are used. You can still answer existing ones.",
        AgencyClients => "Your plan's client workspace limit is reached. End a mandate first.",
        _ => "Your plan's limit is reached."
    };

    /// <summary>The internal Launch plans (seeded in every environment): no limits until pricing is approved.</summary>
    public static readonly Guid LaunchBrand = Guid.Parse("4b000000-0000-4000-8000-000000000001"),
        LaunchCreator = Guid.Parse("4b000000-0000-4000-8000-000000000002"),
        LaunchAgency = Guid.Parse("4b000000-0000-4000-8000-000000000003");

    public static Guid Launch(WorkspaceType type) => type switch
    {
        WorkspaceType.Brand => LaunchBrand,
        WorkspaceType.Creator => LaunchCreator,
        _ => LaunchAgency
    };
}
