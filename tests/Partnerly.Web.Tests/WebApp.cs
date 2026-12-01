using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Application.Tests;
using Partnerly.Domain;
using Partnerly.Web.Services;

namespace Partnerly.Web.Tests;

public sealed class CapturedMail : IAccountMail
{
    public ConcurrentQueue<(string To, string Subject, string Body, string Path)> Sent { get; } = new();

    public Task SendAsync(string address, string subject, string body, string path)
    {
        Sent.Enqueue((address, subject, body, path));
        return Task.CompletedTask;
    }
}

/// <summary>The real application (Program) on an in-memory server, backed by a throwaway PostgreSQL database.</summary>
public class WebApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Test-Password!26";
    public TestDb Db { get; } = new() { Migrate = false };
    public CapturedMail Mail { get; } = new();
    protected virtual string EnvironmentName => "Development";
    /// <summary>False: real SMTP to the compose Mailpit (V4b E3 end-to-end mail test).</summary>
    protected virtual bool CaptureMail => true;
    /// <summary>Generous limits by default: every test client shares one in-memory "IP".</summary>
    protected virtual IDictionary<string, string?> Settings => new Dictionary<string, string?>
    {
        ["RateLimiting:AuthPerIp"] = "100000", ["RateLimiting:AuthPerEmail"] = "1000",
        ["RateLimiting:InvitationsPerUser"] = "1000", ["RateLimiting:ApiPerUser"] = "100000", ["RateLimiting:UploadsPerUser"] = "100000",
        ["Files:MaxOtherBytes"] = "32768", ["Files:MaxVideoBytes"] = "65536", ["Files:MaxFilesPerUpload"] = "3"
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("ConnectionStrings:Partnerly", Db.ConnectionString);
        builder.UseSetting("Seed:Enabled", "false");
        builder.UseSetting("Files:Root", Db.FilesRoot);
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
        if (CaptureMail) builder.ConfigureTestServices(services => services.AddSingleton<IAccountMail>(Mail));
    }

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        await BeforeStartAsync();
        _ = Server; // starts the host, which applies migrations
    }

    protected virtual Task BeforeStartAsync() => Task.CompletedTask;
    protected virtual Task AfterStopAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Db.DisposeAsync();
        await AfterStopAsync();
    }

    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false, HandleCookies = true, BaseAddress = new Uri("https://localhost")
    });

    public async Task<Guid> CreateUserAsync(string email, bool confirmed = true)
    {
        await using var scope = Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
        var user = new IdentityUser<Guid> { Id = Guid.NewGuid(), Email = email, UserName = email, EmailConfirmed = confirmed };
        var result = await users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join(" ", result.Errors.Select(e => e.Description)));
        // As at registration: the current terms and privacy versions are accepted (V4b E1).
        await scope.ServiceProvider.GetRequiredService<AccountService>().AcceptCurrentAsync(user.Id, null);
        return user.Id;
    }

    public async Task<(Guid User, Guid Workspace, string Email)> CreateOwnerAsync(WorkspaceType type, string? name = null)
    {
        var email = $"{type.ToString().ToLowerInvariant()}{Guid.NewGuid():N}@example.test";
        var user = await CreateUserAsync(email);
        await using var scope = Services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<OnboardingService>()
            .CreateWorkspaceAsync(user, new NewWorkspaceRequest(name ?? $"{type} {Guid.NewGuid():N}"[..20], type), null);
        Assert.True(created.Succeeded);
        return (user, created.Value, email);
    }

    public async Task<string> AddMemberAsync(Guid workspace, WorkspaceType type, string role)
    {
        var email = $"{role}{Guid.NewGuid():N}@example.test";
        var user = await CreateUserAsync(email);
        await Db.AddMemberAsync(user, workspace, type, role);
        return email;
    }

    public static async Task<string> AntiforgeryToken(HttpClient client, string formPath)
    {
        var html = await client.GetStringAsync(formPath);
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
        Assert.True(match.Success, $"No antiforgery token on {formPath}");
        return match.Groups[1].Value;
    }

    public static async Task<HttpResponseMessage> PostForm(HttpClient client, string formPath, string action, IDictionary<string, string> fields)
    {
        var token = await AntiforgeryToken(client, formPath);
        var all = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        return await client.PostAsync(action, new FormUrlEncodedContent(all));
    }

    public async Task<HttpClient> SignInAsync(string email, string? password = null)
    {
        var client = Browser();
        var response = await PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = email, ["Password"] = password ?? Password });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }
}
