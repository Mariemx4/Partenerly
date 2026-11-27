using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>The shared collaboration workspace created by an accepted agreement.</summary>
public sealed class CollaborationsController(CollaborationService collaborations) : PartnerlyController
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
}
