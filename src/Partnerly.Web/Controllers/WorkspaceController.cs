using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class WorkspaceController(WorkspaceService workspaces, WorkspaceSwitcher switcher, NotificationService notifications, ProfileService profiles,
    AgencyService agency) : PartnerlyController
{
    /// <summary>The overview: the agency Overview for an agency member in "All client workspaces", otherwise the workspace's own.</summary>
    [RequireWorkspace]
    public async Task<IActionResult> Index() => Actor.HomeWorkspaceType == WorkspaceType.Agency && !Actor.IsDelegated
        ? Show(await agency.OverviewAsync(Actor), o => View("AgencyOverview", o))
        : Show(await workspaces.OverviewAsync(Actor), View);

    /// <summary>Lists the user's active workspaces. Same service method as GET /api/v1/workspaces/me.</summary>
    [HttpGet, RequireSignedIn]
    public async Task<IActionResult> Select() => View(await workspaces.MineAsync(Actor));

    [HttpPost, RequireSignedIn]
    public async Task<IActionResult> Switch(Guid workspaceId)
    {
        var switched = await switcher.SwitchAsync(User, workspaceId);
        return switched ? RedirectToAction(nameof(Index)) : NotFound();
    }

    /// <summary>
    /// The agency scope selector: "All client workspaces" (empty) or one client the member may act for. Validated against
    /// active mandates (and assignments for non-owners); anything else is 404 and audited.
    /// </summary>
    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> Scope(Guid? clientId)
    {
        var switched = await switcher.SwitchScopeAsync(User, Actor, clientId);
        return switched ? RedirectToAction(nameof(Index)) : NotFound();
    }

    private static readonly string[] ProfileTabs = ["about", "socials", "portfolio", "rates"];

    [HttpGet, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> Profile(string? tab) => Show(await profiles.GetMineAsync(Actor), p => View(new MyProfilePage(p, ProfileForm.From(p), Tab(tab, p))));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> Profile(ProfileForm form)
    {
        if (!ModelState.IsValid)
            return Show(await profiles.GetMineAsync(Actor), p => View(new MyProfilePage(p, form, "about")));
        var result = await profiles.UpdateAsync(Actor, new UpdateProfileRequest(form.Name, form.City, form.Specialty, form.Bio, form.Listed, form.Categories, form.Languages));
        return After(result, () => RedirectToAction(nameof(Profile)));
    }

    /// <summary>Avatar or cover image (images only, V2a upload rules).</summary>
    [HttpPost, RequirePermission(Permissions.WorkspaceManage), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> ProfileImage(ProfileImage kind, IFormFile? image) =>
        After(await profiles.SetImageAsync(Actor, kind, UploadLimits.Inputs(image == null ? null : [image]).SingleOrDefault()), () => RedirectToAction(nameof(Profile)));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> AddSocial(string? platform, string? handle, string? url, long? followers, DateOnly? measuredOn) =>
        After(await profiles.AddSocialAsync(Actor, new AddSocialRequest(platform, handle, url, followers, measuredOn)), () => RedirectToAction(nameof(Profile), new { tab = "socials" }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> RemoveSocial(Guid itemId) =>
        After(await profiles.RemoveSocialAsync(Actor, itemId), () => RedirectToAction(nameof(Profile), new { tab = "socials" }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> AddPortfolio(string? title, string? description, string? url, IFormFile? image) =>
        After(await profiles.AddPortfolioAsync(Actor, new AddPortfolioRequest(title, description, url), UploadLimits.Inputs(image == null ? null : [image]).SingleOrDefault()),
            () => RedirectToAction(nameof(Profile), new { tab = "portfolio" }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> RemovePortfolio(Guid itemId) =>
        After(await profiles.RemovePortfolioAsync(Actor, itemId), () => RedirectToAction(nameof(Profile), new { tab = "portfolio" }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> AddRate(string? service, decimal amount) =>
        After(await profiles.AddRateAsync(Actor, service, amount), () => RedirectToAction(nameof(Profile), new { tab = "rates" }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> RemoveRate(Guid itemId) =>
        After(await profiles.RemoveRateAsync(Actor, itemId), () => RedirectToAction(nameof(Profile), new { tab = "rates" }));

    private static string Tab(string? tab, MyProfileDto p) =>
        tab != null && ProfileTabs.Contains(tab) && (tab != "rates" || p.Type == WorkspaceType.Creator) ? tab : "about";

    [RequireWorkspace]
    public async Task<IActionResult> Notifications() => Show(await notifications.ListAsync(Actor), View);

    /// <summary>Marks it read for this user and opens what it is about (the link is decided by the service, never the form).</summary>
    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> Read(long id) => Show(await notifications.OpenAsync(Actor, id), n => n.Link switch
    {
        NotificationLink.Thread => RedirectToAction("Thread", "Messages", new { id = n.ResourceId }),
        NotificationLink.Collaboration => RedirectToAction("Details", "Collaborations", new { id = n.ResourceId, tab = n.Tab }),
        NotificationLink.Finance => RedirectToAction("Finance", "Records"),
        NotificationLink.Calendar => RedirectToAction("Calendar", "Records"),
        NotificationLink.Case => RedirectToAction("Details", "Cases", new { id = n.ResourceId }),
        NotificationLink.Access => RedirectToAction("Index", "Access"),
        NotificationLink.Clients => RedirectToAction("Index", "Clients"),
        NotificationLink.AgencyFinances => RedirectToAction("Index", "Finances"),
        NotificationLink.Settings => RedirectToAction("Index", "Settings", new { tab = n.Tab }),
        NotificationLink.None => RedirectToAction(nameof(Notifications)),
        _ => RedirectToAction("Details", "Partnerships", new { id = n.ResourceId })
    });

    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> ReadAll() => After(await notifications.MarkAllReadAsync(Actor), () => RedirectToAction(nameof(Notifications)));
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
        // Switching workspace always leaves any client scope.
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [WorkspaceClaims.For(workspaceId), .. SignInClaims.Carried(principal)]);
        return true;
    }

    public async Task<bool> SwitchScopeAsync(System.Security.Claims.ClaimsPrincipal principal, ActorContext actor, Guid? clientId)
    {
        var user = await users.GetUserAsync(principal);
        if (user == null || actor.HomeWorkspaceId is not { } home) return false;
        var allowed = await actors.SwitchScopeAsync(actor, clientId);
        if (!allowed.Succeeded) return false;
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [.. WorkspaceClaims.For(home, allowed.Value), .. SignInClaims.Carried(principal)]);
        return true;
    }
}
