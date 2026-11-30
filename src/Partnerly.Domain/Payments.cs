namespace Partnerly.Domain;

public enum PaymentMethod { BankTransfer, Cash, Other }

/// <summary>
/// The payer's immutable statement that an off-platform transfer was made (method, reference, date, optional proof).
/// The payee answers it with exactly one <see cref="PaymentReportDecision"/>. A rejected report stays visible; the payer
/// reports again with a new record. Partnerly never moves money.
/// </summary>
public sealed class PaymentReport
{
    public const int ReferenceMax = 120, NoteMax = 500;

    public Guid Id { get; init; }
    public Guid ObligationId { get; init; }
    public PaymentMethod Method { get; init; }
    public string Reference { get; init; } = "";
    public DateOnly TransferredOn { get; init; }
    public string? Note { get; init; }
    public Guid? ProofFileId { get; init; }
    public StoredFile? ProofFile { get; init; }
    public Guid ReportedByWorkspaceId { get; init; }
    public Guid? ReportedByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

public enum PaymentDecision { Confirmed, Rejected }

/// <summary>The payee's immutable answer to one report (its id is the primary key, so a report is decided once).</summary>
public sealed class PaymentReportDecision
{
    public Guid ReportId { get; init; }
    public PaymentDecision Decision { get; init; }
    public string? Reason { get; init; }
    public Guid DecidedByWorkspaceId { get; init; }
    public Guid? DecidedByUserId { get; init; }
    public DateTime DecidedUtc { get; init; }
}

/// <summary>An immutable dispute opened by either party. It holds completion until it is resolved.</summary>
public sealed class PaymentDispute
{
    public const int ReasonMax = 1000;

    public Guid Id { get; init; }
    public Guid ObligationId { get; init; }
    public Guid OpenedByWorkspaceId { get; init; }
    public Guid? OpenedByUserId { get; init; }
    public string Reason { get; init; } = "";
    /// <summary>The obligation status when the dispute was opened (pending or reported); withdrawing returns to it.</summary>
    public ObligationStatus OpenedFrom { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>
/// How a dispute ended: the payee confirmed receipt (<see cref="Received"/>, obligation paid), the party that opened it
/// withdrew it (<see cref="Withdrawn"/>, obligation back where it was), or — after escalation — Partnerly moderation
/// decided (<see cref="ModeratedPaid"/>: a transfer report and its proof were accepted with a recorded reason;
/// <see cref="ModeratedPending"/>: back to pending). A moderated resolution never writes a payee decision: it is its own record.
/// </summary>
public enum DisputeOutcome { Received, Withdrawn, ModeratedPaid, ModeratedPending }

public sealed class PaymentDisputeResolution
{
    public Guid DisputeId { get; init; }
    public DisputeOutcome Outcome { get; init; }
    public string? Note { get; init; }
    /// <summary>The party that ended it; null for a moderated resolution (no workspace acts).</summary>
    public Guid? ResolvedByWorkspaceId { get; init; }
    public Guid? ResolvedByUserId { get; init; }
    public DateTime ResolvedUtc { get; init; }
    /// <summary>Moderated resolutions: the moderation case and the transfer report whose proof was accepted.</summary>
    public Guid? CaseId { get; init; }
    public Guid? AcceptedReportId { get; init; }

    public bool Moderated => Outcome is DisputeOutcome.ModeratedPaid or DisputeOutcome.ModeratedPending;
}

/// <summary>
/// Rules for a moderator ending an escalated dispute (payments and agency fees). Staff never act as payer or payee: they
/// cannot confirm a report, edit an amount or mark paid without an accepted report, its proof and a recorded reason.
/// </summary>
public static class ModeratedResolution
{
    public static string CheckReason(string? reason)
    {
        var text = reason?.Trim() ?? "";
        if (text.Length is < 10 or > PaymentDispute.ReasonMax) throw new WorkflowException("Record the reason for this resolution (10 to 1,000 characters).");
        return text;
    }

    /// <summary>"Resolved as paid" needs the exact transfer report being accepted and a proof (the report's file or case evidence).</summary>
    public static void CheckPaid(Guid? acceptedReportId, bool reportBelongs, bool hasProof)
    {
        if (acceptedReportId == null || !reportBelongs) throw new WorkflowException("Choose the transfer report whose proof you accept.");
        if (!hasProof) throw new WorkflowException("A payment can be resolved as paid only with a proof of transfer (the report's file or case evidence).");
    }
}

/// <summary>What a payer enters in the "Report transfer" dialog.</summary>
public sealed record TransferDetails(PaymentMethod Method, string? Reference, DateOnly TransferredOn, string? Note)
{
    public (string Reference, string? Note)? Normalized(DateOnly today, DateOnly earliest, out string? error)
    {
        var reference = Reference?.Trim() ?? "";
        var note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim();
        error = !Enum.IsDefined(Method) ? "Choose how the transfer was made."
            : reference.Length is 0 or > PaymentReport.ReferenceMax ? "Enter the transfer reference (up to 120 characters)."
            : reference.Any(char.IsControl) ? "The reference contains characters that are not allowed."
            : TransferredOn > today ? "The transfer date cannot be in the future."
            : TransferredOn < earliest ? "The transfer date cannot be before the agreement."
            : note is { Length: > PaymentReport.NoteMax } ? "The note can be up to 500 characters."
            : null;
        return error == null ? (reference, note) : null;
    }
}

/// <summary>
/// The payment state machine of communication-finance-governance.md, applied to a <see cref="PaymentObligation"/>:
/// pending → reported (payer) → paid (payee confirms) or back to pending (payee rejects); pending/reported → disputed
/// (either party) → paid (payee confirms receipt) or back (opener withdraws). Pure; the caller saves in one transaction.
/// </summary>
public static class PaymentRules
{
    public static PaymentReport Report(PaymentObligation o, Guid actor, Guid? userId, TransferDetails details, Guid? proofFileId,
        DateOnly today, DateOnly agreementDate, DateTime nowUtc)
    {
        if (actor != o.PayerId) throw new SideException("Only the payer reports this transfer.");
        if (o.Status != ObligationStatus.Pending)
            throw new WorkflowException(o.Status switch
            {
                ObligationStatus.Reported => "A transfer report is already waiting for the payee.",
                ObligationStatus.Paid => "This payment is already confirmed.",
                ObligationStatus.Disputed => "This payment is disputed. Resolve the dispute first.",
                _ => "This payment is not awaiting a transfer."
            });
        var normalized = details.Normalized(today, agreementDate, out var error) ?? throw new WorkflowException(error!);
        o.MoveTo(ObligationStatus.Reported);
        return new PaymentReport
        {
            Id = Guid.NewGuid(), ObligationId = o.Id, Method = details.Method, Reference = normalized.Reference, TransferredOn = details.TransferredOn,
            Note = normalized.Note, ProofFileId = proofFileId, ReportedByWorkspaceId = actor, ReportedByUserId = userId, CreatedUtc = nowUtc
        };
    }

    /// <summary>The payee answers the open report. Rejecting needs a reason and returns the obligation to pending.</summary>
    public static PaymentReportDecision Decide(PaymentObligation o, PaymentReport report, bool alreadyDecided, Guid actor, Guid? userId,
        PaymentDecision decision, string? reason, DateTime nowUtc)
    {
        if (actor != o.PayeeId) throw new SideException("Only the payee confirms or rejects a transfer report.");
        if (report.ObligationId != o.Id) throw new WorkflowException("This report belongs to another payment.");
        if (alreadyDecided || o.Status != ObligationStatus.Reported) throw new StaleVersionException();
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (decision == PaymentDecision.Rejected && text is not { Length: > 0 and <= PaymentDispute.ReasonMax })
            throw new WorkflowException("Explain why the transfer was not received (up to 1,000 characters).");
        if (text is { Length: > PaymentDispute.ReasonMax }) throw new WorkflowException("The note can be up to 1,000 characters.");
        if (!Enum.IsDefined(decision)) throw new WorkflowException("Confirm or reject the report.");
        o.MoveTo(decision == PaymentDecision.Confirmed ? ObligationStatus.Paid : ObligationStatus.Pending);
        return new PaymentReportDecision
        {
            ReportId = report.Id, Decision = decision, Reason = text, DecidedByWorkspaceId = actor, DecidedByUserId = userId, DecidedUtc = nowUtc
        };
    }

    public static PaymentDispute OpenDispute(PaymentObligation o, Guid actor, Guid? userId, string? reason, DateTime nowUtc)
    {
        if (actor != o.PayerId && actor != o.PayeeId) throw new SideException("Only the payer or the payee can dispute a payment.");
        if (o.Status is not (ObligationStatus.Pending or ObligationStatus.Reported))
            throw new WorkflowException(o.Status == ObligationStatus.Disputed ? "This payment is already disputed." : "Only open payments can be disputed.");
        var text = reason?.Trim() ?? "";
        if (text.Length is 0 or > PaymentDispute.ReasonMax) throw new WorkflowException("Describe the problem (up to 1,000 characters).");
        var from = o.Status;
        o.MoveTo(ObligationStatus.Disputed);
        return new PaymentDispute
        {
            Id = Guid.NewGuid(), ObligationId = o.Id, OpenedByWorkspaceId = actor, OpenedByUserId = userId, Reason = text, OpenedFrom = from, CreatedUtc = nowUtc
        };
    }

    /// <summary>
    /// Received: only the payee (the one who can attest receipt); the obligation becomes paid. Withdrawn: only the party
    /// that opened the dispute; the obligation returns to the status it had (an undecided report stays open).
    /// </summary>
    /// <summary>A moderator ends an escalated dispute: paid (accepted report + proof + reason) or back to pending.</summary>
    public static PaymentDisputeResolution Moderate(PaymentObligation o, PaymentDispute dispute, bool alreadyResolved, Guid staffUserId, Guid caseId,
        bool paid, string? reason, PaymentReport? acceptedReport, bool caseHasEvidence, DateTime nowUtc)
    {
        if (dispute.ObligationId != o.Id) throw new WorkflowException("This dispute belongs to another payment.");
        if (alreadyResolved || o.Status != ObligationStatus.Disputed) throw new StaleVersionException();
        var text = ModeratedResolution.CheckReason(reason);
        if (paid)
        {
            ModeratedResolution.CheckPaid(acceptedReport?.Id, acceptedReport?.ObligationId == o.Id, acceptedReport?.ProofFileId != null || caseHasEvidence);
            o.MoveTo(ObligationStatus.Paid);
        }
        else o.MoveTo(ObligationStatus.Pending);
        return new PaymentDisputeResolution
        {
            DisputeId = dispute.Id, Outcome = paid ? DisputeOutcome.ModeratedPaid : DisputeOutcome.ModeratedPending, Note = text,
            ResolvedByWorkspaceId = null, ResolvedByUserId = staffUserId, ResolvedUtc = nowUtc, CaseId = caseId, AcceptedReportId = paid ? acceptedReport!.Id : null
        };
    }

    public static PaymentDisputeResolution Resolve(PaymentObligation o, PaymentDispute dispute, bool alreadyResolved, Guid actor, Guid? userId,
        DisputeOutcome outcome, string? note, DateTime nowUtc)
    {
        if (dispute.ObligationId != o.Id) throw new WorkflowException("This dispute belongs to another payment.");
        if (alreadyResolved || o.Status != ObligationStatus.Disputed) throw new StaleVersionException();
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text is { Length: > PaymentDispute.ReasonMax }) throw new WorkflowException("The note can be up to 1,000 characters.");
        switch (outcome)
        {
            case DisputeOutcome.Received when actor == o.PayeeId:
                o.MoveTo(ObligationStatus.Paid);
                break;
            case DisputeOutcome.Withdrawn when actor == dispute.OpenedByWorkspaceId:
                o.MoveTo(dispute.OpenedFrom);
                break;
            case DisputeOutcome.Received or DisputeOutcome.Withdrawn:
                throw new SideException(outcome == DisputeOutcome.Received
                    ? "Only the payee can confirm that the money was received."
                    : "Only the party that opened the dispute can withdraw it.");
            default:
                throw new WorkflowException("Choose how the dispute ends.");
        }
        return new PaymentDisputeResolution
        {
            DisputeId = dispute.Id, Outcome = outcome, Note = text, ResolvedByWorkspaceId = actor, ResolvedByUserId = userId, ResolvedUtc = nowUtc
        };
    }
}
