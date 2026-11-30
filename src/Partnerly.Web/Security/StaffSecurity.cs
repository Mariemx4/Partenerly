using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Partnerly.Application;

namespace Partnerly.Web.Security;

/// <summary>
/// Claims that describe HOW the session signed in. They must survive every cookie re-issue (workspace switch, scope
/// switch, password change, security-stamp refresh), otherwise a staff session would silently lose or keep MFA.
/// </summary>
public static class SignInClaims
{
    /// <summary>ASP.NET Identity's authentication-method claim; "mfa" after a two-factor (authenticator or recovery code) sign-in.</summary>
    public const string AmrType = "amr";
    public const string Mfa = "mfa";
    /// <summary>Set only by the Development demo button for the admin account. Honoured only while Demo:Enabled in Development.</summary>
    public const string DemoType = "partnerly:demo";
    public const string DemoAdmin = "admin";

    public static Claim MfaClaim() => new(AmrType, Mfa);

    public static Claim[] Carried(ClaimsPrincipal? principal) => principal == null ? [] :
        principal.Claims.Where(c => (c.Type == AmrType && c.Value == Mfa) || (c.Type == DemoType && c.Value == DemoAdmin))
            .Select(c => new Claim(c.Type, c.Value)).ToArray();

    /// <summary>The demo bypass applies only when the app runs in Development with Demo:Enabled (read on every request).</summary>
    public static StaffSignIn Strength(ClaimsPrincipal principal, bool demoAllowed) =>
        principal.HasClaim(AmrType, Mfa) ? StaffSignIn.Mfa
        : demoAllowed && principal.HasClaim(DemoType, DemoAdmin) ? StaffSignIn.DemoBypass
        : StaffSignIn.Password;

    public static bool DemoAllowed(IConfiguration configuration, IWebHostEnvironment environment) =>
        environment.IsDevelopment() && configuration.GetValue<bool>("Demo:Enabled");
}

/// <summary>
/// "Confirm your password" for high-risk actions. A successful confirmation sets a separate HttpOnly, SameSite=Strict
/// cookie holding the user id and the confirmation time, protected (encrypted and signed) with Data Protection. It is
/// valid for <see cref="Window"/>; the time comes from <see cref="TimeProvider"/> so tests can move the clock.
/// </summary>
public sealed class Reauthentication(IDataProtectionProvider protection, TimeProvider clock, IWebHostEnvironment environment)
{
    public const string CookieName = "Partnerly.Reauth";
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private IDataProtector Protector => protection.CreateProtector("Partnerly.Reauthentication.v1");

    public void Grant(HttpContext context, Guid userId)
    {
        var now = clock.GetUtcNow();
        context.Response.Cookies.Append(CookieName, Protector.Protect($"{userId:N}|{now.UtcTicks.ToString(CultureInfo.InvariantCulture)}"), new CookieOptions
        {
            HttpOnly = true, IsEssential = true, Path = "/", SameSite = SameSiteMode.Strict, MaxAge = Window,
            Secure = !environment.IsDevelopment() || context.Request.IsHttps
        });
    }

    public void Clear(HttpContext context) => context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });

    public bool IsFresh(HttpContext context, Guid userId)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrEmpty(value)) return false;
        try
        {
            var parts = Protector.Unprotect(value).Split('|');
            if (parts.Length != 2 || parts[0] != userId.ToString("N") || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
                return false;
            var age = clock.GetUtcNow() - new DateTimeOffset(ticks, TimeSpan.Zero);
            return age >= TimeSpan.Zero && age <= Window;
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
    }
}

/// <summary>
/// Requires a password confirmation within the last 5 minutes. GET requests are sent to the confirmation page and come
/// back; a POST without it is not executed and goes to the confirmation page with the form's local "back" address.
/// The application service checks <see cref="ActorContext.Reauthenticated"/> again.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireRecentPasswordAttribute : Attribute, IAsyncActionFilter
{
    public const string Message = "Confirm your password to continue. This is asked again after 5 minutes.";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var actor = context.HttpContext.RequestServices.GetRequiredService<CurrentActor>().Actor;
        if (actor?.Reauthenticated == true)
        {
            await next();
            return;
        }
        var request = context.HttpContext.Request;
        string back;
        if (HttpMethods.IsGet(request.Method)) back = request.Path + request.QueryString;
        else
        {
            var posted = request.HasFormContentType ? request.Form["back"].ToString() : "";
            back = posted.StartsWith('/') && !posted.StartsWith("//", StringComparison.Ordinal) && !posted.StartsWith("/\\", StringComparison.Ordinal) ? posted : "/";
        }
        if (context.Controller is Controller controller) controller.TempData["Status"] = Message;
        context.Result = new RedirectToActionResult("Confirm", "Security", new { returnUrl = back });
    }
}
