using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step B2 over HTTP: calendar views and the meeting flow invite → accept → reschedule → re-accept.</summary>
public sealed class V2bMeetingWebTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Seeded = "10370000-0000-4000-8000-000000000009"; // Maison Bloom × Lina Studio
    private const string MaisonBloom = "10370000-0000-4000-8000-000000000001";
    private static readonly string Meetings = $"/Collaborations/Details/{Seeded}?tab=meetings";

    private static Dictionary<string, string> Fields(string title, int daysAhead, string time = "11:00") => new()
    {
        ["title"] = title, ["date"] = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(daysAhead).ToString("yyyy-MM-dd"), ["time"] = time,
        ["duration"] = "45", ["timeZone"] = "Africa/Tunis", ["link"] = "https://meet.example.test/partnerly", ["agenda"] = "Shot list"
    };

    /// <summary>The page from this test's meeting row on (the seeded meeting comes first in the list).</summary>
    private static string Ours(string html) => html[html.IndexOf("<b>Moodboard review</b>", StringComparison.Ordinal)..];

    [Fact]
    public async Task Calendar_month_day_and_agenda_views_render_csp_safe()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var path in new[] { "/Records/Calendar", "/Records/Calendar?view=agenda", $"/Records/Calendar?day={today.AddDays(3):yyyy-MM-dd}",
                     $"/Records/Calendar?year={today.AddMonths(1).Year}&month={today.AddMonths(1).Month}", "/Records/Calendar?year=1&month=99" })
        {
            var response = await brand.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync();
            Pages.AssertCspSafe(path, html);
            Assert.Contains("Calendar.", html);
        }
        var month = await brand.GetStringAsync("/Records/Calendar");
        Assert.Contains("class=\"calendar\"", month);
        Assert.Contains("New event", month);
        Assert.Contains("Due: ", await brand.GetStringAsync("/Records/Calendar?view=agenda")); // due dates of the seeded collaboration
    }

    [Fact]
    public async Task Invite_accept_reschedule_and_accept_again()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var creator = await Pages.DemoAsync(app, "Creator");
        var schedule = Pages.Form(await brand.GetStringAsync(Meetings), $"/Records/Meeting/{Seeded}") ?? throw new Xunit.Sdk.XunitException("no schedule form");
        var created = await WebApp.PostForm(brand, Meetings, schedule.Action, new Dictionary<string, string>(schedule.Fields).With(Fields("Moodboard review", 4)));
        Assert.Equal(Meetings, created.Headers.Location!.ToString());

        // Lina accepts version 1.
        var page = await creator.GetStringAsync(Meetings);
        Assert.Contains("Moodboard review", page);
        Assert.Contains("https://meet.example.test/partnerly", page);
        var accept = Pages.Form(Ours(page), "/Records/Rsvp/") ?? throw new Xunit.Sdk.XunitException("no rsvp form");
        Assert.Equal("1", accept.Fields["version"]);
        Assert.Equal(Meetings, (await WebApp.PostForm(creator, Meetings, accept.Action, new Dictionary<string, string>(accept.Fields) { ["response"] = "Accepted" })).Headers.Location!.ToString());
        Assert.Contains("Confirmed", Ours(await brand.GetStringAsync(Meetings))[..400]);

        // Maison Bloom moves it: version 2 needs a new answer; the old answer form is stale.
        var brandPage = await brand.GetStringAsync(Meetings);
        var reschedule = Pages.Form(Ours(brandPage), "/Records/Reschedule/") ?? throw new Xunit.Sdk.XunitException("no reschedule form");
        Assert.Equal(Meetings, (await WebApp.PostForm(brand, Meetings, reschedule.Action,
            new Dictionary<string, string>(reschedule.Fields).With(Fields("Moodboard review", 6, "15:30")))).Headers.Location!.ToString());
        var stale = await WebApp.PostForm(creator, Meetings, accept.Action, new Dictionary<string, string>(accept.Fields) { ["response"] = "Accepted" });
        Assert.Equal(Meetings, stale.Headers.Location!.ToString());
        Assert.Contains("rescheduled", await creator.GetStringAsync(Meetings), StringComparison.OrdinalIgnoreCase);
        var again = Pages.Form(Ours(await creator.GetStringAsync(Meetings)), "/Records/Rsvp/") ?? throw new Xunit.Sdk.XunitException("no rsvp form for v2");
        Assert.Equal("2", again.Fields["version"]);
        await WebApp.PostForm(creator, Meetings, again.Action, new Dictionary<string, string>(again.Fields) { ["response"] = "Accepted" });
        var final = Ours(await brand.GetStringAsync(Meetings))[..600];
        Assert.Contains("version 2", final);
        Assert.Contains("15:30", final);
        Assert.Contains("Confirmed", final);

        // Another workspace gets 404 for the same meeting; a viewer of the brand is refused before the service.
        var grain = await app.SignInAsync("grain@partnerly.example", SeededApp.SeedPassword);
        var outsider = await WebApp.PostForm(grain, "/Workspace", again.Action, new Dictionary<string, string>(again.Fields) { ["response"] = "Declined" });
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        var viewer = await app.SignInAsync(await app.AddMemberAsync(Guid.Parse(MaisonBloom), WorkspaceType.Brand, "viewer"));
        var denied = await WebApp.PostForm(viewer, "/Workspace", reschedule.Action, new Dictionary<string, string>(reschedule.Fields).With(Fields("X", 7)));
        Assert.Contains("/Account/AccessDenied", denied.Headers.Location!.ToString());
        Assert.DoesNotContain("Propose new time", await viewer.GetStringAsync(Meetings));
    }

    [Fact]
    public async Task Non_https_links_are_refused()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var schedule = Pages.Form(await brand.GetStringAsync(Meetings), $"/Records/Meeting/{Seeded}")!.Value;
        var fields = new Dictionary<string, string>(schedule.Fields).With(Fields("Plain link", 5));
        fields["link"] = "http://meet.example.test/x";
        await WebApp.PostForm(brand, Meetings, schedule.Action, fields);
        var page = await brand.GetStringAsync(Meetings);
        Assert.DoesNotContain("Plain link", page);
    }
}
