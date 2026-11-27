using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Partnerly.Application.Tests;

namespace Partnerly.Web.Tests;

/// <summary>Seeded app with a low upload rate limit.</summary>
public sealed class UploadLimitedApp : WebApp
{
    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Seed:Enabled"] = "true", ["Seed:Password"] = SeededApp.SeedPassword, ["RateLimiting:UploadsPerUser"] = "2"
    };
}

internal static class Uploads
{
    public const string Seeded = "10370000-0000-4000-8000-000000000009";

    public static async Task<HttpResponseMessage> Share(HttpClient client, string name, byte[] bytes, string contentType = "application/octet-stream",
        string? tokenPage = null)
    {
        var token = await WebApp.AntiforgeryToken(client, tokenPage ?? $"/Collaborations/Details/{Seeded}?tab=files");
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(token), "__RequestVerificationToken");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "files", name);
        return await client.PostAsync($"/Collaborations/Share/{Seeded}", form);
    }

    public static async Task<string> FileId(HttpClient client, string name)
    {
        var html = await client.GetStringAsync($"/Collaborations/Details/{Seeded}?tab=files");
        var row = html[html.IndexOf(name, StringComparison.Ordinal)..];
        return Regex.Match(row, "fileId=([0-9a-f-]{36})").Groups[1].Value;
    }
}

public sealed class V2aFileWebTests(SeededApp app) : IClassFixture<SeededApp>
{
    [Fact]
    public async Task Upload_then_download_with_safe_headers_and_404_for_outsiders()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        // The browser-sent content type is ignored: the verified type is served.
        var shared = await Uploads.Share(brand, "moodboard.png", V2aFileTests.Png(), "text/html");
        Assert.Equal($"/Collaborations/Details/{Uploads.Seeded}?tab=files", shared.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Redirect, (await Uploads.Share(brand, "brief.pdf", V2aFileTests.Pdf())).StatusCode);

        var creator = await Pages.DemoAsync(app, "Creator");
        var files = await creator.GetStringAsync($"/Collaborations/Details/{Uploads.Seeded}?tab=files");
        Pages.AssertCspSafe("files tab", files);
        Assert.Contains("moodboard.png", files);

        var image = await creator.GetAsync($"/Collaborations/Download/{Uploads.Seeded}?fileId={await Uploads.FileId(creator, "moodboard.png")}");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal("inline", image.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("nosniff", image.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("default-src 'none'; sandbox", image.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal(V2aFileTests.Png(), await image.Content.ReadAsByteArrayAsync());

        var pdfId = await Uploads.FileId(creator, "brief.pdf");
        var pdf = await creator.GetAsync($"/Collaborations/Download/{Uploads.Seeded}?fileId={pdfId}");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", pdf.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("brief.pdf", pdf.Content.Headers.ContentDisposition.FileNameStar);

        foreach (var outsider in new[] { await app.SignInAsync("kiln@partnerly.example", SeededApp.SeedPassword), await Pages.DemoAsync(app, "Agency") })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/Collaborations/Download/{Uploads.Seeded}?fileId={pdfId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Uploads.Share(outsider, "x.png", V2aFileTests.Png(), tokenPage: "/Workspace/Select")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Redirect, (await app.Browser().GetAsync($"/Collaborations/Download/{Uploads.Seeded}?fileId={pdfId}")).StatusCode); // sign-in
    }

    [Fact]
    public async Task Bad_uploads_show_a_message_and_store_nothing()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        foreach (var (name, bytes, message) in new[]
        {
            ("evil.svg", "<svg onload=alert(1)>"u8.ToArray(), "Only JPG, PNG, WEBP, PDF, MP4 or MOV"),
            ("renamed.png", V2aFileTests.Pdf(), "does not match its type"),
            ("big.png", V2aFileTests.Png(40_000), "larger than"),
            ("../../escape.png", V2aFileTests.Png(), "file name is not valid"),
        })
        {
            var response = await Uploads.Share(brand, name, bytes);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            var page = await brand.GetStringAsync(response.Headers.Location!.ToString());
            Assert.Contains(System.Net.WebUtility.HtmlEncode(message), page);
            Assert.DoesNotContain("escape.png\" ", page);
        }
    }
}

public sealed class UploadRateLimitTests(UploadLimitedApp app) : IClassFixture<UploadLimitedApp>
{
    [Fact]
    public async Task Uploads_are_rate_limited_per_user()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        Assert.Equal(HttpStatusCode.Redirect, (await Uploads.Share(brand, "a.png", V2aFileTests.Png())).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await Uploads.Share(brand, "b.png", V2aFileTests.Png())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Uploads.Share(brand, "c.png", V2aFileTests.Png())).StatusCode);
    }
}
