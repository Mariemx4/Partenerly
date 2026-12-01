namespace Partnerly.Domain;

/// <summary>
/// A notification to a workspace, either about one partnership (<see cref="ProposalId"/>: proposal / collaboration, same id)
/// or about the workspace itself (V4a: mandates, agency fees, assignments, verification, moderation, suspension; then
/// <see cref="ProposalId"/> is null and <see cref="ResourceId"/> names the record). <see cref="RecipientUserId"/> narrows it
/// to one member (personal kinds such as a report outcome). It is written in the same unit of work as the change it
/// describes, so it exists only if that change committed. Who may read it is decided at display time from its
/// <see cref="Kind"/> and the reader's current permissions; read state is per user (<see cref="NotificationRead"/>).
/// </summary>
public sealed class Notification
{
    public const int TextMax = 300;

    public long Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid? ProposalId { get; set; }
    public Guid? RecipientUserId { get; set; }
    public Guid? ResourceId { get; set; }
    public string Kind { get; set; } = NotificationKinds.Legacy;
    public string Text { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public enum OutboxStatus { Pending, Sent, Failed }

/// <summary>
/// V4b E3: one email job per notification, added in the same SaveChanges as the notification (so it exists only if the
/// change committed). The background sender decides the recipients when it runs — members who may read the notification
/// at that moment and who opted in for its category — and retries with backoff. The email never carries the text.
/// </summary>
public sealed class EmailOutboxItem
{
    public const int MaxAttempts = 5;

    public long Id { get; set; }
    public long NotificationId { get; set; }
    public Notification Notification { get; set; } = null!;
    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptUtc { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? SentUtc { get; set; }
    public int Recipients { get; set; }
    public string? LastError { get; set; }
}

/// <summary>The email preference (Settings → Notifications) that covers a kind, and the words used in the email.</summary>
public static class EmailCategories
{
    public const string Proposals = "proposals", Content = "content", Payments = "payments", Meetings = "meetings", Messages = "messages", Account = "account";

    public static string Of(string kind) => kind.Split('.')[0] switch
    {
        "proposal" => Proposals,
        "message" => Messages,
        "payment" or "agency_fee" => Payments,
        "meeting" => Meetings,
        "content" or "results" or "files" or "completion" or "collaboration" or "cancellation" or "review" => Content,
        _ => Account
    };

    public static string Words(string kind) => Of(kind) switch
    {
        Proposals => "proposal update",
        Messages => "message",
        Payments => "payment update",
        Meetings => "meeting update",
        Content => "collaboration update",
        _ => "account update"
    };
}

/// <summary>One user has read one notification (key: notification, user).</summary>
public sealed class NotificationRead
{
    public long NotificationId { get; init; }
    public Guid UserId { get; init; }
    public DateTime ReadUtc { get; init; }
}

public enum NotificationTarget { Proposal, Thread, Collaboration, Case, Mandates, AgencyFees, Clients, Settings, None }

/// <summary>Kinds, the permission a reader needs to see each one, and where it links to.</summary>
public static class NotificationKinds
{
    public const string ProposalReceived = "proposal.received", ProposalCountered = "proposal.countered", ProposalAccepted = "proposal.accepted",
        ProposalDeclined = "proposal.declined", ProposalWithdrawn = "proposal.withdrawn", ProposalApprovalNeeded = "proposal.approval_needed",
        MessageReceived = "message.received",
        ContentSubmitted = "content.submitted", ContentChangesRequested = "content.changes_requested", ContentApproved = "content.approved",
        ContentPublished = "content.published", ResultsUpdated = "results.updated", FilesShared = "files.shared",
        PaymentReported = "payment.reported", PaymentConfirmed = "payment.confirmed", PaymentRejected = "payment.rejected",
        PaymentDisputed = "payment.disputed", PaymentDisputeResolved = "payment.dispute_resolved",
        MeetingInvited = "meeting.invited", MeetingRescheduled = "meeting.rescheduled", MeetingAnswered = "meeting.answered", MeetingCancelled = "meeting.cancelled",
        CompletionConfirmed = "completion.confirmed", CollaborationCompleted = "collaboration.completed",
        CancellationRequested = "cancellation.requested", CancellationAnswered = "cancellation.answered",
        ReviewReceived = "review.received",
        PaymentEscalated = "payment.escalated",
        // V4a: workspace-level kinds (no partnership).
        CaseOutcome = "case.outcome", CaseDecision = "case.decision", VerificationDecided = "verification.decided",
        WorkspaceSuspended = "workspace.suspended", WorkspaceRestored = "workspace.restored",
        MandateProposed = "mandate.proposed", MandateAuthorized = "mandate.authorized", MandateDeclined = "mandate.declined",
        MandateRevoked = "mandate.revoked", MandateExpired = "mandate.expired",
        AgencyFeeRecorded = "agency_fee.recorded", AgencyFeeReported = "agency_fee.reported", AgencyFeeConfirmed = "agency_fee.confirmed",
        AgencyFeeRejected = "agency_fee.rejected", AgencyFeeDisputed = "agency_fee.disputed", AgencyFeeDisputeResolved = "agency_fee.dispute_resolved",
        AssignmentAdded = "assignment.added", AssignmentRemoved = "assignment.removed",
        FileQuarantined = "file.quarantined",
        /// <summary>Notifications written before kinds existed; their text may mention amounts.</summary>
        Legacy = "legacy";

    public static readonly string[] All =
    [
        ProposalReceived, ProposalCountered, ProposalAccepted, ProposalDeclined, ProposalWithdrawn, ProposalApprovalNeeded, MessageReceived, ContentSubmitted,
        ContentChangesRequested, ContentApproved, ContentPublished, ResultsUpdated, FilesShared, PaymentReported, PaymentConfirmed, PaymentRejected,
        PaymentDisputed, PaymentDisputeResolved, MeetingInvited, MeetingRescheduled, MeetingAnswered, MeetingCancelled, CompletionConfirmed,
        CollaborationCompleted, CancellationRequested, CancellationAnswered, ReviewReceived, PaymentEscalated, CaseOutcome, CaseDecision,
        VerificationDecided, WorkspaceSuspended, WorkspaceRestored, MandateProposed, MandateAuthorized, MandateDeclined, MandateRevoked,
        MandateExpired, AgencyFeeRecorded, AgencyFeeReported, AgencyFeeConfirmed, AgencyFeeRejected, AgencyFeeDisputed,
        AgencyFeeDisputeResolved, AssignmentAdded, AssignmentRemoved, FileQuarantined, Legacy
    ];

    /// <summary>Kinds addressed to one member (<see cref="Notification.RecipientUserId"/>): only that person reads them.</summary>
    public static readonly IReadOnlySet<string> Personal = new HashSet<string>(StringComparer.Ordinal) { CaseOutcome, AssignmentAdded, AssignmentRemoved, FileQuarantined };

    /// <summary>The permission(s) a reader needs (any of them). Payments need finance.read, so amounts never reach other roles.</summary>
    public static string[] RequiredAny(string kind) => kind switch
    {
        _ when kind.StartsWith("proposal.", StringComparison.Ordinal) => [Permissions.ProposalRead],
        MessageReceived => [Permissions.MessageRead],
        _ when kind.StartsWith("payment.", StringComparison.Ordinal) => [Permissions.FinanceRead],
        _ when Personal.Contains(kind) => [],
        CaseDecision or VerificationDecided or WorkspaceSuspended or WorkspaceRestored => [Permissions.WorkspaceManage],
        _ when kind.StartsWith("mandate.", StringComparison.Ordinal) => [Permissions.MandateManage],
        _ when kind.StartsWith("agency_fee.", StringComparison.Ordinal) => [Permissions.FinanceRead, Permissions.AgencyFeeManage],
        _ when kind.StartsWith("meeting.", StringComparison.Ordinal) => [Permissions.CalendarRead],
        ResultsUpdated => [Permissions.ReportRead],
        // Older texts could contain fees: only roles that may see money read them.
        Legacy => [Permissions.ProposalRead, Permissions.FinanceRead],
        _ => [Permissions.CollaborationRead]
    };

    /// <summary>Kinds this permission set may read.</summary>
    public static IReadOnlyList<string> Readable(IReadOnlySet<string> permissions) =>
        All.Where(k => Personal.Contains(k) || RequiredAny(k).Any(permissions.Contains)).ToList();

    public static (NotificationTarget Target, string? Tab) Link(string kind) => kind switch
    {
        _ when kind.StartsWith("proposal.", StringComparison.Ordinal) || kind == Legacy => (NotificationTarget.Proposal, null),
        MessageReceived => (NotificationTarget.Thread, null),
        _ when kind.StartsWith("payment.", StringComparison.Ordinal) => (NotificationTarget.Collaboration, "payments"),
        CaseOutcome => (NotificationTarget.Case, null),
        VerificationDecided => (NotificationTarget.Settings, "workspace"),
        CaseDecision or WorkspaceSuspended or WorkspaceRestored or FileQuarantined => (NotificationTarget.None, null),
        _ when kind.StartsWith("mandate.", StringComparison.Ordinal) => (NotificationTarget.Mandates, null),
        _ when kind.StartsWith("agency_fee.", StringComparison.Ordinal) => (NotificationTarget.AgencyFees, null),
        AssignmentAdded or AssignmentRemoved => (NotificationTarget.Clients, null),
        _ when kind.StartsWith("meeting.", StringComparison.Ordinal) => (NotificationTarget.Collaboration, "meetings"),
        _ when kind.StartsWith("content.", StringComparison.Ordinal) => (NotificationTarget.Collaboration, "deliverables"),
        ResultsUpdated => (NotificationTarget.Collaboration, "results"),
        FilesShared => (NotificationTarget.Collaboration, "files"),
        _ => (NotificationTarget.Collaboration, null)
    };
}
