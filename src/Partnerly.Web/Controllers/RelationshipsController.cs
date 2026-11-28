using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Saved profiles, past partners and reviews; "Save profile" from Discover (directory.save, re-checked in the service).</summary>
public sealed class RelationshipsController(RelationshipService relationships) : PartnerlyController
{
    private static readonly string[] Tabs = ["saved", "partners", "reviews"];

    [HttpGet, RequireWorkspace]
    public async Task<IActionResult> Index(string? tab) => Show(await relationships.GetAsync(Actor), r =>
    {
        ViewData["Tab"] = tab != null && Tabs.Contains(tab) ? tab : "saved";
        ViewData["Nav"] = "relationships";
        return View(r);
    });

    [HttpPost, RequirePermission(Permissions.DirectorySave)]
    public async Task<IActionResult> Save(Guid id, string? returnUrl) => After(await relationships.SaveAsync(Actor, id), () => Back(returnUrl));

    [HttpPost, RequirePermission(Permissions.DirectorySave)]
    public async Task<IActionResult> Unsave(Guid id, string? returnUrl) => After(await relationships.UnsaveAsync(Actor, id), () => Back(returnUrl));

    /// <summary>Only local paths are followed (no open redirect).</summary>
    private IActionResult Back(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
}
