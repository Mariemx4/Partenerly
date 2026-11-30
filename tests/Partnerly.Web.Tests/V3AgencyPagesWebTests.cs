using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step C3 over HTTP: agency Overview, Clients, Client detail tabs and Creators render CSP-safe; no "Soon" left.</summary>
public sealed class V3AgencyPagesWebTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public async Task Agency_pages_render_and_client_detail_tabs_respect_the_mandate()
    {
        var (_, _, agencyEmail) = await app.CreateOwnerAsync(WorkspaceType.Agency, "Pages Agency");
        var (_, brandId, brandEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Pages Brand");
        var agency = await app.SignInAsync(agencyEmail);
        var brand = await app.SignInAsync(brandEmail);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", await WebApp.AntiforgeryToken(agency, "/Clients")), new("email", brandEmail),
            new("requiresApproval", "true"), new("startsOn", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd")),
            new("capabilities", "campaigns"), new("capabilities", "messages"),
        };
        await agency.PostAsync("/Clients/Invite", new FormUrlEncodedContent(fields));
        var answer = Pages.Form(await brand.GetStringAsync("/Access"), "/Access/Answer/")!.Value;
        await WebApp.PostForm(brand, "/Access", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" });

        var overview = await agency.GetStringAsync("/Workspace");
        Pages.AssertCspSafe("/Workspace", overview);
        Assert.Contains("Separate from agency fees", overview);
        Assert.Contains("Review delegated proposals", overview);
        var clients = await agency.GetStringAsync("/Clients");
        Pages.AssertCspSafe("/Clients", clients);
        Assert.Contains("Pages Brand", clients);
        var detail = System.Text.RegularExpressions.Regex.Match(clients, "href=\"(/Clients/Details/[^\"]+)\"").Groups[1].Value;
        foreach (var tab in new[] { "", "?tab=permissions", "?tab=campaigns", "?tab=collaborations", "?tab=budget" })
        {
            var html = await agency.GetStringAsync(detail + tab);
            Pages.AssertCspSafe(detail + tab, html);
        }
        Assert.Contains("Restricted financial records", await agency.GetStringAsync(detail + "?tab=budget"));
        Assert.Contains("Not granted", await agency.GetStringAsync(detail + "?tab=permissions"));
        Assert.Contains("Switch workspace", await agency.GetStringAsync(detail));
        var creators = await agency.GetStringAsync("/Creators");
        Pages.AssertCspSafe("/Creators", creators);
        Assert.Contains("Invite creator", creators);
        Assert.DoesNotContain("Coming in", clients + creators + overview);

        // The brand's own overview is unchanged and has no agency panels.
        Assert.DoesNotContain("Review delegated proposals", await brand.GetStringAsync("/Workspace"));
        Assert.Contains("/Account/AccessDenied", (await brand.GetAsync("/Clients")).Headers.Location!.ToString());
        Assert.Contains("/Account/AccessDenied", (await brand.GetAsync("/Creators")).Headers.Location!.ToString());
        _ = brandId;
    }
}
