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
}
