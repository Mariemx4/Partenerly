using System.Net;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

public sealed class V4DisputeWebTests(GovernanceApp app) : IClassFixture<GovernanceApp>
{
    [Fact]
    public async Task Mfa_moderator_resolves_a_payment_dispute_escalated_by_brand()
    {
        const string path = "/Collaborations/Details/10370000-0000-4000-8000-000000000009?tab=payments";
        var brand = await Pages.DemoAsync(app, "Brand");
        var form = Pages.Form(await brand.GetStringAsync(path), "/Payments/Dispute/")!.Value;
        form.Fields["reason"] = "Please investigate this payment.";
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, path, form.Action, form.Fields)).StatusCode);
        var escalate = Pages.Form(await brand.GetStringAsync(path), "/Payments/Escalate/")!.Value;
        escalate.Fields["detail"] = "Please return this payment to pending.";
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(brand, path, escalate.Action, escalate.Fields)).StatusCode);
        var moderator = await Governance.ModeratorAsync(app);
        var queue = await moderator.GetStringAsync("/Moderation/Disputes?kind=PaymentDispute");
        var match = System.Text.RegularExpressions.Regex.Match(queue, "href=\"(/Moderation/Case/[^\"]+)\"");
        Assert.True(match.Success);
        var casePath = match.Groups[1].Value;
        var resolve = Pages.Form(await moderator.GetStringAsync(casePath), "/Moderation/Resolve/")!.Value;
        resolve.Fields["outcome"] = "BackToPending";
        resolve.Fields["reason"] = "No accepted proof of transfer was provided.";
        Assert.Equal(HttpStatusCode.Redirect, (await WebApp.PostForm(moderator, casePath, resolve.Action, resolve.Fields)).StatusCode);
        Assert.Contains("Back to pending", await moderator.GetStringAsync(casePath));
        Assert.Contains("Partnerly moderation", await brand.GetStringAsync(path));
    }
}
