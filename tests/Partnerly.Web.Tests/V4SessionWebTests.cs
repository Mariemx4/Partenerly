using System.Net;
using System.Web;
using Microsoft.AspNetCore.Identity;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>
/// V4b E4 with the production settings (no test override of the stamp interval): a password or email change ends every
/// other session on its very next request, while the session that made the change stays signed in.
/// </summary>
public sealed class V4SessionWebTests(WebApp app) : IClassFixture<WebApp>
{
    [Fact]
    public void The_security_stamp_is_validated_on_every_request()
    {
        var options = app.Services.GetService(typeof(Microsoft.Extensions.Options.IOptions<SecurityStampValidatorOptions>))
            as Microsoft.Extensions.Options.IOptions<SecurityStampValidatorOptions>;
        Assert.Equal(TimeSpan.Zero, options!.Value.ValidationInterval);
    }

    [Fact]
    public async Task A_password_change_signs_out_other_sessions_immediately()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Creator);
        var here = await app.SignInAsync(email);
        var other = await app.SignInAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/Workspace")).StatusCode);
        var changed = await WebApp.PostForm(here, "/Settings", "/Settings/Password",
            new Dictionary<string, string> { ["CurrentPassword"] = WebApp.Password, ["NewPassword"] = "Fresh-Password!29", ["ConfirmPassword"] = "Fresh-Password!29" });
        Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode);
        Assert.Contains("/Account/Login", (await other.GetAsync("/Workspace")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/Workspace")).StatusCode);
    }

    [Fact]
    public async Task An_email_change_signs_out_other_sessions_immediately()
    {
        var (_, _, email) = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var here = await app.SignInAsync(email);
        var other = await app.SignInAsync(email);
        var newEmail = $"moved{Guid.NewGuid():N}@example.test";
        await WebApp.PostForm(here, "/Settings", "/Settings/Email", new Dictionary<string, string> { ["NewEmail"] = newEmail, ["CurrentPassword"] = WebApp.Password });
        var link = app.Mail.Sent.Single(m => m.To == newEmail).Path;
        var query = HttpUtility.ParseQueryString(new Uri("https://x" + link).Query);
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(here, link, "/Settings/ConfirmEmail",
            new Dictionary<string, string> { ["target"] = query["target"]!, ["code"] = query["code"]! })).StatusCode);
        Assert.Contains("/Account/Login", (await other.GetAsync("/Workspace")).Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await here.GetAsync("/Workspace")).StatusCode);
    }
}
