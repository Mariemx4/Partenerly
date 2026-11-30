namespace Partnerly.Domain;

/// <summary>
/// A notification to a workspace about one partnership (proposal / collaboration, same id). It is written in the same
/// unit of work as the change it describes, so it exists only if that change committed. Who may read it is decided at
/// display time from its <see cref="Kind"/> and the reader's current permissions; read state is per user
/// (<see cref="NotificationRead"/>).
/// </summary>
public sealed class Notification
{
    public const int TextMax = 300;

    public long Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ProposalId { get; set; }
    public string Kind { get; set; } = NotificationKinds.Legacy;
    public string Text { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>One user has read one notification (key: notification, user).</summary>
public sealed class NotificationRead
{
    public long NotificationId { get; init; }
    public Guid UserId { get; init; }
    public DateTime ReadUtc { get; init; }
}

public enum NotificationTarget { Proposal, Thread, Collaboration }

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
        /// <summary>Notifications written before kinds existed; their text may mention amounts.</summary>
        Legacy = "legacy";

    public static readonly string[] All =
    [
        ProposalReceived, ProposalCountered, ProposalAccepted, ProposalDeclined, ProposalWithdrawn, ProposalApprovalNeeded, MessageReceived, ContentSubmitted,
        ContentChangesRequested, ContentApproved, ContentPublished, ResultsUpdated, FilesShared, PaymentReported, PaymentConfirmed, PaymentRejected,
        PaymentDisputed, PaymentDisputeResolved, MeetingInvited, MeetingRescheduled, MeetingAnswered, MeetingCancelled, CompletionConfirmed,
        CollaborationCompleted, CancellationRequested, CancellationAnswered, ReviewReceived, Legacy
    ];

    /// <summary>The permission(s) a reader needs (any of them). Payments need finance.read, so amounts never reach other roles.</summary>
    public static string[] RequiredAny(string kind) => kind switch
    {
        _ when kind.StartsWith("proposal.", StringComparison.Ordinal) => [Permissions.ProposalRead],
        MessageReceived => [Permissions.MessageRead],
        _ when kind.StartsWith("payment.", StringComparison.Ordinal) => [Permissions.FinanceRead],
        _ when kind.StartsWith("meeting.", StringComparison.Ordinal) => [Permissions.CalendarRead],
        ResultsUpdated => [Permissions.ReportRead],
        // Older texts could contain fees: only roles that may see money read them.
        Legacy => [Permissions.ProposalRead, Permissions.FinanceRead],
        _ => [Permissions.CollaborationRead]
    };

    /// <summary>Kinds this permission set may read.</summary>
    public static IReadOnlyList<string> Readable(IReadOnlySet<string> permissions) =>
        All.Where(k => RequiredAny(k).Any(permissions.Contains)).ToList();

    public static (NotificationTarget Target, string? Tab) Link(string kind) => kind switch
    {
        _ when kind.StartsWith("proposal.", StringComparison.Ordinal) || kind == Legacy => (NotificationTarget.Proposal, null),
        MessageReceived => (NotificationTarget.Thread, null),
        _ when kind.StartsWith("payment.", StringComparison.Ordinal) => (NotificationTarget.Collaboration, "payments"),
        _ when kind.StartsWith("meeting.", StringComparison.Ordinal) => (NotificationTarget.Collaboration, "meetings"),
        _ when kind.StartsWith("content.", StringComparison.Ordinal) => (NotificationTarget.Collaboration, "deliverables"),
        ResultsUpdated => (NotificationTarget.Collaboration, "results"),
        FilesShared => (NotificationTarget.Collaboration, "files"),
        _ => (NotificationTarget.Collaboration, null)
    };
}
