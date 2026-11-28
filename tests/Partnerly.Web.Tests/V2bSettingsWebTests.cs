using System.Net;
using System.Web;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Step B4 over HTTP: password change (current password, other sessions out), email change (re-confirmation), pages.</summary>
public sealed class V2bSettingsWebTests(StampEveryRequestApp app) : IClassFixture<StampEveryRequestApp>
{
    [Fact]
    public async Task Password_change_needs_the_current_password_and_signs_out_other_sessions()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var here = await app.SignInAsync(email);
        var other = await app.SignInAsync(email);
        var page = await here.GetStringAsync("/Settings");
        Pages.AssertCspSafe("/Settings", page);

        var wrong = await WebApp.PostForm(here, "/Settings", "/Settings/Password",
            new Dictionary<string, string> { ["CurrentPassword"] = "not-it-at-all", ["NewPassword"] = "Fresh-Password!28", ["ConfirmPassword"] = "Fresh-Password!28" });
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("current password is not correct", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/Workspace")).StatusCode);

        var changed = await WebApp.PostForm(here, "/Settings", "/Settings/Password",
            new Dictionary<string, string> { ["CurrentPassword"] = WebApp.Password, ["NewPassword"] = "Fresh-Password!28", ["ConfirmPassword"] = "Fresh-Password!28" });
        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/Workspace")).StatusCode);
        var after = await other.GetAsync("/Workspace");
        Assert.Contains("/Account/Login", after.Headers.Location!.ToString());
        Assert.Contains(app.Mail.Sent, m => m.To == email && m.Subject.Contains("password was changed"));
    }

    [Fact]
    public async Task Email_change_needs_the_password_and_a_link_to_the_new_address()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var (_, _, taken) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var client = await app.SignInAsync(email);
        var newEmail = $"new{Guid.NewGuid():N}@example.test";

        // Wrong password: nothing is sent.
        await WebApp.PostForm(client, "/Settings", "/Settings/Email", new Dictionary<string, string> { ["NewEmail"] = newEmail, ["CurrentPassword"] = "wrong-wrong-wrong" });
        Assert.DoesNotContain(app.Mail.Sent, m => m.To == newEmail);
        // A taken address gets the same answer and no mail (no account discovery).
        var takenAnswer = await WebApp.PostForm(client, "/Settings", "/Settings/Email", new Dictionary<string, string> { ["NewEmail"] = taken, ["CurrentPassword"] = WebApp.Password });
        Assert.Equal(HttpStatusCode.Redirect, takenAnswer.StatusCode);
        Assert.DoesNotContain(app.Mail.Sent, m => m.To == taken && m.Subject.Contains("Confirm your new"));

        await WebApp.PostForm(client, "/Settings", "/Settings/Email", new Dictionary<string, string> { ["NewEmail"] = newEmail, ["CurrentPassword"] = WebApp.Password });
        var link = app.Mail.Sent.Single(m => m.To == newEmail).Path;
        Assert.Contains(app.Mail.Sent, m => m.To == email && m.Subject.Contains("about to change"));
        Assert.DoesNotContain(newEmail, link); // the target address is encrypted in the link
        // Opening the link changes nothing; confirming (POST) does.
        var confirmPage = await client.GetStringAsync(link);
        Assert.Contains(newEmail, confirmPage);
        Assert.Equal(HttpStatusCode.OK, (await (await app.SignInAsync(email)).GetAsync("/Workspace")).StatusCode);
        var query = HttpUtility.ParseQueryString(new Uri("https://x" + link).Query);
        var tampered = await WebApp.PostForm(client, link, "/Settings/ConfirmEmail", new Dictionary<string, string> { ["target"] = "nonsense", ["code"] = query["code"]! });
        Assert.Contains("invalid or has expired", await tampered.Content.ReadAsStringAsync());
        var confirmed = await WebApp.PostForm(client, link, "/Settings/ConfirmEmail", new Dictionary<string, string> { ["target"] = query["target"]!, ["code"] = query["code"]! });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Contains(app.Mail.Sent, m => m.To == email && m.Subject.Contains("was changed"));
        // The new address signs in; the old one no longer does; the link cannot be used twice.
        Assert.Equal(HttpStatusCode.OK, (await (await app.SignInAsync(newEmail)).GetAsync("/Workspace")).StatusCode);
        var old = await WebApp.PostForm(app.Browser(), "/Account/Login", "/Account/Login", new Dictionary<string, string> { ["Email"] = email, ["Password"] = WebApp.Password });
        Assert.Equal(HttpStatusCode.OK, old.StatusCode); // the sign-in page again, with the generic failure message
        var replay = await WebApp.PostForm(client, link, "/Settings/ConfirmEmail", new Dictionary<string, string> { ["target"] = query["target"]!, ["code"] = query["code"]! });
        Assert.Contains("invalid or has expired", await replay.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Workspace_settings_are_for_workspace_managers_only()
    {
        var (_, workspace, owner) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var viewer = await app.SignInAsync(await app.AddMemberAsync(workspace, WorkspaceType.Brand, "viewer"));
        Assert.DoesNotContain("Save workspace settings", await viewer.GetStringAsync("/Settings?tab=workspace"));
        var denied = await WebApp.PostForm(viewer, "/Settings", "/Settings/Workspace", new Dictionary<string, string> { ["listed"] = "false", ["showRates"] = "false" });
        Assert.Contains("/Account/AccessDenied", denied.Headers.Location!.ToString());
        var client = await app.SignInAsync(owner);
        Assert.Contains("Save workspace settings", await client.GetStringAsync("/Settings?tab=workspace"));
        foreach (var tab in new[] { "notifications", "workspace" }) Pages.AssertCspSafe(tab, await client.GetStringAsync($"/Settings?tab={tab}"));
    }
}
