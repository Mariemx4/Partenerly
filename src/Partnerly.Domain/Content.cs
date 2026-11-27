namespace Partnerly.Domain;

/// <summary>Immutable creator content version for one deliverable (link and/or files + note).</summary>
public sealed class Submission
{
    public Guid Id { get; init; }
    public Guid DeliverableId { get; init; }
    public int VersionNo { get; init; }
    public Guid SubmittedByWorkspaceId { get; init; }
    public Guid? SubmittedByUserId { get; init; }
    public string? Link { get; init; }
    public string Note { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
}

public enum ReviewDecision { Approved, ChangesRequested }

/// <summary>The brand's immutable decision about one exact submission (at most one per submission).</summary>
public sealed class ContentReview
{
    public Guid Id { get; init; }
    public Guid SubmissionId { get; init; }
    public Guid ReviewerWorkspaceId { get; init; }
    public Guid? ReviewerUserId { get; init; }
    public ReviewDecision Decision { get; init; }
    public string? Feedback { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>Where approved content went live. A correction adds a new record; the latest one is shown.</summary>
public sealed class Publication
{
    public Guid Id { get; init; }
    public Guid DeliverableId { get; init; }
    public Guid SubmissionId { get; init; }
    public string Url { get; init; } = "";
    public DateOnly PublishedOn { get; init; }
    public Guid? ByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>Self-reported metrics for one published deliverable. Each update is a new version; blanks mean "not recorded".</summary>
public sealed class PerformanceReport
{
    public Guid Id { get; init; }
    public Guid DeliverableId { get; init; }
    public int VersionNo { get; init; }
    public long? Views { get; init; }
    public long? Reach { get; init; }
    public long? Likes { get; init; }
    public long? Comments { get; init; }
    public long? Saves { get; init; }
    public long? Clicks { get; init; }
    public DateOnly MeasuredOn { get; init; }
    public Guid? ByUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

public sealed record Metrics(long? Views, long? Reach, long? Likes, long? Comments, long? Saves, long? Clicks)
{
    public const long Max = 100_000_000_000;
    public IEnumerable<long?> All => [Views, Reach, Likes, Comments, Saves, Clicks];
}

/// <summary>Content rules: who may submit, review, publish and report, and when. Pure; the caller saves the records.</summary>
public static class ContentRules
{
    public const int NoteMax = 2000, FeedbackMax = 2000, LinkMax = 1800;

    /// <summary>Absolute HTTPS URL without credentials, or null with the reason. The server never fetches it.</summary>
    public static (string? Url, string? Error) Https(string? value, string what)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > LinkMax || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length > 0)
            return (null, $"Enter a valid HTTPS link for the {what} (https://…).");
        return (uri.AbsoluteUri, null);
    }

    /// <summary>The first submission is not a revision; each later one uses one of the included rounds.</summary>
    public static bool RoundsLeft(int submissionsSoFar, int revisionLimit) => submissionsSoFar < 1 + revisionLimit;

    public static Submission Submit(Deliverable d, Collaboration c, Guid actor, Guid? userId, int submissionsSoFar, int revisionLimit,
        string? link, string note, bool hasFiles, DateTime nowUtc)
    {
        if (actor != c.CreatorId) throw new SideException("Only the creator side submits content.");
        EnsureActive(c);
        if (d.Status is not (DeliverableStatus.Pending or DeliverableStatus.ChangesRequested))
            throw new WorkflowException(d.Status == DeliverableStatus.Submitted ? "This deliverable is already waiting for review." : "This deliverable is already approved.");
        if (!RoundsLeft(submissionsSoFar, revisionLimit))
            throw new WorkflowException($"The {revisionLimit} included revision round(s) are used up. Further changes need an amendment to the agreement.");
        if (note.Length > NoteMax) throw new WorkflowException("The note can be up to 2,000 characters.");
        if (link == null && !hasFiles) throw new WorkflowException("Add an HTTPS link or a file to submit.");
        d.Status = DeliverableStatus.Submitted;
        d.Revision++;
        return new Submission
        {
            Id = Guid.NewGuid(), DeliverableId = d.Id, VersionNo = submissionsSoFar + 1, SubmittedByWorkspaceId = actor, SubmittedByUserId = userId,
            Link = link, Note = note, CreatedUtc = nowUtc
        };
    }

    /// <summary>The brand reviews the exact latest submission. A superseded or already reviewed one is refused.</summary>
    public static ContentReview Review(Deliverable d, Collaboration c, Submission submission, int latestVersionNo, bool alreadyReviewed,
        Guid actor, Guid? userId, ReviewDecision decision, string? feedback, DateTime nowUtc)
    {
        if (actor != c.OwnerId) throw new SideException("Only the brand side reviews content.");
        EnsureActive(c);
        if (submission.DeliverableId != d.Id) throw new WorkflowException("This submission belongs to another deliverable.");
        if (submission.VersionNo != latestVersionNo || alreadyReviewed)
            throw new StaleVersionException();
        if (d.Status != DeliverableStatus.Submitted) throw new WorkflowException("This deliverable is not waiting for review.");
        var text = feedback?.Trim();
        if (decision == ReviewDecision.ChangesRequested && string.IsNullOrEmpty(text)) throw new WorkflowException("Explain the changes you need.");
        if (text is { Length: > FeedbackMax }) throw new WorkflowException("Feedback can be up to 2,000 characters.");
        if (!Enum.IsDefined(decision)) throw new WorkflowException("Choose approve or request changes.");
        d.Status = decision == ReviewDecision.Approved ? DeliverableStatus.Approved : DeliverableStatus.ChangesRequested;
        d.Revision++;
        return new ContentReview
        {
            Id = Guid.NewGuid(), SubmissionId = submission.Id, ReviewerWorkspaceId = actor, ReviewerUserId = userId, Decision = decision,
            Feedback = string.IsNullOrEmpty(text) ? null : text, CreatedUtc = nowUtc
        };
    }

    /// <summary>Only an approved (or already published) deliverable gets a publication link, always for the approved submission.</summary>
    public static Publication Publish(Deliverable d, Collaboration c, Guid approvedSubmissionId, Guid actor, Guid? userId, string url, DateOnly publishedOn,
        DateOnly today, DateTime nowUtc)
    {
        if (actor != c.CreatorId) throw new SideException("Only the creator side records the publication.");
        EnsureActive(c);
        if (d.Status is not (DeliverableStatus.Approved or DeliverableStatus.Published))
            throw new WorkflowException("Only approved content can be published.");
        if (publishedOn > today || publishedOn < DateOnly.FromDateTime(c.CreatedUtc)) throw new WorkflowException("Choose the publication date (not in the future).");
        d.Status = DeliverableStatus.Published;
        d.Revision++;
        return new Publication
        {
            Id = Guid.NewGuid(), DeliverableId = d.Id, SubmissionId = approvedSubmissionId, Url = url, PublishedOn = publishedOn, ByUserId = userId, CreatedUtc = nowUtc
        };
    }

    public static PerformanceReport Report(Deliverable d, Collaboration c, Guid actor, Guid? userId, int versionsSoFar, Metrics metrics, DateOnly measuredOn,
        DateOnly publishedOn, DateOnly today, DateTime nowUtc)
    {
        if (actor != c.CreatorId) throw new SideException("Only the creator side records results.");
        if (d.Status != DeliverableStatus.Published) throw new WorkflowException("Record results once the content is published.");
        if (metrics.All.All(m => m == null)) throw new WorkflowException("Enter at least one metric. Leave the others blank rather than guessing.");
        if (metrics.All.Any(m => m is < 0 or > Metrics.Max)) throw new WorkflowException("Metrics must be whole numbers of zero or more.");
        if (measuredOn > today || measuredOn < publishedOn) throw new WorkflowException("The measurement date must be between the publication date and today.");
        return new PerformanceReport
        {
            Id = Guid.NewGuid(), DeliverableId = d.Id, VersionNo = versionsSoFar + 1, Views = metrics.Views, Reach = metrics.Reach, Likes = metrics.Likes,
            Comments = metrics.Comments, Saves = metrics.Saves, Clicks = metrics.Clicks, MeasuredOn = measuredOn, ByUserId = userId, CreatedUtc = nowUtc
        };
    }

    private static void EnsureActive(Collaboration c)
    {
        if (c.Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
    }
}

/// <summary>The actor's workspace is a party, but the wrong side for this action (answered as 403).</summary>
public sealed class SideException(string message) : Exception(message);
