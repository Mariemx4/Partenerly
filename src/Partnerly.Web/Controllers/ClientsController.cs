using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// The agency's client workspaces (mandates). Any agency member opens the list (owners see every client, others only
/// assigned ones); inviting and requesting new terms need a direct agency member with mandate.manage.
/// </summary>
public sealed class ClientsController(MandateService mandates) : PartnerlyController
{
    [RequireWorkspace]
    public async Task<IActionResult> Index() => Show(await mandates.AgencyPageAsync(Actor), p =>
    {
        ViewData["Nav"] = "clients";
        return View(p);
    });

    [HttpPost, RequirePermission(Permissions.MandateManage), EnableRateLimiting(RateLimits.Invitations)]
    public async Task<IActionResult> Invite(string? email, MandateForm form) =>
        After(await mandates.InviteAsync(Actor, email, form.ToTerms()), () => RedirectToAction(nameof(Index)));

    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> RequestChanges(Guid id, int revision, MandateForm form) =>
        After(await mandates.RequestChangesAsync(Actor, id, revision, form.ToTerms()), () => RedirectToAction(nameof(Index)));
}
