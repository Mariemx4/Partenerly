using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>The terms of use and privacy policy (public), and accepting a new version (signed in).</summary>
public sealed class LegalController(AccountService accounts) : Controller
{
    [HttpGet, AllowAnonymous]
    public IActionResult Terms() => Document("Terms of use.", "terms");

    [HttpGet, AllowAnonymous]
    public IActionResult Privacy() => Document("Privacy policy.", "privacy");

    private ViewResult Document(string title, string kind)
    {
        ViewData["Title"] = title;
        ViewData["Public"] = true;
        return View("Document", (kind, kind == "terms" ? accounts.Versions.Terms : accounts.Versions.Privacy));
    }

    /// <summary>Shown by the terms gate when a version changed (or was never accepted).</summary>
    [HttpGet, RequireSignedIn]
    public IActionResult Accept(string? returnUrl)
    {
        ViewData["Title"] = "Updated terms.";
        ViewData["Public"] = true;
        return View((accounts.Versions, Url.IsLocalUrl(returnUrl) ? returnUrl : null));
    }

    [HttpPost, RequireSignedIn, ActionName(nameof(Accept))]
    public async Task<IActionResult> AcceptPost(bool accept, string? returnUrl)
    {
        var actor = HttpContext.RequestServices.GetRequiredService<CurrentActor>().Actor!;
        if (!accept)
        {
            TempData["Status"] = "Accept the terms of use and the privacy policy to continue, or sign out.";
            return RedirectToAction(nameof(Accept), new { returnUrl });
        }
        await accounts.AcceptCurrentAsync(actor.UserId, HttpContext.Connection.RemoteIpAddress?.ToString());
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Index", "Workspace");
    }
}
