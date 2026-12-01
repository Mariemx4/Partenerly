using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Web.Tests;

/// <summary>V4b E2 over HTTP (Development: limits enforced, draft catalog loaded): the Plan tab and a seat race.</summary>
public sealed class V4PlanWebTests(WebApp app) : IClassFixture<WebApp>
{
    private async Task AssignAsync(Guid workspace, string code)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var admin = ActorContext.WithoutWorkspace(await app.CreateUserAsync($"adm{Guid.NewGuid():N}@example.test"), PlatformRole.Admin, null);
        var r = await scope.ServiceProvider.GetRequiredService<PlanService>().AssignAsync(admin, workspace, ProposedPlans.Id(code));
        Assert.True(r.Succeeded, r.Message);
    }

    private static Dictionary<string, string> Invite(string email) => new()
    {
        ["Email"] = email, ["RoleId"] = RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Brand && r.Code == "viewer").Id.ToString()
    };

    [Fact]
    public async Task Two_simultaneous_invites_for_the_last_seat_over_http_have_one_winner_and_the_plan_tab_shows_usage()
    {
        var owner = await app.CreateOwnerAsync(WorkspaceType.Brand);
        await AssignAsync(owner.Workspace, "brand-business"); // 5 seats
        var first = await app.SignInAsync(owner.Email);
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(first, "/Members", "/Members/Invite", Invite($"seat{i}{Guid.NewGuid():N}@example.test"))).StatusCode);
        var second = await app.SignInAsync(owner.Email);
        var token1 = await WebApp.AntiforgeryToken(first, "/Members");
        var token2 = await WebApp.AntiforgeryToken(second, "/Members");
        FormUrlEncodedContent Form(string token) => new(new Dictionary<string, string>(Invite($"race{Guid.NewGuid():N}@example.test")) { ["__RequestVerificationToken"] = token });
        await Task.WhenAll(first.PostAsync("/Members/Invite", Form(token1)), second.PostAsync("/Members/Invite", Form(token2)));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
            Assert.Equal(4, await db.Set<Invitation>().CountAsync(i => i.WorkspaceId == owner.Workspace && i.Status == InvitationStatus.Pending));
        }
        var pages = await Task.WhenAll(first.GetStringAsync("/Members"), second.GetStringAsync("/Members"));
        Assert.Single(pages, html => WebUtility.HtmlDecode(html).Contains(PlanFeatures.Full(PlanFeatures.TeamSeats)));

        var plan = await first.GetStringAsync("/Settings?tab=plan");
        Pages.AssertCspSafe("/Settings?tab=plan", plan);
        Assert.Contains("Current plan: Business", plan);
        Assert.Contains("Pricing not final", plan);
        // A viewer never gets the Plan tab (it falls back to the account tab).
        var viewer = await app.SignInAsync(await app.AddMemberAsync(owner.Workspace, WorkspaceType.Brand, "viewer"));
        Assert.DoesNotContain("Current plan", await viewer.GetStringAsync("/Settings?tab=plan"));
    }
}
