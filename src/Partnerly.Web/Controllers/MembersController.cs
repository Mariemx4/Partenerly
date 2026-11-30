using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;
using Partnerly.Web.Services;

namespace Partnerly.Web.Controllers;

/// <summary>
/// The Team page of the member's own workspace (prototype teamPage). Home permissions: an agency member acting for a client
/// still manages the agency team with the agency role, never the client's team.
/// </summary>
public sealed class MembersController(TeamService team, IAccountMail mail, EmailRateLimiter emailLimits) : PartnerlyController
{
    [RequireHomePermission(Permissions.TeamInvite)]
    public async Task<IActionResult> Index() => Show(await team.GetAsync(Actor), View);

    [HttpPost, RequireHomePermission(Permissions.TeamInvite), EnableRateLimiting(RateLimits.Invitations)]
    public async Task<IActionResult> Invite(InviteMemberForm form)
    {
        if (!ModelState.IsValid) return After(Result.Invalid("Enter a valid email address and role."), Back);
        if (!emailLimits.TryAcquire("invite", form.Email)) return StatusCode(StatusCodes.Status429TooManyRequests);
        var result = await team.InviteAsync(Actor, new InviteMemberRequest(form.Email, form.RoleId, form.Clients));
        if (result.Succeeded)
            await mail.SendAsync(result.Value!.Email, "You are invited to a Partnerly workspace",
                "Sign in with this email address, then open the link within 7 days to join.",
                Url.Action("Accept", "Invitations", new { token = result.Value.Token })!);
        return After(result, _ => Back(), Back);
    }

    [HttpPost, RequireHomePermission(Permissions.TeamManage)]
    public async Task<IActionResult> ChangeRole(Guid membershipId, Guid roleId) =>
        After(await team.ChangeRoleAsync(Actor, membershipId, roleId), Back);

    [HttpPost, RequireHomePermission(Permissions.ClientAssign)]
    public async Task<IActionResult> Assign(Guid membershipId, List<Guid> clients) =>
        After(await team.SetAssignmentsAsync(Actor, membershipId, clients), Back);

    [HttpPost, RequireHomePermission(Permissions.TeamManage)]
    public async Task<IActionResult> Revoke(Guid membershipId) => After(await team.RevokeAsync(Actor, membershipId), Back);

    [HttpPost, RequireHomePermission(Permissions.TeamInvite)]
    public async Task<IActionResult> Withdraw(Guid invitationId) => After(await team.RevokeInvitationAsync(Actor, invitationId), Back);

    private IActionResult Back() => RedirectToAction(nameof(Index));
}

/// <summary>Invitation links. The token is only ever compared by hash.</summary>
public sealed class InvitationsController(TeamService team, WorkspaceSwitcher switcher) : PartnerlyController
{
    [HttpGet, RequireSignedIn]
    public IActionResult Accept(string token) => View(model: token ?? "");

    [HttpPost, RequireSignedIn, EnableRateLimiting(RateLimits.Invitations)]
    [ActionName("Accept")]
    public async Task<IActionResult> AcceptPost(string token)
    {
        var result = await team.AcceptAsync(Actor.UserId, token ?? "", Actor.IpAddress);
        if (!result.Succeeded)
        {
            TempData["Status"] = result.Message;
            return RedirectToAction("Select", "Workspace");
        }
        await switcher.SwitchAsync(User, result.Value);
        TempData["Status"] = "You joined the workspace.";
        return RedirectToAction("Index", "Workspace");
    }
}
