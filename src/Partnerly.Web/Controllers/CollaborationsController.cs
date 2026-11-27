using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>The shared collaboration workspace created by an accepted agreement.</summary>
public sealed class CollaborationsController(CollaborationService collaborations, ContentService content, FileService fileService, CompletionService completion) : PartnerlyController
{
    public static readonly string[] Tabs = ["overview", "agreement", "deliverables", "files", "meetings", "results", "activity", "payments"];

    [RequirePermission(Permissions.CollaborationRead)]
    public async Task<IActionResult> Index(CollaborationFilter? filter)
    {
        var f = filter is { } value && Enum.IsDefined(value) ? value : CollaborationFilter.All;
        ViewData["Filter"] = f;
        return Show(await collaborations.ListAsync(Actor, f), View);
    }

    [RequirePermission(Permissions.CollaborationRead)]
    public async Task<IActionResult> Details(Guid id, string? tab) =>
        Show(await collaborations.GetAsync(Actor, id), c =>
        {
            ViewData["Tab"] = tab != null && Tabs.Contains(tab) ? tab : "overview";
            return View(c);
        });

    /// <summary>Creator side (content.submit): an HTTPS link and/or files. The service checks the side, the revision limit and every file.</summary>
    [HttpPost, RequirePermission(Permissions.ContentSubmit), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Submit(Guid id, Guid deliverableId, int revision, string? link, string? note, List<IFormFile>? files) =>
        After(await content.SubmitAsync(Actor, id, deliverableId, revision, new SubmitContentRequest(link, note), UploadLimits.Inputs(files)), () => Tab(id, "deliverables"));

    /// <summary>Shares files on the Files tab (file.share). Allow-list, signatures and sizes are checked in the service.</summary>
    [HttpPost, RequirePermission(Permissions.FileShare), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Share(Guid id, List<IFormFile>? files) =>
        After(await fileService.ShareAsync(Actor, id, UploadLimits.Inputs(files)), () => Tab(id, "files"));

    /// <summary>
    /// Authorized download: re-checks that the workspace is a party and the file belongs to this collaboration (else 404).
    /// Images may open inline; everything else is an attachment. The type is the verified one, never the client's, and
    /// the response forbids sniffing, scripts and framing.
    /// </summary>
    [HttpGet, RequirePermission(Permissions.CollaborationRead)]
    public async Task<IActionResult> Download(Guid id, Guid fileId)
    {
        var result = await fileService.DownloadAsync(Actor, id, fileId);
        if (!result.Succeeded) return Show(result, _ => NotFound());
        var file = result.Value!;
        var disposition = new ContentDispositionHeaderValue(file.Inline ? "inline" : "attachment");
        disposition.SetHttpFileName(file.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "private, no-store";
        return File(file.Content, file.ContentType, enableRangeProcessing: true);
    }

    /// <summary>Brand side (content.approve, held by content managers). Only the latest, unreviewed submission can be decided.</summary>
    [HttpPost, RequirePermission(Permissions.ContentApprove)]
    public async Task<IActionResult> Review(Guid id, Guid deliverableId, int revision, Guid submissionId, ReviewDecision decision, string? feedback) =>
        After(await content.ReviewAsync(Actor, id, deliverableId, revision, new ReviewContentRequest(submissionId, decision, feedback)), () => Tab(id, "deliverables"));

    [HttpPost, RequirePermission(Permissions.ContentSubmit)]
    public async Task<IActionResult> Publish(Guid id, Guid deliverableId, int revision, string? url, DateOnly publishedOn) =>
        After(await content.PublishAsync(Actor, id, deliverableId, revision, new PublishRequest(url, publishedOn)), () => Tab(id, "deliverables"));

    [HttpPost, RequirePermission(Permissions.ReportSubmit)]
    public async Task<IActionResult> Results(Guid id, Guid deliverableId, ResultsForm form) =>
        After(ModelState.IsValid
                ? await content.ReportResultsAsync(Actor, id, deliverableId, new ResultsRequest(form.Views, form.Reach, form.Likes, form.Comments, form.Saves, form.Clicks, form.MeasuredOn))
                : await content.ReportResultsAsync(Actor, id, deliverableId, new ResultsRequest(null, null, null, null, null, null, default)),
            () => Tab(id, "results"));

    /// <summary>Each party confirms (collaboration.complete); blocked while deliverables or payments are open.</summary>
    [HttpPost, RequirePermission(Permissions.CollaborationComplete)]
    public async Task<IActionResult> Complete(Guid id, int revision) =>
        After(await completion.ConfirmAsync(Actor, id, revision), () => Tab(id, "overview"));

    [HttpPost, RequirePermission(Permissions.CollaborationCancel)]
    public async Task<IActionResult> RequestCancellation(Guid id, int revision, string? reason) =>
        After(await completion.RequestCancellationAsync(Actor, id, revision, reason), () => Tab(id, "overview"));

    /// <summary>Only the party that did not ask answers; the service checks the side.</summary>
    [HttpPost, RequirePermission(Permissions.CollaborationCancel)]
    public async Task<IActionResult> AnswerCancellation(Guid id, Guid requestId, int revision, CancellationAnswer answer) =>
        After(await completion.AnswerCancellationAsync(Actor, id, requestId, revision, answer), () => Tab(id, "overview"));

    /// <summary>One review per side after completion (review.write); the reviewee is always the partner.</summary>
    [HttpPost, RequirePermission(Permissions.ReviewWrite)]
    public async Task<IActionResult> WriteReview(Guid id, int stars, string? comment) =>
        After(await completion.ReviewAsync(Actor, id, stars, comment), () => Tab(id, "overview"));

    private RedirectToActionResult Tab(Guid id, string tab) => RedirectToAction(nameof(Details), new { id, tab = tab == "overview" ? null : tab });
}
