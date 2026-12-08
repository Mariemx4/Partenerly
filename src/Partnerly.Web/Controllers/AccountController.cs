using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Infrastructure;
using Partnerly.Web.Models;
using Partnerly.Web.Security;
using Partnerly.Web.Services;

namespace Partnerly.Web.Controllers;

/// <summary>Account pages are public except sign-out. Each action declares its own access.</summary>
public sealed class AccountController(UserManager<IdentityUser<Guid>> users, SignInManager<IdentityUser<Guid>> signIn,
    AccountRegistration registration, ActorResolver actors, CurrentActor current, IAccountMail mail, EmailRateLimiter emailLimits,
    IOptions<DemoOptions> demo, AccountAuditService accountAudit, Reauthentication reauth,
    IConfiguration configuration, IWebHostEnvironment environment, ILogger<AccountController> log) : Controller
{
    public const string RegisteredMessage = "Open the confirmation email to activate your workspace.";
    public const string LoginFailedMessage = "Sign-in failed. Check your details and confirm your email before signing in.";
    public const string ResetInvalidMessage = "This reset link is invalid or has expired. Request a new one.";
    public const string ResetSentMessage = "If the account is eligible, a reset link is on its way.";
    public const string ResendMessage = "If the account needs confirmation, a new link is on its way.";
    public const string TwoFactorFailedMessage = "That code did not work. Check your authenticator app (or recovery code) and try again.";

    // Verifying against a fixed hash when the email is unknown keeps the response time similar for both cases.
    private static readonly IdentityUser<Guid> TimingUser = new();
    private static readonly string TimingHash = new PasswordHasher<IdentityUser<Guid>>().HashPassword(TimingUser, Guid.NewGuid().ToString());

    [HttpGet, AllowAnonymous]
    public IActionResult Register(WorkspaceType? kind) =>
        View(new RegisterForm { Kind = kind is { } k && Enum.IsDefined(k) ? k : WorkspaceType.Brand });

    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Register(RegisterForm form)
    {
        if (!ModelState.IsValid) return View(form);
        if (!emailLimits.TryAcquire("register", form.Email)) return TooManyRequests();
        var result = await registration.RegisterAsync(form.Email, form.Password, form.Name, form.Kind, Ip);
        switch (result.Outcome)
        {
            case RegistrationOutcome.Rejected:
                foreach (var error in result.Errors) ModelState.AddModelError("", error);
                return View(form);
            case RegistrationOutcome.Created:
                await SendConfirmation(result.User!);
                break;
            case RegistrationOutcome.AlreadyRegistered when result.User?.Email != null:
                // Same page as a new registration; the real owner learns about the attempt by email.
                await mail.SendAsync(result.User.Email, "Your Partnerly account",
                    "Someone tried to create a Partnerly account with this address. If it was you, sign in or reset your password.",
                    Url.Action(nameof(Forgot))!);
                break;
        }
        return Notice(RegisteredMessage);
    }

    [HttpGet, AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        ViewBag.ChooseWorkspace = current.Actor is { HasWorkspace: false };
        return View("Notice", "Your account does not have access to this action.");
    }

    [HttpGet, AllowAnonymous] public IActionResult Login(string? returnUrl) => View(new SignInForm { ReturnUrl = returnUrl });

    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Login(SignInForm form)
    {
        if (!ModelState.IsValid) return View(form);
        if (!emailLimits.TryAcquire("login", form.Email)) return TooManyRequests();
        var user = await users.FindByEmailAsync(form.Email.Trim());
        if (user == null)
        {
            users.PasswordHasher.VerifyHashedPassword(TimingUser, TimingHash, form.Password);
            return LoginFailed(form);
        }
        if (await users.GetTwoFactorEnabledAsync(user))
        {
            // Identity verifies the password (with lockout) and, instead of signing in, keeps the user in its short-lived
            // two-factor cookie. Failed passwords and failed codes count towards the same lockout.
            var pending = await signIn.PasswordSignInAsync(user, form.Password, isPersistent: false, lockoutOnFailure: true);
            if (pending.RequiresTwoFactor) return RedirectToAction(nameof(TwoFactor), new { returnUrl = Url.IsLocalUrl(form.ReturnUrl) ? form.ReturnUrl : null });
            if (pending.Succeeded) await signIn.SignOutAsync(); // never expected (no remembered devices): refuse rather than skip the code
            return LoginFailed(form, user.Id, pending.IsLockedOut);
        }
        // Checks lockout (5 attempts / 15 min) and the confirmed-email requirement.
        var check = await signIn.CheckPasswordSignInAsync(user, form.Password, lockoutOnFailure: true);
        if (!check.Succeeded) return LoginFailed(form, user.Id, check.IsLockedOut);
        return await CompleteSignInAsync(user, [], form.ReturnUrl);
    }

    /// <summary>Second step for accounts with an authenticator: a 6-digit code, or one of the single-use recovery codes.</summary>
    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> TwoFactor(string? returnUrl, bool recovery = false)
    {
        if (await signIn.GetTwoFactorAuthenticationUserAsync() == null) return RedirectToAction(nameof(Login));
        return View(new TwoFactorForm { ReturnUrl = returnUrl, Recovery = recovery });
    }

    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> TwoFactor(TwoFactorForm form)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user == null) return RedirectToAction(nameof(Login));
        if (!ModelState.IsValid) return View(form);
        if (!emailLimits.TryAcquire("two-factor", user.Id.ToString())) return TooManyRequests();
        // Recovery codes contain a dash ("abcde-fghij"); authenticator codes may be typed as "123 456".
        var code = new string(form.Code.Where(c => !char.IsWhiteSpace(c) && (form.Recovery || c != '-')).ToArray());
        Microsoft.AspNetCore.Identity.SignInResult result;
        if (form.Recovery)
        {
            result = await signIn.TwoFactorRecoveryCodeSignInAsync(code);
            // A wrong recovery code counts towards the lockout like a wrong password or authenticator code.
            if (!result.Succeeded && !result.IsLockedOut) await users.AccessFailedAsync(user);
        }
        else result = await signIn.TwoFactorAuthenticatorSignInAsync(code, isPersistent: false, rememberClient: false);
        if (!result.Succeeded)
        {
            log.LogWarning("Two-factor sign-in failed for user {UserId}; locked out: {LockedOut}", user.Id, result.IsLockedOut);
            ModelState.AddModelError("", TwoFactorFailedMessage);
            return View(new TwoFactorForm { ReturnUrl = form.ReturnUrl, Recovery = form.Recovery });
        }
        if (form.Recovery) await accountAudit.RecordAccountChangeAsync(user.Id, null, Ip, AuditActions.RecoveryCodeUsed);
        return await CompleteSignInAsync(user, [SignInClaims.MfaClaim()], form.ReturnUrl);
    }

    /// <summary>Issues the final cookie: the oldest active workspace plus how the session signed in (amr=mfa after a code).</summary>
    private async Task<IActionResult> CompleteSignInAsync(IdentityUser<Guid> user, Claim[] method, string? returnUrl)
    {
        var workspace = await actors.DefaultWorkspaceAsync(user.Id);
        Claim[] claims = workspace is { } id ? [.. method, WorkspaceClaims.For(id)] : method;
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, claims);
        if (Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        if (workspace != null) return RedirectToAction("Index", "Workspace");
        var actor = await actors.ResolveAsync(user.Id, null, null, Ip, method.Length > 0 ? StaffSignIn.Mfa : StaffSignIn.Password);
        return actor.IsModerator ? RedirectToAction("Index", "Moderation")
            : actor.StaffMfaRequired ? RedirectToAction("Index", "Security")
            : RedirectToAction("Select", "Workspace");
    }

    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> Confirm(Guid id, string code)
    {
        var user = await users.FindByIdAsync(id.ToString());
        var ok = user != null && code != null && (await users.ConfirmEmailAsync(user, code)).Succeeded;
        return Notice(ok ? "Your email is confirmed. You can sign in." : "This confirmation link is invalid or expired.");
    }

    [HttpGet, AllowAnonymous] public IActionResult Resend() => View("Email", new EmailForm());

    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Resend(EmailForm form)
    {
        if (!ModelState.IsValid) return View("Email", form);
        if (!emailLimits.TryAcquire("resend", form.Email)) return TooManyRequests();
        var user = await users.FindByEmailAsync(form.Email.Trim());
        if (user is { EmailConfirmed: false }) await SendConfirmation(user);
        return Notice(ResendMessage);
    }

    [HttpGet, AllowAnonymous] public IActionResult Forgot() => View("Email", new EmailForm());

    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Forgot(EmailForm form)
    {
        if (!ModelState.IsValid) return View("Email", form);
        if (!emailLimits.TryAcquire("forgot", form.Email)) return TooManyRequests();
        var user = await users.FindByEmailAsync(form.Email.Trim());
        if (user is { EmailConfirmed: true })
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            await mail.SendAsync(user.Email!, "Reset your Partnerly password", "Use this link to choose a new password.",
                Url.Action(nameof(Reset), new { email = user.Email, code = token })!);
        }
        return Notice(ResetSentMessage);
    }

    [HttpGet, AllowAnonymous] public IActionResult Reset(string email, string code) => View(new ResetForm { Email = email, Code = code });

    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Reset(ResetForm form)
    {
        if (!ModelState.IsValid) return View(form);
        if (!emailLimits.TryAcquire("reset", form.Email)) return TooManyRequests();
        var user = await users.FindByEmailAsync(form.Email.Trim());
        // Password policy errors are shown first and do not depend on whether the account exists.
        var policyErrors = new List<string>();
        foreach (var validator in users.PasswordValidators)
        {
            var check = await validator.ValidateAsync(users, user ?? new IdentityUser<Guid>(), form.Password);
            policyErrors.AddRange(check.Errors.Select(e => e.Description));
        }
        if (policyErrors.Count > 0)
        {
            foreach (var error in policyErrors.Distinct()) ModelState.AddModelError(nameof(form.Password), error);
            return View(form);
        }
        // Unknown email and bad/expired token produce the same message.
        if (user == null || !(await users.ResetPasswordAsync(user, form.Code, form.Password)).Succeeded)
            return Notice(ResetInvalidMessage);
        return Notice("Your password was updated. You can sign in.");
    }

    /// <summary>
    /// Development demo: signs in one of four seed accounts without a password. The client sends only the button name; the
    /// email is chosen here. Hidden and 404 unless Demo:Enabled (which startup refuses outside Development). Audited.
    /// </summary>
    [HttpPost, AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> Demo(DemoAccount account)
    {
        // Read on every request as well: Demo exists only in Development (startup refuses it elsewhere).
        if (!demo.Value.Enabled || !SignInClaims.DemoAllowed(configuration, environment)) return NotFound();
        if (!ModelState.IsValid || !Enum.IsDefined(account)) return BadRequest();
        var email = DemoAccounts.Email(account);
        if (!emailLimits.TryAcquire("demo", email)) return TooManyRequests();
        var user = await users.FindByEmailAsync(email);
        if (user == null || !await signIn.CanSignInAsync(user) || await users.IsLockedOutAsync(user))
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return Notice("This demo account is not available. Load the Development seed data first.");
        }
        var workspace = await actors.DefaultWorkspaceAsync(user.Id);
        // Same claims as a normal sign-in: the current workspace is the oldest active membership. The admin demo button also
        // carries the demo marker, which stands in for MFA only while Demo:Enabled in Development (re-checked per request).
        Claim[] method = account == DemoAccount.Admin ? [new Claim(SignInClaims.DemoType, SignInClaims.DemoAdmin)] : [];
        Claim[] claims = workspace is { } id ? [.. method, WorkspaceClaims.For(id)] : method;
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, claims);
        await accountAudit.RecordDemoSignInAsync(user.Id, workspace, Ip, account.ToString());
        if (workspace != null) return RedirectToAction("Index", "Workspace");
        var actor = await actors.ResolveAsync(user.Id, null, null, Ip, method.Length > 0 ? StaffSignIn.DemoBypass : StaffSignIn.Password);
        return actor.IsModerator ? RedirectToAction("Index", "Moderation") : RedirectToAction("Select", "Workspace");
    }

    [HttpPost, RequireSignedIn]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        reauth.Clear(HttpContext);
        return RedirectToAction("Index", "Home");
    }

    private IActionResult TooManyRequests()
    {
        Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return View("~/Views/Home/Status.cshtml", StatusCodes.Status429TooManyRequests);
    }

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    // Logged for alerting: the user id only (never the typed email), null when the email is unknown.
    private IActionResult LoginFailed(SignInForm form, Guid? userId = null, bool lockedOut = false)
    {
        log.LogWarning("Sign-in failed for user {UserId}; locked out: {LockedOut}", userId, lockedOut);
        ModelState.AddModelError("", LoginFailedMessage);
        return View(form);
    }

    private async Task SendConfirmation(IdentityUser<Guid> user)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        await mail.SendAsync(user.Email!, "Confirm your Partnerly email", "Confirm your email to activate your workspace.",
            Url.Action(nameof(Confirm), new { id = user.Id, code = token })!);
    }

    private IActionResult Notice(string text) => View("Notice", text);
}
