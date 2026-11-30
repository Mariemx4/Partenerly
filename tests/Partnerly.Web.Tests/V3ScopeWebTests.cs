using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step C2 over HTTP: the agency scope selector, client-owned records, a forged scope, and revocation on the next request.</summary>
public sealed class V3ScopeWebTests(WebApp app) : IClassFixture<WebApp>
{
    private static async Task AuthorizeAsync(HttpClient agency, HttpClient brand, string brandEmail)
    {
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", await WebApp.AntiforgeryToken(agency, "/Clients")), new("email", brandEmail),
            new("requiresApproval", "false"), new("startsOn", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd")),
            new("capabilities", "campaigns"), new("capabilities", "proposals"),
        };
        Assert.Equal(HttpStatusCode.Redirect, (await agency.PostAsync("/Clients/Invite", new FormUrlEncodedContent(fields))).StatusCode);
        var answer = Pages.Form(await brand.GetStringAsync("/Access"), "/Access/Answer/") ?? throw new Xunit.Sdk.XunitException("no answer form");
        await WebApp.PostForm(brand, "/Access", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" });
    }

    [Fact]
    public async Task Scope_selector_client_records_forged_scope_and_revocation()
    {
        var (_, _, agencyEmail) = await app.CreateOwnerAsync(WorkspaceType.Agency, "Scope Agency");
        var (_, brandId, brandEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Scope Brand");
        var (_, otherBrand, _) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Other Brand");
        var agency = await app.SignInAsync(agencyEmail);
        var brand = await app.SignInAsync(brandEmail);
        await AuthorizeAsync(agency, brand, brandEmail);

        var home = await agency.GetStringAsync("/Workspace");
        Pages.AssertCspSafe("/Workspace", home);
        Assert.Contains("All client workspaces", home);
        Assert.Contains($"value=\"{brandId}\"", home);

        // A client the agency has no mandate for: 404, and the scope stays unchanged.
        var forged = await WebApp.PostForm(agency, "/Workspace", "/Workspace/Scope", new Dictionary<string, string> { ["clientId"] = otherBrand.ToString() });
        Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Workspace", "/Workspace/Scope", new Dictionary<string, string> { ["clientId"] = brandId.ToString() })).StatusCode);
        Assert.Contains("Scope Brand · via Scope Agency", await agency.GetStringAsync("/Campaigns"));

        // The campaign the agency creates in client scope belongs to the brand.
        var created = await WebApp.PostForm(agency, "/Campaigns/Create", "/Campaigns/Create", new Dictionary<string, string>
        {
            ["Title"] = "Delegated brief", ["Brief"] = "Prepared by the agency.", ["Budget"] = "1500",
            ["Deadline"] = DateTime.UtcNow.Date.AddDays(10).ToString("yyyy-MM-dd"), ["Publish"] = "false"
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var campaign = created.Headers.Location!.ToString();
        Assert.Contains("Delegated brief", await brand.GetStringAsync("/Campaigns"));
        var edit = campaign.Replace("/Campaigns/Details/", "/Campaigns/Edit/");
        Assert.Equal(HttpStatusCode.OK, (await agency.GetAsync(edit)).StatusCode);

        // The brand revokes: the agency's very next request no longer reaches the draft.
        var revoke = Pages.Form(await brand.GetStringAsync("/Access"), "/Access/Revoke/") ?? throw new Xunit.Sdk.XunitException("no revoke form");
        await WebApp.PostForm(brand, "/Access", revoke.Action, new Dictionary<string, string>(revoke.Fields) { ["confirm"] = "true" });
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync(edit)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await agency.GetAsync(campaign)).StatusCode);
        Assert.DoesNotContain("via Scope Agency", await agency.GetStringAsync("/Workspace"));
        Assert.Contains("Delegated brief", await brand.GetStringAsync("/Campaigns")); // history stays with the brand
    }
}
