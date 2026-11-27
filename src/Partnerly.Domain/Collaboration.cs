namespace Partnerly.Domain;

public enum CollaborationStatus { InProgress, Completed, Cancelled }

/// <summary>
/// The shared, private partnership created when a proposal is accepted. Its id is the id of the initial proposal, so the
/// conversation, meetings and links of the negotiation carry over. Only the two parties (and their permitted members) see it.
/// </summary>
public sealed class Collaboration
{
    public Guid Id { get; init; }
    public Proposal Proposal { get; init; } = null!;
    /// <summary>The campaign owner (brand side, payer of the creator fee).</summary>
    public Guid OwnerId { get; init; }
    public Workspace Owner { get; init; } = null!;
    public Guid CreatorId { get; init; }
    public Workspace Creator { get; init; } = null!;
    public CollaborationStatus Status { get; private set; } = CollaborationStatus.InProgress;
    public DateTime CreatedUtc { get; init; }
    public DateTime? CompletedUtc { get; private set; }
    public DateTime? CancelledUtc { get; private set; }
    /// <summary>Concurrency token for completion and cancellation decisions.</summary>
    public int Revision { get; private set; }

    public bool IsParty(Guid workspace) => workspace == OwnerId || workspace == CreatorId;
    public Guid OtherParty(Guid workspace) => workspace == OwnerId ? CreatorId : OwnerId;

    /// <summary>Bumps the concurrency token so two simultaneous decisions on this collaboration cannot both win.</summary>
    public void Touch() => Revision++;

    public void Complete(DateTime nowUtc)
    {
        if (Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        (Status, CompletedUtc) = (CollaborationStatus.Completed, nowUtc);
        Revision++;
    }

    public void Cancel(DateTime nowUtc)
    {
        if (Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        (Status, CancelledUtc) = (CollaborationStatus.Cancelled, nowUtc);
        Revision++;
    }
}

/// <summary>Immutable record of the exact accepted version. Amendments (later) add agreements with higher revision numbers.</summary>
public sealed class Agreement
{
    public Guid Id { get; init; }
    public Guid CollaborationId { get; init; }
    public Guid ProposalId { get; init; }
    public long OfferVersionId { get; init; }
    public OfferVersion Version { get; init; } = null!;
    public int RevisionNo { get; init; } = 1;
    public DateTime AcceptedUtc { get; init; }
    public Guid AcceptedByWorkspaceId { get; init; }
    public Guid? AcceptedByUserId { get; init; }
}

public enum DeliverableStatus { Pending, Submitted, ChangesRequested, Approved, Published, Cancelled }

/// <summary>A working deliverable copied from an accepted specification.</summary>
public sealed class Deliverable
{
    public Guid Id { get; init; }
    public Guid CollaborationId { get; init; }
    public Collaboration Collaboration { get; init; } = null!;
    public Guid AgreementId { get; init; }
    public long? SourceSpecId { get; init; }
    public string Type { get; init; } = "";
    public string Platform { get; init; } = "";
    public int Quantity { get; init; } = 1;
    public DateOnly DueOn { get; init; }
    public string? Description { get; init; }
    public DeliverableStatus Status { get; set; } = DeliverableStatus.Pending;
    public DateTime CreatedUtc { get; init; }
    /// <summary>Concurrency token: creator submissions and brand reviews of the same deliverable never overwrite each other.</summary>
    public int Revision { get; set; }

    public string Title => $"{Quantity} × {Type} · {Platform}";
    public bool IsLate(DateOnly today) => DueOn < today && Status is DeliverableStatus.Pending or DeliverableStatus.ChangesRequested;
}

public enum ObligationKind { Deposit, Balance }
public enum ObligationStatus { Pending, Reported, Paid, Disputed, Cancelled }

/// <summary>
/// What the payer owes the payee under an agreement. Partnerly only tracks it: the payer reports an off-platform transfer
/// and the payee confirms receipt. Amounts are never edited.
/// </summary>
public sealed class PaymentObligation
{
    public Guid Id { get; init; }
    public Guid CollaborationId { get; init; }
    public Collaboration Collaboration { get; init; } = null!;
    public Guid AgreementId { get; init; }
    public ObligationKind Kind { get; init; }
    public Guid PayerId { get; init; }
    public Guid PayeeId { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public DateOnly DueOn { get; init; }
    public ObligationStatus Status { get; private set; } = ObligationStatus.Pending;
    public DateTime CreatedUtc { get; init; }
    public DateTime? ReportedUtc { get; private set; }
    public Guid? ReportedByUserId { get; private set; }
    public DateTime? PaidUtc { get; private set; }
    public Guid? ConfirmedByUserId { get; private set; }
    public int Revision { get; private set; }

    public string Label(decimal depositPct) => Kind == ObligationKind.Deposit ? $"Deposit ({depositPct:0.##} %)" : "Balance";

    /// <summary>The payer records an off-platform transfer.</summary>
    public void Report(Guid actor, Guid userId, DateTime nowUtc)
    {
        if (actor != PayerId) throw new WorkflowException("Only the payer can report this transfer.");
        if (Status != ObligationStatus.Pending) throw new WorkflowException("This payment is not awaiting a transfer.");
        (Status, ReportedUtc, ReportedByUserId) = (ObligationStatus.Reported, nowUtc, userId);
        Revision++;
    }

    /// <summary>The payee confirms receipt. Confirming an already paid obligation changes nothing (returns false).</summary>
    public bool Confirm(Guid actor, Guid userId, DateTime nowUtc)
    {
        if (actor != PayeeId) throw new WorkflowException("Only the payee can confirm receipt.");
        if (Status == ObligationStatus.Paid) return false;
        if (Status != ObligationStatus.Reported) throw new WorkflowException("The payer has not reported this transfer yet.");
        (Status, PaidUtc, ConfirmedByUserId) = (ObligationStatus.Paid, nowUtc, userId);
        Revision++;
        return true;
    }
}

/// <summary>Builds everything an accepted version creates. Pure: the caller saves it in one transaction.</summary>
public static class AgreementFactory
{
    /// <summary>deposit = round(total × pct / 100, 3); balance = total − deposit. Both always sum exactly to the total.</summary>
    public static (decimal Deposit, decimal Balance) Split(decimal total, decimal depositPct)
    {
        var deposit = Math.Round(total * depositPct / 100m, 3, MidpointRounding.AwayFromZero);
        return (deposit, total - deposit);
    }

    public sealed record Created(Collaboration Collaboration, Agreement Agreement, IReadOnlyList<Deliverable> Deliverables,
        IReadOnlyList<PaymentObligation> Obligations);

    public static Created Accept(Proposal proposal, OfferVersion version, Guid acceptedBy, Guid? userId, DateTime nowUtc)
    {
        if (proposal.Stage != DealStage.Accepted || version.ProposalId != proposal.Id || version.VersionNo != proposal.VersionNo)
            throw new WorkflowException("Only the accepted latest version creates an agreement.");
        var collaboration = new Collaboration
        {
            Id = proposal.Id, OwnerId = proposal.OwnerId, CreatorId = proposal.CreatorId, CreatedUtc = nowUtc
        };
        var agreement = new Agreement
        {
            Id = Guid.NewGuid(), CollaborationId = collaboration.Id, ProposalId = proposal.Id, OfferVersionId = version.Id,
            RevisionNo = 1, AcceptedUtc = nowUtc, AcceptedByWorkspaceId = acceptedBy, AcceptedByUserId = userId
        };
        var deliverables = version.Deliverables.OrderBy(d => d.Position).Select(d => new Deliverable
        {
            Id = Guid.NewGuid(), CollaborationId = collaboration.Id, AgreementId = agreement.Id, SourceSpecId = d.Id,
            Type = d.Type, Platform = d.Platform, Quantity = d.Quantity, DueOn = d.DueOn, Description = d.Description, CreatedUtc = nowUtc
        }).ToList();
        var (deposit, balance) = Split(version.Fee, version.DepositPct);
        var obligations = new List<PaymentObligation>();
        // Zero amounts produce no rows (a zero fee produces none at all).
        if (deposit > 0) obligations.Add(Obligation(ObligationKind.Deposit, deposit, version.StartsOn));
        if (balance > 0) obligations.Add(Obligation(ObligationKind.Balance, balance, version.EndsOn));
        return new Created(collaboration, agreement, deliverables, obligations);

        PaymentObligation Obligation(ObligationKind kind, decimal amount, DateOnly due) => new()
        {
            Id = Guid.NewGuid(), CollaborationId = collaboration.Id, AgreementId = agreement.Id, Kind = kind, PayerId = proposal.OwnerId,
            PayeeId = proposal.CreatorId, Amount = amount, Currency = version.Currency, DueOn = due, CreatedUtc = nowUtc
        };
    }
}
