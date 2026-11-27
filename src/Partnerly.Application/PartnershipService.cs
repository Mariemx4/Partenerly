using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed class PartnershipService(IPartnerlyData data, TimeProvider clock)
{
    public IQueryable<Proposal> VisibleTo(Guid actor) =>
        data.Proposals.Include(p => p.Creator).Include(p => p.Campaign).ThenInclude(c => c.Owner)
            .Where(p => p.CreatorId == actor || p.Campaign.OwnerId == actor);

    public async Task<Guid> ApplyAsync(Guid actor, Guid campaignId, string pitch, decimal fee)
    {
        var campaign = await data.Campaigns.FindAsync(campaignId);
        var profile = await data.Profiles.SingleAsync(p => p.Id == actor);
        if (campaign is null || !campaign.AcceptsOffers(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)))
            throw new WorkflowException("This brief is closed.");
        if (profile.Kind == WorkspaceKind.Brand || actor == campaign.OwnerId)
            throw new WorkflowException("This workspace cannot apply to this brief.");
        if (await data.Proposals.AnyAsync(p => p.CreatorId == actor && p.CampaignId == campaignId))
            throw new WorkflowException("You already submitted a proposal for this brief.");
        var proposal = new Proposal { Id = Guid.NewGuid(), CreatorId = actor, CampaignId = campaignId, Pitch = pitch.Trim(), Fee = fee };
        data.Proposals.Add(proposal);
        data.OfferVersions.Add(new OfferVersion { ProposalId = proposal.Id, AuthorId = actor, Scope = proposal.Pitch, Fee = fee });
        Notify(campaign.OwnerId, proposal.Id, $"{profile.Name} sent a proposal for {campaign.Title}.");
        await data.SaveChangesAsync();
        return proposal.Id;
    }

    public async Task CounterAsync(Proposal deal, Guid actor, string scope, decimal fee, int revision)
    {
        if (deal.Revision != revision) throw new WorkflowException("Review the latest terms before countering.");
        deal.Counter(actor, scope.Trim(), fee);
        data.OfferVersions.Add(new OfferVersion { ProposalId = deal.Id, AuthorId = actor, Scope = deal.Pitch, Fee = fee });
        Notify(OtherParty(deal, actor), deal.Id, $"New terms proposed for {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
    }

    public async Task ChangeStageAsync(Proposal deal, Guid actor, DealStage next, string? url, int revision)
    {
        if (deal.Revision != revision) throw new WorkflowException("The partnership changed. Check the latest details.");
        deal.Transition(actor, next, url);
        Notify(OtherParty(deal, actor), deal.Id, $"{deal.Campaign.Title} · {next}");
        // EF commits the transition and its notification in a single transaction.
        await data.SaveChangesAsync();
    }

    public async Task SendAsync(Proposal deal, Guid actor, string body)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 2000)
            throw new WorkflowException("Write a message between 1 and 2,000 characters.");
        data.Messages.Add(new WorkspaceMessage { ProposalId = deal.Id, SenderId = actor, Body = body.Trim() });
        Notify(OtherParty(deal, actor), deal.Id, $"New message in {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
    }

    private static Guid OtherParty(Proposal deal, Guid actor) =>
        actor == deal.CreatorId ? deal.Campaign.OwnerId : deal.CreatorId;

    private void Notify(Guid recipient, Guid proposalId, string text) =>
        data.Notifications.Add(new Notification { RecipientId = recipient, ProposalId = proposalId, Text = text });
}
