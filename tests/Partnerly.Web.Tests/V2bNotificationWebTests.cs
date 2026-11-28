using System.Net;
using System.Text.RegularExpressions;

namespace Partnerly.Web.Tests;

/// <summary>Step B3 over HTTP: bell count, page grouped by day, open → resource, mark all read, someone else's id → 404.</summary>
public sealed class V2bNotificationWebTests(SeededApp app) : IClassFixture<SeededApp>
{
    private static int Bell(string html)
    {
        var m = Regex.Match(html, "<span class=\"count\" aria-hidden=\"true\">(\\d+)</span>");
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    [Fact]
    public async Task Bell_page_open_and_mark_all()
    {
        // The seed tells Lina her proposal was accepted; a message from Maison Bloom adds one more.
        var brand = await Pages.DemoAsync(app, "Brand");
        var thread = "/Messages/Thread/10370000-0000-4000-8000-000000000009";
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, thread, "/Partnerships/Message/10370000-0000-4000-8000-000000000009", new Dictionary<string, string> { ["body"] = "See you Monday", ["from"] = "Messages" })).StatusCode);
        var creator = await Pages.DemoAsync(app, "Creator");
        var overview = await creator.GetStringAsync("/Workspace");
        var before = Bell(overview);
        Assert.True(before >= 2, $"bell shows {before}");

        var page = await creator.GetStringAsync("/Workspace/Notifications");
        Pages.AssertCspSafe("/Workspace/Notifications", page);
        Assert.Contains("<h2>Today</h2>", page);
        Assert.Contains("Mark all as read", page);
        var open = Pages.Form(page, "/Workspace/Read/") ?? throw new Xunit.Sdk.XunitException("no notification");
        var opened = await WebApp.PostForm(creator, "/Workspace/Notifications", open.Action, open.Fields);
        Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
        Assert.Matches("^/(Messages/Thread|Collaborations/Details|Partnerships/Details)/", opened.Headers.Location!.ToString());
        Assert.Equal(before - 1, Bell(await creator.GetStringAsync("/Workspace")));

        // Another workspace cannot open Lina's notification.
        var grain = await app.SignInAsync("grain@partnerly.example", SeededApp.SeedPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await WebApp.PostForm(grain, "/Workspace", open.Action, open.Fields)).StatusCode);

        await WebApp.PostForm(creator, "/Workspace/Notifications", "/Workspace/ReadAll", new Dictionary<string, string>());
        Assert.Equal(0, Bell(await creator.GetStringAsync("/Workspace")));
        Assert.DoesNotContain(">New<", await creator.GetStringAsync("/Workspace/Notifications"));
    }
}
