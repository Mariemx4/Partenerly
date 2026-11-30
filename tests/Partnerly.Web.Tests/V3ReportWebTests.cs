using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step C6 over HTTP: Reports render CSP-safe for every workspace type; export is POST-only, CSV, and rate-limited.</summary>
public sealed class V3ReportWebTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public async Task Reports_pages_and_export()
    {
        foreach (var type in new[] { WorkspaceType.Brand, WorkspaceType.Creator, WorkspaceType.Agency })
        {
            var (_, _, email) = await app.CreateOwnerAsync(type, $"Reports {type}");
            var client = await app.SignInAsync(email);
            var html = await client.GetStringAsync("/Reports");
            Pages.AssertCspSafe($"/Reports ({type})", html);
            Assert.Contains("Self-reported", html);
            Assert.Contains("href=\"/Reports\"", await client.GetStringAsync("/Workspace")); // a real menu item, not "Soon"
        }

        var (_, brandId, brandEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Export Brand");
        var brand = await app.SignInAsync(brandEmail);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await brand.GetAsync("/Reports/Export")).StatusCode);
        var first = await WebApp.PostForm(brand, "/Reports", "/Reports/Export", new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("text/csv", first.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("\"Client\",\"Collaboration\"", (await first.Content.ReadAsStringAsync()).TrimStart('﻿'));
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++) statuses.Add((await WebApp.PostForm(brand, "/Reports", "/Reports/Export", new Dictionary<string, string>())).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);

        // A brand member without report.read (finance) gets access denied.
        var financeEmail = await app.AddMemberAsync(brandId, WorkspaceType.Brand, "finance");
        var finance = await app.SignInAsync(financeEmail);
        Assert.Equal(HttpStatusCode.Redirect, (await finance.GetAsync("/Reports")).StatusCode);
    }
}
