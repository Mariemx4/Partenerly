using Microsoft.AspNetCore.Mvc;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Planned destination shown in the prototype's empty-state style ("Coming in a later version").</summary>
public sealed record ComingSoon(string Title, string Lead, string Version, IReadOnlyList<(string Name, string Detail)>? Items = null);

/// <summary>
/// Menu items of the approved design whose features ship after V1. Each page keeps its own access marker, so a placeholder
/// is reachable exactly by the actors who will be able to use the real feature. No data is read or written here.
/// </summary>
public sealed class SoonController : PartnerlyController
{
    [HttpGet, RequirePermission(Permissions.CollaborationRead)]
    public IActionResult Relationships() => Page("relationships", new("Relationships.", "Past partners, saved profiles and repeat collaborations.", "V2"));

    [HttpGet, RequirePermission(Permissions.WorkspaceManage)]
    public IActionResult Settings() => Page("settings", new("Settings.", "Account, notifications, social links and security preferences.", "V2"));

    [HttpGet, RequireWorkspace]
    public IActionResult Future() => Page("future", new("What comes next.", "Advanced features are separated from the MVP for approval.", "a later version",
    [
        ("Social integrations", "Authorized account connection and audience data"),
        ("Contracts & e-signature", "Formal signing and amendment history"),
        ("Payments & protection", "Provider integration, refunds and disputes"),
        ("Smart matching", "Recommendations by audience, budget and goals"),
        ("Automation", "Reminders, recurring campaigns and follow-ups"),
        ("Affiliate tools", "Promo codes, tracked links and commissions"),
        ("Advanced reporting", "ROI, exports and custom reports"),
    ]));

    [HttpGet, RequirePermission(Permissions.ClientAssign)]
    public IActionResult Clients() => Page("clients", new("Clients.", "Client workspaces, mandates and delegated permissions.", "V3"));

    [HttpGet, RequirePermission(Permissions.ClientAssign)]
    public IActionResult Creators() => Page("creators", new("Creators.", "Represented creators and representation terms.", "V3"));

    [HttpGet, RequirePermission(Permissions.ReportRead)]
    public IActionResult Reports() => Page("reports", new("Reports.", "Client-specific or internal agency performance.", "V3"));

    [HttpGet, RequirePlatformModerator]
    public IActionResult Users() => Page("users", new("User accounts.", "Account review, verification and suspension.", "V4"));

    [HttpGet, RequirePlatformModerator]
    public IActionResult Disputes() => Page("disputes", new("Disputes.", "Partnership disputes and their resolution.", "V4"));

    [HttpGet, RequirePlatformModerator]
    public IActionResult Agencies() => Page("agencies", new("Agency oversight.", "Agency verification and organization membership.", "V4"));

    private ViewResult Page(string nav, ComingSoon model)
    {
        ViewData["Nav"] = nav;
        ViewData["Title"] = model.Title.TrimEnd('.');
        return View("ComingSoon", model);
    }
}
