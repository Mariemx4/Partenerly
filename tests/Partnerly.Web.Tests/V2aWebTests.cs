using System.Net;
using System.Text.RegularExpressions;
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

    private static (string Deliverable, string Revision) SubmitForm(string html)
    {
        var m = Regex.Match(html, """action="[^"]*/Collaborations/Submit/[^"]+"[^>]*>\s*<input type="hidden" name="deliverableId" value="([^"]+)" /><input type="hidden" name="revision" value="(\d+)" """.TrimEnd());
        Assert.True(m.Success, "no submit form");
        return (m.Groups[1].Value, m.Groups[2].Value);
    }

    [Fact]
    public async Task Creator_submits_content_manager_reviews_and_wrong_side_posts_are_refused()
    {
        var creator = await Pages.DemoAsync(app, "Creator");
        var page = Page("deliverables");
        var (deliverable, revision) = SubmitForm(await creator.GetStringAsync(page));
        var brand = await Pages.DemoAsync(app, "Brand");
        // The brand owner lacks content.submit: the marker refuses before the service.
        var wrongSide = await WebApp.PostForm(brand, page, $"/Collaborations/Submit/{Seeded}",
            new Dictionary<string, string> { ["deliverableId"] = deliverable, ["revision"] = revision, ["link"] = "https://example.test/x" });
        Assert.Contains("/Account/AccessDenied", wrongSide.Headers.Location!.ToString());
        var kiln = await app.SignInAsync("ons@partnerly.example", SeededApp.SeedPassword); // a creator, not a party
        var outsider = await WebApp.PostForm(kiln, "/Collaborations", $"/Collaborations/Submit/{Seeded}",
            new Dictionary<string, string> { ["deliverableId"] = deliverable, ["revision"] = revision, ["link"] = "https://example.test/x" });
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);

        var submitted = await WebApp.PostForm(creator, page, $"/Collaborations/Submit/{Seeded}",
            new Dictionary<string, string> { ["deliverableId"] = deliverable, ["revision"] = revision, ["link"] = "https://example.test/first-cut", ["note"] = "First cut" });
        Assert.Equal(page, submitted.Headers.Location!.ToString());

        var email = await app.AddMemberAsync(Guid.Parse(MaisonBloom), WorkspaceType.Brand, "content_manager");
        var content = await app.SignInAsync(email);
        var html = await content.GetStringAsync(page);
        Pages.AssertCspSafe(page, html);
        var review = Regex.Match(html, $"""name="deliverableId" value="{deliverable}" /><input type="hidden" name="revision" value="(\d+)" />\s*<input type="hidden" name="submissionId" value="([^"]+)" """.TrimEnd());
        Assert.True(review.Success, "no review form for the content manager");
        var decided = await WebApp.PostForm(content, page, $"/Collaborations/Review/{Seeded}", new Dictionary<string, string>
        {
            ["deliverableId"] = deliverable, ["revision"] = review.Groups[1].Value, ["submissionId"] = review.Groups[2].Value,
            ["decision"] = "ChangesRequested", ["feedback"] = "Brighter <b>please</b>"
        });
        Assert.Equal(page, decided.Headers.Location!.ToString());
        var after = await creator.GetStringAsync(page);
        Assert.Contains("Changes requested", after);
        Assert.Contains("Brighter &lt;b&gt;please&lt;/b&gt;", after); // encoded, never rendered as HTML
        Assert.Contains("https://example.test/first-cut", after);
    }

    [Fact]
    public async Task Completion_is_blocked_over_http_and_markers_refuse_roles_without_the_permission()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var overview = await brand.GetStringAsync(Page("overview"));
        Assert.Contains("Request cancellation", overview);
        Assert.DoesNotContain("Mark completed", overview); // deliverables and payments are still open
        var revision = Regex.Match(overview, "action=\"/Collaborations/Complete/[^\"]+\"").Success ? "" : Pages.Revision(overview);
        var forced = await WebApp.PostForm(brand, Page("overview"), $"/Collaborations/Complete/{Seeded}", new Dictionary<string, string> { ["revision"] = revision });
        Assert.Equal(Page("overview"), forced.Headers.Location!.ToString());
        Assert.Contains("Completion is blocked", await brand.GetStringAsync(Page("overview")));
        var email = await app.AddMemberAsync(Guid.Parse(MaisonBloom), WorkspaceType.Brand, "viewer");
        var viewer = await app.SignInAsync(email);
        var denied = await WebApp.PostForm(viewer, Page("overview"), $"/Collaborations/Complete/{Seeded}", new Dictionary<string, string> { ["revision"] = revision });
        Assert.Contains("/Account/AccessDenied", denied.Headers.Location!.ToString());
        var review = await WebApp.PostForm(brand, Page("overview"), $"/Collaborations/WriteReview/{Seeded}", new Dictionary<string, string> { ["stars"] = "5", ["comment"] = "Early" });
        Assert.Contains("Reviews open once the collaboration is completed.", await brand.GetStringAsync(review.Headers.Location!.ToString()));
    }

    [Fact]
    public async Task Proposal_dialog_shows_four_deliverable_rows_and_a_counter_adds_one_after_existing_specs()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var html = await brand.GetStringAsync("/Discover/Details/10370000-0000-4000-8000-000000000005");
        Assert.Equal(4, Regex.Matches(html, """name="Deliverables\[\d+\]\.Type" """.TrimEnd()).Count);
        var form = Partnerly.Web.Models.OfferTermsForm.From(new Partnerly.Application.OfferVersionDto(1, "x", false, 1, "TND", default, default, "u", 1, 0, 0, "", null, default,
            [.. Enumerable.Range(0, 4).Select(i => new Partnerly.Application.DeliverableSpecDto("Reel", "Instagram", 1, default, null))]));
        Assert.Equal(5, form.Deliverables.Count);
    }
}
