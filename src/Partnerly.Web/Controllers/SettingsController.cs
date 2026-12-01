using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;
using Partnerly.Web.Services;

namespace Partnerly.Web.Controllers;

public sealed class PasswordForm
{
    [Required, DataType(DataType.Password), StringLength(256), Display(Name = "Current password")] public string CurrentPassword { get; set; } = "";
    [Required, DataType(DataType.Password), StringLength(256), Display(Name = "New password")] public string NewPassword { get; set; } = "";
    [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "The two new passwords do not match."), Display(Name = "Repeat new password")]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class ChangeEmailForm
{
    [Required, EmailAddress, StringLength(254), Display(Name = "New email")] public string NewEmail { get; set; } = "";
    [Required, DataType(DataType.Password), StringLength(256), Display(Name = "Current password")] public string CurrentPassword { get; set; } = "";
}

public sealed record SettingsPage(string Tab, string Email, PreferencesDto Preferences, WorkspaceSettingsDto? Workspace, PasswordForm Password, ChangeEmailForm EmailChange,
    PlanPage? Plan = null);

/// <summary>
/// Personal settings (password, sign-in email, notification preferences) for every member, and workspace settings for
/// workspace.manage. A password change needs the current password and rotates the security stamp (other sessions are
/// signed out at their next stamp check); an email change needs the current password and a link sent to the new address,
/// and the old address is told about it.
/// </summary>
public sealed class SettingsController(UserManager<IdentityUser<Guid>> users, SignInManager<IdentityUser<Guid>> signIn, RelationshipService settings,
    IAccountMail mail, AccountAuditService accountAudit, IDataProtectionProvider protection, PlanService plans) : PartnerlyController
{
    public const string EmailSentMessage = "If this address can be used, a confirmation link is on its way to it. Your sign-in email changes once you confirm.";
    public const string EmailInvalidMessage = "This confirmation link is invalid or has expired. Request the change again.";
    private static readonly string[] Tabs = ["account", "notifications", "workspace", "plan"];

    private IDataProtector Protector => protection.CreateProtector("Partnerly.Settings.ChangeEmail.v1");
    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    [HttpGet, RequireWorkspace]
    public async Task<IActionResult> Index(string? tab) => await Page(tab, new PasswordForm(), new ChangeEmailForm());

    private async Task<IActionResult> Page(string? tab, PasswordForm password, ChangeEmailForm email)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        var workspace = await settings.WorkspaceSettingsAsync(Actor);
        // V4b E2: the Plan tab only for owners with subscription.manage (the service checks it again).
        var plan = await plans.PageAsync(Actor);
        var current = tab != null && Tabs.Contains(tab) && (tab != "workspace" || workspace.Succeeded) && (tab != "plan" || plan.Succeeded) ? tab : "account";
        ViewData["Nav"] = "settings";
        ViewData["Title"] = "Settings";
        return View("Index", new SettingsPage(current, user.Email ?? "", await settings.PreferencesAsync(Actor), workspace.Succeeded ? workspace.Value : null, password, email,
            plan.Succeeded ? plan.Value : null));
    }

    [HttpPost, RequireWorkspace, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Password(PasswordForm form)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (!ModelState.IsValid) return await Page("account", form, new ChangeEmailForm());
        var result = await users.ChangePasswordAsync(user, form.CurrentPassword, form.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors)
                ModelState.AddModelError(e.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? nameof(PasswordForm.CurrentPassword) : nameof(PasswordForm.NewPassword),
                    e.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? "The current password is not correct." : e.Description);
            return await Page("account", new PasswordForm(), new ChangeEmailForm());
        }
        // ChangePassword rotated the security stamp: other sessions fail their next check. Keep this one signed in.
        await KeepSignedInAsync(user);
        await accountAudit.RecordAccountChangeAsync(user.Id, Actor.WorkspaceId, Ip, AuditActions.PasswordChanged);
        await mail.SendAsync(user.Email!, "Your Partnerly password was changed",
            "Your password was just changed and your other sessions were signed out. If this was not you, reset your password now.", Url.Action("Forgot", "Account")!);
        TempData["Status"] = "Password changed. Other sessions are signed out.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequireWorkspace, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Email(ChangeEmailForm form)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (!ModelState.IsValid) return await Page("account", new PasswordForm(), form);
        if (!await users.CheckPasswordAsync(user, form.CurrentPassword))
        {
            ModelState.AddModelError(nameof(ChangeEmailForm.CurrentPassword), "The current password is not correct.");
            return await Page("account", new PasswordForm(), new ChangeEmailForm { NewEmail = form.NewEmail });
        }
        var email = form.NewEmail.Trim();
        // Same message whether or not the address is free, so the form cannot be used to find accounts.
        if (!string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase) && await users.FindByEmailAsync(email) == null)
        {
            var code = await users.GenerateChangeEmailTokenAsync(user, email);
            var target = Protector.Protect(email);
            await mail.SendAsync(email, "Confirm your new Partnerly email", "Confirm this address to use it to sign in to Partnerly.",
                Url.Action(nameof(ConfirmEmail), new { target, code })!);
            await mail.SendAsync(user.Email!, "Your Partnerly email is about to change",
                "Someone signed in to your account asked to change its email. If this was not you, change your password now.", Url.Action(nameof(Index))!);
            await accountAudit.RecordAccountChangeAsync(user.Id, Actor.WorkspaceId, Ip, AuditActions.EmailChangeRequested);
        }
        TempData["Status"] = EmailSentMessage;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The link from the email opens a confirmation page; the change itself is a POST (link scanners cannot trigger it).</summary>
    [HttpGet, RequireSignedIn]
    public IActionResult ConfirmEmail(string target, string code)
    {
        ViewData["Title"] = "Confirm email";
        return View(new ConfirmEmailView(target ?? "", code ?? "", Unprotect(target)));
    }

    [HttpPost, RequireSignedIn, EnableRateLimiting(RateLimits.Auth), ActionName(nameof(ConfirmEmail))]
    public async Task<IActionResult> ConfirmEmailPost(string target, string code)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        var email = Unprotect(target);
        var old = user.Email!;
        if (email == null || await users.FindByEmailAsync(email) != null) return View("~/Views/Account/Notice.cshtml", EmailInvalidMessage);
        var changed = await users.ChangeEmailAsync(user, email, code ?? "");
        if (!changed.Succeeded) return View("~/Views/Account/Notice.cshtml", EmailInvalidMessage);
        await users.SetUserNameAsync(user, email);
        await KeepSignedInAsync(user);
        await accountAudit.RecordAccountChangeAsync(user.Id, Actor.WorkspaceId, Ip, AuditActions.EmailChanged);
        await mail.SendAsync(old, "Your Partnerly email was changed",
            "Your account now signs in with a different email address. If this was not you, contact support immediately.", Url.Action("Login", "Account")!);
        TempData["Status"] = "Your sign-in email was changed.";
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Re-issues this session's cookie with the new security stamp, keeping the current workspace.</summary>
    private Task KeepSignedInAsync(IdentityUser<Guid> user) => Actor.HomeWorkspaceId is { } ws
        ? signIn.SignInWithClaimsAsync(user, isPersistent: false, [.. WorkspaceClaims.For(ws, Actor.Delegation != null ? Actor.WorkspaceId : null), .. SignInClaims.Carried(User)])
        : signIn.SignInWithClaimsAsync(user, isPersistent: false, SignInClaims.Carried(User));

    private string? Unprotect(string? target)
    {
        if (string.IsNullOrEmpty(target)) return null;
        try { return Protector.Unprotect(target); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> Preferences(bool proposals, bool content, bool payments, bool meetings, bool messages, bool account) =>
        After(await settings.UpdatePreferencesAsync(Actor, new PreferencesDto(proposals, content, payments, meetings, messages, account)),
            () => RedirectToAction(nameof(Index), new { tab = "notifications" }));

    [HttpPost, RequirePermission(Permissions.WorkspaceManage)]
    public async Task<IActionResult> Workspace(bool listed, bool showRates, string? contactEmail) =>
        After(await settings.UpdateWorkspaceSettingsAsync(Actor, listed, showRates, contactEmail),
            () => RedirectToAction(nameof(Index), new { tab = "workspace" }));
}

public sealed record ConfirmEmailView(string Target, string Code, string? Email);
