using System.Net;
using System.Text.RegularExpressions;

namespace Partnerly.Web.Tests;

/// <summary>
/// The V3 definition of done over HTTP with the demo buttons (seeded Development host): the agency works for Maison Bloom
/// under a mandate, an offer waits for the brand's approval, Lina accepts, the agency fee goes report → confirm, and the
/// brand's revocation denies the agency on its very next request while the brand keeps the whole history.
/// </summary>
public sealed class V3DoneTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Maison = "10370000-0000-4000-8000-000000000001";
    private const string Lina = "10370000-0000-4000-8000-000000000002";

    private static (string Action, Dictionary<string, string> Fields) Form(string html, string prefix) =>
        Pages.Form(html, prefix) ?? throw new Xunit.Sdk.XunitException($"no form {prefix}");

    private static Task<HttpResponseMessage> Scope(HttpClient agency, string clientId) =>
        WebApp.PostForm(agency, "/Workspace", "/Workspace/Scope", new Dictionary<string, string> { ["clientId"] = clientId });

    [Fact]
    public async Task Agency_acts_for_brand_under_mandate_fee_flow_and_revocation()
    {
        var agency = await Pages.DemoAsync(app, "Agency");
        var brand = await Pages.DemoAsync(app, "Brand");
        var lina = await Pages.DemoAsync(app, "Creator");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Seed: Grain acts for Maison Bloom and represents Ons Visuals; the account manager is assigned to Maison only.
        var clients = await agency.GetStringAsync("/Clients");
        Assert.Contains("Maison Bloom", clients);
        Assert.Contains("Ons Visuals", await agency.GetStringAsync("/Creators"));
        var sarah = await app.SignInAsync("sarah@partnerly.example", SeededApp.SeedPassword);
        var sarahClients = await sarah.GetStringAsync("/Clients");
        Assert.Contains("Maison Bloom", sarahClients);
        Assert.DoesNotContain("Ons Visuals", sarahClients);

        // The agency proposes new terms (adding finance); the brand authorizes them on its Agency access page.
        var mandate = Regex.Match(await agency.GetStringAsync("/Finances"), "name=\"mandateId\">.*?<option value=\"([0-9a-f-]{36})\">Maison Bloom</option>",
            RegexOptions.Singleline).Groups[1].Value;
        Assert.NotEmpty(mandate);
        var permissions = await agency.GetStringAsync($"/Clients/Details/{mandate}?tab=permissions");
        var change = Form(permissions, $"/Clients/RequestChanges/{mandate}");
        var terms = new List<KeyValuePair<string, string>>(change.Fields.Where(f => f.Key != "requiresApproval").Select(f => new KeyValuePair<string, string>(f.Key, f.Value)))
        {
            new("__RequestVerificationToken", await WebApp.AntiforgeryToken(agency, $"/Clients/Details/{mandate}?tab=permissions")),
            new("capabilities", "campaigns"), new("capabilities", "proposals"), new("capabilities", "messages"), new("capabilities", "finance"),
            new("requiresApproval", "true"), new("startsOn", today.ToString("yyyy-MM-dd")),
        };
        Assert.Equal(HttpStatusCode.Redirect, (await agency.PostAsync(change.Action, new FormUrlEncodedContent(terms))).StatusCode);
        var answer = Form(await brand.GetStringAsync("/Access"), "/Access/Answer/");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, "/Access", answer.Action,
            new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" })).StatusCode);
        Assert.Contains("<small>Finance</small><b>Granted</b>", await agency.GetStringAsync($"/Clients/Details/{mandate}?tab=permissions"));

        // Acting for Maison Bloom: a published campaign and an offer to Lina, prepared by the agency.
        Assert.Equal(HttpStatusCode.Redirect, (await Scope(agency, Maison)).StatusCode);
        var campaign = await WebApp.PostForm(agency, "/Campaigns/Create", "/Campaigns/Create", new Dictionary<string, string>
        {
            ["Title"] = "Spring glow edit", ["Brief"] = "Three reels on the new serum.", ["Budget"] = "2400",
            ["Deadline"] = today.AddDays(14).ToString("yyyy-MM-dd"), ["Publish"] = "true"
        });
        Assert.Equal(HttpStatusCode.Redirect, campaign.StatusCode);
        var campaignId = campaign.Headers.Location!.ToString().Split('/').Last();
        var proposed = await WebApp.PostForm(agency, $"/Discover/Details/{Lina}", "/Partnerships/Propose",
            Pages.Terms("1200", message: "Prepared by Grain for Maison Bloom.").With(new() { ["CampaignId"] = campaignId, ["CreatorId"] = Lina }));
        Assert.Equal(HttpStatusCode.Redirect, proposed.StatusCode);
        var deal = proposed.Headers.Location!.ToString();
        var id = deal.Split('/').Last();
        var agencyDeal = await agency.GetStringAsync(deal);
        Assert.True(agencyDeal.Contains("Client approval"), deal + " :: " + Regex.Match(agencyDeal, "<main.{0,1500}", RegexOptions.Singleline).Value);
        Assert.Equal(HttpStatusCode.NotFound, (await lina.GetAsync(deal)).StatusCode); // not sent until the brand approves

        // The brand approves sending; Lina accepts.
        var approve = Form(await brand.GetStringAsync(deal), $"/Partnerships/Approve/{id}");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, deal, approve.Action,
            new Dictionary<string, string>(approve.Fields) { ["approve"] = "true" })).StatusCode);
        var linaPage = await lina.GetStringAsync(deal);
        var accepted = await WebApp.PostForm(lina, deal, $"/Partnerships/Accept/{id}",
            new Dictionary<string, string> { ["revision"] = Pages.Revision(linaPage), ["version"] = Pages.Version(linaPage) });
        Assert.Equal($"/Collaborations/Details/{id}", accepted.Headers.Location!.ToString());

        // The agency records its fee (agency revenue, separate from Lina's fee); the brand reports it; the agency confirms.
        Assert.Equal(HttpStatusCode.Redirect, (await Scope(agency, "")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Finances", "/Finances/Record", new Dictionary<string, string>
        {
            ["mandateId"] = mandate, ["kind"] = "ServiceFee", ["title"] = "Spring campaign management", ["amount"] = "450",
            ["dueOn"] = today.AddDays(15).ToString("yyyy-MM-dd")
        })).StatusCode);
        var report = Form(await brand.GetStringAsync("/Records/Finance?tab=agency"), "/Finances/Report/");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, "/Records/Finance?tab=agency", report.Action,
            new Dictionary<string, string>(report.Fields) { ["method"] = "BankTransfer", ["reference"] = "MB-450", ["transferredOn"] = today.ToString("yyyy-MM-dd") })).StatusCode);
        var confirm = Form(await agency.GetStringAsync("/Finances?tab=fees"), "/Finances/Confirm/");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Finances?tab=fees", confirm.Action, confirm.Fields)).StatusCode);
        var brandFees = await brand.GetStringAsync("/Records/Finance?tab=agency");
        Assert.Contains("Spring campaign management", brandFees);
        Assert.Contains("Paid", brandFees);

        // The brand revokes: the agency's very next request for Maison Bloom's records is 404, and the scope is gone.
        Assert.Equal(HttpStatusCode.Redirect, (await Scope(agency, Maison)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await agency.GetAsync(deal)).StatusCode);
        var revoke = Form(await brand.GetStringAsync("/Access"), "/Access/Revoke/");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, "/Access", revoke.Action,
            new Dictionary<string, string>(revoke.Fields) { ["confirm"] = "true" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync(deal)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync($"/Collaborations/Details/{id}")).StatusCode);
        // The published brief stays public in the directory, but editing it is the brand's alone again.
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync($"/Campaigns/Edit/{campaignId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Scope(agency, Maison)).StatusCode);
        Assert.DoesNotContain($"value=\"{Maison}\"", await sarah.GetStringAsync("/Workspace")); // no longer in the scope selector

        // History stays with the brand (and with Lina); the agency keeps its own fee record.
        Assert.Equal(HttpStatusCode.OK, (await brand.GetAsync(deal)).StatusCode);
        Assert.Contains("Spring glow edit", await brand.GetStringAsync($"/Collaborations/Details/{id}"));
        Assert.Contains("Paid", await brand.GetStringAsync("/Records/Finance?tab=agency"));
        Assert.Equal(HttpStatusCode.OK, (await lina.GetAsync($"/Collaborations/Details/{id}")).StatusCode);
        Assert.Contains("Spring campaign management", await agency.GetStringAsync("/Finances?tab=fees"));

        // Every agency menu item is a real page (no "Soon") and renders without inline script or style.
        var home = await agency.GetStringAsync("/Workspace");
        foreach (var path in new[] { "/Workspace", "/Clients", "/Creators", "/Discover", "/Campaigns", "/Partnerships", "/Messages", "/Collaborations",
                     "/Records/Calendar", "/Finances", "/Members", "/Reports", "/Workspace/Profile", "/Settings" })
        {
            Assert.Contains($"href=\"{path}\"", home);
            var page = await agency.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Pages.AssertCspSafe(path, await page.Content.ReadAsStringAsync());
        }
        Assert.DoesNotContain("href=\"/Soon/Reports\"", home);
    }
}
