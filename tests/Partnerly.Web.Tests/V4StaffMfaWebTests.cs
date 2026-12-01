using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Tests;

/// <summary>Helpers for staff accounts: grant, TOTP codes (RFC 6238, as Identity's authenticator provider), enrolment.</summary>
internal static partial class Staff
{
    [GeneratedRegex("<code class=\"key\">([^<]+)</code>")]
    private static partial Regex KeyTag();
    [GeneratedRegex("<li><code>([^<]+)</code></li>")]
    private static partial Regex CodeTag();

    public static async Task<string> CreateAsync(WebApp app, PlatformRole role = PlatformRole.Moderator)
    {
        var email = $"staff{Guid.NewGuid():N}@example.test";
        var user = await app.CreateUserAsync(email);
        await using var scope = app.Services.CreateAsyncScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<PlatformAdminService>().GrantAsync(user, role, null)).Succeeded);
        return email;
    }

    public static string Totp(string key, int stepOffset = 0)
    {
        var secret = Base32(key.Replace(" ", "").ToUpperInvariant());
        var counter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30 + stepOffset;
        var bytes = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
        var hash = HMACSHA1.HashData(secret, bytes);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    private static byte[] Base32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text.TrimEnd('='))
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8) { output.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return [.. output];
    }

    public static async Task ConfirmPasswordAsync(HttpClient client, string returnUrl, string password = WebApp.Password)
    {
        var confirmed = await WebApp.PostForm(client, "/Security/Confirm", "/Security/Confirm",
            new Dictionary<string, string> { ["Password"] = password, ["ReturnUrl"] = returnUrl });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal(returnUrl, confirmed.Headers.Location!.ToString());
    }

    /// <summary>Enrols the signed-in account: re-authenticate, read the key, verify a code, read the recovery codes.</summary>
    public static async Task<(string Key, List<string> Codes)> EnrollAsync(HttpClient client)
    {
        var first = await client.GetAsync("/Security/Authenticator");
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.StartsWith("/Security/Confirm", first.Headers.Location!.ToString());
        await ConfirmPasswordAsync(client, "/Security/Authenticator");
        var page = await client.GetStringAsync("/Security/Authenticator");
        Pages.AssertCspSafe("/Security/Authenticator", page);
        Assert.Contains("src=\"data:image/png;base64,", page);
        var key = KeyTag().Match(page).Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(key));
        var enabled = await WebApp.PostForm(client, "/Security/Authenticator", "/Security/Authenticator",
            new Dictionary<string, string> { ["code"] = Totp(key), ["back"] = "/Security/Authenticator" });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Assert.Contains("no-store", enabled.Headers.CacheControl!.ToString());
        var codes = CodeTag().Matches(await enabled.Content.ReadAsStringAsync()).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(10, codes.Count);
        return (key, codes);
    }

    /// <summary>Password step of the sign-in; returns the client parked on the two-factor step.</summary>
    public static async Task<HttpClient> PasswordStepAsync(WebApp app, string email)
    {
        var client = app.Browser();
        var login = await WebApp.PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = email, ["Password"] = WebApp.Password });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.StartsWith("/Account/TwoFactor", login.Headers.Location!.ToString());
        return client;
    }

    public static Task<HttpResponseMessage> CodeAsync(HttpClient client, string code, bool recovery = false) =>
        WebApp.PostForm(client, recovery ? "/Account/TwoFactor?recovery=true" : "/Account/TwoFactor", "/Account/TwoFactor",
            new Dictionary<string, string> { ["Code"] = code, ["Recovery"] = recovery ? "true" : "false" });

    public static async Task<HttpClient> SignInWithMfaAsync(WebApp app, string email, string key)
    {
        var client = await PasswordStepAsync(app, email);
        var done = await CodeAsync(client, Totp(key));
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        return client;
    }

    /// <summary>
    /// Refused: access denied, or — since V4b E4 checks the security stamp on every request — signed out because the stamp
    /// rotated (two-factor turned on/off or reset, password change, suspension).
    /// </summary>
    public static bool Denied(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.Redirect && response.Headers.Location!.ToString() is var to
        && (to.Contains("/Account/AccessDenied") || to.Contains("/Account/Login"));
}

/// <summary>V4a D1 over HTTP: staff powers need an enrolled authenticator AND a two-factor sign-in, checked per request.</summary>
public sealed class V4StaffMfaWebTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public async Task Staff_without_mfa_are_blocked_and_a_password_only_session_stays_blocked()
    {
        var email = await Staff.CreateAsync(app);
        var before = await app.SignInAsync(email); // a password-only session that exists before enrolment
        Assert.True(Staff.Denied(await before.GetAsync("/Moderation")));
        Assert.Contains("Platform tools", await before.GetStringAsync("/Security"));

        var enrolling = await app.SignInAsync(email);
        var (key, _) = await Staff.EnrollAsync(enrolling);
        // The enrolling session proved password + code: it is upgraded in place.
        Assert.Equal(HttpStatusCode.OK, (await enrolling.GetAsync("/Moderation")).StatusCode);
        // The older session never used the authenticator: still blocked.
        Assert.True(Staff.Denied(await before.GetAsync("/Moderation")));

        // A new sign-in now stops after the password; a wrong code does not sign in; the right one does.
        var next = await Staff.PasswordStepAsync(app, email);
        Assert.Equal(HttpStatusCode.Redirect, (await next.GetAsync("/Moderation")).StatusCode);
        Assert.Contains("/Account/Login", (await next.GetAsync("/Moderation")).Headers.Location!.ToString());
        var wrong = await Staff.CodeAsync(next, "000000" == Staff.Totp(key) ? "111111" : "000000");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains(WebUtility.HtmlEncode(Partnerly.Web.Controllers.AccountController.TwoFactorFailedMessage), await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await Staff.CodeAsync(next, Staff.Totp(key))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await next.GetAsync("/Moderation")).StatusCode);

        // Workspace-less staff keep MFA across a security-stamp refresh: the claim is carried.
        var mfa = new ClaimsPrincipal(new ClaimsIdentity([SignInClaims.MfaClaim(), new Claim(SignInClaims.DemoType, "admin"), new Claim("x", "y")]));
        Assert.Equal(2, SignInClaims.Carried(mfa).Length);
    }

    [Fact]
    public async Task Turning_mfa_off_or_never_having_it_removes_staff_powers_on_the_next_request()
    {
        var email = await Staff.CreateAsync(app);
        var client = await app.SignInAsync(email);
        await Staff.EnrollAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Moderation")).StatusCode);
        // Turning it off needs a recent password (still fresh here) and immediately drops staff powers.
        var off = await WebApp.PostForm(client, "/Security", "/Security/Disable", new Dictionary<string, string> { ["back"] = "/Security" });
        Assert.Equal("/Security", off.Headers.Location!.ToString());
        Assert.True(Staff.Denied(await client.GetAsync("/Moderation")));
    }

    [Fact]
    public async Task Recovery_codes_work_once()
    {
        var email = await Staff.CreateAsync(app);
        var (_, codes) = await Staff.EnrollAsync(await app.SignInAsync(email));
        var first = await Staff.PasswordStepAsync(app, email);
        Assert.Equal(HttpStatusCode.Redirect, (await Staff.CodeAsync(first, codes[0], recovery: true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/Moderation")).StatusCode);

        var again = await Staff.PasswordStepAsync(app, email);
        Assert.Equal(HttpStatusCode.OK, (await Staff.CodeAsync(again, codes[0], recovery: true)).StatusCode); // form again, not signed in
        Assert.Contains("/Account/Login", (await again.GetAsync("/Moderation")).Headers.Location!.ToString());
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        Assert.Equal(9, await users.CountRecoveryCodesAsync((await users.FindByEmailAsync(email))!));
    }

    [Fact]
    public async Task Lockout_applies_to_authenticator_codes()
    {
        var email = await Staff.CreateAsync(app);
        var (key, _) = await Staff.EnrollAsync(await app.SignInAsync(email));
        var client = await Staff.PasswordStepAsync(app, email);
        var bad = Staff.Totp(key, stepOffset: 40); // a well-formed code far outside the accepted window
        for (var i = 0; i < 5; i++) await Staff.CodeAsync(client, bad);
        // Locked now: even the right code fails, and the password step refuses too.
        Assert.Equal(HttpStatusCode.OK, (await Staff.CodeAsync(client, Staff.Totp(key))).StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByEmailAsync(email))!));
        var login = await WebApp.PostForm(app.Browser(), "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = email, ["Password"] = WebApp.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Wrong_recovery_codes_count_towards_the_lockout()
    {
        var email = await Staff.CreateAsync(app);
        await Staff.EnrollAsync(await app.SignInAsync(email));
        var client = await Staff.PasswordStepAsync(app, email);
        for (var i = 0; i < 5; i++) await Staff.CodeAsync(client, $"wrong-{i}", recovery: true);
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByEmailAsync(email))!));
    }

    [Fact]
    public async Task Setting_up_needs_a_recent_password_and_a_wrong_password_is_refused()
    {
        var client = await app.SignInAsync((await app.CreateOwnerAsync(WorkspaceType.Brand)).Email);
        var refused = await WebApp.PostForm(client, "/Security/Confirm", "/Security/Confirm",
            new Dictionary<string, string> { ["Password"] = "Wrong-Password!1", ["ReturnUrl"] = "/Security/Authenticator" });
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains(Partnerly.Web.Controllers.SecurityController.ConfirmFailedMessage, await refused.Content.ReadAsStringAsync());
        Assert.StartsWith("/Security/Confirm", (await client.GetAsync("/Security/Authenticator")).Headers.Location!.ToString());
        // A POST without a recent password is not executed (no recovery codes, two-factor stays off).
        var post = await WebApp.PostForm(client, "/Security", "/Security/Authenticator", new Dictionary<string, string> { ["code"] = "123456", ["back"] = "/Security" });
        Assert.StartsWith("/Security/Confirm", post.Headers.Location!.ToString());
        // An open redirect through the confirmation page is not possible.
        var away = await WebApp.PostForm(client, "/Security/Confirm", "/Security/Confirm",
            new Dictionary<string, string> { ["Password"] = WebApp.Password, ["ReturnUrl"] = "https://evil.example/" });
        Assert.Equal("/Security", away.Headers.Location!.ToString());
    }
}

/// <summary>Low per-user limit: the two-factor step answers 429 after 3 attempts for the same account.</summary>
public sealed class TwoFactorLimitApp : WebApp
{
    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings) { ["RateLimiting:AuthPerEmail"] = "3" };
}

public sealed class V4TwoFactorRateLimitTests(TwoFactorLimitApp app) : IClassFixture<TwoFactorLimitApp>
{
    [Fact]
    public async Task Two_factor_attempts_are_rate_limited_per_account()
    {
        var email = await Staff.CreateAsync(app);
        await Staff.EnrollAsync(await app.SignInAsync(email));
        var client = await Staff.PasswordStepAsync(app, email);
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++) statuses.Add((await Staff.CodeAsync(client, $"00000{i}")).StatusCode);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, (HttpStatusCode)429], statuses);
    }
}

/// <summary>A seeded Development host whose clock the test controls (re-authentication expiry) and whose Demo switch it flips.</summary>
public sealed class StaffDemoApp : WebApp
{
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Seed:Enabled"] = "true", ["Seed:Password"] = SeededApp.SeedPassword, ["Demo:Enabled"] = "true"
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(Clock));
    }
}

public sealed class V4StaffDemoAndReauthTests(StaffDemoApp app) : IClassFixture<StaffDemoApp>
{
    [Fact]
    public async Task Demo_admin_skips_mfa_only_while_demo_is_enabled_in_development()
    {
        var demo = await Pages.DemoAsync(app, "Admin");
        Assert.Equal(HttpStatusCode.OK, (await demo.GetAsync("/Moderation")).StatusCode);
        var configuration = app.Services.GetRequiredService<IConfiguration>();
        try
        {
            configuration["Demo:Enabled"] = "false";
            // The same cookie is refused on the very next request once Demo is off.
            Assert.True(Staff.Denied(await demo.GetAsync("/Moderation")));
            Assert.Equal(HttpStatusCode.NotFound, (await WebApp.PostForm(app.Browser(), "/Account/Login", "/Account/Demo",
                new Dictionary<string, string> { ["account"] = "Admin" })).StatusCode);
        }
        finally { configuration["Demo:Enabled"] = "true"; }
        Assert.Equal(HttpStatusCode.OK, (await demo.GetAsync("/Moderation")).StatusCode);
        // Outside Development the marker never counts, whatever the switch says.
        var marked = new ClaimsPrincipal(new ClaimsIdentity([new Claim(SignInClaims.DemoType, SignInClaims.DemoAdmin)], "test"));
        Assert.Equal(StaffSignIn.Password, SignInClaims.Strength(marked, demoAllowed: false));
        Assert.Equal(StaffSignIn.DemoBypass, SignInClaims.Strength(marked, demoAllowed: true));
    }

    [Fact]
    public async Task A_password_confirmation_lasts_five_minutes()
    {
        var client = await app.SignInAsync((await app.CreateOwnerAsync(WorkspaceType.Creator)).Email);
        await Staff.ConfirmPasswordAsync(client, "/Security/Authenticator");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Security/Authenticator")).StatusCode);
        app.Clock.Advance(TimeSpan.FromMinutes(4));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Security/Authenticator")).StatusCode);
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.StartsWith("/Security/Confirm", (await client.GetAsync("/Security/Authenticator")).Headers.Location!.ToString());
        // The confirmation belongs to this browser and this user: another signed-in user gets nothing from it.
        var other = await app.SignInAsync((await app.CreateOwnerAsync(WorkspaceType.Brand)).Email);
        Assert.StartsWith("/Security/Confirm", (await other.GetAsync("/Security/Authenticator")).Headers.Location!.ToString());
    }
}
