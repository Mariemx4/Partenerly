using System.Globalization;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Views;

/// <summary>Display formatting shared by the views (money, dates, stage labels). Output is always Razor-encoded.</summary>
public static class Fmt
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>Amounts keep the stored precision: 780.000 TND.</summary>
    public static string Money(decimal amount, string currency) => amount.ToString("N3", CultureInfo.InvariantCulture) + " " + currency;

    public static string Money(IReadOnlyList<MoneyTotal> totals) =>
        totals.Count == 0 ? Money(0, Partnerly.Domain.Money.DefaultCurrency) : string.Join(" · ", totals.Select(t => Money(t.Amount, t.Currency)));

    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", En);
    public static string Date(DateTime utc) => utc.ToString("d MMM yyyy", En);
    public static string DateTime(DateTime utc) => utc.ToString("d MMM · HH:mm", En) + " UTC";
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string Count(int value) => value.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>The prototype's status vocabulary for a negotiation.</summary>
    public static string Stage(DealStage stage) => stage switch
    {
        DealStage.Proposed => "Proposed",
        DealStage.Accepted => "Accepted",
        DealStage.Declined => "Declined",
        DealStage.Withdrawn => "Withdrawn",
        DealStage.ClientApproval => "Client approval",
        _ => stage.ToString()
    };

    public static string Status(CollaborationStatus status) => status switch
    {
        CollaborationStatus.InProgress => "In progress",
        _ => status.ToString()
    };

    public static string Status(DeliverableStatus status) => status switch
    {
        DeliverableStatus.ChangesRequested => "Changes requested",
        _ => status.ToString()
    };

    public static string Status(AgencyFeeStatus status) => status.ToString();

    public static string Status(ObligationStatus status) => status switch
    {
        ObligationStatus.Paid => "Paid",
        _ => status.ToString()
    };

    /// <summary>A meeting time in its own time zone: "Fri 5 Dec · 10:00 (Africa/Tunis)".</summary>
    public static string MeetingTime(DateTime local, string zone) => local.ToString("ddd d MMM yyyy · HH:mm", En) + $" ({zone})";

    public static string Kind(CalendarEventKind kind) => kind switch { CalendarEventKind.Deadline => "Due date", _ => kind.ToString() };

    /// <summary>Calendar chip colour per event kind (CSS classes, never inline styles).</summary>
    public static string EventClass(CalendarEventKind kind) => kind switch
    {
        CalendarEventKind.Deadline => "deadline",
        CalendarEventKind.Publication => "publication",
        _ => "meeting"
    };

    /// <summary>Self-reported follower count: 12.4K, 1.2M.</summary>
    public static string Followers(long n) => n >= 1_000_000 ? (n / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M"
        : n >= 1_000 ? (n / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K" : n.ToString(CultureInfo.InvariantCulture);

    /// <summary>Short category label for a notification kind.</summary>
    public static string Notice(string kind) => kind.Split('.')[0] switch
    {
        "proposal" => "Proposal",
        "message" => "Message",
        "content" or "results" or "files" => "Content",
        "payment" => "Payment",
        "meeting" => "Meeting",
        "completion" or "collaboration" or "cancellation" => "Collaboration",
        "review" => "Review",
        "case" or "verification" or "workspace" => "Moderation",
        "mandate" => "Representation",
        "agency_fee" => "Agency fee",
        "assignment" => "Team",
        _ => "Update"
    };

    public static string Kind(CaseKind kind) => kind switch
    {
        CaseKind.ProfileReport => "Profile report",
        CaseKind.CampaignReport => "Campaign report",
        CaseKind.MessageReport => "Message report",
        CaseKind.CollaborationReport => "Collaboration report",
        CaseKind.AgencyReport => "Agency issue",
        CaseKind.Verification => "Verification request",
        CaseKind.PaymentDispute => "Payment dispute",
        CaseKind.AgencyFeeDispute => "Agency fee dispute",
        CaseKind.CancellationConflict => "Cancellation conflict",
        _ => kind.ToString()
    };

    public static string CaseState(CaseStatus status) => status switch
    {
        CaseStatus.Open => "Pending",
        CaseStatus.InReview => "In review",
        CaseStatus.Resolved => "Resolved",
        CaseStatus.Dismissed => "Dismissed",
        _ => status.ToString()
    };

    public static string Outcome(CaseOutcome outcome) => outcome switch
    {
        CaseOutcome.Resolved => "Resolved · action taken",
        CaseOutcome.Dismissed => "Dismissed",
        CaseOutcome.Verified => "Verified",
        CaseOutcome.Unverified => "Unverified",
        CaseOutcome.MoreInformation => "More information requested",
        CaseOutcome.ResolvedAsPaid => "Resolved as paid",
        CaseOutcome.BackToPending => "Back to pending",
        _ => outcome.ToString()
    };

    public static string Category(ReportCategory? category) => category switch
    {
        ReportCategory.Spam => "Spam",
        ReportCategory.Fraud => "Fraud or scam",
        ReportCategory.Harassment => "Harassment",
        ReportCategory.Impersonation => "Impersonation",
        ReportCategory.InappropriateContent => "Inappropriate content",
        ReportCategory.PaymentIssue => "Payment issue",
        ReportCategory.Other => "Other",
        _ => "—"
    };

    public static string Method(PaymentMethod method) => method == PaymentMethod.BankTransfer ? "Bank transfer" : method.ToString();

    public static string Decision(PaymentDecision? decision) => decision switch
    {
        PaymentDecision.Confirmed => "Confirmed",
        PaymentDecision.Rejected => "Rejected",
        _ => "Reported"
    };

    public static string Outcome(DisputeOutcome? outcome) => outcome switch
    {
        DisputeOutcome.Received => "Resolved · received",
        DisputeOutcome.Withdrawn => "Withdrawn",
        DisputeOutcome.ModeratedPaid => "Resolved by Partnerly · paid",
        DisputeOutcome.ModeratedPending => "Resolved by Partnerly · back to pending",
        _ => "Disputed"
    };

    /// <summary>Progress bar width class (the CSP forbids inline widths).</summary>
    public static string ProgressClass(int percent) => percent >= 100 ? "w-100" : percent >= 75 ? "w-75" : percent >= 50 ? "w-50" : percent >= 25 ? "w-25" : "w-0";

    public static string Kind(FileKind kind) => kind switch { FileKind.Jpeg => "JPG", FileKind.Mov => "MOV", _ => kind.ToString().ToUpperInvariant() };

    public static string Size(long bytes) => bytes >= 1024 * 1024
        ? (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB"
        : Math.Max(1, bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";

    public static string Usage(string rights, int days) => days > 0 ? $"{rights} · {days} days" : $"{rights} · duration not specified";

    public static string Status(CampaignStatus status) => status.ToString();

    /// <summary>Greeting in the workspace's local time (Tunisia, UTC+1, no daylight saving).</summary>
    public static string Greeting(DateTime utcNow)
    {
        var hour = utcNow.AddHours(1).Hour;
        return hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
    }

    public static string Today(DateTime utcNow) => utcNow.AddHours(1).ToString("dddd, d MMMM", En).ToUpperInvariant();

    public static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    /// <summary>Stable cover tone (0–4) for an id, replacing the prototype's inline background colours.</summary>
    public static int Tone(Guid id) => Math.Abs(id.GetHashCode() % 5);
}
