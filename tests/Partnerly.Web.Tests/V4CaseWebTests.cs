using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>A seeded Development host for the V4a governance flows (demo accounts, real clock).</summary>
public sealed class GovernanceApp : WebApp
{
    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Seed:Enabled"] = "true", ["Seed:Password"] = SeededApp.SeedPassword, ["Demo:Enabled"] = "true"
    };
}

internal static partial class Governance
{
    public const string MaisonBloom = "10370000-0000-4000-8000-000000000001";

    [GeneratedRegex("href=\"/Moderation/Evidence/([^\"]+)\"")]
    private static partial Regex EvidenceLink();
    [GeneratedRegex("/Cases/Details/([0-9a-f-]{36})")]
    private static partial Regex CaseLink();

    /// <summary>A moderator signed in with an authenticator (the real path, not the demo bypass).</summary>
    public static async Task<HttpClient> ModeratorAsync(WebApp app)
    {
        var email = await Staff.CreateAsync(app);
        var (key, _) = await Staff.EnrollAsync(await app.SignInAsync(email));
        return await Staff.SignInWithMfaAsync(app, email, key);
    }

    /// <summary>Posts the report form (multipart, with an optional PNG) and returns the new case id.</summary>
    public static async Task<Guid> ReportAsync(HttpClient client, string kind, string id, string detail, bool withEvidence = true)
    {
        var path = $"/Cases/Report?kind={kind}&id={id}";
        var token = await WebApp.AntiforgeryToken(client, path);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent(kind), "kind" }, { new StringContent(id), "id" },
            { new StringContent("Harassment"), "category" }, { new StringContent(detail), "detail" },
        };
        if (withEvidence)
        {
            var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8]);
            png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(png, "files", "screenshot.png");
        }
        var posted = await client.PostAsync("/Cases/Report", form);
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        return Guid.Parse(CaseLink().Match(posted.Headers.Location!.ToString()).Groups[1].Value);
    }

    public static string? Evidence(string html) => EvidenceLink().Match(html) is { Success: true } m ? "/Moderation/Evidence/" + WebUtility.HtmlDecode(m.Groups[1].Value) : null;
}

/// <summary>V4a D2 over HTTP: a creator reports a profile with evidence, a moderator with MFA dismisses it, the reporter is told.</summary>
public sealed class V4CaseWebTests(GovernanceApp app) : IClassFixture<GovernanceApp>
{
    [Fact]
    public async Task Creator_reports_a_profile_moderator_dismisses_it_and_the_reporter_is_notified()
    {
        var creator = await Pages.DemoAsync(app, "Creator");
        var profile = await creator.GetStringAsync($"/Discover/Details/{Governance.MaisonBloom}");
        Assert.Contains($"/Cases/Report/{Governance.MaisonBloom}?kind=ProfileReport", profile);
        var form = await creator.GetStringAsync($"/Cases/Report?kind=ProfileReport&id={Governance.MaisonBloom}");
        Pages.AssertCspSafe("/Cases/Report", form);
        var id = await Governance.ReportAsync(creator, "ProfileReport", Governance.MaisonBloom, "Their team sent insulting messages after I declined.");
        Assert.Contains("Pending", await creator.GetStringAsync($"/Cases/Details/{id}"));

        // Another member, the subject and an outsider cannot open the report; members cannot reach the queue or evidence.
        var brand = await Pages.DemoAsync(app, "Brand");
        Assert.Equal(HttpStatusCode.NotFound, (await brand.GetAsync($"/Cases/Details/{id}")).StatusCode);
        Assert.True(Staff.Denied(await brand.GetAsync($"/Moderation/Case/{id}")));
        Assert.DoesNotContain("Their team sent", await brand.GetStringAsync("/Workspace/Notifications"));

        var moderator = await Governance.ModeratorAsync(app);
        var queue = await moderator.GetStringAsync("/Moderation/Disputes?kind=ProfileReport&status=Open");
        Pages.AssertCspSafe("/Moderation/Disputes", queue);
        Assert.Contains($"/Moderation/Case/{id}", queue);
        var casePage = await moderator.GetStringAsync($"/Moderation/Case/{id}");
        Pages.AssertCspSafe("/Moderation/Case", casePage);
        Assert.Contains("lina@partnerly.example", casePage); // staff see the reporter
        var evidence = Governance.Evidence(casePage) ?? throw new Xunit.Sdk.XunitException("no evidence link");
        var file = await moderator.GetAsync(evidence);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("default-src 'none'; sandbox", file.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("no-store", file.Headers.CacheControl!.ToString());
        Assert.True(Staff.Denied(await creator.GetAsync(evidence)));
        Assert.True(Staff.Denied(await brand.GetAsync(evidence)));

        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(moderator, $"/Moderation/Case/{id}", $"/Moderation/Note/{id}",
            new Dictionary<string, string> { ["text"] = "Staff-only: no evidence of insults in the thread." })).StatusCode);
        var decide = Pages.Form(await moderator.GetStringAsync($"/Moderation/Case/{id}"), $"/Moderation/Decide/{id}")!.Value;
        decide.Fields["outcome"] = "Dismissed";
        decide.Fields["reason"] = "We found no breach of the community policy.";
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(moderator, $"/Moderation/Case/{id}", decide.Action, decide.Fields)).StatusCode);

        var notifications = await creator.GetStringAsync("/Workspace/Notifications");
        Assert.Contains("Maison Bloom", notifications);
        var details = await creator.GetStringAsync($"/Cases/Details/{id}");
        Assert.Contains("We found no breach of the community policy.", details);
        Assert.DoesNotContain("Staff-only", details);
        // Dismissed: the reported workspace is not told anything.
        Assert.DoesNotContain("moderation took a decision", await brand.GetStringAsync("/Workspace/Notifications"));
    }

    [Fact]
    public async Task Report_form_answers_404_for_records_the_member_cannot_see()
    {
        var creator = await Pages.DemoAsync(app, "Creator");
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync($"/Cases/Report?kind=CollaborationReport&id={Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync("/Cases/Report?kind=MessageReport&id=999999999")).StatusCode);
    }
}
