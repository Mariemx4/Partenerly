using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Partnerly.Domain;
using Partnerly.Web.Controllers;
using Partnerly.Web.Security;

namespace Partnerly.Web.Tests;

public sealed class HeaderTests(WebApp app) : IClassFixture<WebApp>
{
    [Theory]
    [InlineData("/")]
    [InlineData("/Discover")]
    [InlineData("/css/site.css")]
    [InlineData("/does-not-exist")]
    [InlineData("/api/v1/workspaces/me")]
    public async Task Security_headers_are_on_every_response(string path)
    {
        var response = await app.Browser().GetAsync(path);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("camera=(), microphone=(), geolocation=()", response.Headers.GetValues("Permissions-Policy").Single());
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Pages_contain_no_inline_scripts_styles_or_handlers()
    {
        // Rendered output matters: tag helpers (e.g. asp-validation-summary) can emit inline styles the CSP would block.
        static void AssertCspSafe(string path, string html)
        {
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(html, @"<script(?![^>]*\bsrc=)"), $"inline script on {path}");
            Assert.False(html.Contains("<style", StringComparison.OrdinalIgnoreCase), $"<style> on {path}");
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(html, @"\sstyle="), $"style attribute on {path}");
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(html, @"\son[a-z]+="""), $"inline handler on {path}");
        }
        var anonymous = app.Browser();
        foreach (var path in new[] { "/", "/Discover", "/Account/Login", "/Account/Register", "/Account/Forgot", "/Account/Resend", "/Account/Reset?email=a&code=b" })
            AssertCspSafe(path, await anonymous.GetStringAsync(path));
        // A form posted back with errors renders the error summary.
        var invalid = await WebApp.PostForm(anonymous, "/Account/Register", "/Account/Register", new Dictionary<string, string> { ["Email"] = "not-an-email" });
        AssertCspSafe("/Account/Register (errors)", await invalid.Content.ReadAsStringAsync());

        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var owner = await app.SignInAsync(email);
        foreach (var path in new[] { "/Workspace", "/Workspace/Profile", "/Workspace/Select", "/Workspace/Notifications", "/Campaigns", "/Campaigns/Create",
                     "/Partnerships", "/Records/Calendar", "/Records/Finance", "/Access", "/Members" })
        {
            var response = await owner.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertCspSafe(path, await response.Content.ReadAsStringAsync());
        }

        var views = Directory.GetFiles(Path.Combine(SolutionRoot(), "src", "Partnerly.Web", "Views"), "*.cshtml", SearchOption.AllDirectories);
        foreach (var view in views)
        {
            var source = File.ReadAllText(view);
            Assert.DoesNotContain("Html.Raw", source);
            Assert.DoesNotContain("asp-validation-summary", source);
            Assert.DoesNotMatch(@"\sstyle=""", source);
            Assert.DoesNotMatch(@"<script(?![^>]*\bsrc=)", source);
            Assert.DoesNotMatch(@"\son(click|load|submit|change|input|error)=", source);
        }
        Assert.DoesNotContain("innerHTML", File.ReadAllText(Path.Combine(SolutionRoot(), "src", "Partnerly.Web", "wwwroot", "js", "navigation.js")));
    }

    [Fact]
    public async Task Auth_cookie_is_http_only_and_lax()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = app.Browser();
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = email, ["Password"] = WebApp.Password });
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".AspNetCore.Identity.Application", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Locked_out_account_cannot_sign_in_even_with_the_right_password()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var client = app.Browser();
        for (var i = 0; i < 5; i++)
            await WebApp.PostForm(client, "/Account/Login", "/Account/Login", new Dictionary<string, string> { ["Email"] = email, ["Password"] = "Wrong-Password!" + i });
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = email, ["Password"] = WebApp.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // form shown again, no sign-in redirect
        Assert.Contains(WebUtility.HtmlEncode(AccountController.LoginFailedMessage), await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith(".AspNetCore.Identity.Application=C", StringComparison.Ordinal)));
    }

    internal static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Partnerly.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}

/// <summary>Low limits so the 429 responses can be observed.</summary>
public sealed class RateLimitedApp : WebApp
{
    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["RateLimiting:AuthPerIp"] = "6", ["RateLimiting:AuthPerEmail"] = "3", ["RateLimiting:ApiPerUser"] = "3",
        ["RateLimiting:InvitationsPerUser"] = "1000"
    };
}

public sealed class RateLimitTests(RateLimitedApp app) : IClassFixture<RateLimitedApp>
{
    [Fact]
    public async Task Auth_endpoints_return_429_per_email_and_per_ip()
    {
        var client = app.Browser();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            statuses.Add((await WebApp.PostForm(client, "/Account/Forgot", "/Account/Forgot",
                new Dictionary<string, string> { ["Email"] = "same@example.test" })).StatusCode);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, (HttpStatusCode)429], statuses);

        // Different emails still hit the per-IP window (6 per minute in this host).
        var perIp = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
            perIp.Add((await WebApp.PostForm(client, "/Account/Resend", "/Account/Resend",
                new Dictionary<string, string> { ["Email"] = $"other{i}@example.test" })).StatusCode);
        Assert.Contains((HttpStatusCode)429, perIp);
    }

    [Fact]
    public async Task Api_prefix_is_rate_limited()
    {
        var client = app.Browser();
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++) statuses.Add((await client.GetAsync("/api/v1/workspaces/me")).StatusCode);
        Assert.Contains((HttpStatusCode)429, statuses);
    }
}

/// <summary>Production configuration: secrets come from settings (environment variables in real deployments).</summary>
public sealed class ProductionApp : WebApp
{
    private static readonly string CertificatePath = CreateCertificate();
    protected override string EnvironmentName => "Production";

    private readonly string role = "prod_" + Guid.NewGuid().ToString("N")[..10];
    private readonly string rolePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    private string? connectionString;

    /// <summary>Everything a Production start needs; tests remove or flip one entry to prove the start is refused.</summary>
    public static Dictionary<string, string?> RequiredSettings(string connection) => new()
    {
        ["ConnectionStrings:Partnerly"] = connection,
        ["https_port"] = "443",
        ["AllowedHosts"] = "partnerly.test",
        ["Mail:Host"] = "smtp.invalid", ["Mail:Origin"] = "https://partnerly.test",
        ["Files:Scanner:Mode"] = "clamav", ["Files:Scanner:Host"] = "clamav.invalid",
        ["Mail:Username"] = "relay-user", ["Mail:Password"] = "relay-secret", ["Mail:EnableSsl"] = "true",
        ["DataProtection:KeysPath"] = Path.Combine(Path.GetTempPath(), "partnerly-test-keys-" + Guid.NewGuid().ToString("N")),
        ["DataProtection:CertificatePath"] = CertificatePath, ["DataProtection:CertificatePassword"] = "test-only",
        ["Seed:Enabled"] = "false", ["Demo:Enabled"] = "false",
        ["Files:Root"] = Path.Combine(Path.GetTempPath(), "partnerly-test-files-" + Guid.NewGuid().ToString("N"))
    };

    protected override IDictionary<string, string?> Settings
    {
        get
        {
            var settings = new Dictionary<string, string?>(base.Settings);
            foreach (var (key, value) in RequiredSettings(connectionString!)) settings[key] = value;
            // This throwaway host owns its database and migrates it itself (real deployments use the migrate step).
            settings["Database:MigrateOnStartup"] = "true";
            return settings;
        }
    }

    /// <summary>Production refuses the development database password, so this host connects as a throwaway role.</summary>
    protected override async Task BeforeStartAsync()
    {
        var database = new Npgsql.NpgsqlConnectionStringBuilder(Db.ConnectionString).Database;
        await Sql($"CREATE ROLE \"{role}\" LOGIN PASSWORD '{rolePassword}'; ALTER DATABASE \"{database}\" OWNER TO \"{role}\";");
        connectionString = new Npgsql.NpgsqlConnectionStringBuilder(Db.ConnectionString) { Username = role, Password = rolePassword }.ConnectionString;
    }

    protected override Task AfterStopAsync() => Sql($"DROP ROLE IF EXISTS \"{role}\";");

    private static async Task Sql(string sql)
    {
        await using var conn = new Npgsql.NpgsqlConnection(Partnerly.Application.Tests.TestDb.ServerConnection);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string CreateCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=partnerly-test-dataprotection", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(Path.GetTempPath(), $"partnerly-test-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, "test-only"));
        return path;
    }
}

public sealed class ProductionTests(ProductionApp app) : IClassFixture<ProductionApp>
{
    private HttpClient Client() => app.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("https://partnerly.test") });

    [Fact]
    public async Task Http_is_redirected_to_https()
    {
        var client = app.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://partnerly.test") });
        var response = await client.GetAsync("/Discover");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal("https://partnerly.test/Discover", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Https_responses_carry_hsts()
    {
        var response = await Client().GetAsync("/Discover");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("max-age=31536000", response.Headers.GetValues("Strict-Transport-Security").Single());
    }

    [Fact]
    public async Task Errors_show_the_generic_page_without_details()
    {
        var response = await Client().GetAsync($"/Discover/Details/{Guid.NewGuid()}");
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("find that page", html);
        Assert.DoesNotContain("Exception", html);
        Assert.DoesNotContain("   at ", html);
    }

    [Fact]
    public async Task Auth_cookie_is_secure_in_production()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var response = await WebApp.PostForm(Client(), "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = email, ["Password"] = WebApp.Password });
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".AspNetCore.Identity.Application", StringComparison.Ordinal));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }
}
