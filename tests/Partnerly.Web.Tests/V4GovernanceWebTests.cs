using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

public sealed class V4GovernanceWebTests(GovernanceApp app) : IClassFixture<GovernanceApp>
{
    [Fact]
    public async Task Workspace_suspension_blocks_next_request_and_counterparty_keeps_history()
    {
        const string collaboration = "/Collaborations/Details/10370000-0000-4000-8000-000000000009";
        var brand = await Pages.DemoAsync(app, "Brand");
        var creator = await Pages.DemoAsync(app, "Creator");
        var moderator = await Governance.ModeratorAsync(app);
        Assert.True(Staff.Denied(await brand.GetAsync("/Governance/Users")));
        Assert.True(Staff.Denied(await brand.GetAsync("/Governance/Audit")));
        var page = await moderator.GetStringAsync("/Governance/Users?query=maison@partnerly.example");
        Pages.AssertCspSafe("/Governance/Users", page);
        var form = Pages.Form(page, "/Governance/SuspendWorkspace/" + Governance.MaisonBloom)!.Value;
        form.Fields["suspended"] = "true"; form.Fields["reason"] = "Workspace policy violation confirmed.";
        var first = await WebApp.PostForm(moderator, "/Governance/Users", form.Action, form.Fields);
        Assert.StartsWith("/Security/Confirm", first.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await brand.GetAsync(collaboration)).StatusCode);
        await Staff.ConfirmPasswordAsync(moderator, "/Governance/Users");
        Assert.Equal(HttpStatusCode.BadRequest, (await moderator.PostAsync(form.Action, new FormUrlEncodedContent(form.Fields))).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(moderator, "/Governance/Users", form.Action, form.Fields)).StatusCode);
        Assert.True(Staff.Denied(await brand.GetAsync(collaboration)));
        var retained = await creator.GetStringAsync(collaboration);
        Assert.Contains("suspended", retained);
        Assert.Contains("Maison Bloom", retained);
        Assert.Equal(HttpStatusCode.NotFound, (await creator.GetAsync("/Discover/Details/" + Governance.MaisonBloom)).StatusCode);
        var audit = await moderator.GetStringAsync("/Governance/Audit?action=workspace.suspended");
        Pages.AssertCspSafe("/Governance/Audit", audit);
        Assert.Contains("workspace.suspended", audit);
    }
    [Fact]
    public async Task Mfa_reset_requires_reauth_and_removes_staff_access_on_next_request()
    {
        var email = await Staff.CreateAsync(app);
        var (key, _) = await Staff.EnrollAsync(await app.SignInAsync(email));
        var target = await Staff.SignInWithMfaAsync(app, email, key);
        var mod = await Governance.ModeratorAsync(app);
        await using var scope = app.Services.CreateAsyncScope();
        var id = (await scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser<Guid>>>().FindByEmailAsync(email))!.Id;
        var reset = new Dictionary<string,string> { ["reason"] = "Account owner requested authenticator recovery.", ["back"] = "/Governance/Users" };
        Assert.StartsWith("/Security/Confirm", (await WebApp.PostForm(mod, "/Governance/Users", "/Governance/ResetMfa/" + id, reset)).Headers.Location!.ToString());
        await Staff.ConfirmPasswordAsync(mod, "/Governance/Users");
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(mod, "/Governance/Users", "/Governance/ResetMfa/" + id, reset)).StatusCode);
        Assert.True(Staff.Denied(await target.GetAsync("/Moderation")));
    }
}
