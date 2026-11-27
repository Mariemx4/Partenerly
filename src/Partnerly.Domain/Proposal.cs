namespace Partnerly.Domain;

public enum DealStage { Proposed, Accepted, Submitted, Completed, Declined, Withdrawn }

public sealed class Proposal
{
    public Guid Id { get; set; }
    public Guid CampaignId { get; set; }
    public Campaign Campaign { get; set; } = null!;
    public Guid CreatorId { get; set; }
    public Workspace Creator { get; set; } = null!;
    public string Pitch { get; set; } = "";
    public decimal Fee { get; set; }
    public string Currency { get; set; } = Money.DefaultCurrency;
    public DealStage Stage { get; private set; } = DealStage.Proposed;
    public string? Delivery { get; private set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public int Revision { get; private set; }

    public TransferState Transfer { get; private set; }
    public bool OwnerMadeLatestOffer { get; private set; }

    /// <summary>A campaign owner's offer to a creator: the creator decides first.</summary>
    public static Proposal OfferFromOwner(Guid id, Campaign campaign, Guid creatorId, string scope, decimal fee, DateTime nowUtc)
    {
        if (creatorId == campaign.OwnerId) throw new WorkflowException("A workspace cannot send a proposal to itself.");
        return new Proposal
        {
            Id = id, CampaignId = campaign.Id, Campaign = campaign, CreatorId = creatorId, Pitch = scope, Fee = fee, Currency = campaign.Currency,
            CreatedUtc = nowUtc, OwnerMadeLatestOffer = true
        };
    }

    /// <summary>The party who made the latest offer waits; the other party decides.</summary>
    public bool MadeLatestOffer(Guid actor) => OwnerMadeLatestOffer ? actor == Campaign.OwnerId : actor == CreatorId;

    public bool MayDecide(Guid actor) =>
        OwnerMadeLatestOffer ? actor == CreatorId : actor == Campaign.OwnerId;

    public void Counter(Guid actor, string scope, decimal fee)
    {
        if (Stage != DealStage.Proposed || !MayDecide(actor))
            throw new WorkflowException("Wait for your partner to respond to the latest offer.");
        OwnerMadeLatestOffer = actor == Campaign.OwnerId;
        Pitch = scope;
        Fee = fee;
        Revision++;
    }

    public void RecordTransfer(Guid actor)
    {
        if (Stage is DealStage.Proposed or DealStage.Declined)
            throw new WorkflowException("Accept the agreement before recording a transfer.");
        Transfer = Transfer switch
        {
            TransferState.Pending when actor == Campaign.OwnerId => TransferState.Reported,
            TransferState.Reported when actor == CreatorId => TransferState.Confirmed,
            _ => throw new WorkflowException("Only the responsible partner can update this transfer.")
        };
        Revision++;
    }

    // The same rules govern form submissions and any future API client.
    public void Transition(Guid actor, DealStage next, string? link)
    {
        bool owner = actor == Campaign.OwnerId;
        bool creator = actor == CreatorId;
        bool allowed = (Stage, next) switch
        {
            (DealStage.Proposed, DealStage.Accepted or DealStage.Declined) => MayDecide(actor),
            // Only the author of the latest offer can take it back, and only while it is still open.
            (DealStage.Proposed, DealStage.Withdrawn) => MadeLatestOffer(actor),
            (DealStage.Accepted, DealStage.Submitted) => creator,
            (DealStage.Submitted, DealStage.Completed or DealStage.Accepted) => owner,
            _ => false
        };
        if (!allowed) throw new WorkflowException("This action is unavailable at the current stage.");
        if (next == DealStage.Submitted)
        {
            if (link?.Length > 1800 || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new WorkflowException("Enter a valid HTTPS link to the deliverable.");
            Delivery = uri.AbsoluteUri;
        }
        Stage = next;
        Revision++;
    }
}
