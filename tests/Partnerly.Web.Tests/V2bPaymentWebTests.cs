using System.Net;
using System.Net.Http.Headers;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step B1 over HTTP: Finances / Earnings pages, the payment dialog actions, proof download headers, denials.</summary>
public sealed class V2bPaymentWebTests(SeededApp app) : IClassFixture<SeededApp>
{
    private const string Seeded = "10370000-0000-4000-8000-000000000009"; // Maison Bloom × Lina Studio
    private const string MaisonBloom = "10370000-0000-4000-8000-000000000001";
    private static readonly string Payments = $"/Collaborations/Details/{Seeded}?tab=payments";

    [Fact]
    public async Task Finances_and_earnings_render_with_tabs_and_filters()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        foreach (var path in new[] { "/Records/Finance", "/Records/Finance?tab=invoices", "/Records/Finance?tab=summary", "/Records/Finance?filter=Paid" })
        {
            var html = await brand.GetStringAsync(path);
            Pages.AssertCspSafe(path, html);
            Assert.Contains("Finances.", html);
        }
        Assert.Contains("Remaining budget", await brand.GetStringAsync("/Records/Finance?tab=summary"));
        var creator = await Pages.DemoAsync(app, "Creator");
        var earnings = await creator.GetStringAsync("/Records/Finance?tab=summary");
        Assert.Contains("Your earnings.", earnings);
        Assert.DoesNotContain("Remaining budget", earnings);
        // Unknown filter values fall back to the full list instead of failing.
        Assert.Equal(HttpStatusCode.OK, (await creator.GetAsync("/Records/Finance?filter=Nope&campaign=not-a-guid")).StatusCode);
    }

    [Fact]
    public async Task Report_with_proof_then_reject_then_the_proof_downloads_safely()
    {
        var brand = await Pages.DemoAsync(app, "Brand");
        var page = await brand.GetStringAsync(Payments);
        var report = Pages.Form(page, "/Payments/Report/") ?? throw new Xunit.Sdk.XunitException("no report form");
        var token = await WebApp.AntiforgeryToken(brand, Payments);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent(report.Fields["revision"]), "revision" },
            { new StringContent(report.Fields["back"]), "back" },
            { new StringContent("BankTransfer"), "method" },
            { new StringContent("VIR-778"), "reference" },
            { new StringContent(DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd")), "transferredOn" },
        };
        var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8]);
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(png, "proof", "receipt.png");
        var posted = await brand.PostAsync(report.Action, form);
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal(Payments, posted.Headers.Location!.ToString());

        var creator = await Pages.DemoAsync(app, "Creator");
        var creatorPage = await creator.GetStringAsync(Payments);
        Assert.Contains("VIR-778", creatorPage);
        var proofLink = System.Text.RegularExpressions.Regex.Match(creatorPage, "href=\"(/Payments/Proof/[^\"]+)\"").Groups[1].Value.Replace("&amp;", "&");
        var proof = await creator.GetAsync(proofLink);
        Assert.Equal(HttpStatusCode.OK, proof.StatusCode);
        Assert.Equal("image/png", proof.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", proof.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("default-src 'none'; sandbox", proof.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("no-store", proof.Headers.CacheControl!.ToString());

        var reject = Pages.Form(creatorPage, "/Payments/Reject/") ?? throw new Xunit.Sdk.XunitException("no reject form");
        reject.Fields["reason"] = "No transfer with this reference.";
        Assert.Equal(Payments, (await WebApp.PostForm(creator, Payments, reject.Action, reject.Fields)).Headers.Location!.ToString());
        var after = await brand.GetStringAsync(Payments);
        Assert.Contains("No transfer with this reference.", after);
        Assert.NotNull(Pages.Form(after, "/Payments/Report/"));

        // A content manager (no finance.read) cannot download the proof or post a report; another workspace gets 404.
        var content = await app.SignInAsync(await app.AddMemberAsync(Guid.Parse(MaisonBloom), WorkspaceType.Brand, "content_manager"));
        Assert.Contains("/Account/AccessDenied", (await content.GetAsync(proofLink)).Headers.Location!.ToString());
        var grain = await app.SignInAsync("grain@partnerly.example", SeededApp.SeedPassword);
        Assert.Equal(HttpStatusCode.NotFound, (await grain.GetAsync(proofLink.Replace("/Payments/Proof/", "/Payments/Invoice/").Split('?')[0])).StatusCode);
        var again = Pages.Form(after, "/Payments/Report/")!.Value;
        var denied = await WebApp.PostForm(content, "/Workspace", again.Action, new Dictionary<string, string>(again.Fields) { ["reference"] = "X", ["method"] = "Cash", ["transferredOn"] = "2026-11-27" });
        Assert.Contains("/Account/AccessDenied", denied.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Invoice_preview_says_it_is_not_a_tax_invoice()
    {
        var creator = await Pages.DemoAsync(app, "Creator");
        var invoices = await creator.GetStringAsync("/Records/Finance?tab=invoices");
        var link = System.Text.RegularExpressions.Regex.Match(invoices, "href=\"(/Payments/Invoice/[^\"]+)\"").Groups[1].Value;
        var html = await creator.GetStringAsync(link);
        Pages.AssertCspSafe(link, html);
        Assert.Contains("Not a tax invoice", html);
        Assert.Contains("PREVIEW-", html);
    }
}
