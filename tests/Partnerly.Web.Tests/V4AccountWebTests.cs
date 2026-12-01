using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>V4b E1 over HTTP: terms gate, registration acceptance, own-data export and account deletion.</summary>
public sealed partial class V4AccountWebTests(WebApp app) : IClassFixture<WebApp>
{
    [GeneratedRegex("href=\"(/MyData/Download/[^\"]+)\"")]
    private static partial Regex DownloadLink();

    private async Task<ActorContext> ActorAsync(Guid user, Guid workspace)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ActorResolver>().ResolveAsync(user, workspace, "127.0.0.1");
    }

    private async Task<T> Call<TService, T>(Func<TService, Task<T>> f) where TService : notnull
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await f(scope.ServiceProvider.GetRequiredService<TService>());
    }

    [Fact]
    public async Task Registration_requires_accepting_the_terms_and_an_unaccepted_version_gates_every_page()
    {
        var anonymous = app.Browser();
        var refused = await WebApp.PostForm(anonymous, "/Account/Register", "/Account/Register", new Dictionary<string, string>
        {
            ["Name"] = "No Terms", ["Kind"] = "Brand", ["Email"] = $"noterms{Guid.NewGuid():N}@example.test", ["Password"] = "Brand-New-Pass!26", ["AcceptTerms"] = "false"
        });
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Accept the terms of use", await refused.Content.ReadAsStringAsync());
        Pages.AssertCspSafe("/Legal/Terms", await anonymous.GetStringAsync("/Legal/Terms"));

        // A person who has not accepted the current versions is sent to the acceptance page first.
        var email = $"gate{Guid.NewGuid():N}@example.test";
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
            Assert.True((await users.CreateAsync(new IdentityUser<Guid> { Id = Guid.NewGuid(), Email = email, UserName = email, EmailConfirmed = true }, WebApp.Password)).Succeeded);
        }
        var client = await app.SignInAsync(email);
        var gated = await client.GetAsync("/Workspace/Select");
        Assert.StartsWith("/Legal/Accept", gated.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/workspaces/me")).StatusCode);
        var accept = await client.GetStringAsync(gated.Headers.Location!.ToString());
        Pages.AssertCspSafe("/Legal/Accept", accept);
        var accepted = await WebApp.PostForm(client, "/Legal/Accept", "/Legal/Accept", new Dictionary<string, string> { ["accept"] = "true", ["returnUrl"] = "/Workspace/Select" });
        Assert.Equal("/Workspace/Select", accepted.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Workspace/Select")).StatusCode);
    }

    [Fact]
    public async Task Export_needs_a_recent_password_and_downloads_once()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var client = await app.SignInAsync(email);
        Pages.AssertCspSafe("/MyData", await client.GetStringAsync("/MyData"));
        var first = await WebApp.PostForm(client, "/MyData", "/MyData/Export", new Dictionary<string, string> { ["back"] = "/MyData" });
        Assert.StartsWith("/Security/Confirm", first.Headers.Location!.ToString());
        await Staff.ConfirmPasswordAsync(client, "/MyData");
        var ready = await WebApp.PostForm(client, "/MyData", "/MyData/Export", new Dictionary<string, string> { ["back"] = "/MyData" });
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var html = await ready.Content.ReadAsStringAsync();
        Pages.AssertCspSafe("/MyData/Export", html);
        var link = WebUtility.HtmlDecode(DownloadLink().Match(html).Groups[1].Value);
        var other = await app.SignInAsync((await app.CreateOwnerAsync(WorkspaceType.Brand)).Email);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(link)).StatusCode);
        var zip = await client.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, zip.StatusCode);
        Assert.Equal("application/zip", zip.Content.Headers.ContentType!.MediaType);
        Assert.Contains("no-store", zip.Headers.CacheControl!.ToString());
        using (var archive = new ZipArchive(await zip.Content.ReadAsStreamAsync()))
            Assert.Contains(archive.Entries, e => e.Name == "account.json");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(link)).StatusCode);
    }

    [Fact]
    public async Task Deleting_an_account_needs_csrf_a_recent_password_and_the_typed_word_and_keeps_counterparty_history()
    {
        // A brand with a finance member, a creator, an accepted deal and a reported deposit.
        var brand = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var creator = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var financeEmail = await app.AddMemberAsync(brand.Workspace, WorkspaceType.Brand, "finance");
        var brandActor = await ActorAsync(brand.User, brand.Workspace);
        var creatorActor = await ActorAsync(creator.User, creator.Workspace);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var campaign = (await Call<CampaignService, Result<Guid>>(s => s.CreateAsync(brandActor, new CreateCampaignRequest(null, "Deletion check", "Studio shots.", 1000m, today.AddDays(14))))).Value;
        var terms = new OfferTerms(800m, today.AddDays(2), today.AddDays(20), "Organic social", 90, 50m, 2, "Hello", null, [new DeliverableSpec("Reel", "Instagram", 1, today.AddDays(10))]);
        var deal = (await Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(creatorActor, campaign, terms))).Value;
        var details = (await Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(brandActor, deal))).Value!;
        Assert.True((await Call<PartnershipService, Result>(s => s.AcceptAsync(brandActor, deal, details.VersionNo, details.Revision))).Succeeded);
        var finance = await app.SignInAsync(financeEmail);
        var otherSession = await app.SignInAsync(financeEmail); // another browser of the same person
        var financeId = (await Call<UserManager<IdentityUser<Guid>>, IdentityUser<Guid>?>(u => u.FindByEmailAsync(financeEmail)))!.Id;
        var financeActor = await ActorAsync(financeId, brand.Workspace);
        var deposit = (await Call<PaymentService, Result<FinanceDto>>(s => s.FinanceAsync(financeActor))).Value!.Rows.Single(o => o.Kind == ObligationKind.Deposit);
        Assert.True((await Call<PaymentService, Result>(s => s.ReportAsync(financeActor, deposit.Id, deposit.Revision,
            new ReportTransferRequest(PaymentMethod.BankTransfer, "VIR-KEEP", today, null)))).Succeeded);

        // No antiforgery token: refused. No recent password: sent to the confirmation page, nothing deleted.
        var forged = await finance.PostAsync("/MyData/Delete", new FormUrlEncodedContent(new Dictionary<string, string> { ["confirmation"] = "DELETE" }));
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.StartsWith("/Security/Confirm", (await finance.GetAsync("/MyData/Delete")).Headers.Location!.ToString());
        var early = await WebApp.PostForm(finance, "/MyData", "/MyData/Delete", new Dictionary<string, string> { ["confirmation"] = "DELETE", ["back"] = "/MyData/Delete" });
        Assert.StartsWith("/Security/Confirm", early.Headers.Location!.ToString());
        await Staff.ConfirmPasswordAsync(finance, "/MyData/Delete");
        Pages.AssertCspSafe("/MyData/Delete", await finance.GetStringAsync("/MyData/Delete"));
        var wrong = await WebApp.PostForm(finance, "/MyData/Delete", "/MyData/Delete", new Dictionary<string, string> { ["confirmation"] = "yes", ["back"] = "/MyData/Delete" });
        Assert.Equal("/MyData/Delete", wrong.Headers.Location!.ToString());
        var done = await WebApp.PostForm(finance, "/MyData/Delete", "/MyData/Delete", new Dictionary<string, string> { ["confirmation"] = "DELETE", ["back"] = "/MyData/Delete" });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Contains("Your account was deleted", await done.Content.ReadAsStringAsync());

        // The old session is dead and the person cannot sign in again.
        Assert.Contains("/Account/Login", (await finance.GetAsync("/Records/Finance")).Headers.Location!.ToString());
        // The other browser is signed out on its very next request (rotated stamp, V4b E4); the deleted state blocks it too.
        Assert.Contains("/Account/Login", (await otherSession.GetAsync("/Records/Finance")).Headers.Location!.ToString());
        var login = await WebApp.PostForm(app.Browser(), "/Account/Login", "/Account/Login", new Dictionary<string, string> { ["Email"] = financeEmail, ["Password"] = WebApp.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // The creator (counterparty) and the brand owner still see the reported transfer.
        var creatorClient = await app.SignInAsync(creator.Email);
        Assert.Contains("VIR-KEEP", await creatorClient.GetStringAsync($"/Collaborations/Details/{deal}?tab=payments"));
        var owner = await app.SignInAsync(brand.Email);
        Assert.Contains("VIR-KEEP", await owner.GetStringAsync("/Records/Finance"));
        // The creator owner, with an open collaboration, is blocked with a clear message.
        await Staff.ConfirmPasswordAsync(creatorClient, "/MyData/Delete");
        Assert.Contains("last owner", WebUtility.HtmlDecode(await creatorClient.GetStringAsync("/MyData/Delete")));
    }
}
