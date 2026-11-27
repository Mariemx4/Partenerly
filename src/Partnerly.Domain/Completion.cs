namespace Partnerly.Domain;

/// <summary>One party's immutable confirmation that the collaboration is complete.</summary>
public sealed class CompletionDecision
{
    public Guid CollaborationId { get; init; }
    public Guid PartyWorkspaceId { get; init; }
    public Guid? UserId { get; init; }
    public DateTime ConfirmedUtc { get; init; }
}

/// <summary>An immutable request to cancel; the other party's answer is a separate <see cref="CancellationDecision"/>.</summary>
public sealed class CancellationRequest
{
    public Guid Id { get; init; }
    public Guid CollaborationId { get; init; }
    public Guid RequestedByWorkspaceId { get; init; }
    public Guid? RequestedByUserId { get; init; }
    public string Reason { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
}

public enum CancellationAnswer { Accepted, Declined }

public sealed class CancellationDecision
{
    public Guid RequestId { get; init; }
    public CancellationAnswer Answer { get; init; }
    public Guid DecidedByWorkspaceId { get; init; }
    public Guid? DecidedByUserId { get; init; }
    public DateTime DecidedUtc { get; init; }
}

/// <summary>Completion and cancellation rules. Pure; the caller loads the records and saves the result in one transaction.</summary>
public static class CompletionRules
{
    public const int ReasonMax = 1000, ReviewMax = 800;

    /// <summary>Why the collaboration cannot be confirmed complete yet (empty when it can).</summary>
    public static IReadOnlyList<string> Blockers(IEnumerable<Deliverable> deliverables, IEnumerable<PaymentObligation> obligations, bool pendingCancellation)
    {
        var blockers = new List<string>();
        var open = deliverables.Count(d => d.Status is not (DeliverableStatus.Approved or DeliverableStatus.Published or DeliverableStatus.Cancelled));
        if (open > 0) blockers.Add($"{open} deliverable(s) not yet approved");
        var unpaid = obligations.Count(o => o.Status is not (ObligationStatus.Paid or ObligationStatus.Cancelled));
        if (unpaid > 0) blockers.Add($"{unpaid} payment(s) not yet confirmed as received");
        if (pendingCancellation) blockers.Add("a cancellation request is waiting for an answer");
        return blockers;
    }

    /// <summary>Records the actor's confirmation; returns true when both parties have now confirmed (the caller completes).</summary>
    public static CompletionDecision Confirm(Collaboration c, Guid actor, Guid? userId, IReadOnlyList<string> blockers, IEnumerable<Guid> alreadyConfirmed, DateTime nowUtc)
    {
        if (!c.IsParty(actor)) throw new SideException("Only the two parties confirm completion.");
        if (c.Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        if (blockers.Count > 0) throw new WorkflowException("Completion is blocked: " + string.Join("; ", blockers) + ".");
        if (alreadyConfirmed.Contains(actor)) throw new WorkflowException("You already confirmed completion. Waiting for your partner.");
        return new CompletionDecision { CollaborationId = c.Id, PartyWorkspaceId = actor, UserId = userId, ConfirmedUtc = nowUtc };
    }

    public static CancellationRequest RequestCancellation(Collaboration c, Guid actor, Guid? userId, string reason, bool pendingExists, DateTime nowUtc)
    {
        if (!c.IsParty(actor)) throw new SideException("Only the two parties can request cancellation.");
        if (c.Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        if (pendingExists) throw new WorkflowException("A cancellation request is already waiting for an answer.");
        var text = reason?.Trim() ?? "";
        if (text.Length is 0 or > ReasonMax) throw new WorkflowException("Give a reason of up to 1,000 characters.");
        c.Touch();
        return new CancellationRequest { Id = Guid.NewGuid(), CollaborationId = c.Id, RequestedByWorkspaceId = actor, RequestedByUserId = userId, Reason = text, CreatedUtc = nowUtc };
    }

    /// <summary>Only the other party answers. Accepting cancels the collaboration; history and payment records stay as they are.</summary>
    public static CancellationDecision Answer(Collaboration c, CancellationRequest request, bool alreadyDecided, Guid actor, Guid? userId, CancellationAnswer answer, DateTime nowUtc)
    {
        if (!c.IsParty(actor) || request.RequestedByWorkspaceId == actor) throw new SideException("Only the other party answers a cancellation request.");
        if (alreadyDecided) throw new StaleVersionException();
        if (c.Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        if (!Enum.IsDefined(answer)) throw new WorkflowException("Accept or decline the request.");
        if (answer == CancellationAnswer.Accepted) c.Cancel(nowUtc);
        else c.Touch();
        return new CancellationDecision { RequestId = request.Id, Answer = answer, DecidedByWorkspaceId = actor, DecidedByUserId = userId, DecidedUtc = nowUtc };
    }

    public static PartnershipReview Review(Collaboration c, Guid actor, Guid? userId, int stars, string? comment, bool alreadyReviewed, DateTime nowUtc)
    {
        if (!c.IsParty(actor)) throw new SideException("Only the two parties review a collaboration.");
        if (c.Status != CollaborationStatus.Completed) throw new WorkflowException("Reviews open once the collaboration is completed.");
        var text = comment?.Trim() ?? "";
        if (stars is < 1 or > 5 || text.Length is 0 or > ReviewMax) throw new WorkflowException("Give 1–5 stars and a comment of up to 800 characters.");
        if (alreadyReviewed) throw new StaleVersionException();
        return new PartnershipReview
        {
            ProposalId = c.Id, AuthorId = actor, SubjectId = c.OtherParty(actor), Stars = stars, Comment = text, ByUserId = userId, CreatedUtc = nowUtc
        };
    }
}
