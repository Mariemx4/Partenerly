using System.Net;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Infrastructure;
using Partnerly.Web.Controllers;
using Partnerly.Web.Security;
using Partnerly.Web.Services;

if (args is ["--healthcheck"]) return await StartupChecks.ProbeAsync();

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
var configuration = builder.Configuration;
var development = builder.Environment.IsDevelopment();
// Docker secrets: each file in /run/secrets is a setting (file name = key, "__" = section separator).
var secretsDirectory = Environment.GetEnvironmentVariable("PARTNERLY_SECRETS_DIR") ?? "/run/secrets";
if (Directory.Exists(secretsDirectory))
    configuration.AddKeyPerFile(source =>
    {
        source.FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(secretsDirectory);
        source.Optional = true;
        source.IgnoreCondition = name => name.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase);
    });
// V4b E4: `dotnet Partnerly.Web.dll migrate` is the one-off migration step. It runs with the OWNER connection string and
// grants the runtime role (Database:RuntimeRole) row access only; the web app itself then runs as that role.
if (args is ["migrate"])
    return await DatabaseRoles.MigrateAsync(configuration.GetConnectionString("Partnerly")!, configuration["Database:RuntimeRole"],
        configuration["Database:RuntimePassword"], Console.Out);
StartupChecks.Enforce(configuration, builder.Environment);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

services.AddPartnerlyInfrastructure(sp => sp.GetRequiredService<IConfiguration>().GetConnectionString("Partnerly"));
// Uploads live outside wwwroot (Files:Root; a Docker volume in compose). Startup refuses a root inside the web root.
services.AddPartnerlyFileStore(UploadLimits.Root(configuration, builder.Environment));
services.AddSingleton(UploadLimits.From(configuration));
// Current legal document versions. Raising one asks every signed-in person to accept it before continuing.
services.AddSingleton(new LegalVersions(configuration["Legal:TermsVersion"] ?? "2026-12-01", configuration["Legal:PrivacyVersion"] ?? "2026-12-01"));
// Plans: off by default (everyone on the internal Launch plan, no limits) until pricing is approved.
services.AddSingleton(new PlanSettings(configuration.GetValue<bool>("Plans:Enforce"), configuration.GetValue<bool>("Plans:AllowUnpublished")));
services.AddPartnerlyApplication();

// Identity: unique confirmed email, 10+ character passwords, lockout after 5 failures for 15 minutes.
services.AddIdentity<IdentityUser<Guid>, IdentityRole<Guid>>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedEmail = true;
    options.Password.RequiredLength = 10;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
}).AddEntityFrameworkStores<PartnerlyDbContext>().AddDefaultTokenProviders();

services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
    // API callers get status codes, not login redirects.
    options.Events.OnRedirectToLogin = context => ApiAware(context, StatusCodes.Status401Unauthorized);
    options.Events.OnRedirectToAccessDenied = context => ApiAware(context, StatusCodes.Status403Forbidden);
});
services.AddAntiforgery(options =>
{
    options.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
services.Configure<SecurityStampValidatorOptions>(options =>
{
    // V4b E4: the security stamp is checked against the database on EVERY request, so a password or email change, an MFA
    // reset, a suspension or an account deletion (which all rotate the stamp) ends every other session immediately.
    // Revoked memberships do not rotate it: they lose that one workspace on the very next request through ActorResolver.
    options.ValidationInterval = TimeSpan.Zero;
    // The refresh must keep the current-workspace and client-scope claims; both are re-checked on every request anyway.
    options.OnRefreshingPrincipal = context =>
    {
        var workspace = context.CurrentPrincipal?.FindFirst(WorkspaceClaims.Type);
        var scope = context.CurrentPrincipal?.FindFirst(WorkspaceClaims.ScopeType);
        if (context.NewPrincipal?.Identity is ClaimsIdentity identity)
        {
            if (workspace != null) identity.AddClaim(new Claim(WorkspaceClaims.Type, workspace.Value));
            if (scope != null) identity.AddClaim(new Claim(WorkspaceClaims.ScopeType, scope.Value));
            // How the session signed in (amr=mfa) must survive the refresh, or staff would lose MFA every 5 minutes.
            identity.AddClaims(SignInClaims.Carried(context.CurrentPrincipal));
        }
        return Task.CompletedTask;
    };
});

// Data protection keys (cookies, antiforgery, Identity tokens) persist across restarts; in Production they are encrypted at rest.
var dataProtection = services.AddDataProtection().SetApplicationName("Partnerly");
if (configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath) dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
if (configuration["DataProtection:CertificatePath"] is { Length: > 0 } certificatePath)
    dataProtection.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(certificatePath, configuration["DataProtection:CertificatePassword"]));

// Behind a reverse proxy: trust X-Forwarded-For/Proto only from configured proxies or networks.
services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var proxy in configuration.GetSection("ReverseProxy:KnownProxies").Get<string[]>() ?? [])
        options.KnownProxies.Add(IPAddress.Parse(proxy));
    foreach (var network in configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>() ?? [])
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
});
services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

services.AddScoped<CurrentActor>();
services.AddScoped<WorkspaceSwitcher>();
services.AddSingleton<Reauthentication>();
services.AddHttpContextAccessor();
services.AddSingleton<IAuthorizationPolicyProvider, PartnerlyPolicyProvider>();
services.AddScoped<IAuthorizationHandler, ActorRequirementHandler>();
services.AddAuthorization(options =>
{
    // Deny by default: any endpoint without an explicit attribute still requires a signed-in user.
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});
services.AddPartnerlyRateLimits(configuration);
services.Configure<DemoOptions>(configuration.GetSection("Demo"));
services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
services.AddScoped<IAccountMail, AccountMail>();
// V4b E3: notification emails leave through the outbox after the business change committed.
services.AddHostedService<NotificationEmailSender>();
// V4b E4: uploads stay "pending" until ClamAV (compose service) says clean; only clean files are ever served.
services.AddPartnerlyMalwareScanning(configuration);
services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
// Razor still encodes every HTML-significant character; this only stops non-Latin text (·, é, Arabic) becoming numeric entities.
services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(options =>
    options.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));

builder.Services.AddHostedService<MandateExpiryWorker>();
var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
    // Development (and tests) migrate at startup; elsewhere the runtime role cannot, and the migrate step does it.
    if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup")) await db.Database.MigrateAsync();
    if (args is ["grant-moderator", var email])
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        var user = await users.FindByEmailAsync(email);
        if (user is not { EmailConfirmed: true }) throw new InvalidOperationException("A confirmed account is required.");
        var granted = await scope.ServiceProvider.GetRequiredService<PlatformAdminService>().GrantAsync(user.Id, PlatformRole.Moderator, null);
        if (!granted.Succeeded) throw new InvalidOperationException(granted.Message);
        Console.WriteLine("Moderation access granted. It applies from the next request.");
        return 0;
    }
    // The draft plan catalog (proposed-plans.md, unpublished) exists only in Development.
    if (app.Environment.IsDevelopment()) await ProposedPlans.EnsureAsync(db);
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Seed:Enabled"))
        await scope.ServiceProvider.GetRequiredService<SampleCatalog>().LoadAsync(
            Path.Combine(AppContext.BaseDirectory, "Seed", "catalog.json"), app.Configuration["Seed:Password"]!);
}

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
if (!app.Environment.IsDevelopment())
{
    // Generic error page; the exception is logged server-side with the request's trace id (shown to the user as a reference).
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
    // The container health probe calls http://127.0.0.1/health from inside the container.
    app.UseWhen(context => !context.Request.Path.StartsWithSegments("/health"), branch => branch.UseHttpsRedirection());
}
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/Home/Status/{0}"));
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<ActorContextMiddleware>();
app.UseMiddleware<TermsGateMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.MapHealthChecks("/health").AllowAnonymous();
await app.RunAsync();
return 0;

static Task ApiAware(RedirectContext<CookieAuthenticationOptions> context, int status)
{
    if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = status;
    else context.Response.Redirect(context.RedirectUri);
    return Task.CompletedTask;
}

public partial class Program;
