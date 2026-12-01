using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Partnerly.Web.Security;

namespace Partnerly.Web.Tests;

public sealed class ConfigurationTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Partnerly.Web";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static IConfiguration Config(IDictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    private static Dictionary<string, string?> Valid() => ProductionApp.RequiredSettings("Host=db;Database=partnerly;Username=app;Password=strong-secret");

    [Fact]
    public void Complete_production_configuration_passes()
    {
        Assert.Empty(StartupChecks.Problems(Config(Valid()), new Env("Production")));
    }

    [Theory]
    [InlineData("Seed:Enabled", "true")]
    [InlineData("Demo:Enabled", "true")]
    [InlineData("ConnectionStrings:Partnerly", null)]
    [InlineData("ConnectionStrings:Partnerly", "Host=db;Username=partnerly;Password=local-partnerly")]
    [InlineData("Mail:Host", null)]
    [InlineData("Mail:Username", null)]
    [InlineData("Files:Scanner:Mode", "development-allow")]
    [InlineData("Files:Scanner:Host", null)]
    [InlineData("Mail:Password", null)]
    [InlineData("Mail:EnableSsl", "false")]
    [InlineData("Mail:Origin", "http://partnerly.test")]
    [InlineData("DataProtection:CertificatePath", null)]
    [InlineData("DataProtection:CertificatePassword", null)]
    [InlineData("DataProtection:KeysPath", null)]
    [InlineData("AllowedHosts", "*")]
    [InlineData("Files:Root", null)]
    public void Production_refuses_unsafe_or_incomplete_configuration(string key, string? value)
    {
        var settings = Valid();
        settings[key] = value;
        var problems = StartupChecks.Problems(Config(settings), new Env("Production"));
        Assert.Single(problems);
        Assert.Contains(key, problems[0]);
        Assert.DoesNotContain("strong-secret", problems[0]);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Uploads_are_never_stored_under_wwwroot(string environment)
    {
        var settings = Valid();
        settings["Files:Root"] = Path.Combine(AppContext.BaseDirectory, "wwwroot", "uploads");
        Assert.Contains("Files:Root must be outside wwwroot.", StartupChecks.Problems(Config(settings), new Env(environment)));
        settings["Files:Root"] = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Assert.Contains("Files:Root must be outside wwwroot.", StartupChecks.Problems(Config(settings), new Env(environment)));
        settings["Files:MaxVideoBytes"] = "999999999999";
        Assert.Contains(StartupChecks.Problems(Config(settings), new Env(environment)), p => p.StartsWith("Files size limits"));
    }

    [Fact]
    public void Upload_caps_must_fit_within_the_virus_scanner_limit()
    {
        // 110 MB is allowed by the request limit (120 MB) but above clamd's 100 MB stream limit: it could never be scanned.
        var settings = Valid();
        settings["Files:MaxVideoBytes"] = (110L * 1024 * 1024).ToString();
        Assert.Contains(StartupChecks.Problems(Config(settings), new Env("Production")), p => p.Contains("Files:Scanner:MaxStreamBytes"));
        // Raising the scanner limit (with clamd's StreamMaxLength) to match makes it valid again.
        settings["Files:Scanner:MaxStreamBytes"] = (120L * 1024 * 1024).ToString();
        Assert.Empty(StartupChecks.Problems(Config(settings), new Env("Production")));
    }

    [Fact]
    public void Development_is_not_checked()
    {
        Assert.Empty(StartupChecks.Problems(Config(new Dictionary<string, string?> { ["Seed:Enabled"] = "true" }), new Env("Development")));
    }

    [Theory]
    [InlineData("Seed:Enabled")]
    [InlineData("Demo:Enabled")]
    public void Production_host_with_seed_or_demo_enabled_refuses_to_start(string flag)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            foreach (var (key, value) in Valid()) builder.UseSetting(key, value);
            builder.UseSetting(flag, "true");
        });
        var error = Assert.ThrowsAny<Exception>(() => factory.Server);
        Assert.Contains(flag, error.ToString());
    }

    [Fact]
    public void Committed_appsettings_contain_no_secrets_and_disable_seed_and_demo()
    {
        var root = HeaderTests.SolutionRoot();
        var baseline = new ConfigurationBuilder().AddJsonFile(Path.Combine(root, "src", "Partnerly.Web", "appsettings.json")).Build();
        Assert.True(string.IsNullOrEmpty(baseline.GetConnectionString("Partnerly")));
        Assert.False(baseline.GetValue<bool>("Seed:Enabled"));
        Assert.False(baseline.GetValue<bool>("Demo:Enabled"));
        Assert.Null(baseline["Seed:Password"]);
        Assert.DoesNotContain("Password=", File.ReadAllText(Path.Combine(root, "src", "Partnerly.Web", "appsettings.json")));
        var development = new ConfigurationBuilder().AddJsonFile(Path.Combine(root, "src", "Partnerly.Web", "appsettings.Development.json")).Build();
        Assert.True(development.GetValue<bool>("Demo:Enabled"));
    }
}

public sealed class DemoFlagTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public void Demo_flag_is_on_in_development()
    {
        Assert.True(app.Services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled);
    }

    [Fact]
    public async Task Health_endpoint_reports_status_without_data()
    {
        var response = await app.Browser().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}

public sealed class ProductionFlagTests(ProductionApp app) : IClassFixture<ProductionApp>
{
    [Fact]
    public void Demo_flag_is_off_by_default()
    {
        Assert.False(app.Services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled);
    }

    [Fact]
    public async Task Health_endpoint_answers_over_plain_http_inside_the_container()
    {
        var client = app.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://partnerly.test") });
        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
