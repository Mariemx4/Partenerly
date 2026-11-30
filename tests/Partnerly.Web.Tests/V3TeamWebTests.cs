using System.Net;
using System.Text.RegularExpressions;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step C4 over HTTP: the agency Team page, assigning a client, a forged assignment, and team access from client scope.</summary>
public sealed class V3TeamWebTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public async Task Team_page_assigns_clients_and_rejects_foreign_mandates()
    {
        var (_, agencyId, agencyEmail) = await app.CreateOwnerAsync(WorkspaceType.Agency, "Team Agency");
        var (_, brandId, brandEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Team Brand");
        var agency = await app.SignInAsync(agencyEmail);
        var brand = await app.SignInAsync(brandEmail);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", await WebApp.AntiforgeryToken(agency, "/Clients")), new("email", brandEmail),
            new("requiresApproval", "false"), new("startsOn", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd")),
            new("capabilities", "campaigns"),
        };
        Assert.Equal(HttpStatusCode.Redirect, (await agency.PostAsync("/Clients/Invite", new FormUrlEncodedContent(fields))).StatusCode);
        var answer = Pages.Form(await brand.GetStringAsync("/Access"), "/Access/Answer/") ?? throw new Xunit.Sdk.XunitException("no answer form");
        await WebApp.PostForm(brand, "/Access", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" });
        var mandate = Regex.Match(await agency.GetStringAsync("/Clients"), "/Clients/Details/([0-9a-f-]{36})").Groups[1].Value;

        var memberEmail = await app.AddMemberAsync(agencyId, WorkspaceType.Agency, "account_manager");
        var member = await app.SignInAsync(memberEmail);
        Assert.Equal(HttpStatusCode.Redirect, (await member.GetAsync("/Members")).StatusCode); // no team.invite: access denied

        var html = await agency.GetStringAsync("/Members");
        Pages.AssertCspSafe("/Members", html);
        Assert.Contains("Assigned clients", html);
        Assert.Contains("Permission model", html);
        Assert.Contains("Team Brand", html);
        var assign = Pages.Form(html, "/Members/Assign") ?? throw new Xunit.Sdk.XunitException("no assign form");

        // Another agency's mandate (here: a random id) is not visible: 404, nothing assigned.
        var forged = await WebApp.PostForm(agency, "/Members", assign.Action,
            new Dictionary<string, string> { ["membershipId"] = assign.Fields["membershipId"], ["clients"] = Guid.NewGuid().ToString() });
        Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
        Assert.DoesNotContain($"value=\"{brandId}\"", await member.GetStringAsync("/Workspace"));

        var ok = await WebApp.PostForm(agency, "/Members", assign.Action,
            new Dictionary<string, string> { ["membershipId"] = assign.Fields["membershipId"], ["clients"] = mandate });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Contains($"value=\"{brandId}\"", await member.GetStringAsync("/Workspace"));

        // The owner keeps managing the agency team while acting for the client.
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Workspace", "/Workspace/Scope", new Dictionary<string, string> { ["clientId"] = brandId.ToString() })).StatusCode);
        var scoped = await agency.GetStringAsync("/Members");
        Assert.Contains("Team Agency", await agency.GetStringAsync("/Workspace"));
        Assert.Contains(memberEmail, scoped, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(brandEmail, scoped, StringComparison.OrdinalIgnoreCase);
    }
}
