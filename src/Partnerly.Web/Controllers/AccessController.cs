using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record AccessView(ClientAccessPage Mandates, AccessPage? Team);

/// <summary>
/// Brand "Agency access" / Creator "Representation": the client side of agency mandates (authorize, decline, revoke) and,
/// for brands, the V1 team publishing grants. Every action needs a direct member with mandate.manage (re-checked in the services).
/// </summary>
public sealed class AccessController(MandateService mandates, AccessService access) : PartnerlyController
{
    [RequireWorkspace]
    public async Task<IActionResult> Index()
    {
        var page = await mandates.ClientPageAsync(Actor);
        if (!page.Succeeded) return Show(page, _ => NotFound());
        var team = Actor.WorkspaceType == WorkspaceType.Brand ? await access.GetAsync(Actor) : null;
        return View(new AccessView(page.Value!, team is { Succeeded: true } ? team.Value : null));
    }

    /// <summary>Authorize (with the confirm checkbox) or decline the exact version shown.</summary>
    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Answer(Guid id, int version, int revision, MandateAnswer answer, bool confirm) =>
        After(await mandates.AnswerAsync(Actor, id, version, revision, answer, confirm), Back);

    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Revoke(Guid id, int revision, bool confirm) =>
        After(await mandates.RevokeAsync(Actor, id, revision, confirm), Back);

    [HttpPost, RequirePermission(Permissions.MandateManage), EnableRateLimiting(RateLimits.Invitations)]
    public async Task<IActionResult> Invite(string email) => After(await access.InviteAsync(Actor, email ?? "", GrantKind.Team), Back);

    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Accept(Guid id) => After(await access.AcceptAsync(Actor, id), Back);

    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Remove(Guid id) => After(await access.RemoveAsync(Actor, id), Back);

    private IActionResult Back() => RedirectToAction(nameof(Index));
}
