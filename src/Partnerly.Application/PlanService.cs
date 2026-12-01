using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>
/// "Plans" configuration. <see cref="Enforce"/> false (the production default) keeps every workspace on the internal
/// Launch plan with no limits until pricing is approved. With it on, a workspace's active subscription sets its limits;
/// a workspace without one stays on Launch. <see cref="AllowUnpublished"/> lets admins assign the draft catalog (Development).
/// </summary>
public sealed record PlanSettings(bool Enforce = false, bool AllowUnpublished = false);

public sealed record UsageRow(string Feature, string Label, int Used, int? Limit);
public sealed record CatalogPlan(Guid Id, string Code, string Name, decimal MonthlyPrice, decimal AnnualPrice, string Currency, bool Published,
    IReadOnlyDictionary<string, int?> Limits);
public sealed record PlanPage(string PlanName, bool Internal, bool Enforced, IReadOnlyList<UsageRow> Usage, IReadOnlyList<CatalogPlan> Catalog);

/// <summary>
/// Plan limits (V4b E2). <see cref="CheckAsync"/> runs inside the caller's transaction AFTER it has row-locked the
/// workspace, so two simultaneous capacity-consuming actions are serialized and only one can take the last slot. Limits
/// are only checked when something new would consume capacity: viewing, answering and finishing existing work never are,
/// so a downgrade never blocks existing obligations.
/// </summary>
public sealed class Entitlements
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly PlanSettings settings;

    internal Entitlements(IPartnerlyData data, TimeProvider clock, PlanSettings settings)
    {
        this.data = data;
        this.clock = clock;
        this.settings = settings;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>The plan in force: the active subscription when limits are enforced, otherwise the internal Launch plan.</summary>
    internal async Task<Plan> PlanOfAsync(Guid workspace)
    {
        var type = await data.Workspaces.Where(w => w.Id == workspace).Select(w => w.Type).SingleAsync();
        var now = Now;
        Guid? planId = settings.Enforce
            ? await data.Subscriptions.Where(s => s.WorkspaceId == workspace && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial)
                    && s.StartsUtc <= now && (s.EndsUtc == null || s.EndsUtc > now))
                .OrderByDescending(s => s.StartsUtc).Select(s => (Guid?)s.PlanId).FirstOrDefaultAsync()
            : null;
        var id = planId ?? PlanFeatures.Launch(type);
        return await data.Plans.AsNoTracking().Include(p => p.Entitlements).SingleAsync(p => p.Id == id);
    }

    internal static int? Limit(Plan plan, string feature) =>
        plan.Entitlements.FirstOrDefault(e => e.FeatureCode == feature) is { Enabled: true } e ? e.LimitValue : plan.Entitlements.Any(e => e.FeatureCode == feature) ? 0 : null;

    internal async Task<int> UsageAsync(Guid ws, string feature)
    {
        var now = Now;
        var today = DateOnly.FromDateTime(now);
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return feature switch
        {
            PlanFeatures.TeamSeats =>
                await data.Memberships.CountAsync(m => m.WorkspaceId == ws && m.Status == MembershipStatus.Active)
                + await data.Invitations.CountAsync(i => i.WorkspaceId == ws && i.Status == InvitationStatus.Pending && i.ExpiresUtc > now),
            PlanFeatures.ActiveCampaigns => await data.Campaigns.CountAsync(c => c.OwnerId == ws && !c.IsDraft && c.IsOpen && c.Deadline >= today),
            PlanFeatures.ActiveCollaborations => await data.Collaborations.CountAsync(c => (c.OwnerId == ws || c.CreatorId == ws) && c.Status == CollaborationStatus.InProgress),
            PlanFeatures.ProposalsPerMonth => await data.OfferVersions.CountAsync(v => v.VersionNo == 1 && v.AuthorId == ws && v.CreatedUtc >= month),
            PlanFeatures.AgencyClients => await data.Mandates.CountAsync(m => m.AgencyId == ws && (m.Status == MandateStatus.Pending || m.Status == MandateStatus.Active)),
            _ => 0
        };
    }

    /// <summary>
    /// Null when <paramref name="adding"/> more fits the plan; otherwise a Conflict with a clear message. Call it inside a
    /// transaction after <see cref="IPartnerlyData.LockWorkspaceAsync"/> on <paramref name="ws"/>.
    /// </summary>
    internal async Task<Result?> CheckAsync(Guid ws, string feature, int adding = 1)
    {
        var limit = Limit(await PlanOfAsync(ws), feature);
        if (limit == null) return null;
        return await UsageAsync(ws, feature) + adding > limit ? Result.Conflict(PlanFeatures.Full(feature)) : null;
    }
}

/// <summary>The Settings → Plan tab (owner, subscription.manage) and the admin-only plan assignment. No checkout, no billing.</summary>
public sealed class PlanService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly Entitlements entitlements;
    private readonly PlanSettings settings;

    internal PlanService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, Entitlements entitlements, PlanSettings settings)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.entitlements = entitlements;
        this.settings = settings;
    }

    public async Task<Result<PlanPage>> PageAsync(ActorContext actor)
    {
        // subscription.manage is never delegated: an agency acting for a client never sees the client's plan.
        if (!actor.IsDirect || !actor.Has(Permissions.SubscriptionManage)) return Result.Forbidden();
        var ws = actor.Workspace;
        var plan = await entitlements.PlanOfAsync(ws);
        var features = actor.WorkspaceType == WorkspaceType.Agency ? PlanFeatures.All : PlanFeatures.All.Where(f => f != PlanFeatures.AgencyClients);
        var usage = new List<UsageRow>();
        foreach (var f in features) usage.Add(new UsageRow(f, PlanFeatures.Label(f), await entitlements.UsageAsync(ws, f), Entitlements.Limit(plan, f)));
        var catalog = await data.Plans.AsNoTracking().Include(p => p.Entitlements).Where(p => p.WorkspaceType == actor.WorkspaceType && !p.IsInternal)
            .OrderBy(p => p.MonthlyPrice).ToListAsync();
        return new PlanPage(plan.Name, plan.IsInternal, settings.Enforce, usage,
            catalog.Select(p => new CatalogPlan(p.Id, p.Code, p.Name, p.MonthlyPrice, p.AnnualPrice, p.Currency, p.IsPublished,
                features.ToDictionary(f => f, f => Entitlements.Limit(p, f)))).ToList());
    }

    /// <summary>
    /// A platform admin moves a workspace to a plan (no payment involved). The previous subscription ends now; existing work
    /// is untouched. Unpublished (draft) plans only where <see cref="PlanSettings.AllowUnpublished"/>.
    /// </summary>
    public async Task<Result> AssignAsync(ActorContext actor, Guid workspaceId, Guid planId)
    {
        if (actor.PlatformRole != PlatformRole.Admin) return Result.Forbidden();
        var type = await data.Workspaces.Where(w => w.Id == workspaceId).Select(w => (WorkspaceType?)w.Type).SingleOrDefaultAsync();
        var plan = await data.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId);
        if (type == null || plan == null) return Result.NotFound();
        if (plan.WorkspaceType != type) return Result.Invalid("This plan is for another workspace type.");
        if (!plan.IsPublished && !plan.IsInternal && !settings.AllowUnpublished) return Result.Invalid("This plan is not published.");
        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(workspaceId);
        foreach (var s in await data.Subscriptions.Where(s => s.WorkspaceId == workspaceId && (s.EndsUtc == null || s.EndsUtc > now)
                     && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.Trial)).ToListAsync())
        {
            s.Status = SubscriptionStatus.Cancelled;
            // A plan changed in the same instant it started still needs EndsUtc > StartsUtc (1 µs, the database precision).
            s.EndsUtc = s.StartsUtc >= now ? s.StartsUtc.AddTicks(10) : now;
        }
        data.Subscriptions.Add(new Subscription
        {
            Id = Guid.NewGuid(), WorkspaceId = workspaceId, PlanId = planId, BillingCycle = BillingCycle.Monthly, Status = SubscriptionStatus.Active,
            StartsUtc = now, CreatedUtc = now, CreatedByUserId = actor.UserId
        });
        audit.Record(actor.UserId, workspaceId, actor.IpAddress, AuditActions.PlanAssigned, nameof(Subscription), workspaceId, $"plan={plan.Code}");
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result.Ok($"{plan.Name} assigned.");
    }
}
