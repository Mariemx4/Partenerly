using Partnerly.Domain;
using Xunit;

namespace Partnerly.Domain.Tests;

public sealed class ProposalTests
{
    private static readonly DateOnly Today = new(2026, 11, 27);
    private static readonly DateTime Now = new(2026, 11, 27, 9, 0, 0, DateTimeKind.Utc);
    private readonly Guid owner = Guid.NewGuid();
    private readonly Guid creator = Guid.NewGuid();

    public static OfferTerms Terms(decimal fee = 650m, decimal deposit = 50m, DateOnly? expires = null) =>
        new(fee, Today.AddDays(3), Today.AddDays(20), "Organic social", 90, deposit, 2, "Hello", expires,
            [new DeliverableSpec("Reel", "Instagram", 1, Today.AddDays(10)), new DeliverableSpec("Photo set", "Instagram", 6, Today.AddDays(12))]);

    private (Proposal Deal, OfferVersion V1) Application(OfferTerms? terms = null) =>
        Proposal.ApplicationFromCreator(Guid.NewGuid(), new Campaign { Id = Guid.NewGuid(), OwnerId = owner, Title = "Winter" }, creator, terms ?? Terms(), null, Now);

    [Fact]
    public void Author_of_a_version_cannot_accept_it_and_a_counter_creates_version_two()
    {
        var (deal, v1) = Application();
        Assert.Equal(1, v1.VersionNo);
        Assert.Throws<WorkflowException>(() => deal.Accept(creator, 1, Now));
        var v2 = deal.Counter(owner, null, Terms(680m), 1, Now);
        Assert.Equal(2, v2.VersionNo);
        Assert.Equal(owner, v2.AuthorId);
        Assert.Throws<WorkflowException>(() => deal.Accept(owner, 2, Now));
        deal.Accept(creator, 2, Now);
        Assert.Equal(DealStage.Accepted, deal.Stage);
        Assert.Equal(680m, deal.Fee);
    }

    [Fact]
    public void Accepting_or_countering_a_stale_version_is_rejected()
    {
        var (deal, _) = Application();
        deal.Counter(owner, null, Terms(700m), 1, Now);
        Assert.Throws<StaleVersionException>(() => deal.Accept(creator, 1, Now));
        Assert.Throws<StaleVersionException>(() => deal.Counter(creator, null, Terms(690m), 1, Now));
        Assert.Equal(DealStage.Proposed, deal.Stage);
    }

    [Fact]
    public void Expired_offers_cannot_be_accepted_or_countered()
    {
        var (deal, _) = Application(Terms(expires: Today.AddDays(1)));
        Assert.False(deal.IsExpired(Now));
        var later = Today.AddDays(2).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        Assert.True(deal.IsExpired(later));
        Assert.Throws<WorkflowException>(() => deal.Accept(owner, 1, later));
        Assert.Throws<WorkflowException>(() => deal.Counter(owner, null, Terms(), 1, later));
        deal.Accept(owner, 1, Now);
        Assert.False(deal.IsExpired(later)); // accepted offers never expire
    }

    [Theory]
    [InlineData("1000", "50", "500", "500")]
    [InlineData("999.999", "33.33", "333.300", "666.699")]
    [InlineData("100.001", "50", "50.001", "50.000")]
    [InlineData("0.001", "50", "0.001", "0.000")]
    [InlineData("750", "0", "0", "750")]
    [InlineData("750", "100", "750", "0")]
    public void Deposit_and_balance_always_add_up_to_the_total(string total, string pct, string deposit, string balance)
    {
        var (d, b) = AgreementFactory.Split(decimal.Parse(total), decimal.Parse(pct));
        Assert.Equal(decimal.Parse(deposit), d);
        Assert.Equal(decimal.Parse(balance), b);
        Assert.Equal(decimal.Parse(total), d + b);
    }

    [Fact]
    public void Accepted_version_creates_deliverables_and_non_zero_obligations()
    {
        var (deal, v1) = Application(Terms(fee: 800m, deposit: 100m));
        deal.Accept(owner, 1, Now);
        var created = AgreementFactory.Accept(deal, v1, owner, null, Now);
        Assert.Equal(deal.Id, created.Collaboration.Id);
        Assert.Equal(2, created.Deliverables.Count);
        var only = Assert.Single(created.Obligations); // 100 % deposit: no zero balance row
        Assert.Equal((ObligationKind.Deposit, 800m, owner, creator), (only.Kind, only.Amount, only.PayerId, only.PayeeId));

        var (free, fv) = Application(Terms(fee: 0m));
        free.Accept(owner, 1, Now);
        Assert.Empty(AgreementFactory.Accept(free, fv, owner, null, Now).Obligations);
    }

    [Fact]
    public void Only_the_accepted_latest_version_creates_an_agreement()
    {
        var (deal, v1) = Application();
        Assert.Throws<WorkflowException>(() => AgreementFactory.Accept(deal, v1, owner, null, Now));
        deal.Counter(owner, null, Terms(700m), 1, Now);
        deal.Accept(creator, 2, Now);
        Assert.Throws<WorkflowException>(() => AgreementFactory.Accept(deal, v1, creator, null, Now));
    }

    [Fact]
    public void Terms_validation_rejects_bad_input()
    {
        Assert.Null(Terms().Normalized().Validate(Today));
        Assert.NotNull((Terms() with { DepositPct = 101 }).Validate(Today));
        Assert.NotNull((Terms() with { EndsOn = Today.AddDays(1) }).Validate(Today));          // ends before start
        Assert.NotNull((Terms() with { Deliverables = [] }).Validate(Today));
        Assert.NotNull((Terms() with { Deliverables = [new DeliverableSpec("Reel", "Myspace", 1, Today.AddDays(5))] }).Validate(Today));
        Assert.NotNull((Terms() with { Deliverables = [new DeliverableSpec("Reel", "Instagram", 1, Today.AddDays(30))] }).Validate(Today));
        Assert.NotNull((Terms() with { Fee = 1.0001m }).Validate(Today));
        Assert.NotNull((Terms() with { UsageDays = 0 }).Validate(Today));
        Assert.NotNull((Terms() with { RevisionLimit = -1 }).Validate(Today));
        // Blank rows of the form are dropped, not rejected.
        var padded = Terms() with { Deliverables = [.. Terms().Deliverables, new DeliverableSpec("", "Instagram", 1, default)] };
        Assert.Equal(2, padded.Normalized().Deliverables.Count);
    }

    private static TransferDetails Transfer(string reference = "R-1") => new(PaymentMethod.BankTransfer, reference, DateOnly.FromDateTime(Now), null);

    [Fact]
    public void Payment_state_machine_follows_the_planned_diagram()
    {
        var today = DateOnly.FromDateTime(Now);
        var o = new PaymentObligation { Id = Guid.NewGuid(), PayerId = owner, PayeeId = creator, Amount = 10, Kind = ObligationKind.Balance };
        Assert.Throws<SideException>(() => PaymentRules.Report(o, creator, null, Transfer(), null, today, today, Now));
        var first = PaymentRules.Report(o, owner, null, Transfer(), null, today, today, Now);
        Assert.Equal((ObligationStatus.Reported, 1), (o.Status, o.Revision));
        Assert.Throws<WorkflowException>(() => PaymentRules.Report(o, owner, null, Transfer(), null, today, today, Now));
        Assert.Throws<SideException>(() => PaymentRules.Decide(o, first, false, owner, null, PaymentDecision.Confirmed, null, Now));
        Assert.Throws<WorkflowException>(() => PaymentRules.Decide(o, first, false, creator, null, PaymentDecision.Rejected, " ", Now));
        PaymentRules.Decide(o, first, false, creator, null, PaymentDecision.Rejected, "Nothing arrived", Now);
        Assert.Equal(ObligationStatus.Pending, o.Status);
        var second = PaymentRules.Report(o, owner, null, Transfer("R-2"), null, today, today, Now);
        Assert.Throws<StaleVersionException>(() => PaymentRules.Decide(o, first, true, creator, null, PaymentDecision.Confirmed, null, Now));
        var dispute = PaymentRules.OpenDispute(o, creator, null, "Wrong reference", Now);
        Assert.Equal((ObligationStatus.Disputed, ObligationStatus.Reported), (o.Status, dispute.OpenedFrom));
        Assert.Throws<WorkflowException>(() => PaymentRules.OpenDispute(o, owner, null, "Again", Now));
        Assert.Throws<SideException>(() => PaymentRules.Resolve(o, dispute, false, owner, null, DisputeOutcome.Received, null, Now));
        Assert.Throws<SideException>(() => PaymentRules.Resolve(o, dispute, false, owner, null, DisputeOutcome.Withdrawn, null, Now));
        PaymentRules.Resolve(o, dispute, false, creator, null, DisputeOutcome.Withdrawn, null, Now);
        Assert.Equal(ObligationStatus.Reported, o.Status);
        PaymentRules.Decide(o, second, false, creator, null, PaymentDecision.Confirmed, null, Now);
        Assert.Equal(ObligationStatus.Paid, o.Status);
        Assert.Throws<WorkflowException>(() => PaymentRules.OpenDispute(o, creator, null, "Late", Now));
    }

    [Fact]
    public void Transfer_details_are_checked()
    {
        var today = DateOnly.FromDateTime(Now);
        Assert.Null(new TransferDetails(PaymentMethod.Cash, "", today, null).Normalized(today, today, out _));
        Assert.Null(new TransferDetails(PaymentMethod.Cash, "R", today, null).Normalized(today, today, out var control));
        Assert.NotNull(control);
        Assert.Null(new TransferDetails(PaymentMethod.Cash, "R", today.AddDays(1), null).Normalized(today, today, out _));
        Assert.Null(new TransferDetails(PaymentMethod.Cash, "R", today.AddDays(-1), null).Normalized(today, today, out _));
        Assert.Equal(("R", (string?)null), new TransferDetails(PaymentMethod.Cash, "  R ", today, "  ").Normalized(today, today, out _));
    }
}
