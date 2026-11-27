using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class WorkspaceController(WorkspaceService workspaces, WorkspaceSwitcher switcher) : PartnerlyController
{
    [RequireWorkspace]
    public async Task<IActionResult> Index() => Show(await workspaces.OverviewAsync(Actor), View);

    /// <summary>Lists the user's active workspaces. Same service method as GET /api/v1/workspaces/me.</summary>
    [HttpGet, RequireSignedIn]
    public async Task<IActionResult> Select() => View(await workspaces.MineAsync(Actor));

    [HttpPost, RequireSignedIn]
    public async Task<IActionResult> Switch(Guid workspaceId)
    {
        var switched = await switcher.SwitchAsync(User, workspaceId);
        return switched ? RedirectToAction(nameof(Index)) : NotFound();
    }

    [HttpGet, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> Profile() => Show(await workspaces.GetProfileAsync(Actor), p => View(new ProfileForm
    {
        Name = p.Name, City = p.City, Specialty = p.Specialty, Bio = p.Bio, Listed = p.Listed
    }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> Profile(ProfileForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var result = await workspaces.UpdateProfileAsync(Actor, new UpdateProfileRequest(form.Name, form.City, form.Specialty, form.Bio, form.Listed));
        return After(result, () => RedirectToAction(nameof(Profile)));
    }

    [RequireWorkspace]
    public async Task<IActionResult> Notifications() => Show(await workspaces.NotificationsAsync(Actor), View);

    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> Read(long id) =>
        Show(await workspaces.OpenNotificationAsync(Actor, id), proposal => RedirectToAction("Details", "Partnerships", new { id = proposal }));
}

/// <summary>Re-issues the auth cookie with a new current-workspace claim after the membership is re-checked.</summary>
public sealed class WorkspaceSwitcher(ActorResolver actors, UserManager<IdentityUser<Guid>> users,
    SignInManager<IdentityUser<Guid>> signIn, IHttpContextAccessor http)
{
    public async Task<bool> SwitchAsync(System.Security.Claims.ClaimsPrincipal principal, Guid workspaceId)
    {
        var user = await users.GetUserAsync(principal);
        if (user == null) return false;
        var allowed = await actors.SwitchAsync(user.Id, workspaceId, http.HttpContext?.Connection.RemoteIpAddress?.ToString());
        if (!allowed.Succeeded) return false;
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [WorkspaceClaims.For(workspaceId)]);
        return true;
    }
}
