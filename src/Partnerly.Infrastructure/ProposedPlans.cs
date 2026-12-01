using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Infrastructure;

/// <summary>
/// The draft plan catalog of docs/architecture/02-database/proposed-plans.md. Loaded ONLY in Development and never
/// published (<see cref="Plan.IsPublished"/> false): prices and limits are proposals waiting for business approval.
/// "Fair use", "TBD" and "not limited" are stored as no limit.
/// </summary>
public static class ProposedPlans
{
    private sealed record Draft(string Id, WorkspaceType Type, string Code, string Name, decimal Monthly, decimal Annual,
        int? Seats, int? Collaborations, int? Campaigns, int? Proposals, int? Clients);

    private static readonly Draft[] Catalog =
    [
        new("4b000000-0000-4000-8000-000000000011", WorkspaceType.Brand, "brand-discover", "Discover", 0m, 0m, 1, 1, 0, 3, null),
        new("4b000000-0000-4000-8000-000000000012", WorkspaceType.Brand, "brand-studio", "Studio", 39m, 390m, 1, 10, 3, 30, null),
        new("4b000000-0000-4000-8000-000000000013", WorkspaceType.Brand, "brand-business", "Business", 89m, 890m, 5, 50, 15, null, null),
        new("4b000000-0000-4000-8000-000000000021", WorkspaceType.Creator, "creator", "Creator", 0m, 0m, 1, null, null, null, null),
        new("4b000000-0000-4000-8000-000000000022", WorkspaceType.Creator, "creator-plus", "Creator Plus", 15m, 150m, 1, null, null, null, null),
        new("4b000000-0000-4000-8000-000000000031", WorkspaceType.Agency, "agency", "Agency", 179m, 1790m, 10, 100, null, null, 5),
        new("4b000000-0000-4000-8000-000000000032", WorkspaceType.Agency, "agency-scale", "Agency Scale", 299m, 2990m, 20, 250, null, null, 15),
    ];

    public static Guid Id(string code) => Guid.Parse(Catalog.Single(d => d.Code == code).Id);

    /// <summary>Idempotent. The caller decides the environment (Program: Development only; tests: their own databases).</summary>
    public static async Task EnsureAsync(PartnerlyDbContext db)
    {
        foreach (var d in Catalog)
        {
            var id = Guid.Parse(d.Id);
            if (await db.Set<Plan>().AnyAsync(p => p.Id == id)) continue;
            var plan = new Plan
            {
                Id = id, WorkspaceType = d.Type, Code = d.Code, Name = d.Name, MonthlyPrice = d.Monthly, AnnualPrice = d.Annual, IsPublished = false,
                Entitlements =
                [
                    new PlanEntitlement { PlanId = id, FeatureCode = PlanFeatures.TeamSeats, LimitValue = d.Seats },
                    new PlanEntitlement { PlanId = id, FeatureCode = PlanFeatures.ActiveCollaborations, LimitValue = d.Collaborations },
                    new PlanEntitlement { PlanId = id, FeatureCode = PlanFeatures.ActiveCampaigns, LimitValue = d.Campaigns },
                    new PlanEntitlement { PlanId = id, FeatureCode = PlanFeatures.ProposalsPerMonth, LimitValue = d.Proposals },
                    new PlanEntitlement { PlanId = id, FeatureCode = PlanFeatures.AgencyClients, LimitValue = d.Clients },
                ]
            };
            db.Set<Plan>().Add(plan);
        }
        await db.SaveChangesAsync();
    }
}
