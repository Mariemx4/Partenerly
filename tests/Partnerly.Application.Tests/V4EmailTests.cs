using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V4b E3: the notification email outbox — recipients re-checked at send time, preferences, retries.</summary>
public sealed class V4EmailTests(World w) : IClassFixture<World>
{
    private sealed class Inbox
    {
        public ConcurrentQueue<(string To, string Subject, string Body, string Path)> Sent { get; } = new();
        public bool Accept { get; set; } = true;
        public Task<bool> Deliver(string to, string subject, string body, string path)
        {
            if (Accept) Sent.Enqueue((to, subject, body, path));
            return Task.FromResult(Accept);
        }
    }

    private async Task<int> Process(Inbox inbox) => await w.Call<NotificationMailService, int>(s => s.ProcessDueAsync(inbox.Deliver, 500));

    private async Task<string> EmailOf(Guid user) => (await w.Db.Data(d => d.Accounts.SingleAsync(a => a.Id == user))).Email!;

    [Fact]
    public async Task Every_notification_gets_one_job_and_emails_go_only_to_members_who_may_read_it()
    {
        await Process(new Inbox()); // drain what the fixture created
        var before = await w.Db.Data(d => d.Notifications.CountAsync());
        var deal = await w.NewDealAsync(); // proposal.received → brand
        Assert.Equal(await w.Db.Data(d => d.Notifications.CountAsync()) - before,
            await w.Db.Data(d => d.EmailOutbox.CountAsync(o => o.Status == OutboxStatus.Pending)));
        var inbox = new Inbox();
        Assert.True(await Process(inbox) >= 1);
        var to = inbox.Sent.Select(m => m.To).ToList();
        Assert.Contains(w.BrandEmail, to);
        Assert.Contains(await EmailOf(w.BrandMarketing.UserId), to);
        Assert.Contains(await EmailOf(w.BrandViewer.UserId), to);
        Assert.DoesNotContain(await EmailOf(w.BrandFinance.UserId), to);  // finance cannot read proposals
        Assert.DoesNotContain(await EmailOf(w.BrandContent.UserId), to);  // nor can content managers
        Assert.DoesNotContain(w.CreatorEmail, to);                         // the sender's side is not addressed
        var mail = inbox.Sent.First(m => m.To == w.BrandEmail);
        Assert.Equal("New proposal update on Partnerly", mail.Subject);
        Assert.Equal("/Workspace/Notifications", mail.Path);
        Assert.DoesNotContain("900", mail.Body);
        Assert.DoesNotContain("Brief", mail.Body);
        // Nothing is sent twice.
        var again = new Inbox();
        await Process(again);
        Assert.Empty(again.Sent);
        Assert.True(await w.Db.Data(d => d.EmailOutbox.AnyAsync(o => o.Status == OutboxStatus.Sent && o.Recipients >= 3)));
    }

    [Fact]
    public async Task Preferences_unsubscribe_and_lost_access_is_rechecked_at_send_time()
    {
        await Process(new Inbox());
        Assert.True((await w.Call<RelationshipService, Result>(s => s.UpdatePreferencesAsync(w.BrandMarketing,
            new PreferencesDto(false, true, true, true, true, true)))).Succeeded);
        // A viewer who loses access before the job runs gets nothing.
        var viewerUser = await w.Db.CreateUserAsync($"lost{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(viewerUser, w.Brand.Workspace, WorkspaceType.Brand, "viewer");
        await w.NewDealAsync();
        await w.Db.Data(async d =>
        {
            var m = await d.Memberships.SingleAsync(x => x.UserId == viewerUser);
            m.Revoke(DateTime.UtcNow);
            return await d.SaveChangesAsync();
        });
        var inbox = new Inbox();
        await Process(inbox);
        var to = inbox.Sent.Select(m => m.To).ToList();
        Assert.Contains(w.BrandEmail, to);
        Assert.DoesNotContain(await EmailOf(w.BrandMarketing.UserId), to);
        Assert.DoesNotContain(await EmailOf(viewerUser), to);
        Assert.True((await w.Call<RelationshipService, Result>(s => s.UpdatePreferencesAsync(w.BrandMarketing,
            new PreferencesDto(true, true, true, true, true, true)))).Succeeded);
    }

    [Fact]
    public async Task Mail_failures_never_undo_the_business_change_and_are_retried_with_backoff()
    {
        await Process(new Inbox());
        var deal = await w.NewDealAsync();
        var job = await w.Db.Data(d => d.EmailOutbox.Where(o => o.Status == OutboxStatus.Pending).OrderByDescending(o => o.Id).FirstAsync());
        var down = new Inbox { Accept = false };
        await Process(down);
        var after = await w.Db.Data(d => d.EmailOutbox.AsNoTracking().SingleAsync(o => o.Id == job.Id));
        Assert.Equal((OutboxStatus.Pending, 1), (after.Status, after.Attempts));
        Assert.True(after.NextAttemptUtc > w.Db.Clock.GetUtcNow().UtcDateTime);
        Assert.True((await w.Details(deal)).Revision >= 0); // the proposal itself is there
        for (var i = 0; i < EmailOutboxItem.MaxAttempts; i++)
        {
            w.Db.Clock.Advance(TimeSpan.FromHours(2));
            await Process(down);
        }
        Assert.Equal(OutboxStatus.Failed, (await w.Db.Data(d => d.EmailOutbox.AsNoTracking().SingleAsync(o => o.Id == job.Id))).Status);
    }

    [Fact]
    public async Task Migration_adds_the_outbox_up_down_up_keeping_preferences()
    {
        Assert.True((await w.Call<RelationshipService, Result>(s => s.UpdatePreferencesAsync(w.Creator, new PreferencesDto(true, false, true, true, true, true)))).Succeeded);
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_NotificationEmailOutbox")).Last());
        await migrator.MigrateAsync();
        var p = await w.Db.Data(d => d.UserPreferences.AsNoTracking().SingleAsync(x => x.UserId == w.Creator.UserId));
        Assert.Equal((false, true), (p.EmailContent, p.EmailAccount));
    }
}
