using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>The shared collaboration workspace created by an accepted agreement.</summary>
public sealed class CollaborationsController(CollaborationService collaborations, ContentService content) : PartnerlyController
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

    /// <summary>Creator side (content.submit). The service also checks the side and the agreement's revision limit.</summary>
    [HttpPost, RequirePermission(Permissions.ContentSubmit)]
    public async Task<IActionResult> Submit(Guid id, Guid deliverableId, int revision, string? link, string? note) =>
        After(await content.SubmitAsync(Actor, id, deliverableId, revision, new SubmitContentRequest(link, note)), () => Tab(id, "deliverables"));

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

    private RedirectToActionResult Tab(Guid id, string tab) => RedirectToAction(nameof(Details), new { id, tab });
}
