using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Web.Models;
using Partnerly.Web.Security;
using Partnerly.Web.Services;
using QRCoder;

namespace Partnerly.Web.Controllers;

public sealed record SecurityPage(string Email, bool TwoFactorEnabled, int RecoveryCodesLeft, bool StaffGrant, bool StaffActive, bool Reauthenticated);
public sealed record AuthenticatorPage(string SharedKey, string QrDataUri);
public sealed record RecoveryCodesPage(IReadOnlyList<string> Codes);

/// <summary>
/// Two-factor sign-in (TOTP authenticator through ASP.NET Identity) and "confirm your password" re-authentication, for
/// every signed-in account. Platform staff need it: their PlatformAdmins grant is ignored until the authenticator is set
/// up AND the current sign-in used it. Enrolling, regenerating recovery codes and turning it off all need a password
/// confirmation from the last 5 minutes; recovery codes are shown once and stored hashed by Identity.
/// </summary>
public sealed class SecurityController(UserManager<IdentityUser<Guid>> users, SignInManager<IdentityUser<Guid>> signIn, Reauthentication reauth,
    AccountAuditService accountAudit, EmailRateLimiter limits, IAccountMail mail) : PartnerlyController
{
    public const string ConfirmFailedMessage = "The password is not correct.";
    private const int RecoveryCodeCount = 10;
    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    [HttpGet, RequireSignedIn]
    public async Task<IActionResult> Index()
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        var enabled = await users.GetTwoFactorEnabledAsync(user);
        ViewData["Title"] = "Security";
        ViewData["Nav"] = "security";
        return View(new SecurityPage(user.Email ?? "", enabled, enabled ? await users.CountRecoveryCodesAsync(user) : 0,
            Actor.IsModerator || Actor.StaffMfaRequired, Actor.IsModerator, Actor.Reauthenticated));
    }

    /// <summary>Shows the QR code (rendered on the server as an image, no script) and the key for manual entry.</summary>
    [HttpGet, RequireSignedIn, RequireRecentPassword]
    public async Task<IActionResult> Authenticator()
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (await users.GetTwoFactorEnabledAsync(user)) return RedirectToAction(nameof(Index));
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user); // rotates the security stamp: keep this session signed in
            await RefreshCookieAsync(user, keepMfa: false);
            key = await users.GetAuthenticatorKeyAsync(user);
        }
        NoStore();
        ViewData["Title"] = "Set up two-factor sign-in";
        ViewData["Nav"] = "security";
        return View(new AuthenticatorPage(Group(key!), QrDataUri(OtpUri(user.Email ?? user.Id.ToString(), key!))));
    }

    [HttpPost, RequireSignedIn, RequireRecentPassword, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Authenticator(string? code)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (await users.GetTwoFactorEnabledAsync(user)) return RedirectToAction(nameof(Index));
        if (!limits.TryAcquire("two-factor-setup", user.Id.ToString())) return StatusCode(StatusCodes.Status429TooManyRequests);
        var token = new string((code ?? "").Where(char.IsDigit).ToArray());
        if (token.Length != 6 || !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, token))
        {
            TempData["Status"] = "That code did not match. Enter the current 6-digit code from your authenticator app.";
            return RedirectToAction(nameof(Authenticator));
        }
        await users.SetTwoFactorEnabledAsync(user, true); // rotates the stamp: other sessions are signed out
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount))!.ToList();
        // This session just proved the password (within 5 minutes) and the authenticator: it counts as an MFA sign-in.
        await RefreshCookieAsync(user, keepMfa: true);
        await accountAudit.RecordAccountChangeAsync(user.Id, Actor.HomeWorkspaceId, Ip, AuditActions.MfaEnabled);
        await mail.SendAsync(user.Email!, "Two-factor sign-in is on", "Two-factor sign-in was turned on for your Partnerly account. If this was not you, reset your password now.",
            Url.Action("Forgot", "Account")!);
        return Codes(codes);
    }

    [HttpPost, RequireSignedIn, RequireRecentPassword, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> RecoveryCodes()
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (!await users.GetTwoFactorEnabledAsync(user)) return RedirectToAction(nameof(Index));
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount))!.ToList();
        await accountAudit.RecordAccountChangeAsync(user.Id, Actor.HomeWorkspaceId, Ip, AuditActions.RecoveryCodesGenerated);
        return Codes(codes);
    }

    [HttpPost, RequireSignedIn, RequireRecentPassword, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Disable()
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        if (await users.GetTwoFactorEnabledAsync(user))
        {
            await users.SetTwoFactorEnabledAsync(user, false);
            await users.ResetAuthenticatorKeyAsync(user);
            await RefreshCookieAsync(user, keepMfa: false);
            await accountAudit.RecordAccountChangeAsync(user.Id, Actor.HomeWorkspaceId, Ip, AuditActions.MfaDisabled);
            await mail.SendAsync(user.Email!, "Two-factor sign-in is off", "Two-factor sign-in was turned off for your Partnerly account. If this was not you, reset your password now.",
                Url.Action("Forgot", "Account")!);
            TempData["Status"] = Actor.IsModerator || Actor.StaffMfaRequired
                ? "Two-factor sign-in is off. Platform tools stay locked until you set it up again."
                : "Two-factor sign-in is off.";
        }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>The re-authentication page: enter the password again; valid for 5 minutes for high-risk actions.</summary>
    [HttpGet, RequireSignedIn]
    public IActionResult Confirm(string? returnUrl)
    {
        ViewData["Title"] = "Confirm your password";
        ViewData["Nav"] = "security";
        return View(new PasswordConfirmForm { ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null });
    }

    [HttpPost, RequireSignedIn, EnableRateLimiting(RateLimits.Auth), ActionName(nameof(Confirm))]
    public async Task<IActionResult> ConfirmPost(PasswordConfirmForm form)
    {
        var user = await users.GetUserAsync(User);
        if (user == null) return Challenge();
        ViewData["Title"] = "Confirm your password";
        ViewData["Nav"] = "security";
        if (!ModelState.IsValid) return View(nameof(Confirm), new PasswordConfirmForm { ReturnUrl = form.ReturnUrl });
        if (!limits.TryAcquire("reauth", user.Id.ToString())) return StatusCode(StatusCodes.Status429TooManyRequests);
        // Same lockout as the sign-in form: 5 wrong passwords lock the account for 15 minutes.
        var check = await signIn.CheckPasswordSignInAsync(user, form.Password, lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            await accountAudit.RecordAccountChangeAsync(user.Id, Actor.HomeWorkspaceId, Ip, AuditActions.ReauthenticationFailed);
            ModelState.AddModelError(nameof(PasswordConfirmForm.Password), ConfirmFailedMessage);
            return View(nameof(Confirm), new PasswordConfirmForm { ReturnUrl = form.ReturnUrl });
        }
        reauth.Grant(HttpContext, user.Id);
        await accountAudit.RecordAccountChangeAsync(user.Id, Actor.HomeWorkspaceId, Ip, AuditActions.Reauthenticated);
        TempData["Status"] = "Password confirmed for the next 5 minutes.";
        return Url.IsLocalUrl(form.ReturnUrl) ? LocalRedirect(form.ReturnUrl) : RedirectToAction(nameof(Index));
    }

    private ViewResult Codes(IReadOnlyList<string> codes)
    {
        NoStore();
        ViewData["Title"] = "Recovery codes";
        ViewData["Nav"] = "security";
        return View("RecoveryCodes", new RecoveryCodesPage(codes));
    }

    private void NoStore()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
    }

    /// <summary>Re-issues this session's cookie after the security stamp rotated, keeping the workspace and client scope.</summary>
    private Task RefreshCookieAsync(IdentityUser<Guid> user, bool keepMfa)
    {
        var claims = new List<Claim>();
        if (Actor.HomeWorkspaceId is { } ws) claims.AddRange(WorkspaceClaims.For(ws, Actor.Delegation != null ? Actor.WorkspaceId : null));
        if (keepMfa) claims.Add(SignInClaims.MfaClaim());
        else claims.AddRange(SignInClaims.Carried(User).Where(c => c.Type != SignInClaims.AmrType));
        return signIn.SignInWithClaimsAsync(user, isPersistent: false, claims);
    }

    private static string OtpUri(string account, string key) =>
        $"otpauth://totp/{Uri.EscapeDataString("Partnerly:" + account)}?secret={key}&issuer=Partnerly&digits=6";

    private static string Group(string key)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4) builder.Append(key.AsSpan(i, Math.Min(4, key.Length - i))).Append(' ');
        return builder.ToString().TrimEnd().ToLowerInvariant();
    }

    private static string QrDataUri(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);
        var png = new PngByteQRCode(data).GetGraphic(6);
        return "data:image/png;base64," + Convert.ToBase64String(png);
    }
}
