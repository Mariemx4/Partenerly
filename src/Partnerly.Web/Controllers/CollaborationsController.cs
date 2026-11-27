using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Accepted partnerships: stage, agreed fee and deliverables. Changes post to the existing Partnerships/Records actions.</summary>
public sealed class CollaborationsController(PartnershipService deals) : PartnerlyController
{
    [RequirePermission(Permissions.CollaborationRead)]
    public async Task<IActionResult> Index(CollaborationFilter? filter)
    {
        var f = filter is { } value && Enum.IsDefined(value) ? value : CollaborationFilter.All;
        ViewData["Filter"] = f;
        return Show(await deals.CollaborationsAsync(Actor, f), View);
    }

    [RequirePermission(Permissions.CollaborationRead)]
    public async Task<IActionResult> Details(Guid id, string? tab) =>
        Show(await deals.CollaborationAsync(Actor, id), c =>
        {
            ViewData["Tab"] = tab is "agreement" or "payments" ? tab : "overview";
            return View(c);
        });

    /// <summary>Creator side: content.submit (not proposal.read).</summary>
    [HttpPost, RequirePermission(Permissions.ContentSubmit)]
    public async Task<IActionResult> Submit(Guid id, int revision, string? url) =>
        After(await deals.ChangeStageAsync(Actor, id, DealStage.Submitted, url, revision), () => RedirectToAction(nameof(Details), new { id }));

    /// <summary>Brand side: content.approve (content managers hold it without proposal.read).</summary>
    [HttpPost, RequirePermission(Permissions.ContentApprove)]
    public async Task<IActionResult> RequestChanges(Guid id, int revision) =>
        After(await deals.ChangeStageAsync(Actor, id, DealStage.Accepted, null, revision), () => RedirectToAction(nameof(Details), new { id }));

    [HttpPost, RequirePermission(Permissions.CollaborationComplete)]
    public async Task<IActionResult> Complete(Guid id, int revision) =>
        After(await deals.ChangeStageAsync(Actor, id, DealStage.Completed, null, revision), () => RedirectToAction(nameof(Details), new { id }));
}
