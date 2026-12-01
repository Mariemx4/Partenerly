using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Partnerly.Domain;
using Partnerly.Web.Controllers;

namespace Partnerly.Web.Tests;

public sealed class AccessTests(WebApp app) : IClassFixture<WebApp>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Anonymous_requests_are_denied_by_default()
    {
        var client = app.Browser();
        var page = await client.GetAsync("/Workspace");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("/Account/Login", page.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/workspaces/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Discover")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Web_page_and_api_return_the_same_workspace_data()
    {
        var (_, workspace, email) = await app.CreateOwnerAsync(WorkspaceType.Brand, "Parity Brand");
        var client = await app.SignInAsync(email);
        var api = await client.GetFromJsonAsync<Partnerly.Application.MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.NotNull(api?.Current);
        var html = await client.GetStringAsync("/Workspace/Select");
        Assert.Equal(workspace, api.Current.Id);
        Assert.Contains($"data-current-workspace=\"{api.Current.Id}\"", html);
        Assert.Contains(api.Current.Name, html);
        Assert.Contains($"{api.Current.Type} · {api.Current.Role}", html);
        Assert.Contains(string.Join(", ", api.Current.Permissions), html);
        Assert.All(api.Workspaces, w => Assert.Contains(w.WorkspaceId.ToString(), html));
    }

    [Fact]
    public async Task Switching_requires_an_active_membership()
    {
        var (_, own, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var (_, foreign, _) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = await app.SignInAsync(email);
        var denied = await WebApp.PostForm(client, "/Workspace/Select", "/Workspace/Switch", new Dictionary<string, string> { ["workspaceId"] = foreign.ToString() });
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var allowed = await WebApp.PostForm(client, "/Workspace/Select", "/Workspace/Switch", new Dictionary<string, string> { ["workspaceId"] = own.ToString() });
        Assert.Equal(HttpStatusCode.Redirect, allowed.StatusCode);
    }

    [Fact]
    public async Task Member_with_two_workspaces_switches_and_the_claim_drives_permissions()
    {
        var (_, brand, _) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var (creatorUser, creator, creatorEmail) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        await app.Db.AddMemberAsync(creatorUser, brand, WorkspaceType.Brand, "viewer");
        var client = await app.SignInAsync(creatorEmail);
        // Default workspace: the oldest membership (the creator workspace) - may not publish briefs.
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Campaigns/Create")).StatusCode);
        await WebApp.PostForm(client, "/Workspace/Select", "/Workspace/Switch", new Dictionary<string, string> { ["workspaceId"] = brand.ToString() });
        var me = await client.GetFromJsonAsync<Partnerly.Application.MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Equal(brand, me!.Current!.Id);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/Campaigns")).StatusCode); // viewer: campaign.read
        var create = await client.GetAsync("/Campaigns/Create");                         // viewer: no campaign.create
        Assert.Contains("/Account/AccessDenied", create.Headers.Location!.ToString());
        Assert.Equal(2, me.Workspaces.Count);
        Assert.Contains(me.Workspaces, w => w.WorkspaceId == creator);
    }

    [Fact]
    public async Task Revoked_membership_has_no_access_on_the_next_request()
    {
        var (owner, brand, ownerEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var memberEmail = await app.AddMemberAsync(brand, WorkspaceType.Brand, "marketing_manager");
        var member = await app.SignInAsync(memberEmail);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync("/Campaigns/Create")).StatusCode);

        var ownerClient = await app.SignInAsync(ownerEmail);
        var team = await ownerClient.GetStringAsync("/Members");
        // The first membership id after the member's email belongs to that member's row.
        var membershipId = Regex.Match(team[team.IndexOf(memberEmail, StringComparison.Ordinal)..],
            "name=\"membershipId\" value=\"([^\"]+)\"").Groups[1].Value;
        var revoke = await WebApp.PostForm(ownerClient, "/Members", "/Members/Revoke", new Dictionary<string, string> { ["membershipId"] = membershipId });
        Assert.Equal(HttpStatusCode.Redirect, revoke.StatusCode);

        var after = await member.GetAsync("/Campaigns/Create");
        Assert.Contains("/Account/AccessDenied", after.Headers.Location!.ToString());
        var me = await member.GetFromJsonAsync<Partnerly.Application.MyWorkspacesDto>("/api/v1/workspaces/me", Json);
        Assert.Null(me!.Current);
    }

    [Fact]
    public async Task Password_reset_with_unknown_email_looks_like_a_bad_token()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var client = app.Browser();
        async Task<string> Reset(string address) => await (await WebApp.PostForm(client, "/Account/Reset?email=x&code=y", "/Account/Reset",
            new Dictionary<string, string> { ["Email"] = address, ["Code"] = "not-a-real-token", ["Password"] = "Another-Pass!2026" })).Content.ReadAsStringAsync();
        var known = await Reset(email);
        var unknown = await Reset("nobody-" + Guid.NewGuid().ToString("N") + "@example.test");
        Assert.Contains(System.Net.WebUtility.HtmlEncode(AccountController.ResetInvalidMessage), known);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(AccountController.ResetInvalidMessage), unknown);

        // Policy errors are shown the same way for both.
        var weakKnown = await (await WebApp.PostForm(client, "/Account/Reset?email=x&code=y", "/Account/Reset",
            new Dictionary<string, string> { ["Email"] = email, ["Code"] = "x", ["Password"] = "short" })).Content.ReadAsStringAsync();
        Assert.DoesNotContain(System.Net.WebUtility.HtmlEncode(AccountController.ResetInvalidMessage), weakKnown);
    }

    [Fact]
    public async Task Registering_an_existing_email_shows_the_same_page()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = app.Browser();
        async Task<HttpResponseMessage> Register(string address) => await WebApp.PostForm(client, "/Account/Register", "/Account/Register",
            new Dictionary<string, string> { ["Name"] = "New Studio", ["Kind"] = "Creator", ["Email"] = address, ["Password"] = "Brand-New-Pass!26", ["AcceptTerms"] = "true" });
        var existing = await (await Register(email)).Content.ReadAsStringAsync();
        var fresh = await (await Register($"fresh{Guid.NewGuid():N}@example.test")).Content.ReadAsStringAsync();
        Assert.Contains(AccountController.RegisteredMessage, existing);
        Assert.Contains(AccountController.RegisteredMessage, fresh);
        Assert.Contains(app.Mail.Sent, m => m.To == email && m.Subject == "Your Partnerly account");
    }

    [Fact]
    public async Task Login_failure_message_is_the_same_for_unknown_and_wrong_password()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Agency);
        var client = app.Browser();
        async Task<string> Login(string address, string password) => await (await WebApp.PostForm(client, "/Account/Login", "/Account/Login",
            new Dictionary<string, string> { ["Email"] = address, ["Password"] = password })).Content.ReadAsStringAsync();
        Assert.Contains(System.Net.WebUtility.HtmlEncode(AccountController.LoginFailedMessage), await Login(email, "Wrong-Password!1"));
        Assert.Contains(System.Net.WebUtility.HtmlEncode(AccountController.LoginFailedMessage), await Login("ghost@example.test", "Wrong-Password!1"));
    }

    [Fact]
    public async Task Hidden_partnership_answers_404_not_403()
    {
        var (_, _, outsiderEmail) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = await app.SignInAsync(outsiderEmail);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Partnerships/Details/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/Campaigns/Details/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Posts_without_an_antiforgery_token_are_rejected()
    {
        var (_, workspace, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = await app.SignInAsync(email);
        var response = await client.PostAsync("/Workspace/Switch", new FormUrlEncodedContent(new Dictionary<string, string> { ["workspaceId"] = workspace.ToString() }));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
