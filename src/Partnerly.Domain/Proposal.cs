namespace Partnerly.Domain;

/// <summary>
/// Negotiation stage of a proposal. Accepting creates a <see cref="Collaboration"/>; delivery, completion and cancellation
/// are tracked there, not here. Expiry is computed from the latest version (<see cref="Proposal.IsExpired"/>).
/// </summary>
/// <remarks>ClientApproval: an agency prepared the latest version for its client under a mandate that requires prior
/// approval; the counterparty does not see it (or cannot act on it) until a direct member of the client releases it.</remarks>
public enum DealStage { Proposed, Accepted, Declined, Withdrawn, ClientApproval }

/// <summary>Thrown when an action targets a version that is no longer the latest (answered as 409 Conflict).</summary>
public sealed class StaleVersionException() : Exception("A newer version of these terms exists. Review it before deciding.");

/// <summary>
/// One negotiation thread between a campaign owner and a creator. Every offer and counteroffer is an immutable
/// <see cref="OfferVersion"/>; the proposal only keeps the latest version number, fee and message for listings.
/// </summary>
public sealed class Proposal
{
    public Guid Id { get; set; }
    public Guid CampaignId { get; set; }
    public Campaign Campaign { get; set; } = null!;
    public Guid CreatorId { get; set; }
    public Workspace Creator { get; set; } = null!;
    /// <summary>Message of the latest version (for listings).</summary>
    public string Pitch { get; set; } = "";
    /// <summary>Total fee of the latest version (for listings).</summary>
    public decimal Fee { get; set; }
    public string Currency { get; set; } = Money.DefaultCurrency;
    public DealStage Stage { get; private set; } = DealStage.Proposed;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>Concurrency token: every counteroffer and decision increments it.</summary>
    public int Revision { get; private set; }
    /// <summary>Number of the latest <see cref="OfferVersion"/>; an accept must name it.</summary>
    public int VersionNo { get; private set; }
    /// <summary>Expiry of the latest version (UTC), if its author set one.</summary>
    public DateTime? ExpiresUtc { get; private set; }
    /// <summary>Fee of the latest version the counterparty can see (differs from <see cref="Fee"/> while a version awaits the client).</summary>
    public decimal ReleasedFee { get; private set; }

    public bool OwnerMadeLatestOffer { get; private set; }

    public Guid OwnerId => Campaign.OwnerId;

    /// <summary>A campaign owner's offer to a creator: the creator decides first.</summary>
    public static (Proposal Proposal, OfferVersion Version) OfferFromOwner(Guid id, Campaign campaign, Guid creatorId, OfferTerms terms, Guid? userId, DateTime nowUtc,
        Guid? preparedByAgency = null, bool needsClientApproval = false)
    {
        if (creatorId == campaign.OwnerId) throw new WorkflowException("A workspace cannot send a proposal to itself.");
        var proposal = New(id, campaign, creatorId, nowUtc);
        return (proposal, proposal.AddVersion(campaign.OwnerId, userId, terms, nowUtc, preparedByAgency, needsClientApproval));
    }

    /// <summary>A creator's application to a campaign: the campaign owner decides first.</summary>
    public static (Proposal Proposal, OfferVersion Version) ApplicationFromCreator(Guid id, Campaign campaign, Guid creatorId, OfferTerms terms, Guid? userId, DateTime nowUtc,
        Guid? preparedByAgency = null, bool needsClientApproval = false)
    {
        if (creatorId == campaign.OwnerId) throw new WorkflowException("This workspace cannot apply to its own brief.");
        var proposal = New(id, campaign, creatorId, nowUtc);
        return (proposal, proposal.AddVersion(creatorId, userId, terms, nowUtc, preparedByAgency, needsClientApproval));
    }

    private static Proposal New(Guid id, Campaign campaign, Guid creatorId, DateTime nowUtc) => new()
    {
        Id = id, CampaignId = campaign.Id, Campaign = campaign, CreatorId = creatorId, Currency = campaign.Currency, CreatedUtc = nowUtc
    };

    public bool IsParty(Guid workspace) => workspace == CreatorId || workspace == Campaign.OwnerId;

    public bool IsExpired(DateTime nowUtc) => Stage == DealStage.Proposed && ExpiresUtc is { } expires && nowUtc >= expires;

    /// <summary>The party who made the latest offer waits; the other party decides.</summary>
    public bool MadeLatestOffer(Guid actor) => OwnerMadeLatestOffer ? actor == Campaign.OwnerId : actor == CreatorId;

    public bool MayDecide(Guid actor) => IsParty(actor) && !MadeLatestOffer(actor);

    public Guid OtherParty(Guid workspace) => workspace == CreatorId ? Campaign.OwnerId : CreatorId;

    /// <summary>A counteroffer: a new immutable version authored by the deciding party. No earlier acceptance carries forward.</summary>
    public OfferVersion Counter(Guid actor, Guid? userId, OfferTerms terms, int expectedVersion, DateTime nowUtc,
        Guid? preparedByAgency = null, bool needsClientApproval = false)
    {
        EnsureOpen(nowUtc);
        if (expectedVersion != VersionNo) throw new StaleVersionException();
        if (!MayDecide(actor)) throw new WorkflowException("Wait for your partner to respond to the latest offer.");
        return AddVersion(actor, userId, terms, nowUtc, preparedByAgency, needsClientApproval);
    }

    /// <summary>
    /// The client (the author party of the latest version, acting directly) releases the version its agency prepared: it
    /// is sent to the counterparty. The approval itself is recorded by the caller as an immutable <see cref="OfferApproval"/>.
    /// </summary>
    public void ReleaseByClient(Guid actor, int expectedVersion)
    {
        if (Stage != DealStage.ClientApproval) throw new WorkflowException("Nothing is waiting for your approval.");
        if (!MadeLatestOffer(actor)) throw new SideException("Only the workspace the agency prepared the offer for approves it.");
        if (expectedVersion != VersionNo) throw new StaleVersionException();
        (Stage, ReleasedFee) = (DealStage.Proposed, Fee);
        Revision++;
    }

    /// <summary>The client refuses the prepared version: the negotiation ends (declined), nothing more is sent.</summary>
    public void RefuseByClient(Guid actor, int expectedVersion)
    {
        if (Stage != DealStage.ClientApproval) throw new WorkflowException("Nothing is waiting for your approval.");
        if (!MadeLatestOffer(actor)) throw new SideException("Only the workspace the agency prepared the offer for decides on it.");
        if (expectedVersion != VersionNo) throw new StaleVersionException();
        Stage = DealStage.Declined;
        Revision++;
    }

    /// <summary>Whether <paramref name="workspace"/> is the counterparty that must not see a version waiting for the client.</summary>
    public bool HiddenFrom(Guid workspace) => Stage == DealStage.ClientApproval && IsParty(workspace) && !MadeLatestOffer(workspace);

    /// <summary>The receiving party accepts the exact latest version. Its author never can.</summary>
    public void Accept(Guid actor, int expectedVersion, DateTime nowUtc)
    {
        EnsureOpen(nowUtc);
        if (expectedVersion != VersionNo) throw new StaleVersionException();
        if (!MayDecide(actor)) throw new WorkflowException("The author of an offer cannot accept it. Wait for your partner's decision.");
        Stage = DealStage.Accepted;
        Revision++;
    }

    public void Decline(Guid actor, DateTime nowUtc)
    {
        EnsureOpen(nowUtc);
        if (!MayDecide(actor)) throw new WorkflowException("This action is unavailable at the current stage.");
        Stage = DealStage.Declined;
        Revision++;
    }

    /// <summary>Only the author of the latest offer can take it back, and only while it is still open.</summary>
    public void Withdraw(Guid actor, DateTime nowUtc)
    {
        EnsureOpen(nowUtc);
        if (!MadeLatestOffer(actor)) throw new WorkflowException("This action is unavailable at the current stage.");
        Stage = DealStage.Withdrawn;
        Revision++;
    }

    private void EnsureOpen(DateTime nowUtc)
    {
        if (Stage != DealStage.Proposed) throw new WorkflowException("This action is unavailable at the current stage.");
        if (IsExpired(nowUtc)) throw new WorkflowException("This offer has expired and can no longer be accepted or countered.");
    }

    private OfferVersion AddVersion(Guid author, Guid? userId, OfferTerms terms, DateTime nowUtc, Guid? preparedByAgency, bool needsClientApproval)
    {
        if (needsClientApproval && preparedByAgency == null) throw new WorkflowException("Only an agency's offer waits for client approval.");
        VersionNo++;
        OwnerMadeLatestOffer = author == Campaign.OwnerId;
        Fee = terms.Fee;
        Pitch = terms.Message ?? "";
        ExpiresUtc = terms.ExpiresUtc;
        Stage = needsClientApproval ? DealStage.ClientApproval : DealStage.Proposed;
        if (!needsClientApproval) ReleasedFee = terms.Fee;
        Revision++;
        var version = OfferVersion.From(Id, VersionNo, author, userId, terms, Currency, nowUtc);
        return version.PreparedBy(preparedByAgency, needsClientApproval);
    }
}
