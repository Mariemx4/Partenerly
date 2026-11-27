using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record CampaignSummary(Guid Id, string Title, string Brief, string OwnerName, decimal Budget, string Currency, DateOnly Deadline, bool AcceptsOffers);
public sealed record CampaignList(IReadOnlyList<CampaignSummary> Campaigns, bool CanPublish);
public sealed record CampaignDetails(CampaignSummary Campaign, bool IsOwner, Guid? OwnProposalId, IReadOnlyList<ProposalSummary> Applications,
    bool CanApply, bool CanClose);
public sealed record CreateCampaignRequest(Guid? Client, string Title, string Brief, decimal Budget, DateOnly Deadline);
public sealed record PublishContext(Guid? Client, string? ClientName);

public sealed class CampaignService
{
    public const int TitleMax = 120, BriefMax = 4000;
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;

    internal CampaignService(IPartnerlyData data, TimeProvider clock)
    {
        this.data = data;
        this.clock = clock;
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public async Task<Result<CampaignList>> ListAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.CampaignRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var today = Today;
        var list = await data.Campaigns.AsNoTracking().Where(c => c.OwnerId == ws || (c.IsOpen && c.Deadline >= today))
            .OrderBy(c => c.Deadline).ThenBy(c => c.Title)
            .Select(c => new CampaignSummary(c.Id, c.Title, c.Brief, c.Owner.Name, c.Budget, c.Currency, c.Deadline, c.IsOpen && c.Deadline >= today))
            .ToListAsync();
        return new CampaignList(list, actor.Has(Permissions.CampaignCreate));
    }

    /// <summary>
    /// Open briefs are visible to every workspace with campaign.read. A closed brief is visible only to its owner and to
    /// workspaces that sent a proposal on it; for everyone else it does not exist (404).
    /// </summary>
    public async Task<Result<CampaignDetails>> GetAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.CampaignRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var today = Today;
        var campaign = await data.Campaigns.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new { c.OwnerId, Summary = new CampaignSummary(c.Id, c.Title, c.Brief, c.Owner.Name, c.Budget, c.Currency, c.Deadline, c.IsOpen && c.Deadline >= today) })
            .SingleOrDefaultAsync();
        if (campaign == null) return Result.NotFound();
        var isOwner = campaign.OwnerId == ws;
        var ownProposal = await data.Proposals.Where(p => p.CampaignId == id && p.CreatorId == ws).Select(p => (Guid?)p.Id).SingleOrDefaultAsync();
        if (!campaign.Summary.AcceptsOffers && !isOwner && ownProposal == null) return Result.NotFound();
        var applications = isOwner && actor.Has(Permissions.ProposalRead)
            ? await PartnershipQueries.Summaries(data.Proposals.Where(p => p.CampaignId == id).OrderByDescending(p => p.CreatedUtc)).ToListAsync()
            : [];
        return new CampaignDetails(campaign.Summary, isOwner, ownProposal, applications,
            CanApply: campaign.Summary.AcceptsOffers && !isOwner && ownProposal == null && actor.Has(Permissions.ApplicationSend),
            CanClose: isOwner && campaign.Summary.AcceptsOffers && actor.Has(Permissions.CampaignUpdate));
    }

    /// <summary>Publishing for a client needs campaign.create here and an accepted grant from that client.</summary>
    public async Task<Result<PublishContext>> PrepareAsync(ActorContext actor, Guid? client)
    {
        if (!actor.Has(Permissions.CampaignCreate)) return Result.Forbidden();
        if (client == null) return new PublishContext(null, null);
        var name = await data.Grants.Where(g => g.OwnerId == client && g.DelegateId == actor.WorkspaceId && g.Accepted
                && g.Owner.Status == WorkspaceStatus.Active)
            .Select(g => g.Owner.Name).SingleOrDefaultAsync();
        return name == null ? Result.Forbidden("This workspace has no active publishing access for that client.") : new PublishContext(client, name);
    }

    public async Task<Result<Guid>> CreateAsync(ActorContext actor, CreateCampaignRequest request)
    {
        // Re-resolve the grant on POST so a revocation applies even to an open form.
        var context = await PrepareAsync(actor, request.Client);
        if (!context.Succeeded) return Result.Forbidden(context.Message);
        var title = request.Title?.Trim() ?? "";
        var brief = request.Brief?.Trim() ?? "";
        if (title.Length is 0 or > TitleMax || brief.Length is 0 or > BriefMax)
            return Result.Invalid("Enter a title of up to 120 characters and a brief of up to 4,000 characters.");
        if (!Money.IsValidAmount(request.Budget)) return Result.Invalid("Enter a budget between 0.001 and 999,999,999 TND.");
        if (request.Deadline < Today || request.Deadline > Today.AddYears(2)) return Result.Invalid("Choose a deadline between today and two years from now.");
        var campaign = new Campaign
        {
            Id = Guid.NewGuid(), OwnerId = request.Client ?? actor.Workspace, Title = title, Brief = brief, Budget = request.Budget,
            Currency = Money.DefaultCurrency, Deadline = request.Deadline
        };
        data.Campaigns.Add(campaign);
        await data.SaveChangesAsync();
        return campaign.Id;
    }

    public async Task<Result> CloseAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.CampaignUpdate)) return Result.Forbidden();
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == actor.WorkspaceId);
        if (campaign == null) return Result.NotFound();
        campaign.IsOpen = false;
        await data.SaveChangesAsync();
        return Result.Ok("Applications are closed.");
    }
}
