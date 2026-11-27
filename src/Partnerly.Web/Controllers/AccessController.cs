using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Workspace-to-workspace publishing grants (team / agency).</summary>
public sealed class AccessController(AccessService access) : PartnerlyController
{
    [RequireWorkspace]
    public async Task<IActionResult> Index() => Show(await access.GetAsync(Actor), View);

    [HttpPost, RequirePermission(Permissions.MandateManage), EnableRateLimiting(RateLimits.Invitations)]
    public async Task<IActionResult> Invite(string email, GrantKind kind) =>
        After(await access.InviteAsync(Actor, email ?? "", kind), Back);

    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Accept(Guid id) => After(await access.AcceptAsync(Actor, id), Back);

    [HttpPost, RequirePermission(Permissions.MandateManage)]
    public async Task<IActionResult> Remove(Guid id) => After(await access.RemoveAsync(Actor, id), Back);

    private IActionResult Back() => RedirectToAction(nameof(Index));
}
