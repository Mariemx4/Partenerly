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
    public async Task Admin_is_an_active_platform_admin_without_a_workspace()
    {
        var client = app.Browser();
        var login = await WebApp.PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = "admin@partnerly.example", ["Password"] = SeededApp.SeedPassword });
        Assert.Equal("/Moderation", login.Headers.Location!.ToString());
        var moderation = await client.GetStringAsync("/Moderation");
        Assert.Contains("Maison Bloom", moderation);
        var me = await client.GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Null(me!.Current);
        Assert.True(me.IsPlatformModerator);
        Assert.Contains("/Account/AccessDenied", (await client.GetAsync("/Campaigns")).Headers.Location!.ToString());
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
    public async Task Proposal_flow_apply_counter_accept_submit_complete_pay_review_works_end_to_end()
    {
        var ons = await app.SignInAsync("ons@partnerly.example", SeededApp.SeedPassword);
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        const string brief = "/Campaigns/Details/10370000-0000-4000-8000-000000000007";

        var applied = await WebApp.PostForm(ons, brief, brief.Replace("Details", "Apply"),
            new Dictionary<string, string> { ["Pitch"] = "A morning in the studio, twelve stills.", ["Fee"] = "850" });
        Assert.Equal(HttpStatusCode.Redirect, applied.StatusCode);
        var deal = applied.Headers.Location!.ToString();
        Assert.StartsWith("/Partnerships/Details/", deal);

        // Before acceptance the forms live on the proposal page; afterwards on the collaboration page (V1 screens).
        async Task<string> Revision(HttpClient client, string? page = null) =>
            Regex.Match(await client.GetStringAsync(page ?? deal), "name=\"revision\" value=\"(\\d+)\"").Groups[1].Value;
        async Task Post(HttpClient client, string action, Dictionary<string, string> fields)
        {
            var response = await WebApp.PostForm(client, deal, action, fields);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal(deal, response.Headers.Location!.ToString());
        }
        var id = deal.Split('/').Last();
        var collaboration = $"/Collaborations/Details/{id}";
        var payments = collaboration + "?tab=payments";

        await Post(kiln, $"/Partnerships/Counter/{id}", new() { ["revision"] = await Revision(kiln), ["Pitch"] = "Ten stills.", ["Fee"] = "780" });
        await Post(ons, $"/Partnerships/Change/{id}", new() { ["revision"] = await Revision(ons), ["next"] = "Accepted" });
        await Post(ons, $"/Partnerships/Change/{id}", new() { ["revision"] = await Revision(ons, collaboration), ["next"] = "Submitted", ["url"] = "https://example.test/lookbook" });
        await Post(kiln, $"/Partnerships/Change/{id}", new() { ["revision"] = await Revision(kiln, collaboration), ["next"] = "Completed" });
        await Post(kiln, $"/Records/Payment/{id}", new() { ["revision"] = await Revision(kiln, payments) });
        await Post(ons, $"/Records/Payment/{id}", new() { ["revision"] = await Revision(ons, payments) });
        await Post(ons, $"/Records/Review/{id}", new() { ["stars"] = "5", ["comment"] = "Clear brief, quick feedback." });

        var page = await kiln.GetStringAsync(deal);
        Assert.Contains("<span class=\"status\">Completed</span>", page);
        Assert.Contains("Confirmed · 780.000 TND", page);
        Assert.Contains("A partnership review was published.", page);
        var finance = await ons.GetStringAsync("/Records/Finance");
        Assert.Contains("780.000 TND", finance);
        // An unrelated workspace still cannot open it.
        Assert.Equal(HttpStatusCode.NotFound, (await (await app.SignInAsync("grain@partnerly.example", SeededApp.SeedPassword)).GetAsync(deal)).StatusCode);
    }
}
