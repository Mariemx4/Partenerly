using Partnerly.Domain;
using Xunit;

namespace Partnerly.Domain.Tests;

public sealed class ProposalTests
{
    private readonly Guid owner = Guid.NewGuid();
    private readonly Guid creator = Guid.NewGuid();

    private Proposal NewProposal() => new()
    {
        Campaign = new Campaign { OwnerId = owner },
        CreatorId = creator,
        Fee = 650m,
        Pitch = "Three edited stills."
    };

    [Fact]
    public void Author_cannot_accept_their_own_counteroffer()
    {
        var deal = NewProposal();
        deal.Counter(owner, "Four edited stills.", 680m);
        Assert.Throws<WorkflowException>(() => deal.Transition(owner, DealStage.Accepted, null));
        deal.Transition(creator, DealStage.Accepted, null);
        Assert.Equal(680m, deal.Fee);
        Assert.Equal(2, deal.Revision);
    }

    [Fact]
    public void Creator_can_resubmit_after_the_publisher_requests_changes()
    {
        var deal = NewProposal();
        deal.Transition(owner, DealStage.Accepted, null);
        deal.Transition(creator, DealStage.Submitted, "https://example.org/draft");
        deal.Transition(owner, DealStage.Accepted, null);
        deal.Transition(creator, DealStage.Submitted, "https://example.org/final");
        deal.Transition(owner, DealStage.Completed, null);
        Assert.Equal(DealStage.Completed, deal.Stage);
        Assert.Equal("https://example.org/final", deal.Delivery);
    }

    [Fact]
    public void Failed_submission_preserves_the_previous_revision()
    {
        var deal = NewProposal();
        deal.Transition(owner, DealStage.Accepted, null);
        Assert.Throws<WorkflowException>(() => deal.Transition(creator, DealStage.Submitted, "file:///draft"));
        Assert.Equal(1, deal.Revision);
        Assert.Equal(DealStage.Accepted, deal.Stage);
    }

    [Fact]
    public void Payer_cannot_confirm_their_own_payment_report()
    {
        var deal = NewProposal();
        deal.Transition(owner, DealStage.Accepted, null);
        deal.RecordTransfer(owner);
        Assert.Throws<WorkflowException>(() => deal.RecordTransfer(owner));
        deal.RecordTransfer(creator);
        Assert.Equal(TransferState.Confirmed, deal.Transfer);
    }
}
