using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Domain;
using Partnerly.Infrastructure;
using Partnerly.Web.Models;
using Partnerly.Web.Services;

namespace Partnerly.Web.Controllers;

public sealed class AccountController(UserManager<IdentityUser<Guid>> users, SignInManager<IdentityUser<Guid>> signIn,
    PartnerlyDbContext db, AccountMail mail) : Controller
{
    [HttpGet] public IActionResult Register() => View(new RegisterForm());

    [HttpPost]
    public async Task<IActionResult> Register(RegisterForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var user = new IdentityUser<Guid> { Id = Guid.NewGuid(), Email = form.Email.Trim(), UserName = form.Email.Trim() };
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await users.CreateAsync(user, form.Password);
        if (!result.Succeeded) { AddErrors(result); return View(form); }
        db.Profiles.Add(new Profile { Id = user.Id, Name = form.Name.Trim(), Kind = form.Kind, Listed = false });
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await SendConfirmation(user);
        return Notice("Open the confirmation email to activate your workspace.");
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Notice("Your account does not have access to this action.");
    }

    [HttpGet] public IActionResult Login() => View(new LoginForm());

    [HttpPost]
    public async Task<IActionResult> Login(LoginForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var result = await signIn.PasswordSignInAsync(form.Email.Trim(), form.Password, false, lockoutOnFailure: true);
        if (result.Succeeded) return RedirectToAction("Index", "Workspace");
        ModelState.AddModelError("", "Sign-in failed. Check your details and confirm your email before signing in.");
        return View(form);
    }

    [HttpGet]
    public async Task<IActionResult> Confirm(Guid id, string code)
    {
        var user = await users.FindByIdAsync(id.ToString());
        var ok = user != null && code != null && (await users.ConfirmEmailAsync(user, code)).Succeeded;
        return Notice(ok ? "Your email is confirmed. You can sign in." : "This confirmation link is invalid or expired.");
    }

    [HttpGet] public IActionResult Resend() => View("Email", new EmailForm());

    [HttpPost]
    public async Task<IActionResult> Resend(EmailForm form)
    {
        if (!ModelState.IsValid) return View("Email", form);
        var user = await users.FindByEmailAsync(form.Email.Trim());
        if (user is { EmailConfirmed: false }) await SendConfirmation(user);
        return Notice("If the account needs confirmation, a new link is on its way.");
    }

    [HttpGet] public IActionResult Forgot() => View("Email", new EmailForm());

    [HttpPost]
    public async Task<IActionResult> Forgot(EmailForm form)
    {
        if (!ModelState.IsValid) return View("Email", form);
        var user = await users.FindByEmailAsync(form.Email.Trim());
        if (user is { EmailConfirmed: true })
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            await mail.SendAsync(user.Email!, "Reset your Partnerly password", Url.Action(nameof(Reset), new { email = user.Email, code = token })!);
        }
        return Notice("If the account is eligible, a reset link is on its way.");
    }

    [HttpGet] public IActionResult Reset(string email, string code) => View(new ResetForm { Email = email, Code = code });

    [HttpPost]
    public async Task<IActionResult> Reset(ResetForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var user = await users.FindByEmailAsync(form.Email.Trim());
        if (user == null) return Notice("This reset link is invalid.");
        var result = await users.ResetPasswordAsync(user, form.Code, form.Password);
        if (!result.Succeeded) { AddErrors(result); return View(form); }
        return Notice("Your password was updated. You can sign in.");
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Logout()
    {
        await signIn.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    private async Task SendConfirmation(IdentityUser<Guid> user)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        await mail.SendAsync(user.Email!, "Confirm your Partnerly email", Url.Action(nameof(Confirm), new { id = user.Id, code = token })!);
    }

    private IActionResult Notice(string text) => View("Notice", text);

    private void AddErrors(IdentityResult result)
    {
        foreach (var error in result.Errors) ModelState.AddModelError("", error.Description);
    }
}
