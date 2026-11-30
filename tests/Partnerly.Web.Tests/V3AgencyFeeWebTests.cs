using System.Net;
using System.Text.RegularExpressions;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step C5 over HTTP: agency records a fee, the brand reports it, the agency confirms; the agency in client scope cannot report.</summary>
public sealed class V3AgencyFeeWebTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public async Task Agency_fee_flow_over_http()
    {
        var (_, agencyId, agencyEmail) = await app.CreateOwnerAsync(WorkspaceType.Agency, "Fee Agency");
        var (_, brandId, brandEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Fee Brand");
        var agency = await app.SignInAsync(agencyEmail);
        var brand = await app.SignInAsync(brandEmail);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("__RequestVerificationToken", await WebApp.AntiforgeryToken(agency, "/Clients")), new("email", brandEmail),
            new("requiresApproval", "false"), new("startsOn", DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd")),
            new("capabilities", "campaigns"), new("capabilities", "finance"),
        };
        Assert.Equal(HttpStatusCode.Redirect, (await agency.PostAsync("/Clients/Invite", new FormUrlEncodedContent(fields))).StatusCode);
        var answer = Pages.Form(await brand.GetStringAsync("/Access"), "/Access/Answer/") ?? throw new Xunit.Sdk.XunitException("no answer form");
        await WebApp.PostForm(brand, "/Access", answer.Action, new Dictionary<string, string>(answer.Fields) { ["answer"] = "Accepted", ["confirm"] = "true" });
        var mandate = Regex.Match(await agency.GetStringAsync("/Clients"), "/Clients/Details/([0-9a-f-]{36})").Groups[1].Value;

        var page = await agency.GetStringAsync("/Finances");
        Pages.AssertCspSafe("/Finances", page);
        Assert.Contains("Record agency fee", page);
        var recorded = await WebApp.PostForm(agency, "/Finances", "/Finances/Record", new Dictionary<string, string>
        {
            ["mandateId"] = mandate, ["kind"] = "ServiceFee", ["title"] = "November retainer", ["amount"] = "750",
            ["dueOn"] = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(20).ToString("yyyy-MM-dd")
        });
        Assert.Equal(HttpStatusCode.Redirect, recorded.StatusCode);
        foreach (var tab in new[] { "fees", "creators", "budgets", "invoices" })
            Pages.AssertCspSafe($"/Finances?tab={tab}", await agency.GetStringAsync($"/Finances?tab={tab}"));
        Assert.Contains("November retainer", await agency.GetStringAsync("/Finances?tab=fees"));

        // The agency acting for the brand (finance delegated) cannot report its own fee: 404.
        var clientView = await brand.GetStringAsync("/Records/Finance?tab=agency");
        Pages.AssertCspSafe("/Records/Finance?tab=agency", clientView);
        var report = Pages.Form(clientView, "/Finances/Report/") ?? throw new Xunit.Sdk.XunitException("no report form");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Workspace", "/Workspace/Scope", new Dictionary<string, string> { ["clientId"] = brandId.ToString() })).StatusCode);
        var forged = await WebApp.PostForm(agency, "/Workspace", report.Action, new Dictionary<string, string>(report.Fields)
            { ["method"] = "BankTransfer", ["reference"] = "SELF", ["transferredOn"] = DateTime.UtcNow.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.NotFound, forged.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Workspace", "/Workspace/Scope", new Dictionary<string, string> { ["clientId"] = "" })).StatusCode);

        var sent = await WebApp.PostForm(brand, "/Records/Finance?tab=agency", report.Action, new Dictionary<string, string>(report.Fields)
            { ["method"] = "BankTransfer", ["reference"] = "TRF-750", ["transferredOn"] = DateTime.UtcNow.ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        var confirm = Pages.Form(await agency.GetStringAsync("/Finances?tab=fees"), "/Finances/Confirm/") ?? throw new Xunit.Sdk.XunitException("no confirm form");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(agency, "/Finances?tab=fees", confirm.Action, confirm.Fields)).StatusCode);
        Assert.Contains("Paid", await brand.GetStringAsync("/Records/Finance?tab=agency"));

        var invoice = Regex.Match(await brand.GetStringAsync("/Records/Finance?tab=agency"), "/Finances/Invoice/([0-9a-f-]{36})").Value;
        var preview = await brand.GetStringAsync(invoice);
        Pages.AssertCspSafe(invoice, preview);
        Assert.Contains("Not a tax invoice", preview);

        // A role without finance.read never opens agency Finances.
        var managerEmail = await app.AddMemberAsync(agencyId, WorkspaceType.Agency, "account_manager");
        var manager = await app.SignInAsync(managerEmail);
        Assert.Equal(HttpStatusCode.Redirect, (await manager.GetAsync("/Finances")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(invoice)).StatusCode);
    }
}
