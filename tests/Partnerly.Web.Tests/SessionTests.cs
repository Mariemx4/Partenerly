using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>The real app with the security stamp validated on every request, so session effects show immediately.</summary>
public sealed class StampEveryRequestApp : WebApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
            services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));
    }
}

public sealed class SessionTests(StampEveryRequestApp app) : IClassFixture<StampEveryRequestApp>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Revoking_one_membership_keeps_the_users_other_workspaces_signed_in()
    {
        var (_, agency, ownerEmail) = await app.CreateOwnerAsync(WorkspaceType.Agency);
        var (memberUser, creator, memberEmail) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        await app.Db.AddMemberAsync(memberUser, agency, WorkspaceType.Agency, "viewer");
        var member = await app.SignInAsync(memberEmail);
        // A second session of the same user stays on the creator workspace.
        var otherSession = await app.SignInAsync(memberEmail);
        await WebApp.PostForm(otherSession, "/Workspace/Select", "/Workspace/Switch", new Dictionary<string, string> { ["workspaceId"] = creator.ToString() });
        await WebApp.PostForm(member, "/Workspace/Select", "/Workspace/Switch", new Dictionary<string, string> { ["workspaceId"] = agency.ToString() });

        var owner = await app.SignInAsync(ownerEmail);
        var team = await owner.GetStringAsync("/Members");
        var membershipId = Regex.Match(team[team.IndexOf(memberEmail, StringComparison.Ordinal)..], "name=\"membershipId\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(owner, "/Members", "/Members/Revoke", new Dictionary<string, string> { ["membershipId"] = membershipId })).StatusCode);

        // The revoked workspace is gone on the next request; the session itself is still valid.
        var me = await member.GetFromJsonAsync<Partnerly.Application.MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Null(me!.Current);
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(member, "/Workspace/Select", "/Workspace/Switch", new Dictionary<string, string> { ["workspaceId"] = creator.ToString() })).StatusCode);
        var home = await member.GetAsync("/Workspace");
        Assert.True(home.StatusCode == HttpStatusCode.OK, home.Headers.Location?.ToString());
        var other = await otherSession.GetAsync("/Workspace");
        Assert.True(other.StatusCode == HttpStatusCode.OK, other.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Password_reset_signs_out_every_other_session()
    {
        var (user, _, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var session = await app.SignInAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/Workspace")).StatusCode);

        string token;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser<Guid>>>();
            token = await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(user.ToString()))!);
        }
        var reset = await WebApp.PostForm(app.Browser(), "/Account/Reset?email=x&code=y", "/Account/Reset",
            new Dictionary<string, string> { ["Email"] = email, ["Code"] = token, ["Password"] = "Another-Password!27" });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        var after = await session.GetAsync("/Workspace");
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains("/Account/Login", after.Headers.Location!.ToString());
    }
}
