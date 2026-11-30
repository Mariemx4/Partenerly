namespace Partnerly.Domain;

public enum AgencyFeeKind { ServiceFee, Commission, Other }

public enum AgencyFeeStatus { Pending, Reported, Paid, Cancelled }

/// <summary>
/// What a client owes its agency under one mandate (payer = client, payee = agency). It is separate from creator fees and
/// from the client's budget: Partnerly never subtracts a commission from a creator payment, and never moves money. The
/// amount, currency and parties are fixed at creation (a database trigger refuses any change); only the status moves,
/// behind <see cref="Revision"/>. A pending record the agency entered by mistake is cancelled, never edited.
/// </summary>
public sealed class AgencyFee
{
    public const int TitleMax = 120;

    public Guid Id { get; init; }
    public Guid AgencyId { get; init; }
    public Guid ClientId { get; init; }
    public Guid MandateId { get; init; }
    /// <summary>The mandate version in force when the fee was recorded (its commission and service fee are the reference).</summary>
    public Guid MandateVersionId { get; init; }
    public AgencyFeeKind Kind { get; init; }
    public string Title { get; init; } = "";
    public decimal Amount { get; init; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public DateOnly DueOn { get; init; }
    public AgencyFeeStatus Status { get; private set; } = AgencyFeeStatus.Pending;
    public Guid? CreatedByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime? CancelledUtc { get; private set; }
    public int Revision { get; private set; }

    internal void MoveTo(AgencyFeeStatus next, DateTime nowUtc)
    {
        Status = next;
        if (next == AgencyFeeStatus.Cancelled) CancelledUtc = nowUtc;
        Revision++;
    }
}

/// <summary>The client's immutable statement that it transferred an agency fee outside Partnerly.</summary>
public sealed class AgencyFeeReport
{
    public Guid Id { get; init; }
    public Guid FeeId { get; init; }
    public PaymentMethod Method { get; init; }
    public string Reference { get; init; } = "";
    public DateOnly TransferredOn { get; init; }
    public string? Note { get; init; }
    public Guid ReportedByWorkspaceId { get; init; }
    public Guid? ReportedByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>The agency's immutable answer to one report (key = report id: a report is answered once).</summary>
public sealed class AgencyFeeDecision
{
    public Guid ReportId { get; init; }
    public PaymentDecision Decision { get; init; }
    public string? Reason { get; init; }
    public Guid DecidedByWorkspaceId { get; init; }
    public Guid? DecidedByUserId { get; init; }
    public DateTime DecidedUtc { get; init; }
}

/// <summary>What the agency enters in "Record agency fee".</summary>
public sealed record AgencyFeeInput(AgencyFeeKind Kind, string? Title, decimal Amount, DateOnly DueOn);

/// <summary>
/// The agency fee flow, the same as V2b payments: pending → reported (only the client, the payer) → paid (only the agency,
/// the payee, confirms) or back to pending (the agency rejects with a reason). Pure; the caller saves in one transaction.
/// </summary>
public static class AgencyFeeRules
{
    public static AgencyFee Create(Mandate mandate, MandateVersion? active, Guid actor, Guid? userId, AgencyFeeInput input, DateOnly today, DateTime nowUtc)
    {
        if (actor != mandate.AgencyId) throw new SideException("Only the agency records its own fees.");
        if (!mandate.IsUsable(active, nowUtc)) throw new WorkflowException("Fees are recorded under an active mandate only.");
        if (!Enum.IsDefined(input.Kind)) throw new WorkflowException("Choose the kind of fee.");
        var title = input.Title?.Trim() ?? "";
        if (title.Length is 0 or > AgencyFee.TitleMax || title.Any(char.IsControl))
            throw new WorkflowException("Describe the fee (up to 120 characters).");
        if (!Money.IsValidAmount(input.Amount)) throw new WorkflowException("The amount must be between 0.001 and 999,999,999 TND with at most 3 decimals.");
        if (input.DueOn < today.AddYears(-1) || input.DueOn > today.AddYears(2)) throw new WorkflowException("Choose a due date within the next two years.");
        return new AgencyFee
        {
            Id = Guid.NewGuid(), AgencyId = mandate.AgencyId, ClientId = mandate.ClientId, MandateId = mandate.Id, MandateVersionId = active!.Id,
            Kind = input.Kind, Title = title, Amount = input.Amount, Currency = active.Currency, DueOn = input.DueOn, CreatedByUserId = userId, CreatedUtc = nowUtc
        };
    }

    public static AgencyFeeReport Report(AgencyFee fee, Guid actor, Guid? userId, TransferDetails details, DateOnly today, DateTime nowUtc)
    {
        if (actor != fee.ClientId) throw new SideException("Only the client reports the transfer of an agency fee.");
        if (fee.Status != AgencyFeeStatus.Pending)
            throw new WorkflowException(fee.Status switch
            {
                AgencyFeeStatus.Reported => "A transfer report is already waiting for the agency.",
                AgencyFeeStatus.Paid => "This fee is already confirmed.",
                _ => "This fee was cancelled."
            });
        var normalized = details.Normalized(today, DateOnly.FromDateTime(fee.CreatedUtc).AddYears(-1), out var error) ?? throw new WorkflowException(error!);
        fee.MoveTo(AgencyFeeStatus.Reported, nowUtc);
        return new AgencyFeeReport
        {
            Id = Guid.NewGuid(), FeeId = fee.Id, Method = details.Method, Reference = normalized.Reference, TransferredOn = details.TransferredOn,
            Note = normalized.Note, ReportedByWorkspaceId = actor, ReportedByUserId = userId, CreatedUtc = nowUtc
        };
    }

    public static AgencyFeeDecision Decide(AgencyFee fee, AgencyFeeReport report, bool alreadyDecided, Guid actor, Guid? userId,
        PaymentDecision decision, string? reason, DateTime nowUtc)
    {
        if (actor != fee.AgencyId) throw new SideException("Only the agency confirms or rejects a fee transfer.");
        if (report.FeeId != fee.Id) throw new WorkflowException("This report belongs to another fee.");
        if (alreadyDecided || fee.Status != AgencyFeeStatus.Reported) throw new StaleVersionException();
        if (!Enum.IsDefined(decision)) throw new WorkflowException("Confirm or reject the report.");
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (decision == PaymentDecision.Rejected && text is not { Length: > 0 and <= PaymentDispute.ReasonMax })
            throw new WorkflowException("Explain why the transfer was not received (up to 1,000 characters).");
        if (text is { Length: > PaymentDispute.ReasonMax }) throw new WorkflowException("The note can be up to 1,000 characters.");
        fee.MoveTo(decision == PaymentDecision.Confirmed ? AgencyFeeStatus.Paid : AgencyFeeStatus.Pending, nowUtc);
        return new AgencyFeeDecision
        {
            ReportId = report.Id, Decision = decision, Reason = text, DecidedByWorkspaceId = actor, DecidedByUserId = userId, DecidedUtc = nowUtc
        };
    }

    /// <summary>The agency withdraws a pending record it entered by mistake. Reported and paid fees are never cancelled.</summary>
    public static void Cancel(AgencyFee fee, Guid actor, DateTime nowUtc)
    {
        if (actor != fee.AgencyId) throw new SideException("Only the agency cancels its own fee record.");
        if (fee.Status != AgencyFeeStatus.Pending) throw new WorkflowException("Only a fee without a transfer report can be cancelled.");
        fee.MoveTo(AgencyFeeStatus.Cancelled, nowUtc);
    }
}
