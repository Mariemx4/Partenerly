using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record MyDataPage(DeletionCheck Deletion, bool Reauthenticated);

/// <summary>
/// "Your data" (V4b E1): download a ZIP of your own data and delete your account. Both need a password confirmation from
/// the last 5 minutes (filter here, <see cref="ActorContext.Reauthenticated"/> again in the service), are POST-only with
/// antiforgery, rate limited and audited. Deletion also needs the typed word DELETE. Reachable without a workspace.
/// </summary>
public sealed class MyDataController(AccountService accounts, SignInManager<IdentityUser<Guid>> signIn, Reauthentication reauth) : PartnerlyController
{
    [HttpGet, RequireSignedIn]
    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "Your data";
        ViewData["Nav"] = "settings";
        return View(new MyDataPage(await accounts.CheckDeletionAsync(Actor.UserId), Actor.Reauthenticated));
    }

    [HttpPost, RequireSignedIn, RequireRecentPassword, EnableRateLimiting(RateLimits.Exports)]
    public async Task<IActionResult> Export()
    {
        var result = await accounts.CreateExportAsync(Actor);
        if (!result.Succeeded) return After(result, _ => RedirectToAction(nameof(Index)), () => RedirectToAction(nameof(Index)));
        Response.Headers.CacheControl = "no-store";
        ViewData["Title"] = "Your data is ready";
        ViewData["Nav"] = "settings";
        return View("Ready", result.Value!);
    }

    /// <summary>Single-use, 15-minute link for the same signed-in person; anything else is 404. Audited.</summary>
    [HttpGet, RequireSignedIn]
    public async Task<IActionResult> Download(Guid id, string? token)
    {
        var result = await accounts.DownloadExportAsync(Actor, id, token);
        if (!result.Succeeded) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "private, no-store";
        return File(result.Value!.Content, "application/zip", result.Value.FileName);
    }

    [HttpGet, RequireSignedIn, RequireRecentPassword]
    public async Task<IActionResult> Delete()
    {
        ViewData["Title"] = "Delete your account";
        ViewData["Nav"] = "settings";
        return View(new MyDataPage(await accounts.CheckDeletionAsync(Actor.UserId), true));
    }

    [HttpPost, RequireSignedIn, RequireRecentPassword, EnableRateLimiting(RateLimits.Auth), ActionName(nameof(Delete))]
    public async Task<IActionResult> DeletePost(string? confirmation)
    {
        var result = await accounts.DeleteAsync(Actor, confirmation);
        if (!result.Succeeded) return After(result, () => RedirectToAction(nameof(Delete)));
        await signIn.SignOutAsync();
        reauth.Clear(HttpContext);
        return View("~/Views/Account/Notice.cshtml", "Your account was deleted. Business records other people rely on are kept without your personal details.");
    }
}
