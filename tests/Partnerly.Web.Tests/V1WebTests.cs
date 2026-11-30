using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Npgsql;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Seeded Development host with Demo:Enabled=false.</summary>
public sealed class DemoDisabledApp : WebApp
{
    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Seed:Enabled"] = "true", ["Seed:Password"] = SeededApp.SeedPassword, ["Demo:Enabled"] = "false"
    };
}

internal static partial class Pages
{
    [GeneratedRegex("<a\\b[^>]*\\bdata-nav=\"(?<key>[^\"]+)\"[^>]*>")]
    private static partial Regex NavLink();
    [GeneratedRegex("href=\"(?<href>[^\"]+)\"")]
    private static partial Regex Href();
    [GeneratedRegex("name=\"revision\" value=\"(\\d+)\"")]
    private static partial Regex RevisionField();

    /// <summary>Side-menu entries (key → href) of a rendered frame page.</summary>
    public static Dictionary<string, string> Menu(string html) => NavLink().Matches(html)
        .ToDictionary(m => m.Groups["key"].Value, m => WebUtility.HtmlDecode(Href().Match(m.Value).Groups["href"].Value));

    public static string Revision(string html) => RevisionField().Match(html).Groups[1].Value;

    [GeneratedRegex("<form\\b[^>]*\\baction=\"(?<action>[^\"]+)\"[^>]*>(?<body>.*?)</form>", RegexOptions.Singleline)]
    private static partial Regex FormTag();
    [GeneratedRegex("<input type=\"hidden\" name=\"(?<name>[^\"]+)\" value=\"(?<value>[^\"]*)\"")]
    private static partial Regex HiddenField();

    /// <summary>
    /// The first form whose action starts with <paramref name="actionPrefix"/>: its action and hidden fields (without the
    /// antiforgery token, which PostForm adds). Null when the page offers no such form.
    /// </summary>
    public static (string Action, Dictionary<string, string> Fields)? Form(string html, string actionPrefix, int skip = 0)
    {
        var form = FormTag().Matches(html).Where(m => WebUtility.HtmlDecode(m.Groups["action"].Value).StartsWith(actionPrefix, StringComparison.Ordinal))
            .Skip(skip).FirstOrDefault();
        if (form == null) return null;
        var fields = HiddenField().Matches(form.Groups["body"].Value).Where(m => m.Groups["name"].Value != "__RequestVerificationToken")
            .ToDictionary(m => m.Groups["name"].Value, m => WebUtility.HtmlDecode(m.Groups["value"].Value));
        return (WebUtility.HtmlDecode(form.Groups["action"].Value), fields);
    }

    [GeneratedRegex("name=\"version\" value=\"(\\d+)\"")]
    private static partial Regex VersionField();
    public static string Version(string html) => VersionField().Match(html).Groups[1].Value;

    /// <summary>The proposal dialog's fields: two deliverables, deposit, usage, revisions, dates relative to today (UTC).</summary>
    public static Dictionary<string, string> Terms(string fee, string deposit = "50", string revisions = "2", string message = "Hello")
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        string D(int days) => today.AddDays(days).ToString("yyyy-MM-dd");
        return new Dictionary<string, string>
        {
            ["Fee"] = fee, ["DepositPct"] = deposit, ["StartsOn"] = D(2), ["EndsOn"] = D(20), ["UsageRights"] = "Organic social", ["UsageDays"] = "90",
            ["RevisionLimit"] = revisions, ["Message"] = message,
            ["Deliverables[0].Type"] = "Reel", ["Deliverables[0].Platform"] = "Instagram", ["Deliverables[0].Quantity"] = "1", ["Deliverables[0].DueOn"] = D(10),
            ["Deliverables[1].Type"] = "Photo set", ["Deliverables[1].Platform"] = "Instagram", ["Deliverables[1].Quantity"] = "6", ["Deliverables[1].DueOn"] = D(12),
            ["Deliverables[2].Type"] = "", ["Deliverables[2].Platform"] = "Instagram", ["Deliverables[2].Quantity"] = "1", ["Deliverables[2].DueOn"] = "",
        };
    }

    public static Dictionary<string, string> With(this Dictionary<string, string> fields, Dictionary<string, string> more)
    {
        foreach (var (k, v) in more) fields[k] = v;
        return fields;
    }

    public static void AssertCspSafe(string path, string html)
    {
        Assert.False(Regex.IsMatch(html, @"<script(?![^>]*\bsrc=)"), $"inline script on {path}");
        Assert.False(html.Contains("<style", StringComparison.OrdinalIgnoreCase), $"<style> on {path}");
        Assert.False(Regex.IsMatch(html, @"\sstyle="), $"style attribute on {path}");
        Assert.False(Regex.IsMatch(html, @"\son[a-z]+="""), $"inline handler on {path}");
    }

    public static async Task<HttpClient> DemoAsync(WebApp app, string account)
    {
        var client = app.Browser();
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Demo", new Dictionary<string, string> { ["account"] = account });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return client;
    }
}

public sealed class V1MenuAndDemoTests(SeededApp app) : IClassFixture<SeededApp>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static TheoryData<string, string> Menus => new()
    {
        { "maison@partnerly.example", "overview discover campaigns proposals messages collaborations calendar finances reports relationships team access notifications profile settings future" },
        { "lina@partnerly.example", "overview discover campaigns proposals messages collaborations calendar finances reports relationships access notifications profile settings future" },
        { "grain@partnerly.example", "overview clients creators discover campaigns proposals messages collaborations calendar finances team reports notifications profile settings future" },
        { "admin@partnerly.example", "moderation users disputes agencies audit" },
    };

    [Theory, MemberData(nameof(Menus))]
    public async Task Menu_matches_workspace_type_and_every_entry_opens_a_csp_safe_page(string email, string expected)
    {
        // V4a D1: staff powers need MFA; the Development demo button stands in for it.
        var client = email.StartsWith("admin", StringComparison.Ordinal) ? await Pages.DemoAsync(app, "Admin") : await app.SignInAsync(email, SeededApp.SeedPassword);
        var start = email.StartsWith("admin", StringComparison.Ordinal) ? "/Moderation" : "/Workspace";
        var html = await client.GetStringAsync(start);
        var menu = Pages.Menu(html);
        Assert.Equal(expected.Split(' ').Order(), menu.Keys.Order());
        foreach (var (key, href) in menu)
        {
            Assert.StartsWith("/", href);
            var response = await client.GetAsync(href);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key} → {href} answered {(int)response.StatusCode}");
            Pages.AssertCspSafe(href, await response.Content.ReadAsStringAsync());
        }
    }

    [Theory]
    [InlineData("Brand", "/Workspace", "Maison Bloom")]
    [InlineData("Creator", "/Workspace", "Lina Studio")]
    [InlineData("Agency", "/Workspace", "Grain Collective")]
    [InlineData("Admin", "/Moderation", null)]
    public async Task Demo_buttons_sign_in_the_mapped_seed_account_and_are_audited(string account, string landing, string? workspace)
    {
        var client = app.Browser();
        var login = await client.GetStringAsync("/Account/Login");
        Assert.Contains("Try a demo account", login);
        Pages.AssertCspSafe("/Account/Login", login);
        var before = await AuditCount(account);
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Demo", new Dictionary<string, string> { ["account"] = account });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(landing, response.Headers.Location!.ToString());
        var me = await client.GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Equal(workspace, me!.Current?.Name);
        Assert.Equal(account == "Admin", me.IsPlatformModerator);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(landing)).StatusCode);
        Assert.Equal(before + 1, await AuditCount(account));
    }

    [Theory]
    [InlineData("Hacker")]
    [InlineData("99")]
    [InlineData("0")]
    [InlineData("")]
    public async Task Unknown_demo_accounts_are_rejected(string account)
    {
        var client = app.Browser();
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Demo", new Dictionary<string, string> { ["account"] = account });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/workspaces/me")).StatusCode);
    }

    [Fact]
    public async Task Demo_sign_in_requires_antiforgery_and_ignores_client_supplied_emails()
    {
        var client = app.Browser();
        var noToken = await client.PostAsync("/Account/Demo", new FormUrlEncodedContent(new Dictionary<string, string> { ["account"] = "Brand" }));
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/workspaces/me")).StatusCode);
        // Extra fields are not part of the contract: the server picks the email from the enum.
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Demo",
            new Dictionary<string, string> { ["account"] = "Creator", ["email"] = "kiln@partnerly.example", ["userId"] = Guid.NewGuid().ToString() });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var me = await client.GetFromJsonAsync<MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Equal("Lina Studio", me!.Current!.Name);
    }

    [Fact]
    public async Task Landing_page_tabs_work_without_javascript_and_stay_csp_safe()
    {
        var client = app.Browser();
        foreach (var path in new[] { "/", "/?audience=Creator&step=2&plan=Agency&billing=year", "/?audience=Nope&step=99" })
        {
            var html = await client.GetStringAsync(path);
            Pages.AssertCspSafe(path, html);
            Assert.Contains("Good things", html);
        }
        Assert.Contains("BUILT FOR CREATORS", await client.GetStringAsync("/?audience=Creator"));
        Assert.Contains("299 DT / month", await client.GetStringAsync("/?plan=Agency"));
        Assert.Contains("2990 DT / year", await client.GetStringAsync("/?plan=Agency&billing=year"));
        foreach (var path in new[] { "/js/navigation.js", "/js/dialogs.js" })
        {
            var script = await client.GetStringAsync(path);
            Assert.DoesNotContain("innerHTML", script);
            Assert.DoesNotContain("insertAdjacentHTML", script);
            Assert.DoesNotContain("eval(", script);
        }
    }

    private async Task<long> AuditCount(string account)
    {
        await using var conn = new NpgsqlConnection(app.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("""SELECT count(*) FROM "AuditEntries" WHERE "Action" = 'demo.sign_in' AND "Details" = @d""", conn);
        cmd.Parameters.AddWithValue("d", "account=" + account);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}

public sealed class V1DemoDisabledTests(DemoDisabledApp app) : IClassFixture<DemoDisabledApp>
{
    [Fact]
    public async Task Demo_section_is_hidden_and_the_action_is_404_when_disabled()
    {
        var client = app.Browser();
        var login = await client.GetStringAsync("/Account/Login");
        Assert.DoesNotContain("Try a demo account", login);
        Assert.DoesNotContain("/Account/Demo", login);
        Assert.DoesNotContain("/Account/Demo", await client.GetStringAsync("/"));
        var response = await WebApp.PostForm(client, "/Account/Login", "/Account/Demo", new Dictionary<string, string> { ["account"] = "Brand" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

/// <summary>Menus for narrow roles on a fresh (non-seeded) host.</summary>
public sealed class V1RoleMenuTests(WebApp app) : IClassFixture<WebApp>
{
    [Theory]
    [InlineData("finance", "overview finances notifications settings future")]
    [InlineData("viewer", "overview discover campaigns proposals collaborations calendar reports relationships notifications settings future")]
    [InlineData("content_manager", "overview discover messages collaborations calendar reports relationships notifications settings future")]
    [InlineData("marketing_manager", "overview discover campaigns proposals messages collaborations calendar reports relationships notifications settings future")]
    public async Task Brand_staff_see_only_what_their_role_allows(string role, string expected)
    {
        var (_, workspace, _) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var email = await app.AddMemberAsync(workspace, WorkspaceType.Brand, role);
        var client = await app.SignInAsync(email);
        // The member's oldest membership is the brand workspace.
        var menu = Pages.Menu(await client.GetStringAsync("/Workspace"));
        Assert.Equal(expected.Split(' ').Order(), menu.Keys.Order());
        foreach (var (key, href) in menu)
            Assert.True((await client.GetAsync(href)).StatusCode == HttpStatusCode.OK, $"{role}: {key} → {href}");
    }

    [Fact]
    public void Every_menu_item_of_every_predefined_role_is_backed_by_a_held_permission()
    {
        foreach (var role in RoleCatalog.Roles)
        {
            var actor = new ActorContext(Guid.NewGuid(), Guid.NewGuid(), role.WorkspaceType, Guid.NewGuid(), role.Code,
                role.Permissions.ToHashSet(), null, null);
            foreach (var item in Navigation.Menu.For(actor).SelectMany(g => g.Items))
                Assert.True(item.Permission == null || actor.Has(item.Permission), $"{role.WorkspaceType}/{role.Code}: {item.Key}");
            foreach (var shortcut in Navigation.Menu.Shortcuts(actor))
                Assert.True(shortcut.Item.Permission == null || actor.Has(shortcut.Item.Permission), $"{role.WorkspaceType}/{role.Code}: bottom {shortcut.Item.Key}");
        }
    }
}

/// <summary>The V1 definition of done, over HTTP with the demo buttons, plus the cross-workspace and concurrency checks.</summary>
public sealed class V1LoopTests(SeededApp app) : IClassFixture<SeededApp>
{
    private static string Deadline => DateTime.UtcNow.Date.AddDays(12).ToString("yyyy-MM-dd");

    private static async Task<string> CreateCampaign(HttpClient brand, string title, bool publish)
    {
        var response = await WebApp.PostForm(brand, "/Campaigns/Create", "/Campaigns/Create", new Dictionary<string, string>
        {
            ["Title"] = title, ["Brief"] = "Three morning stills and one reel.", ["Budget"] = "900", ["Deadline"] = Deadline,
            ["Publish"] = publish ? "true" : "false"
        });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith("/Campaigns/Details/", location);
        return location;
    }

    private static async Task Post(HttpClient client, string formPage, string action, Dictionary<string, string> fields, string expectedLocation)
    {
        var response = await WebApp.PostForm(client, formPage, action, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expectedLocation, response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Brand_publishes_creator_applies_brand_counters_creator_accepts_they_talk_and_both_see_the_collaboration()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var creator = await Pages.DemoAsync(app, "Creator");
        var title = "V1 loop " + Guid.NewGuid().ToString("N")[..6];

        var campaign = await CreateCampaign(brand, title, publish: true);
        Assert.Contains(title, await creator.GetStringAsync("/Campaigns"));
        var applied = await WebApp.PostForm(creator, campaign, campaign.Replace("Details", "Apply"),
            Pages.Terms("700", message: "Golden-hour stills."));
        Assert.Equal(HttpStatusCode.Redirect, applied.StatusCode);
        var deal = applied.Headers.Location!.ToString();
        var id = deal.Split('/').Last();
        Assert.Contains("Awaiting your response", await brand.GetStringAsync("/Partnerships?filter=Received"));

        var first = await brand.GetStringAsync(deal);
        await Post(brand, deal, $"/Partnerships/Counter/{id}", Pages.Terms("640", message: "Two stills, one reel.")
            .With(new() { ["revision"] = Pages.Revision(first), ["version"] = Pages.Version(first) }), deal);
        // The brand made the latest offer (version 2), so it cannot accept it.
        var brandPage = await brand.GetStringAsync(deal);
        Assert.Contains("Version 2", brandPage);
        Assert.DoesNotContain("Accept agreement", brandPage);
        await Post(brand, deal, $"/Partnerships/Accept/{id}", new() { ["revision"] = Pages.Revision(brandPage), ["version"] = "2" }, deal);
        var afterRefusal = await brand.GetStringAsync(deal);
        Assert.Contains("The author of an offer cannot accept it.", afterRefusal);
        Assert.Contains("Awaiting partner response", afterRefusal);
        Assert.Contains("Awaiting your response", await creator.GetStringAsync("/Partnerships?filter=Received"));
        var creatorPage = await creator.GetStringAsync(deal);
        Pages.AssertCspSafe(deal, creatorPage);
        // Accepting the superseded version 1 is a conflict; version 2 opens the collaboration.
        await Post(creator, deal, $"/Partnerships/Accept/{id}", new() { ["revision"] = Pages.Revision(creatorPage), ["version"] = "1" }, deal);
        Assert.Contains("A newer version of these terms exists.", await creator.GetStringAsync(deal));
        var accepted = await WebApp.PostForm(creator, deal, $"/Partnerships/Accept/{id}", new Dictionary<string, string> { ["revision"] = Pages.Revision(creatorPage), ["version"] = "2" });
        Assert.Equal($"/Collaborations/Details/{id}", accepted.Headers.Location!.ToString());

        var thread = $"/Messages/Thread/{id}";
        await Post(creator, thread, $"/Partnerships/Message/{id}", new() { ["body"] = "Hello from Lina", ["from"] = "Messages" }, thread);
        Assert.Contains("Hello from Lina", await brand.GetStringAsync(thread));
        await Post(brand, thread, $"/Partnerships/Message/{id}", new() { ["body"] = "Welcome aboard", ["from"] = "Messages" }, thread);
        var creatorThread = await creator.GetStringAsync(thread);
        Assert.Contains("Welcome aboard", creatorThread);
        Assert.Contains("bubble mine", creatorThread);
        Pages.AssertCspSafe(thread, creatorThread);

        foreach (var client in new[] { brand, creator })
        {
            Assert.Contains(title, await client.GetStringAsync("/Collaborations"));
            var detail = await client.GetStringAsync($"/Collaborations/Details/{id}");
            Assert.Contains("640.000 TND", detail);
            Assert.Contains("In progress", detail);
            Pages.AssertCspSafe("/Collaborations/Details", detail);
        }

        // Another brand and another creator see none of it.
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        var ons = await app.SignInAsync("ons@partnerly.example", SeededApp.SeedPassword);
        foreach (var outsider in new[] { kiln, ons })
        foreach (var path in new[] { deal, thread, $"/Collaborations/Details/{id}" })
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(path)).StatusCode);
        Assert.DoesNotContain(title, await kiln.GetStringAsync("/Messages"));
        var forged = await WebApp.PostForm(kiln, "/Messages", $"/Partnerships/Message/{id}", new Dictionary<string, string> { ["body"] = "Injected", ["from"] = "Messages" });
        Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
    }

    [Fact]
    public async Task Drafts_are_invisible_to_other_workspaces_until_published()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var title = "Draft " + Guid.NewGuid().ToString("N")[..6];
        var draft = await CreateCampaign(brand, title, publish: false);
        var id = draft.Split('/').Last();
        Assert.Contains(title, await brand.GetStringAsync("/Campaigns?status=Draft"));

        var creator = await Pages.DemoAsync(app, "Creator");
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync(draft)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await kiln.GetAsync(draft)).StatusCode);
        Assert.DoesNotContain(title, await creator.GetStringAsync("/Campaigns"));
        var apply = await WebApp.PostForm(creator, "/Campaigns", $"/Campaigns/Apply/{id}", Pages.Terms("1"));
        Assert.Equal(HttpStatusCode.NotFound, apply.StatusCode);
        // A malformed form to an invisible brief is still a 404, not a validation message.
        apply = await WebApp.PostForm(creator, "/Campaigns", $"/Campaigns/Apply/{id}", new Dictionary<string, string> { ["Fee"] = "abc" });
        Assert.Equal(HttpStatusCode.NotFound, apply.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await kiln.GetAsync($"/Campaigns/Edit/{id}")).StatusCode);

        await Post(brand, draft, $"/Campaigns/Publish/{id}", new() { ["revision"] = Pages.Revision(await brand.GetStringAsync(draft)) }, draft);
        Assert.Equal(HttpStatusCode.OK, (await creator.GetAsync(draft)).StatusCode);
    }

    [Fact]
    public async Task Stale_campaign_edit_is_rejected_with_a_conflict_message()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var campaign = await CreateCampaign(brand, "Edit me " + Guid.NewGuid().ToString("N")[..6], publish: true);
        var id = campaign.Split('/').Last();
        var edit = $"/Campaigns/Edit/{id}";
        var revision = Pages.Revision(await brand.GetStringAsync(edit));
        var fields = new Dictionary<string, string> { ["revision"] = revision, ["Title"] = "Edited once", ["Brief"] = "New brief.", ["Budget"] = "950", ["Deadline"] = Deadline };
        await Post(brand, edit, edit, fields, campaign);
        Assert.Contains("Campaign updated.", await brand.GetStringAsync(campaign));
        await Post(brand, edit, edit, new(fields) { ["Title"] = "Edited twice" }, campaign);
        var page = await brand.GetStringAsync(campaign);
        Assert.Contains("Someone else changed this campaign", page);
        Assert.Contains("Edited once", page);
        Assert.DoesNotContain("Edited twice", page);

        // Another brand cannot edit, publish or close it (404), and a creator lacks campaign.update (403 → access denied).
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await WebApp.PostForm(kiln, "/Campaigns", edit, new Dictionary<string, string>(fields) { ["Title"] = "Hijack" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await WebApp.PostForm(kiln, "/Campaigns", $"/Campaigns/Close/{id}", new Dictionary<string, string>())).StatusCode);
        var creator = await Pages.DemoAsync(app, "Creator");
        var denied = await WebApp.PostForm(creator, "/Campaigns", $"/Campaigns/Close/{id}", new Dictionary<string, string>());
        Assert.Contains("/Account/AccessDenied", denied.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Brand_sends_a_proposal_from_a_creator_profile_and_can_withdraw_it_but_not_accept_it()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var campaign = await CreateCampaign(brand, "Direct " + Guid.NewGuid().ToString("N")[..6], publish: true);
        var campaignId = campaign.Split('/').Last();
        const string ons = "10370000-0000-4000-8000-000000000005";
        var profile = $"/Discover/Details/{ons}";
        var profileHtml = await brand.GetStringAsync(profile);
        Assert.Contains("Send proposal", profileHtml);
        Pages.AssertCspSafe(profile, profileHtml);
        var sent = await WebApp.PostForm(brand, profile, "/Partnerships/Propose",
            Pages.Terms("1100", message: "A studio day.").With(new() { ["CampaignId"] = campaignId, ["CreatorId"] = ons }));
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        var deal = sent.Headers.Location!.ToString();
        var id = deal.Split('/').Last();

        var onsClient = await app.SignInAsync("ons@partnerly.example", SeededApp.SeedPassword);
        var onsPage = await onsClient.GetStringAsync(deal);
        Assert.Contains("Accept agreement", onsPage);
        Assert.DoesNotContain("value=\"Withdrawn\"", onsPage);
        // Ons cannot withdraw the brand's offer.
        await Post(onsClient, deal, $"/Partnerships/Change/{id}", new() { ["revision"] = Pages.Revision(onsPage), ["next"] = "Withdrawn" }, deal);

        var brandPage = await brand.GetStringAsync(deal);
        Assert.DoesNotContain("Accept agreement", brandPage);
        Assert.Contains("value=\"Withdrawn\"", brandPage);
        await Post(brand, deal, $"/Partnerships/Change/{id}", new() { ["revision"] = Pages.Revision(brandPage), ["next"] = "Withdrawn" }, deal);
        Assert.Contains("Withdrawn", await onsClient.GetStringAsync("/Partnerships?filter=Declined"));

        // A proposal to a workspace that is not a public creator is not found.
        const string atelierSable = "10370000-0000-4000-8000-000000000003"; // a brand, not a creator
        var wrong = await WebApp.PostForm(brand, profile, "/Partnerships/Propose",
            Pages.Terms("1").With(new() { ["CampaignId"] = campaignId, ["CreatorId"] = atelierSable }));
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        // A creator cannot send owner proposals (no proposal on a campaign it does not own).
        var creator = await Pages.DemoAsync(app, "Creator");
        var forged = await WebApp.PostForm(creator, "/Partnerships", "/Partnerships/Propose",
            Pages.Terms("1").With(new() { ["CampaignId"] = campaignId, ["CreatorId"] = ons }));
        Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
    }

    [Fact]
    public async Task Creator_sees_open_campaigns_only_and_its_own_proposals()
    {
        var creator = await Pages.DemoAsync(app, "Creator");
        var page = await creator.GetStringAsync("/Campaigns");
        Assert.Contains("Opportunities.", page);
        Assert.DoesNotContain("+ New campaign", page);
        Assert.DoesNotContain("status=Draft", page);
        var proposals = await creator.GetStringAsync("/Partnerships");
        Assert.DoesNotContain("Ons Visuals", proposals);
        Assert.Equal(HttpStatusCode.OK, (await creator.GetAsync("/Discover")).StatusCode);
        Assert.Contains("Discover brands.", await creator.GetStringAsync("/Discover"));
    }
}
