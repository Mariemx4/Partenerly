using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step C1 over HTTP: the agency invites a client, the client authorizes on Agency access, then revokes.</summary>
public sealed class V3MandateWebTests(WebApp app) : IClassFixture<WebApp>
{
    private static Dictionary<string, string> Terms()
    {
        var f = new Dictionary<string, string>
        {
            ["requiresApproval"] = "true", ["commissionPct"] = "12", ["serviceFee"] = "300",
            ["startsOn"] = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"), ["note"] = "Winter season"
        };
        return f;
    }

    private static FormUrlEncodedContent Form(string token, Dictionary<string, string> fields, params string[] caps) =>
        new(fields.Append(new("__RequestVerificationToken", token)).Concat(caps.Select(c => new KeyValuePair<string, string>("capabilities", c))));

    [Fact]
    public async Task Invite_authorize_and_revoke_through_the_pages()
    {
        var (_, _, agencyEmail) = await app.CreateOwnerAsync(WorkspaceType.Agency, "Studio Test");
        var (_, brandId, brandEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Bloom Test");
        var agency = await app.SignInAsync(agencyEmail);
        var brand = await app.SignInAsync(brandEmail);

        var clients = await agency.GetStringAsync("/Clients");
        Pages.AssertCspSafe("/Clients", clients);
        Assert.Contains("Invite a client", clients);
        var fields = Terms();
        fields["email"] = brandEmail;
        var invited = await agency.PostAsync("/Clients/Invite", Form(await WebApp.AntiforgeryToken(agency, "/Clients"), fields, "campaigns", "proposals"));
        Assert.Equal(HttpStatusCode.Redirect, invited.StatusCode);
        Assert.Contains("Invitation pending", await agency.GetStringAsync("/Clients"));

        var access = await brand.GetStringAsync("/Access");
        Pages.AssertCspSafe("/Access", access);
        Assert.Contains("Agency access.", access);
        Assert.Contains("Campaigns, Proposals", access);
        Assert.Contains("I authorize these terms", access);
        // Without the confirm box nothing changes.
        var answer = Pages.Form(access, "/Access/Answer/") ?? throw new Xunit.Sdk.XunitException("no answer form");
        await WebApp.PostForm(brand, "/Access", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted" });
        Assert.Contains("Invitation pending", await brand.GetStringAsync("/Access"));
        // The agency cannot answer on the brand's behalf (wrong workspace: 404 from the service, after the marker).
        var forged = await WebApp.PostForm(agency, "/Clients", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" });
        Assert.Contains("/Account/AccessDenied", forged.Headers.Location!.ToString());
        await WebApp.PostForm(brand, "/Access", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" });
        Assert.Contains("Authorized", await agency.GetStringAsync("/Clients"));

        var revoke = Pages.Form(await brand.GetStringAsync("/Access"), "/Access/Revoke/") ?? throw new Xunit.Sdk.XunitException("no revoke form");
        Assert.Contains("Existing commercial obligations remain in force", await brand.GetStringAsync("/Access"));
        await WebApp.PostForm(brand, "/Access", revoke.Action, new Dictionary<string, string>(revoke.Fields) { ["confirm"] = "true" });
        Assert.Contains("Revoked", await agency.GetStringAsync("/Clients"));
        Assert.Contains("Revoked", await brand.GetStringAsync("/Access"));

        // A brand viewer sees the page but cannot act.
        var viewer = await app.SignInAsync(await app.AddMemberAsync(brandId, WorkspaceType.Brand, "viewer"));
        Assert.Contains("Your role cannot manage agency access", await viewer.GetStringAsync("/Access"));
    }
}
