using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>V2a screens over HTTP on the seeded app: tabs per role, CSP-safe markup, 404 for non-participants.</summary>
public sealed class V2aWebTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Seeded = "10370000-0000-4000-8000-000000000009"; // Maison Bloom × Lina Studio
    private const string MaisonBloom = "10370000-0000-4000-8000-000000000001";
    private static readonly string[] Tabs = ["overview", "agreement", "deliverables", "files", "meetings", "results", "activity", "payments"];

    private static string Page(string tab) => $"/Collaborations/Details/{Seeded}" + (tab == "overview" ? "" : $"?tab={tab}");

    [Fact]
    public async Task Both_parties_see_every_tab_and_the_markup_is_csp_safe()
    {
        foreach (var account in new[] { "Brand", "Creator" })
        {
            var client = await Pages.DemoAsync(app, account);
            foreach (var tab in Tabs)
            {
                var response = await client.GetAsync(Page(tab));
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var html = await response.Content.ReadAsStringAsync();
                Pages.AssertCspSafe(Page(tab), html);
                var current = System.Text.RegularExpressions.Regex.Match(html, "<a class=\"tab on\"[^>]*>");
                Assert.True(current.Success, $"no current tab on {tab}");
                Assert.Contains($"href=\"{Page(tab)}\"", current.Value);
            }
            var agreement = await client.GetStringAsync(Page("agreement"));
            Assert.Contains("1,350.000 TND", agreement);
            Assert.Contains("50 % · 675.000 TND", agreement);
            Assert.Contains("1 × Reel · Instagram", agreement);
            Assert.Contains("6 × Photo set · Instagram", agreement);
            Assert.Contains("accepted v1", await client.GetStringAsync(Page("activity")));
        }
    }

    [Fact]
    public async Task Content_manager_has_no_payments_tab_and_sees_no_fees()
    {
        var email = await app.AddMemberAsync(Guid.Parse(MaisonBloom), WorkspaceType.Brand, "content_manager");
        var client = await app.SignInAsync(email);
        var overview = await client.GetStringAsync(Page("overview"));
        Assert.DoesNotContain("?tab=payments", overview);
        Assert.DoesNotContain("TND", overview);
        // Asking for the payments tab shows the overview instead.
        var forced = await client.GetStringAsync(Page("payments"));
        Assert.DoesNotContain("Report transfer sent", forced);
        Assert.DoesNotContain("675.000", forced);
        Assert.DoesNotContain("TND", await client.GetStringAsync(Page("activity")));
    }

    [Fact]
    public async Task Non_participants_get_404_on_every_tab()
    {
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        var grain = await Pages.DemoAsync(app, "Agency");
        foreach (var client in new[] { kiln, grain })
        foreach (var tab in Tabs)
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Page(tab))).StatusCode);
    }
}
