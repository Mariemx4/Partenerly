using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// Represented creators (creator mandates) and the agency's creator network. A network entry grants nothing; only an active
/// creator mandate lets the agency act for a creator.
/// </summary>
public sealed class CreatorsController(AgencyService agency, MandateService mandates) : PartnerlyController
{
    [RequireWorkspace]
    public async Task<IActionResult> Index() => Show(await agency.CreatorsAsync(Actor), p =>
    {
        ViewData["Nav"] = "creators";
        return View(p);
    });

    /// <summary>Invite creator by email (same answer whether or not it exists) with commission and permissions.</summary>
    [HttpPost, RequireHomePermission(Permissions.MandateManage), EnableRateLimiting(RateLimits.Invitations)]
    public async Task<IActionResult> Invite(string? email, MandateForm form) =>
        After(await mandates.InviteAsync(Actor, email, form.ToTerms()), () => RedirectToAction(nameof(Index)));

    /// <summary>Request representation of a public creator from the network.</summary>
    [HttpPost, RequireHomePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Represent(Guid id, MandateForm form) =>
        After(await mandates.InviteCreatorAsync(Actor, id, form.ToTerms()), () => RedirectToAction(nameof(Index)));

    [HttpPost, RequireHomePermission(Permissions.DirectorySave)]
    public async Task<IActionResult> Add(Guid id, string? returnUrl) =>
        After(await agency.AddToNetworkAsync(Actor, id), () => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index)));

    [HttpPost, RequireHomePermission(Permissions.DirectorySave)]
    public async Task<IActionResult> Remove(Guid id) => After(await agency.RemoveFromNetworkAsync(Actor, id), () => RedirectToAction(nameof(Index)));
}
