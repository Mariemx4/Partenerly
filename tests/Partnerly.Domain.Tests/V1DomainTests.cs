using Xunit;
using Partnerly.Domain;

namespace Partnerly.Domain.Tests;

public sealed class V1DomainTests
{
    private static readonly Guid Owner = Guid.NewGuid(), Creator = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 11, 27);

    private static Campaign NewCampaign(bool draft = false) =>
        new() { Id = Guid.NewGuid(), OwnerId = Owner, Title = "Winter", Brief = "Brief", Budget = 100, Deadline = Today.AddDays(5), IsDraft = draft };

    [Fact]
    public void Owner_offer_lets_only_the_creator_decide_and_only_the_owner_withdraw()
    {
        var deal = Proposal.OfferFromOwner(Guid.NewGuid(), NewCampaign(), Creator, "Scope", 500, DateTime.UtcNow);
        Assert.True(deal.MayDecide(Creator));
        Assert.False(deal.MayDecide(Owner));
        Assert.Throws<WorkflowException>(() => deal.Transition(Owner, DealStage.Accepted, null));
        Assert.Throws<WorkflowException>(() => deal.Transition(Creator, DealStage.Withdrawn, null));
        deal.Transition(Owner, DealStage.Withdrawn, null);
        Assert.Equal(DealStage.Withdrawn, deal.Stage);
        Assert.Throws<WorkflowException>(() => deal.Transition(Creator, DealStage.Accepted, null));
    }

    [Fact]
    public void Owner_cannot_offer_to_itself()
    {
        var campaign = NewCampaign();
        Assert.Throws<WorkflowException>(() => Proposal.OfferFromOwner(Guid.NewGuid(), campaign, Owner, "Scope", 500, DateTime.UtcNow));
    }

    [Fact]
    public void Drafts_accept_no_offers_until_published_and_each_change_bumps_the_revision()
    {
        var campaign = NewCampaign(draft: true);
        Assert.False(campaign.AcceptsOffers(Today));
        Assert.Equal(CampaignStatus.Draft, campaign.StatusOn(Today));
        campaign.Publish(Today);
        Assert.True(campaign.AcceptsOffers(Today));
        Assert.Equal(1, campaign.Revision);
        Assert.Throws<WorkflowException>(() => campaign.Publish(Today));
        campaign.Edit("Spring", "New", 200, Today.AddDays(9));
        Assert.Equal(2, campaign.Revision);
        campaign.Close();
        Assert.Equal(CampaignStatus.Closed, campaign.StatusOn(Today));
        Assert.Throws<WorkflowException>(() => campaign.Edit("Again", "New", 200, Today.AddDays(9)));
    }

    [Fact]
    public void A_draft_with_a_past_deadline_cannot_be_published()
    {
        var campaign = NewCampaign(draft: true);
        campaign.Deadline = Today.AddDays(-1);
        Assert.Throws<WorkflowException>(() => campaign.Publish(Today));
    }
}
