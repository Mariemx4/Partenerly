using System.Net;

namespace Partnerly.Web.Tests;

/// <summary>
/// "V2b done when" (payments): with the demo accounts, a fresh collaboration's deposit is reported → rejected (reason kept)
/// → reported again → confirmed; the balance is reported → confirmed; only then can both parties confirm completion, and
/// the collaboration completes. The meeting flow is <see cref="V2bMeetingWebTests"/>. Every page is checked for CSP-safe markup.
/// </summary>
public sealed class V2bDoneTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Lina = "10370000-0000-4000-8000-000000000002";

    private static async Task<string> Get(HttpClient client, string path)
    {
        var html = await client.GetStringAsync(path);
        Pages.AssertCspSafe(path, html);
        return html;
    }

    private static async Task<string> Post(HttpClient client, string page, string action, Dictionary<string, string> fields)
    {
        var response = await WebApp.PostForm(client, page, action, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.ToString();
    }

    private static (string Action, Dictionary<string, string> Fields) Form(string html, string prefix) =>
        Pages.Form(html, prefix) ?? throw new Xunit.Sdk.XunitException($"no form {prefix}");

    [Fact]
    public async Task Report_reject_report_confirm_then_completion_with_the_demo_accounts()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var creator = await Pages.DemoAsync(app, "Creator");
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");

        // A campaign and a one-deliverable offer from Maison Bloom that Lina accepts.
        var campaign = await Post(brand, "/Campaigns/Create", "/Campaigns/Create", new()
        {
            ["Title"] = "V2b payments " + Guid.NewGuid().ToString("N")[..6], ["Brief"] = "One reel.", ["Budget"] = "2000",
            ["Deadline"] = DateTime.UtcNow.Date.AddDays(14).ToString("yyyy-MM-dd"), ["Publish"] = "true"
        });
        var profile = $"/Discover/Details/{Lina}";
        await Get(brand, profile);
        var terms = Pages.Terms("1000", deposit: "50");
        terms["Deliverables[1].Type"] = "";
        var deal = await Post(brand, profile, "/Partnerships/Propose", terms.With(new() { ["CampaignId"] = campaign.Split('/').Last(), ["CreatorId"] = Lina }));
        var id = deal.Split('/').Last();
        var offer = await Get(creator, deal);
        var collaboration = await Post(creator, deal, $"/Partnerships/Accept/{id}", new() { ["revision"] = Pages.Revision(offer), ["version"] = Pages.Version(offer) });
        var payments = collaboration + "?tab=payments";
        var overview = collaboration;

        // Content approved, so payments are the only thing left.
        var deliverables = collaboration + "?tab=deliverables";
        var submit = Form(await Get(creator, deliverables), $"/Collaborations/Submit/{id}");
        submit.Fields["link"] = "https://example.test/reel";
        submit.Fields["note"] = "Final";
        await Post(creator, deliverables, submit.Action, submit.Fields);
        var review = Form(await Get(brand, deliverables), $"/Collaborations/Review/{id}");
        review.Fields["decision"] = "Approved";
        await Post(brand, deliverables, review.Action, review.Fields);
        Assert.Contains("payment(s) not yet confirmed", await Get(brand, overview));
        Assert.Null(Pages.Form(await brand.GetStringAsync(overview), $"/Collaborations/Complete/{id}"));

        // Deposit: report → reject (reason) → report again → confirm.
        Dictionary<string, string> Transfer(Dictionary<string, string> f, string reference) =>
            new(f) { ["method"] = "BankTransfer", ["reference"] = reference, ["transferredOn"] = today, ["note"] = "" };
        var report = Form(await Get(brand, payments), "/Payments/Report/");
        Assert.Equal(payments, await Post(brand, payments, report.Action, Transfer(report.Fields, "VIR-001")));
        var reject = Form(await Get(creator, payments), "/Payments/Reject/");
        reject.Fields["reason"] = "Nothing on the account with VIR-001.";
        Assert.Equal(payments, await Post(creator, payments, reject.Action, reject.Fields));
        var afterReject = await Get(brand, payments);
        Assert.Contains("Nothing on the account with VIR-001.", afterReject);
        Assert.Contains("Rejected", afterReject);
        var again = Form(afterReject, "/Payments/Report/");
        Assert.Equal(report.Action, again.Action); // the same deposit, reported again
        await Post(brand, payments, again.Action, Transfer(again.Fields, "VIR-002"));
        var confirm = Form(await Get(creator, payments), "/Payments/Confirm/");
        await Post(creator, payments, confirm.Action, confirm.Fields);

        // Balance: report → confirm.
        var balance = Form(await Get(brand, payments), "/Payments/Report/");
        Assert.NotEqual(report.Action, balance.Action);
        await Post(brand, payments, balance.Action, Transfer(balance.Fields, "VIR-003"));
        var confirmBalance = Form(await Get(creator, payments), "/Payments/Confirm/");
        await Post(creator, payments, confirmBalance.Action, confirmBalance.Fields);
        var paid = await Get(brand, payments);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(paid, "<span class=\"status\">Paid</span>").Count);
        Assert.Contains("VIR-001", paid); // the rejected report stays in the history

        // Completion is now possible: both confirm.
        var complete = Form(await Get(brand, overview), $"/Collaborations/Complete/{id}");
        await Post(brand, overview, complete.Action, complete.Fields);
        var creatorComplete = Form(await Get(creator, overview), $"/Collaborations/Complete/{id}");
        await Post(creator, overview, creatorComplete.Action, creatorComplete.Fields);
        Assert.Contains("<span class=\"status\">Completed</span>", await Get(brand, overview));

        // Activity, finances and notifications reflect it; an outsider still gets 404.
        var activity = await Get(brand, collaboration + "?tab=activity");
        foreach (var line in new[] { "Maison Bloom reported the deposit transfer", "Lina Studio rejected the deposit transfer report",
                     "Lina Studio confirmed receipt of the deposit", "Lina Studio confirmed receipt of the balance", "Collaboration completed" })
            Assert.Contains(line, activity);
        Assert.Contains("1,000.000 TND", await Get(creator, "/Records/Finance?tab=summary"));
        Assert.Contains("a transfer report was rejected", await Get(brand, "/Workspace/Notifications"));
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await kiln.GetAsync(payments)).StatusCode);
    }

    [Theory]
    [InlineData("Brand")]
    [InlineData("Creator")]
    public async Task No_menu_item_is_a_coming_in_v2_placeholder(string account)
    {
        var client = await Pages.DemoAsync(app, account);
        var menu = Pages.Menu(await client.GetStringAsync("/Workspace"));
        foreach (var (key, href) in menu)
        {
            var html = await Get(client, href);
            Assert.DoesNotContain("Coming in V2", html);
            if (key != "future") Assert.DoesNotContain("Coming in", html);
        }
    }
}
