using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Partnerly.Application.Tests;

namespace Partnerly.Web.Tests;

/// <summary>
/// "V2a done when": with the demo buttons, the brand sends a full proposal → the creator counters (new version) → the brand
/// accepts → a collaboration with deliverables and deposit/balance obligations exists → the creator submits → the brand
/// requests changes → the creator resubmits with a file → the brand approves → the creator adds the publication link and
/// results. Every page on the way is checked for CSP-safe markup.
/// </summary>
public sealed class V2aDoneTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Lina = "10370000-0000-4000-8000-000000000002";

    private static void Safe(string path, string html) => Pages.AssertCspSafe(path, html);

    private static async Task<string> Get(HttpClient client, string path)
    {
        var html = await client.GetStringAsync(path);
        Safe(path, html);
        return html;
    }

    private static async Task<string> Post(HttpClient client, string formPage, string action, Dictionary<string, string> fields)
    {
        var response = await WebApp.PostForm(client, formPage, action, fields);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.ToString();
    }

    private static Match Form(string html, string action, string pattern)
    {
        var start = html.IndexOf($"action=\"{action}", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no form for {action}");
        var m = Regex.Match(html[start..], pattern);
        Assert.True(m.Success, $"form fields not found for {action}");
        return m;
    }

    [Fact]
    public async Task Full_partnership_from_proposal_to_results_with_the_demo_accounts()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var creator = await Pages.DemoAsync(app, "Creator");

        // A fresh published campaign so the brand can propose to Lina.
        var title = "V2a launch " + Guid.NewGuid().ToString("N")[..6];
        var campaign = await Post(brand, "/Campaigns/Create", "/Campaigns/Create", new()
        {
            ["Title"] = title, ["Brief"] = "One reel and a photo set for the launch.", ["Budget"] = "2000",
            ["Deadline"] = DateTime.UtcNow.Date.AddDays(14).ToString("yyyy-MM-dd"), ["Publish"] = "true"
        });
        var campaignId = campaign.Split('/').Last();

        // 1. Brand sends a full proposal from Lina's profile (version 1).
        var profile = $"/Discover/Details/{Lina}";
        Assert.Contains("Deposit (%)", await Get(brand, profile));
        var deal = await Post(brand, profile, "/Partnerships/Propose", Pages.Terms("1200", deposit: "30", revisions: "2", message: "Launch week, warm light.")
            .With(new() { ["CampaignId"] = campaignId, ["CreatorId"] = Lina }));
        var id = deal.Split('/').Last();
        Assert.Contains("Version 1", await Get(brand, deal));

        // 2. Creator counters with new terms (version 2).
        var offer = await Get(creator, deal);
        Assert.Contains("Accept agreement", offer);
        Assert.Contains("360.000 TND", offer); // 30 % of 1,200
        Assert.Equal(deal, await Post(creator, deal, $"/Partnerships/Counter/{id}", Pages.Terms("1350", deposit: "40", revisions: "2", message: "Six stills, not four.")
            .With(new() { ["revision"] = Pages.Revision(offer), ["version"] = Pages.Version(offer) })));
        var countered = await Get(brand, deal);
        Assert.Contains("Version 2", countered);
        Assert.Contains("v1 · Maison Bloom", countered);
        Assert.Contains("v2 · Lina Studio", countered);

        // 3. Brand accepts version 2 → collaboration.
        var collaboration = await Post(brand, deal, $"/Partnerships/Accept/{id}", new() { ["revision"] = Pages.Revision(countered), ["version"] = "2" });
        Assert.Equal($"/Collaborations/Details/{id}", collaboration);

        // 4. Deliverables and deposit/balance obligations exist.
        var agreement = await Get(brand, collaboration + "?tab=agreement");
        Assert.Contains("v2 · by Maison Bloom", agreement);
        var payments = await Get(brand, collaboration + "?tab=payments");
        Assert.Contains("Deposit (40 %)", payments);
        Assert.Contains("540.000 TND", payments);  // 40 % of 1,350
        Assert.Contains("810.000 TND", payments);  // balance
        var deliverables = collaboration + "?tab=deliverables";
        var work = await Get(creator, deliverables);
        Assert.Contains("1 × Reel · Instagram", work);
        Assert.Contains("6 × Photo set · Instagram", work);

        // 5. Creator submits the reel (link).
        var submit = Form(work, $"/Collaborations/Submit/{id}", "name=\"deliverableId\" value=\"([^\"]+)\" /><input type=\"hidden\" name=\"revision\" value=\"(\\d+)\"");
        var reel = submit.Groups[1].Value;
        Assert.Equal(deliverables, await Post(creator, deliverables, $"/Collaborations/Submit/{id}", new()
        {
            ["deliverableId"] = reel, ["revision"] = submit.Groups[2].Value, ["link"] = "https://example.test/reel-v1", ["note"] = "First cut"
        }));

        // 6. Brand requests changes.
        string ReviewPattern() => $"name=\"deliverableId\" value=\"{reel}\" /><input type=\"hidden\" name=\"revision\" value=\"(\\d+)\" />\\s*<input type=\"hidden\" name=\"submissionId\" value=\"([^\"]+)\"";
        var toReview = await Get(brand, deliverables);
        var review = Form(toReview, $"/Collaborations/Review/{id}", ReviewPattern());
        await Post(brand, deliverables, $"/Collaborations/Review/{id}", new()
        {
            ["deliverableId"] = reel, ["revision"] = review.Groups[1].Value, ["submissionId"] = review.Groups[2].Value,
            ["decision"] = "ChangesRequested", ["feedback"] = "Warmer grade, please."
        });
        var feedback = await Get(creator, deliverables);
        Assert.Contains("Warmer grade, please.", feedback);

        // 7. Creator resubmits with a file (multipart, antiforgery).
        var resubmit = Form(feedback, $"/Collaborations/Submit/{id}", $"name=\"deliverableId\" value=\"{reel}\" /><input type=\"hidden\" name=\"revision\" value=\"(\\d+)\"");
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent(await WebApp.AntiforgeryToken(creator, deliverables)), "__RequestVerificationToken");
            form.Add(new StringContent(reel), "deliverableId");
            form.Add(new StringContent(resubmit.Groups[1].Value), "revision");
            form.Add(new StringContent("Warmer grade attached."), "note");
            var file = new ByteArrayContent(V2aFileTests.Mp4());
            file.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            form.Add(file, "files", "reel-v2.mp4");
            var posted = await creator.PostAsync($"/Collaborations/Submit/{id}", form);
            Assert.Equal(deliverables, posted.Headers.Location!.ToString());
        }
        var second = await Get(brand, deliverables);
        Assert.Contains("reel-v2.mp4", second);
        Assert.Contains("https://example.test/reel-v1", second); // the first submission stays visible

        // 8. Brand approves the latest version (and can download its file).
        var approve = Form(second, $"/Collaborations/Review/{id}", ReviewPattern());
        await Post(brand, deliverables, $"/Collaborations/Review/{id}", new()
        {
            ["deliverableId"] = reel, ["revision"] = approve.Groups[1].Value, ["submissionId"] = approve.Groups[2].Value, ["decision"] = "Approved"
        });
        var fileId = Regex.Match(second, "fileId=([0-9a-f-]{36})").Groups[1].Value;
        var download = await brand.GetAsync($"/Collaborations/Download/{id}?fileId={fileId}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);

        // 9. Creator adds the publication link (HTTPS) and results.
        var approved = await Get(creator, deliverables);
        var publish = Form(approved, $"/Collaborations/Publish/{id}", $"name=\"deliverableId\" value=\"{reel}\" /><input type=\"hidden\" name=\"revision\" value=\"(\\d+)\"");
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        await Post(creator, deliverables, $"/Collaborations/Publish/{id}", new()
        {
            ["deliverableId"] = reel, ["revision"] = publish.Groups[1].Value, ["url"] = "https://instagram.example/p/launch", ["publishedOn"] = today
        });
        Assert.Contains("https://instagram.example/p/launch", await Get(brand, deliverables));
        var results = collaboration + "?tab=results";
        await Get(creator, results);
        Assert.Equal(results, await Post(creator, results, $"/Collaborations/Results/{id}", new()
        {
            ["deliverableId"] = reel, ["Views"] = "18400", ["Reach"] = "12100", ["Likes"] = "1260", ["Comments"] = "", ["Saves"] = "88", ["Clicks"] = "", ["MeasuredOn"] = today
        }));
        var shown = await Get(brand, results);
        Assert.Contains("18,400", shown);
        Assert.Contains("12,100", shown);

        var activity = await Get(brand, collaboration + "?tab=activity");
        foreach (var line in new[] { "Maison Bloom sent the proposal", "Lina Studio sent counteroffer v2", "Maison Bloom accepted v2",
                     "Maison Bloom requested changes on 1 × Reel · Instagram v1", "Maison Bloom approved 1 × Reel · Instagram v2",
                     "Lina Studio recorded the publication of 1 × Reel · Instagram", "Lina Studio recorded results for 1 × Reel · Instagram" })
            Assert.Contains(line, activity);

        // Outsiders see none of it.
        var kiln = await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword);
        foreach (var path in new[] { deal, collaboration, deliverables, results, $"/Collaborations/Download/{id}?fileId={fileId}" })
            Assert.Equal(HttpStatusCode.NotFound, (await kiln.GetAsync(path)).StatusCode);
    }
}
