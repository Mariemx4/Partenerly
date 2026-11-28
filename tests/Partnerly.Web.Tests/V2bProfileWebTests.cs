using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace Partnerly.Web.Tests;

/// <summary>Step B4 over HTTP: my profile, avatar upload and public image headers, Discover filters and save, relationships.</summary>
public sealed class V2bProfileWebTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Lina = "10370000-0000-4000-8000-000000000002";

    [Fact]
    public async Task Profile_pages_render_and_the_avatar_is_served_safely()
    {
        var creator = await Pages.DemoAsync(app, "Creator");
        foreach (var path in new[] { "/Workspace/Profile", "/Workspace/Profile?tab=socials", "/Workspace/Profile?tab=portfolio", "/Workspace/Profile?tab=rates" })
            Pages.AssertCspSafe(path, await creator.GetStringAsync(path));
        Assert.Contains("Self-reported", await creator.GetStringAsync("/Workspace/Profile?tab=socials"));

        var token = await WebApp.AntiforgeryToken(creator, "/Workspace/Profile");
        using var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" }, { new StringContent("Avatar"), "kind" } };
        var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9]);
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(png, "image", "me.png");
        Assert.Equal(HttpStatusCode.Redirect, (await creator.PostAsync("/Workspace/ProfileImage", form)).StatusCode);

        var anonymous = app.Browser();
        var image = await anonymous.GetAsync($"/Discover/Image/{Lina}?kind=avatar");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", image.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("default-src 'none'; sandbox", image.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/Discover/Image/{Lina}?kind=cover")).StatusCode);

        var publicPage = await anonymous.GetStringAsync($"/Discover/Details/{Lina}?tab=rates");
        Pages.AssertCspSafe("public rates", publicPage);
        Assert.Contains("Instagram Reel", publicPage);
        Assert.Contains("48.2K", await anonymous.GetStringAsync($"/Discover/Details/{Lina}"));
    }

    [Fact]
    public async Task Discover_filters_save_and_relationships()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var filtered = await brand.GetStringAsync("/Discover?kind=Creator&minFollowers=40000&language=fr");
        Pages.AssertCspSafe("filters", filtered);
        Assert.Contains("Lina Studio", filtered);
        Assert.DoesNotContain("Ons Visuals", filtered);
        Assert.Contains("Filters (on)", filtered);
        Assert.Equal(HttpStatusCode.OK, (await brand.GetAsync("/Discover?kind=Creator&minFollowers=abc&maxRate=-4&fcategory=%27--")).StatusCode);

        var save = Pages.Form(filtered, $"/Relationships/Save/{Lina}") ?? throw new Xunit.Sdk.XunitException("no save button");
        var saved = await WebApp.PostForm(brand, "/Discover", save.Action, save.Fields);
        Assert.StartsWith("/Discover", saved.Headers.Location!.ToString());
        var relationships = await brand.GetStringAsync("/Relationships");
        Pages.AssertCspSafe("/Relationships", relationships);
        Assert.Contains("Lina Studio", relationships);
        foreach (var tab in new[] { "partners", "reviews" }) Pages.AssertCspSafe(tab, await brand.GetStringAsync($"/Relationships?tab={tab}"));
        // An external return URL is never followed.
        var external = await WebApp.PostForm(brand, "/Discover", save.Action, new Dictionary<string, string> { ["returnUrl"] = "https://evil.example/" });
        Assert.Equal("/Relationships", external.Headers.Location!.ToString());
        // Anonymous visitors see Discover without save buttons.
        Assert.DoesNotContain("/Relationships/Save/", await app.Browser().GetStringAsync("/Discover?kind=Creator"));
    }
}
