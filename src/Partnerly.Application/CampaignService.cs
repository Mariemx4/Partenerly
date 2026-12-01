using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public enum CampaignScope { Mine, Open }

public sealed record CampaignSummary(Guid Id, string Title, string Brief, string OwnerName, decimal Budget, string Currency, DateOnly Deadline,
    bool AcceptsOffers, CampaignStatus Status = CampaignStatus.Open, int Applications = 0, bool IsOwner = false);
public sealed record CampaignList(IReadOnlyList<CampaignSummary> Campaigns, bool CanPublish, CampaignScope Scope, CampaignStatus? Filter);
public sealed record CampaignDetails(CampaignSummary Campaign, bool IsOwner, Guid? OwnProposalId, IReadOnlyList<ProposalSummary> Applications,
    bool CanApply, bool CanClose, bool CanEdit = false, bool CanPublish = false, int Revision = 0);
public sealed record CreateCampaignRequest(Guid? Client, string Title, string Brief, decimal Budget, DateOnly Deadline, bool Publish = true);
public sealed record UpdateCampaignRequest(string Title, string Brief, decimal Budget, DateOnly Deadline);
public sealed record CampaignEdit(Guid Id, string Title, string Brief, decimal Budget, DateOnly Deadline, int Revision, CampaignStatus Status);
public sealed record CampaignChoice(Guid Id, string Title, string Currency);
public sealed record PublishContext(Guid? Client, string? ClientName);

public sealed class CampaignService
{
    public const int TitleMax = 120, BriefMax = 4000;
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;

    private readonly Entitlements plans;

    internal CampaignService(IPartnerlyData data, TimeProvider clock, Entitlements plans)
    {
        this.data = data;
        this.clock = clock;
        this.plans = plans;
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>
    /// Mine: the workspace's own campaigns, drafts included. Open: published briefs of other workspaces that still accept
    /// offers (the creator "Opportunities" list). Drafts of other workspaces never appear.
    /// </summary>
    public async Task<Result<CampaignList>> ListAsync(ActorContext actor, CampaignScope scope = CampaignScope.Mine, CampaignStatus? filter = null)
    {
        if (!actor.Has(Permissions.CampaignRead)) return Result.Forbidden();
        if (!Enum.IsDefined(scope)) scope = CampaignScope.Mine;
        if (filter.HasValue && !Enum.IsDefined(filter.Value)) filter = null;
        var ws = actor.Workspace;
        var today = Today;
        var query = data.Campaigns.AsNoTracking();
        query = scope == CampaignScope.Mine
            ? query.Where(c => c.OwnerId == ws)
            : query.Where(c => c.OwnerId != ws && c.IsOpen && !c.IsDraft && c.Deadline >= today);
        query = filter switch
        {
            CampaignStatus.Draft => query.Where(c => c.IsDraft),
            CampaignStatus.Open => query.Where(c => !c.IsDraft && c.IsOpen && c.Deadline >= today),
            CampaignStatus.Closed => query.Where(c => !c.IsDraft && (!c.IsOpen || c.Deadline < today)),
            _ => query
        };
        var list = await Summaries(query.OrderBy(c => c.Deadline).ThenBy(c => c.Title), ws, today).ToListAsync();
        return new CampaignList(list, actor.Has(Permissions.CampaignCreate), scope, filter);
    }

    private IQueryable<CampaignSummary> Summaries(IQueryable<Campaign> campaigns, Guid ws, DateOnly today) => campaigns.Select(c =>
        new CampaignSummary(c.Id, c.Title, c.Brief, c.Owner.Name, c.Budget, c.Currency, c.Deadline, c.IsOpen && !c.IsDraft && c.Deadline >= today,
            c.IsDraft ? CampaignStatus.Draft : c.IsOpen && c.Deadline >= today ? CampaignStatus.Open : CampaignStatus.Closed,
            c.OwnerId == ws ? data.Proposals.Count(p => p.CampaignId == c.Id && !(p.Stage == DealStage.ClientApproval && p.VersionNo == 1 && !p.OwnerMadeLatestOffer)) : 0, c.OwnerId == ws));

    /// <summary>
    /// Open briefs are visible to every workspace with campaign.read. Drafts are visible only to their owner. A closed brief
    /// is visible only to its owner and to workspaces that have a proposal on it; for everyone else it does not exist (404).
    /// </summary>
    public async Task<Result<CampaignDetails>> GetAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.CampaignRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var today = Today;
        var campaign = await data.Campaigns.AsNoTracking().Where(c => c.Id == id).SingleOrDefaultAsync();
        if (campaign == null) return Result.NotFound();
        var isOwner = campaign.OwnerId == ws;
        var ownProposal = await PartnershipQueries.VisibleTo(data, ws).Where(p => p.CampaignId == id && p.CreatorId == ws).Select(p => (Guid?)p.Id).SingleOrDefaultAsync();
        if (!isOwner && (campaign.IsDraft || (!campaign.AcceptsOffers(today) && ownProposal == null))) return Result.NotFound();
        var summary = await Summaries(data.Campaigns.AsNoTracking().Where(c => c.Id == id), ws, today).SingleAsync();
        var applications = isOwner && actor.Has(Permissions.ProposalRead)
            ? await PartnershipQueries.Summaries(PartnershipQueries.VisibleTo(data, ws).Where(p => p.CampaignId == id).OrderByDescending(p => p.CreatedUtc), ws, clock.GetUtcNow().UtcDateTime).ToListAsync()
            : [];
        var canUpdate = isOwner && actor.Has(Permissions.CampaignUpdate);
        return new CampaignDetails(summary, isOwner, ownProposal, applications,
            CanApply: summary.AcceptsOffers && !isOwner && ownProposal == null && actor.Has(Permissions.ApplicationSend),
            CanClose: canUpdate && campaign.IsOpen && !campaign.IsDraft,
            CanEdit: canUpdate && campaign.IsOpen,
            CanPublish: canUpdate && campaign.IsDraft,
            Revision: campaign.Revision);
    }

    /// <summary>The actor's own campaigns that accept offers: the choices when sending a proposal to a creator.</summary>
    public async Task<Result<IReadOnlyList<CampaignChoice>>> ProposableAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.ProposalSend) || !actor.Has(Permissions.CampaignRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var today = Today;
        return await data.Campaigns.AsNoTracking().Where(c => c.OwnerId == ws && c.IsOpen && !c.IsDraft && c.Deadline >= today)
            .OrderBy(c => c.Title).Select(c => new CampaignChoice(c.Id, c.Title, c.Currency)).ToListAsync();
    }

    /// <summary>Open briefs published by one workspace (shown on its directory profile to signed-in readers).</summary>
    public async Task<Result<IReadOnlyList<CampaignSummary>>> OpenByOwnerAsync(ActorContext actor, Guid ownerId)
    {
        if (!actor.Has(Permissions.CampaignRead)) return Result.Forbidden();
        var today = Today;
        return await Summaries(data.Campaigns.AsNoTracking().Where(c => c.OwnerId == ownerId && c.IsOpen && !c.IsDraft && c.Deadline >= today)
            .OrderBy(c => c.Deadline), actor.Workspace, today).ToListAsync();
    }

    /// <summary>
    /// Publishing for another workspace needs campaign.create here and an accepted team grant from it. Agencies work for a
    /// client through the client scope (the campaign is then created with the client as owner) instead.
    /// </summary>
    public async Task<Result<PublishContext>> PrepareAsync(ActorContext actor, Guid? client)
    {
        if (!actor.Has(Permissions.CampaignCreate)) return Result.Forbidden();
        if (client == null) return new PublishContext(null, null);
        if (!actor.IsDirect) return Result.Forbidden("This workspace has no active publishing access for that client.");
        var name = await data.Grants.Where(g => g.OwnerId == client && g.DelegateId == actor.WorkspaceId && g.Accepted
                && g.Owner.Status == WorkspaceStatus.Active)
            .Select(g => g.Owner.Name).SingleOrDefaultAsync();
        return name == null ? Result.Forbidden("This workspace has no active publishing access for that client.") : new PublishContext(client, name);
    }

    private string? Validate(string title, string brief, decimal budget, DateOnly deadline)
    {
        if (title.Length is 0 or > TitleMax || brief.Length is 0 or > BriefMax)
            return "Enter a title of up to 120 characters and a brief of up to 4,000 characters.";
        if (!Money.IsValidAmount(budget)) return "Enter a budget between 0.001 and 999,999,999 TND.";
        if (deadline < Today || deadline > Today.AddYears(2)) return "Choose a deadline between today and two years from now.";
        return null;
    }

    public async Task<Result<Guid>> CreateAsync(ActorContext actor, CreateCampaignRequest request)
    {
        // Re-resolve the grant on POST so a revocation applies even to an open form.
        var context = await PrepareAsync(actor, request.Client);
        if (!context.Succeeded) return Result.Forbidden(context.Message);
        var title = request.Title?.Trim() ?? "";
        var brief = request.Brief?.Trim() ?? "";
        if (Validate(title, brief, request.Budget, request.Deadline) is { } invalid) return Result.Invalid(invalid);
        var campaign = new Campaign
        {
            Id = Guid.NewGuid(), OwnerId = request.Client ?? actor.Workspace, Title = title, Brief = brief, Budget = request.Budget,
            Currency = Money.DefaultCurrency, Deadline = request.Deadline, IsDraft = !request.Publish
        };
        await using var tx = await data.BeginTransactionAsync();
        if (request.Publish)
        {
            await data.LockWorkspaceAsync(campaign.OwnerId);
            if (await plans.CheckAsync(campaign.OwnerId, PlanFeatures.ActiveCampaigns) is { } full) return full;
        }
        data.Campaigns.Add(campaign);
        await data.SaveChangesAsync();
        await tx.CommitAsync();
        return Result<Guid>.Ok(campaign.Id, request.Publish ? "Your campaign is published." : "Draft saved. Only your workspace can see it.");
    }

    public async Task<Result<CampaignEdit>> GetForEditAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.CampaignUpdate)) return Result.Forbidden();
        var campaign = await data.Campaigns.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == actor.WorkspaceId);
        if (campaign == null) return Result.NotFound();
        if (!campaign.IsOpen) return Result.Invalid("A closed campaign can no longer be edited.");
        return new CampaignEdit(campaign.Id, campaign.Title, campaign.Brief, campaign.Budget, campaign.Deadline, campaign.Revision, campaign.StatusOn(Today));
    }

    public async Task<Result> UpdateAsync(ActorContext actor, Guid id, int revision, UpdateCampaignRequest request)
    {
        if (!actor.Has(Permissions.CampaignUpdate)) return Result.Forbidden();
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == actor.WorkspaceId);
        if (campaign == null) return Result.NotFound();
        var title = request.Title?.Trim() ?? "";
        var brief = request.Brief?.Trim() ?? "";
        if (Validate(title, brief, request.Budget, request.Deadline) is { } invalid) return Result.Invalid(invalid);
        if (campaign.Revision != revision) return Result.Conflict("Someone else changed this campaign. Review the latest version.");
        try { campaign.Edit(title, brief, request.Budget, request.Deadline); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        return await Save("Campaign updated.");
    }

    public async Task<Result> PublishAsync(ActorContext actor, Guid id, int revision)
    {
        if (!actor.Has(Permissions.CampaignUpdate)) return Result.Forbidden();
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == actor.WorkspaceId);
        if (campaign == null) return Result.NotFound();
        if (campaign.Revision != revision) return Result.Conflict("Someone else changed this campaign. Review the latest version.");
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(campaign.OwnerId);
        if (await plans.CheckAsync(campaign.OwnerId, PlanFeatures.ActiveCampaigns) is { } full) return full;
        try { campaign.Publish(Today); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var saved = await Save("Your campaign is published.");
        if (saved.Succeeded) await tx.CommitAsync();
        return saved;
    }

    public async Task<Result> CloseAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.CampaignUpdate)) return Result.Forbidden();
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == actor.WorkspaceId);
        if (campaign == null) return Result.NotFound();
        if (campaign.IsDraft) return Result.Invalid("Publish the campaign before closing it.");
        try { campaign.Close(); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        return await Save("Applications are closed.");
    }

    private async Task<Result> Save(string message)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict("Someone else changed this campaign. Review the latest version."); }
        return Result.Ok(message);
    }
}
