using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record SubmitContentRequest(string? Link, string? Note);
public sealed record ReviewContentRequest(Guid SubmissionId, ReviewDecision Decision, string? Feedback);
public sealed record PublishRequest(string? Url, DateOnly PublishedOn);
public sealed record ResultsRequest(long? Views, long? Reach, long? Likes, long? Comments, long? Saves, long? Clicks, DateOnly MeasuredOn);

/// <summary>
/// Deliverable work inside a collaboration: the creator submits (content.submit), the brand reviews (content.approve),
/// the creator records the publication (content.submit) and self-reported results (report.submit). Every method
/// re-resolves the deliverable through a collaboration the actor's workspace is a party to (otherwise 404), then
/// requires the action's permission and the right side (otherwise 403).
/// </summary>
public sealed class ContentService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileService files;

    internal ContentService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, FileService files)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.files = files;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    private Task<Deliverable?> LoadAsync(ActorContext actor, Guid collaborationId, Guid deliverableId)
    {
        var ws = actor.Workspace;
        return data.Deliverables.Include(d => d.Collaboration).ThenInclude(c => c.Proposal).ThenInclude(p => p.Campaign)
            .SingleOrDefaultAsync(d => d.Id == deliverableId && d.CollaborationId == collaborationId
                && (d.Collaboration.OwnerId == ws || d.Collaboration.CreatorId == ws));
    }

    /// <summary>A submission carries an HTTPS link and/or files (checked like every upload) plus a note.</summary>
    public async Task<Result> SubmitAsync(ActorContext actor, Guid collaborationId, Guid deliverableId, int revision, SubmitContentRequest request,
        IReadOnlyList<UploadInput>? uploads = null)
    {
        uploads ??= [];
        if (!actor.HasWorkspace) return Result.Forbidden();
        var d = await LoadAsync(actor, collaborationId, deliverableId);
        if (d == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, d.Collaboration.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.ContentSubmit)) return Result.Forbidden();
        if (d.Collaboration.CreatorId != actor.Workspace) return Result.Forbidden("Only the creator side submits content.");
        string? link = null;
        if (!string.IsNullOrWhiteSpace(request.Link))
        {
            var (url, error) = ContentRules.Https(request.Link, "content");
            if (url == null) return Result.Invalid(error!);
            link = url;
        }
        if (d.Revision != revision) return Result.Conflict("This deliverable changed. Review its current status before submitting.");
        var count = await data.Submissions.CountAsync(s => s.DeliverableId == d.Id);
        var limit = await data.Agreements.Where(a => a.Id == d.AgreementId).Select(a => a.Version.RevisionLimit).SingleAsync();
        Submission submission;
        try { submission = ContentRules.Submit(d, d.Collaboration, actor.Workspace, actor.UserId, count, limit, link, request.Note?.Trim() ?? "", uploads.Count > 0, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        // Files are written only once the submission itself is allowed.
        var (stored, fileError) = await files.StoreAllAsync(actor, uploads);
        if (fileError != null) return Result.Invalid(fileError);
        data.Submissions.Add(submission);
        foreach (var file in stored)
        {
            data.Files.Add(file);
            data.SubmissionFiles.Add(new SubmissionFile { SubmissionId = submission.Id, FileId = file.Id });
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id,
                $"collaboration={d.CollaborationId};submission={submission.Id};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        PartnershipQueries.Notify(data, d.Collaboration.OwnerId, d.CollaborationId, NotificationKinds.ContentSubmitted,
            $"{d.Collaboration.Proposal.Campaign.Title}: {d.Title} v{submission.VersionNo} was submitted for review.");
        audit.Record(actor, AuditActions.ContentSubmitted, nameof(Submission), submission.Id, $"deliverable={d.Id};version={submission.VersionNo};files={stored.Count}");
        if (!await files.SaveOrDiscardAsync(stored)) return Result.Conflict("Someone updated this deliverable. Review its current status.");
        return Result.Ok($"Version {submission.VersionNo} submitted for review.");
    }

    public async Task<Result> ReviewAsync(ActorContext actor, Guid collaborationId, Guid deliverableId, int revision, ReviewContentRequest request)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var d = await LoadAsync(actor, collaborationId, deliverableId);
        if (d == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, d.Collaboration.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.ContentApprove)) return Result.Forbidden();
        if (d.Collaboration.OwnerId != actor.Workspace) return Result.Forbidden("Only the brand side reviews content.");
        var submission = await data.Submissions.SingleOrDefaultAsync(s => s.Id == request.SubmissionId && s.DeliverableId == d.Id);
        if (submission == null) return Result.NotFound();
        if (d.Revision != revision) return Result.Conflict("This deliverable changed. Review the latest submission.");
        var latest = await data.Submissions.Where(s => s.DeliverableId == d.Id).MaxAsync(s => s.VersionNo);
        var reviewed = await data.ContentReviews.AnyAsync(r => r.SubmissionId == submission.Id);
        ContentReview review;
        try { review = ContentRules.Review(d, d.Collaboration, submission, latest, reviewed, actor.Workspace, actor.UserId, request.Decision, request.Feedback, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("A newer submission exists or this one was already reviewed. Review the latest version."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.ContentReviews.Add(review);
        var approved = review.Decision == ReviewDecision.Approved;
        PartnershipQueries.Notify(data, d.Collaboration.CreatorId, d.CollaborationId, approved ? NotificationKinds.ContentApproved : NotificationKinds.ContentChangesRequested,
            $"{d.Collaboration.Proposal.Campaign.Title}: {d.Title} v{submission.VersionNo} {(approved ? "was approved" : "needs changes")}.");
        audit.Record(actor, AuditActions.ContentReviewed, nameof(ContentReview), review.Id,
            $"deliverable={d.Id};version={submission.VersionNo};decision={(approved ? "approved" : "changes_requested")}");
        // ContentReviews.SubmissionId is unique: of two simultaneous reviews one wins.
        return await Save("This submission was already reviewed.", approved ? "Content approved." : "Changes requested. The creator has been notified.");
    }

    public async Task<Result> PublishAsync(ActorContext actor, Guid collaborationId, Guid deliverableId, int revision, PublishRequest request)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var d = await LoadAsync(actor, collaborationId, deliverableId);
        if (d == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, d.Collaboration.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.ContentSubmit)) return Result.Forbidden();
        if (d.Collaboration.CreatorId != actor.Workspace) return Result.Forbidden("Only the creator side records the publication.");
        var (url, error) = ContentRules.Https(request.Url, "publication");
        if (url == null) return Result.Invalid(error!);
        if (d.Revision != revision) return Result.Conflict("This deliverable changed. Review its current status.");
        var approvedSubmission = await data.Submissions
            .Where(s => s.DeliverableId == d.Id && data.ContentReviews.Any(r => r.SubmissionId == s.Id && r.Decision == ReviewDecision.Approved))
            .Select(s => (Guid?)s.Id).SingleOrDefaultAsync();
        if (approvedSubmission == null) return Result.Invalid("Only approved content can be published.");
        Publication publication;
        try { publication = ContentRules.Publish(d, d.Collaboration, approvedSubmission.Value, actor.Workspace, actor.UserId, url, request.PublishedOn, Today, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.Publications.Add(publication);
        PartnershipQueries.Notify(data, d.Collaboration.OwnerId, d.CollaborationId, NotificationKinds.ContentPublished, $"{d.Collaboration.Proposal.Campaign.Title}: {d.Title} is live.");
        audit.Record(actor, AuditActions.ContentPublished, nameof(Publication), publication.Id, $"deliverable={d.Id}");
        return await Save("This deliverable changed. Review its current status.", "Publication link saved.");
    }

    public async Task<Result> ReportResultsAsync(ActorContext actor, Guid collaborationId, Guid deliverableId, ResultsRequest request)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var d = await LoadAsync(actor, collaborationId, deliverableId);
        if (d == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, d.Collaboration.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.ReportSubmit)) return Result.Forbidden();
        if (d.Collaboration.CreatorId != actor.Workspace) return Result.Forbidden("Only the creator side records results.");
        var published = await data.Publications.Where(p => p.DeliverableId == d.Id).OrderByDescending(p => p.CreatedUtc)
            .Select(p => (DateOnly?)p.PublishedOn).FirstOrDefaultAsync();
        if (published == null) return Result.Invalid("Record results once the content is published.");
        var count = await data.PerformanceReports.CountAsync(r => r.DeliverableId == d.Id);
        PerformanceReport report;
        try
        {
            report = ContentRules.Report(d, d.Collaboration, actor.Workspace, actor.UserId, count,
                new Metrics(request.Views, request.Reach, request.Likes, request.Comments, request.Saves, request.Clicks),
                request.MeasuredOn, published.Value, Today, Now);
        }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.PerformanceReports.Add(report);
        PartnershipQueries.Notify(data, d.Collaboration.OwnerId, d.CollaborationId, NotificationKinds.ResultsUpdated, $"{d.Collaboration.Proposal.Campaign.Title}: results for {d.Title} were updated.");
        audit.Record(actor, AuditActions.ResultsReported, nameof(PerformanceReport), report.Id, $"deliverable={d.Id};version={report.VersionNo}");
        // (DeliverableId, VersionNo) is unique: a simultaneous second report is a conflict, never an overwrite.
        return await Save("Results were updated at the same time. Review the latest figures.", "Results saved.");
    }

    private async Task<Result> Save(string conflict, string success)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict(conflict); }
        return Result.Ok(success);
    }
}
