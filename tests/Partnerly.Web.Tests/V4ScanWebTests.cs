using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Application.Tests;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>The real app with the test antivirus (EICAR = infected) instead of the Development "allow" scanner.</summary>
public sealed class EicarApp : WebApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IMalwareScanner>(new EicarScanner()));
    }
}

/// <summary>V4b E4 over HTTP: an EICAR test file uploaded to a collaboration is blocked from download; a clean one is served.</summary>
public sealed partial class V4ScanWebTests(EicarApp app) : IClassFixture<EicarApp>
{
    [GeneratedRegex("(?<name>eicar\\.png|clean\\.png)</b>.*?href=\"(/Collaborations/Download/[^\"]+)\"", RegexOptions.Singleline)]
    private static partial Regex DownloadLink();

    [Fact]
    public async Task An_eicar_upload_is_blocked_from_download_and_the_uploader_is_told()
    {
        var brand = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var creator = await app.CreateOwnerAsync(WorkspaceType.Creator);
        Guid deal;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var resolver = scope.ServiceProvider.GetRequiredService<ActorResolver>();
            var b = await resolver.ResolveAsync(brand.User, brand.Workspace, null);
            var c = await resolver.ResolveAsync(creator.User, creator.Workspace, null);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var campaign = (await scope.ServiceProvider.GetRequiredService<CampaignService>().CreateAsync(b, new CreateCampaignRequest(null, "Scan check", "Shots.", 500m, today.AddDays(14)))).Value;
            deal = (await scope.ServiceProvider.GetRequiredService<PartnershipService>().ApplyAsync(c, campaign,
                new OfferTerms(300m, today.AddDays(2), today.AddDays(20), "Organic social", 90, 50m, 1, "Hi", null, [new DeliverableSpec("Reel", "Instagram", 1, today.AddDays(10))]))).Value;
            var partnerships = scope.ServiceProvider.GetRequiredService<PartnershipService>();
            var d = (await partnerships.GetAsync(b, deal)).Value!;
            Assert.True((await partnerships.AcceptAsync(b, deal, d.VersionNo, d.Revision)).Succeeded);
        }
        var uploader = await app.SignInAsync(creator.Email);
        var files = $"/Collaborations/Details/{deal}?tab=files";
        foreach (var (name, bytes) in new[] { ("eicar.png", V4ScanTests.EicarPng()), ("clean.png", V2aFileTests.Png()) })
        {
            var token = await WebApp.AntiforgeryToken(uploader, files);
            using var form = new MultipartFormDataContent { { new StringContent(token), "__RequestVerificationToken" } };
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, "files", name);
            Assert.Equal(HttpStatusCode.Redirect, (await uploader.PostAsync($"/Collaborations/Share/{deal}", form)).StatusCode);
        }
        var page = await uploader.GetStringAsync(files);
        var links = DownloadLink().Matches(page).ToDictionary(m => m.Groups["name"].Value, m => WebUtility.HtmlDecode(m.Groups[1].Value));
        var other = await app.SignInAsync(brand.Email);
        var blocked = await other.GetAsync(links["eicar.png"]);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains(FileService.BlockedMessage, await blocked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await uploader.GetAsync(links["eicar.png"])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync(links["clean.png"])).StatusCode);
        Assert.Contains("blocked by the virus scan", WebUtility.HtmlDecode(await uploader.GetStringAsync("/Workspace/Notifications")));
    }
}
