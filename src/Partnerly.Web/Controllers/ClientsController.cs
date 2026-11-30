using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// The agency's client workspaces. Any agency member opens them (owners see every client, others only assigned ones);
/// inviting, requesting new terms and editing details need the member's own agency role (mandate.manage; owners for edits),
/// whatever client scope is selected. Every check is repeated in the services.
/// </summary>
public sealed class ClientsController(AgencyService agency, MandateService mandates) : PartnerlyController
{
    private static readonly string[] Tabs = ["overview", "permissions", "campaigns", "collaborations", "budget"];

    [RequireWorkspace]
    public async Task<IActionResult> Index()
    {
        var page = await mandates.AgencyPageAsync(Actor);
        if (!page.Succeeded) return Show(page, _ => NotFound());
        ViewData["Nav"] = "clients";
        return View(new ClientsPage((await agency.ClientsAsync(Actor)).Value ?? [], page.Value!.CanInvite));
    }

    [RequireWorkspace]
    public async Task<IActionResult> Details(Guid id, string? tab) => Show(await agency.ClientAsync(Actor, id), c =>
    {
        ViewData["Nav"] = "clients";
        ViewData["Tab"] = tab != null && Tabs.Contains(tab) ? tab : "overview";
        return View(c);
    });

    [HttpPost, RequireHomePermission(Permissions.MandateManage), EnableRateLimiting(RateLimits.Invitations)]
    public async Task<IActionResult> Invite(string? email, MandateForm form) =>
        After(await mandates.InviteAsync(Actor, email, form.ToTerms()), () => RedirectToAction(nameof(Index)));

    [HttpPost, RequireHomePermission(Permissions.MandateManage)]
    public async Task<IActionResult> RequestChanges(Guid id, int revision, MandateForm form) =>
        After(await mandates.RequestChangesAsync(Actor, id, revision, form.ToTerms()), () => RedirectToAction(nameof(Details), new { id, tab = "permissions" }));

    /// <summary>Owner only: agency-side notes (contact, account manager, budget, agency fee). Never changes the mandate.</summary>
    [HttpPost, RequireHomePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Edit(Guid id, int revision, string? contactEmail, Guid? accountManager, decimal? budget, decimal? agencyFee) =>
        After(await agency.EditClientAsync(Actor, id, revision, new EditClientRequest(contactEmail, accountManager, budget, agencyFee)),
            () => RedirectToAction(nameof(Details), new { id }));
}

public sealed record ClientsPage(IReadOnlyList<ClientCardDto> Cards, bool CanInvite);
