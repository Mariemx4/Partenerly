using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Infrastructure;

namespace Partnerly.Web.Tests;

/// <summary>Development host that loads database/seed/catalog.json at startup.</summary>
public sealed class SeededApp : WebApp
{
    public const string SeedPassword = "PartnerlyLocal!26";

    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Seed:Enabled"] = "true", ["Seed:Password"] = SeedPassword
    };
}

public sealed class SeedAndFlowTests(SeededApp app) : IClassFixture<SeededApp>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static TheoryData<string, string, string> Accounts => new()
    {
        { "maison@partnerly.example", "Maison Bloom", "Brand" },
        { "lina@partnerly.example", "Lina Studio", "Creator" },
        { "kiln@partnerly.example", "Atelier Sable", "Brand" },
        { "grain@partnerly.example", "Grain Collective", "Agency" },
        { "ons@partnerly.example", "Ons Visuals", "Creator" },
    };

    [Theory, MemberData(nameof(Accounts))]
    public async Task Seed_accounts_sign_in_to_exactly_their_own_workspace(string email, string workspace, string type)
    {
        var client = await app.SignInAsync(email, SeededApp.SeedPassword);
        var me = await client.GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Equal(workspace, me!.Current!.Name);
        Assert.Equal(type, me.Current.Type.ToString());
        Assert.Equal("Owner", me.Current.Role);
        Assert.Single(me.Workspaces);
        Assert.False(me.IsPlatformModerator);
        // V1 frame: the side menu shows the current workspace name; the overview greets by first name.
        var overview = await client.GetStringAsync("/Workspace");
        Assert.Contains($"<b>{workspace}</b>", overview);
        Assert.Contains($", {workspace.Split(' ')[0]}.</h1>", overview);
    }

    [Fact]
    public async Task Only_the_two_partners_see_the_seeded_partnership()
    {
        const string partnership = "/Partnerships/Details/10370000-0000-4000-8000-000000000009";
        Assert.Equal(HttpStatusCode.OK, (await (await app.SignInAsync("maison@partnerly.example", SeededApp.SeedPassword)).GetAsync(partnership)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await app.SignInAsync("lina@partnerly.example", SeededApp.SeedPassword)).GetAsync(partnership)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword)).GetAsync(partnership)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await (await app.SignInAsync("ons@partnerly.example", SeededApp.SeedPassword)).GetAsync(partnership)).StatusCode);
    }

    [Fact]
    public async Task Admin_is_a_platform_admin_without_a_workspace_whose_powers_need_mfa()
    {
        // V4a D1: a password-only sign-in of the seeded admin lands on Security and gets no platform powers.
        var client = app.Browser();
        var login = await WebApp.PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = "admin@partnerly.example", ["Password"] = SeededApp.SeedPassword });
        Assert.Equal("/Security", login.Headers.Location!.ToString());
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/Moderation")).Headers.Location!.ToString());
        var me = await client.GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Null(me!.Current);
        Assert.False(me.IsPlatformModerator);
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/Campaigns")).Headers.Location!.ToString());

        // The Development demo button (Demo:Enabled) stands in for MFA, and still grants no workspace.
        var demo = await Pages.DemoAsync(app, "Admin");
        Assert.Contains("Maison Bloom", await demo.GetStringAsync("/Moderation"));
        Assert.True((await demo.GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json))!.IsPlatformModerator);
        Assert.Contains("/Account/AccessDenied", (await demo.GetAsync("/Campaigns")).Headers.Location!.ToString());
    }

    [Fact]
    public async Task Seeding_again_is_idempotent()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var catalog = Path.Combine(AppContext.BaseDirectory, "Seed", "catalog.json");
        await scope.ServiceProvider.GetRequiredService<SampleCatalog>().LoadAsync(catalog, SeededApp.SeedPassword);
        var me = await (await app.SignInAsync("grain@partnerly.example", SeededApp.SeedPassword))
            .GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Single(me!.Workspaces);
    }

    [Fact]
    public async Task Proposal_flow_apply_counter_accept_and_pay_works_end_to_end()
    {
        var ons = await app.SignInAsync("ons@partnerly.example", SeededApp.SeedPassword);
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        const string brief = "/Campaigns/Details/10370000-0000-4000-8000-000000000007";

        var applied = await WebApp.PostForm(ons, brief, brief.Replace("Details", "Apply"), Pages.Terms("850", message: "A morning in the studio, twelve stills."));
        Assert.Equal(HttpStatusCode.Redirect, applied.StatusCode);
        var deal = applied.Headers.Location!.ToString();
        Assert.StartsWith("/Partnerships/Details/", deal);
        var id = deal.Split('/').Last();
        var collaboration = $"/Collaborations/Details/{id}";
        var payments = collaboration + "?tab=payments";

        var kilnPage = await kiln.GetStringAsync(deal);
        var countered = await WebApp.PostForm(kiln, deal, $"/Partnerships/Counter/{id}", Pages.Terms("780", deposit: "40", message: "Ten stills.")
            .With(new() { ["revision"] = Pages.Revision(kilnPage), ["version"] = Pages.Version(kilnPage) }));
        Assert.Equal(deal, countered.Headers.Location!.ToString());
        var onsPage = await ons.GetStringAsync(deal);
        Assert.Contains("312.000 TND", onsPage); // 40 % deposit of 780
        var accepted = await WebApp.PostForm(ons, deal, $"/Partnerships/Accept/{id}", new Dictionary<string, string> { ["revision"] = Pages.Revision(onsPage), ["version"] = "2" });
        Assert.Equal(collaboration, accepted.Headers.Location!.ToString());

        // Deposit and balance: the brand reports each transfer, the creator confirms it.
        foreach (var _ in new[] { "deposit", "balance" })
        {
            var report = Pages.Form(await kiln.GetStringAsync(payments), "/Payments/Report/") ?? throw new Xunit.Sdk.XunitException("no report form");
            report.Fields["method"] = "BankTransfer";
            report.Fields["reference"] = "VIR-2026-001";
            report.Fields["transferredOn"] = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd");
            Assert.Equal(payments, (await WebApp.PostForm(kiln, payments, report.Action, report.Fields)).Headers.Location!.ToString());
            var confirm = Pages.Form(await ons.GetStringAsync(payments), "/Payments/Confirm/") ?? throw new Xunit.Sdk.XunitException("no confirm form");
            Assert.Equal(payments, (await WebApp.PostForm(ons, payments, confirm.Action, confirm.Fields)).Headers.Location!.ToString());
        }
        var page = await kiln.GetStringAsync(payments);
        Assert.True(Regex.Matches(page, "<span class=\"status\">Paid</span>").Count >= 2);
        Assert.Contains("312.000 TND", page);
        Assert.Contains("468.000 TND", page);
        var finance = await ons.GetStringAsync("/Records/Finance");
        Assert.Contains("780.000 TND", finance);
        // An unrelated workspace still cannot open it.
        var grain = await app.SignInAsync("grain@partnerly.example", SeededApp.SeedPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await grain.GetAsync(deal)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await grain.GetAsync(collaboration)).StatusCode);
    }
}
