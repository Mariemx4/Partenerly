using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Tests;

/// <summary>Real SMTP to the compose Mailpit (`docker compose up -d mail`), the outbox sender running every second.</summary>
public sealed class MailpitApp : WebApp
{
    public static readonly Uri Api = new("http://127.0.0.1:8025/");
    protected override bool CaptureMail => false;
    protected override IDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Mail:Host"] = "127.0.0.1", ["Mail:Port"] = "1025", ["Mail:Origin"] = "http://localhost:5080", ["Mail:OutboxIntervalSeconds"] = "1"
    };
}

/// <summary>V4b E3 over the real pipeline: a proposal → notification → outbox → SMTP → Mailpit, with no private content.</summary>
public sealed class V4EmailWebTests(MailpitApp app) : IClassFixture<MailpitApp>
{
    private static async Task<JsonElement?> WaitForMailAsync(string to)
    {
        using var mailpit = new HttpClient { BaseAddress = MailpitApp.Api };
        for (var i = 0; i < 40; i++)
        {
            var found = await mailpit.GetFromJsonAsync<JsonElement>($"api/v1/search?query={Uri.EscapeDataString($"to:\"{to}\"")}");
            var messages = found.GetProperty("messages");
            if (messages.GetArrayLength() > 0)
                return await mailpit.GetFromJsonAsync<JsonElement>($"api/v1/message/{messages[0].GetProperty("ID").GetString()}");
            await Task.Delay(500);
        }
        return null;
    }

    [Fact]
    public async Task A_proposal_sends_a_short_email_to_the_brand_through_mailpit()
    {
        var brand = await app.CreateOwnerAsync(WorkspaceType.Brand);
        var creator = await app.CreateOwnerAsync(WorkspaceType.Creator);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var resolver = scope.ServiceProvider.GetRequiredService<ActorResolver>();
            var b = await resolver.ResolveAsync(brand.User, brand.Workspace, null);
            var c = await resolver.ResolveAsync(creator.User, creator.Workspace, null);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var campaign = (await scope.ServiceProvider.GetRequiredService<CampaignService>()
                .CreateAsync(b, new CreateCampaignRequest(null, "Secret Launch", "Confidential brief.", 1234m, today.AddDays(14)))).Value;
            var applied = await scope.ServiceProvider.GetRequiredService<PartnershipService>().ApplyAsync(c, campaign,
                new OfferTerms(777m, today.AddDays(2), today.AddDays(20), "Organic social", 90, 50m, 1, "Private note", null, [new DeliverableSpec("Reel", "Instagram", 1, today.AddDays(10))]));
            Assert.True(applied.Succeeded, applied.Message);
        }
        var message = await WaitForMailAsync(brand.Email) ?? throw new Xunit.Sdk.XunitException("No email reached Mailpit. Is `docker compose up -d mail` running?");
        Assert.Equal("New proposal update on Partnerly", message.GetProperty("Subject").GetString());
        var text = message.GetProperty("Text").GetString()!;
        Assert.Contains("http://localhost:5080/Workspace/Notifications", text);
        foreach (var secret in new[] { "777", "1234", "Secret Launch", "Private note", "Confidential" }) Assert.DoesNotContain(secret, text);
        // The creator (who sent it) receives nothing.
        using var mailpit = new HttpClient { BaseAddress = MailpitApp.Api };
        var creatorMail = await mailpit.GetFromJsonAsync<JsonElement>($"api/v1/search?query={Uri.EscapeDataString($"to:\"{creator.Email}\"")}");
        Assert.Equal(0, creatorMail.GetProperty("messages").GetArrayLength());
    }
}
