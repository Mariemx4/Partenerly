namespace Partnerly.Domain;

/// <summary>What a moderation case is about. Reports come from members (case.report); the others are opened by the platform flows.</summary>
public enum CaseKind
{
    ProfileReport, CampaignReport, MessageReport, CollaborationReport, AgencyReport,
    Verification, PaymentDispute, AgencyFeeDispute, CancellationConflict
}

public enum CaseStatus { Open, InReview, Resolved, Dismissed }

public enum ReportCategory { Spam, Fraud, Harassment, Impersonation, InappropriateContent, PaymentIssue, Other }

/// <summary>
/// A staff decision. Report cases end Resolved (action taken) or Dismissed; verification requests end Verified, Unverified
/// or stay open with MoreInformation; dispute cases end ResolvedAsPaid or BackToPending (D3).
/// </summary>
public enum CaseOutcome { Resolved, Dismissed, Verified, Unverified, MoreInformation, ResolvedAsPaid, BackToPending }

/// <summary>
/// A report, verification request or escalated dispute. Who reported, what about and why are fixed at creation (a database
/// trigger refuses changes to them and any DELETE); only <see cref="Status"/>, <see cref="AssigneeUserId"/> and the
/// <see cref="Revision"/> move. Every step is a new append-only note or decision row.
/// </summary>
public sealed class ModerationCase
{
    public const int DetailMax = 2000, NoteMax = 2000, ReasonMax = 1000, SubjectLabelMax = 160;

    public Guid Id { get; init; }
    public CaseKind Kind { get; init; }
    public ReportCategory? Category { get; init; }
    public string Detail { get; init; } = "";
    /// <summary>The workspace the case is about (reported profile/agency, campaign owner, sender, other party).</summary>
    public Guid? SubjectWorkspaceId { get; init; }
    /// <summary>The reported record: a campaign, message, collaboration, payment dispute or agency-fee dispute id.</summary>
    public string? SubjectType { get; init; }
    public string? SubjectId { get; init; }
    /// <summary>Short display label captured at creation (e.g. the campaign title), so staff see what was reported.</summary>
    public string SubjectLabel { get; init; } = "";
    public Guid ReporterUserId { get; init; }
    public Guid? ReporterWorkspaceId { get; init; }
    public CaseStatus Status { get; private set; } = CaseStatus.Open;
    public Guid? AssigneeUserId { get; private set; }
    public DateTime CreatedUtc { get; init; }
    public DateTime UpdatedUtc { get; private set; }
    public int Revision { get; private set; }

    public bool IsClosed => Status is CaseStatus.Resolved or CaseStatus.Dismissed;
    public bool IsReport => Kind is CaseKind.ProfileReport or CaseKind.CampaignReport or CaseKind.MessageReport or CaseKind.CollaborationReport or CaseKind.AgencyReport or CaseKind.CancellationConflict;
    public bool IsDispute => Kind is CaseKind.PaymentDispute or CaseKind.AgencyFeeDispute;

    public void Assign(Guid? staffUserId, DateTime nowUtc)
    {
        if (IsClosed) throw new WorkflowException("This case is closed.");
        AssigneeUserId = staffUserId;
        if (staffUserId != null && Status == CaseStatus.Open) Status = CaseStatus.InReview;
        Touch(nowUtc);
    }

    public void StartReview(DateTime nowUtc)
    {
        if (IsClosed) throw new WorkflowException("This case is closed.");
        Status = CaseStatus.InReview;
        Touch(nowUtc);
    }

    /// <summary>Closes the case with a final outcome, or keeps it open (more information requested).</summary>
    internal void Apply(CaseOutcome outcome, DateTime nowUtc)
    {
        if (IsClosed) throw new WorkflowException("This case is already decided.");
        Status = outcome switch
        {
            CaseOutcome.Dismissed or CaseOutcome.Unverified => CaseStatus.Dismissed,
            CaseOutcome.MoreInformation => CaseStatus.Open,
            _ => CaseStatus.Resolved
        };
        Touch(nowUtc);
    }

    private void Touch(DateTime nowUtc)
    {
        UpdatedUtc = nowUtc;
        Revision++;
    }
}

/// <summary>A private evidence file attached to a case (reporter upload). Downloads: platform staff only, audited.</summary>
public sealed class ModerationEvidence
{
    public Guid CaseId { get; init; }
    public Guid FileId { get; init; }
    public StoredFile File { get; init; } = null!;
    public Guid AddedByUserId { get; init; }
    public DateTime AddedUtc { get; init; }
}

/// <summary>An internal staff note. Never shown to the reporter or the subject. Append-only.</summary>
public sealed class ModerationNote
{
    public Guid Id { get; init; }
    public Guid CaseId { get; init; }
    public Guid AuthorUserId { get; init; }
    public string Text { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
}

/// <summary>
/// A staff decision with the reason (policy text) that the reporter and, where policy allows, the subject see. Append-only:
/// a later decision (e.g. after "more information") is a new row, never an edit.
/// </summary>
public sealed class ModerationDecision
{
    public Guid Id { get; init; }
    public Guid CaseId { get; init; }
    public Guid StaffUserId { get; init; }
    public CaseOutcome Outcome { get; init; }
    public string Reason { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
}

/// <summary>Pure rules for opening and deciding cases.</summary>
public static class CaseRules
{
    /// <summary>Reports a member may file per 24 hours (besides the web rate limit).</summary>
    public const int ReportsPerDay = 10;

    public static bool OutcomeFits(CaseKind kind, CaseOutcome outcome) => kind switch
    {
        CaseKind.Verification => outcome is CaseOutcome.Verified or CaseOutcome.Unverified or CaseOutcome.MoreInformation,
        CaseKind.PaymentDispute or CaseKind.AgencyFeeDispute => outcome is CaseOutcome.ResolvedAsPaid or CaseOutcome.BackToPending or CaseOutcome.Dismissed,
        _ => outcome is CaseOutcome.Resolved or CaseOutcome.Dismissed
    };

    public static ModerationCase Report(CaseKind kind, ReportCategory category, string? detail, Guid? subjectWorkspace, string? subjectType, string? subjectId,
        string subjectLabel, Guid reporterUser, Guid? reporterWorkspace, DateTime nowUtc)
    {
        if (!Enum.IsDefined(category)) throw new WorkflowException("Choose a reason.");
        return Open(kind, category, detail, subjectWorkspace, subjectType, subjectId, subjectLabel, reporterUser, reporterWorkspace, nowUtc);
    }

    public static ModerationCase Open(CaseKind kind, ReportCategory? category, string? detail, Guid? subjectWorkspace, string? subjectType, string? subjectId,
        string subjectLabel, Guid reporterUser, Guid? reporterWorkspace, DateTime nowUtc)
    {
        var text = detail?.Trim() ?? "";
        if (text.Length is < 10 or > ModerationCase.DetailMax) throw new WorkflowException("Describe what happened (10 to 2,000 characters).");
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) throw new WorkflowException("The description contains characters that are not allowed.");
        var label = subjectLabel.Trim();
        if (label.Length > ModerationCase.SubjectLabelMax) label = label[..(ModerationCase.SubjectLabelMax - 1)] + "…";
        return new ModerationCase
        {
            Id = Guid.NewGuid(), Kind = kind, Category = category, Detail = text, SubjectWorkspaceId = subjectWorkspace, SubjectType = subjectType,
            SubjectId = subjectId, SubjectLabel = label, ReporterUserId = reporterUser, ReporterWorkspaceId = reporterWorkspace, CreatedUtc = nowUtc
        };
    }

    public static ModerationNote Note(ModerationCase c, Guid staff, string? text, DateTime nowUtc)
    {
        var body = text?.Trim() ?? "";
        if (body.Length is 0 or > ModerationCase.NoteMax) throw new WorkflowException("Write the note (up to 2,000 characters).");
        return new ModerationNote { Id = Guid.NewGuid(), CaseId = c.Id, AuthorUserId = staff, Text = body, CreatedUtc = nowUtc };
    }

    public static ModerationDecision Decide(ModerationCase c, Guid staff, CaseOutcome outcome, string? reason, DateTime nowUtc)
    {
        if (!Enum.IsDefined(outcome) || !OutcomeFits(c.Kind, outcome)) throw new WorkflowException("Choose a decision that fits this case.");
        var text = reason?.Trim() ?? "";
        if (text.Length is < 10 or > ModerationCase.ReasonMax) throw new WorkflowException("Give the reason the parties will see (10 to 1,000 characters).");
        c.Apply(outcome, nowUtc);
        return new ModerationDecision { Id = Guid.NewGuid(), CaseId = c.Id, StaffUserId = staff, Outcome = outcome, Reason = text, CreatedUtc = nowUtc };
    }
}
