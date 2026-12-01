using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Delivers one email; returns false (or throws) when the relay did not accept it, so the job is retried.</summary>
public delegate Task<bool> DeliverEmail(string address, string subject, string body, string path);

/// <summary>
/// Notification emails (V4b E3) from the outbox that every notification gets in its own commit. When a job runs, the
/// recipients are worked out again: active members of the addressed workspace (or the one person for personal kinds)
/// whose current role still lets them read that notification (same rule as the bell), with a confirmed email, not
/// suspended or deleted, who did not untick its category. The email says only "you have a new … on Partnerly" with a
/// link that needs sign-in; never amounts or text. A failure never touches the business change; jobs back off and stop
/// after <see cref="EmailOutboxItem.MaxAttempts"/>.
/// </summary>
public sealed class NotificationMailService
{
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)];
    private static readonly TimeSpan Claim = TimeSpan.FromMinutes(10);

    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly ActorResolver resolver;

    internal NotificationMailService(IPartnerlyData data, TimeProvider clock, ActorResolver resolver)
    {
        this.data = data;
        this.clock = clock;
        this.resolver = resolver;
    }

    /// <summary>Processes due jobs; returns how many were handled. Safe with several senders (each job is claimed first).</summary>
    public async Task<int> ProcessDueAsync(DeliverEmail deliver, int batch = 20)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await data.EmailOutbox.AsNoTracking().Where(o => o.Status == OutboxStatus.Pending && o.NextAttemptUtc <= now)
            .OrderBy(o => o.Id).Select(o => new { o.Id, o.Attempts }).Take(batch).ToListAsync();
        var handled = 0;
        foreach (var job in due)
        {
            // Claim: only the sender that moves NextAttemptUtc forward first works on it (a crash retries after the claim).
            var claimed = await data.EmailOutbox.Where(o => o.Id == job.Id && o.Status == OutboxStatus.Pending && o.Attempts == job.Attempts && o.NextAttemptUtc <= now)
                .ExecuteUpdateAsync(u => u.SetProperty(o => o.Attempts, o => o.Attempts + 1).SetProperty(o => o.NextAttemptUtc, now + Claim));
            if (claimed != 1) continue;
            handled++;
            string? error = null;
            var sent = 0;
            try { sent = await SendAsync(job.Id, deliver); }
            catch (Exception ex) when (ex is not OperationCanceledException) { error = ex.GetType().Name; }
            var attempts = job.Attempts + 1;
            if (error == null)
                await data.EmailOutbox.Where(o => o.Id == job.Id).ExecuteUpdateAsync(u => u
                    .SetProperty(o => o.Status, OutboxStatus.Sent).SetProperty(o => o.SentUtc, now).SetProperty(o => o.Recipients, sent).SetProperty(o => o.LastError, (string?)null));
            else
                await data.EmailOutbox.Where(o => o.Id == job.Id).ExecuteUpdateAsync(u => u
                    .SetProperty(o => o.Status, attempts >= EmailOutboxItem.MaxAttempts ? OutboxStatus.Failed : OutboxStatus.Pending)
                    .SetProperty(o => o.NextAttemptUtc, now + Backoff[Math.Min(attempts - 1, Backoff.Length - 1)])
                    .SetProperty(o => o.LastError, error));
        }
        return handled;
    }

    /// <summary>Sends to every eligible member; throws if any delivery fails (the whole job is retried; see the docs).</summary>
    private async Task<int> SendAsync(long id, DeliverEmail deliver)
    {
        var notificationId = await data.EmailOutbox.Where(o => o.Id == id).Select(o => o.NotificationId).SingleAsync();
        var n = await data.Notifications.AsNoTracking().SingleAsync(x => x.Id == notificationId);
        var category = EmailCategories.Of(n.Kind);
        var candidates = await data.Memberships.AsNoTracking()
            .Where(m => m.WorkspaceId == n.RecipientId && m.Status == MembershipStatus.Active && (n.RecipientUserId == null || m.UserId == n.RecipientUserId))
            .Select(m => m.UserId).Distinct().ToListAsync();
        var sent = 0;
        foreach (var user in candidates)
        {
            var account = await data.Accounts.SingleOrDefaultAsync(a => a.Id == user);
            if (account is not { EmailConfirmed: true, Email: { } email }) continue;
            var preference = await data.UserPreferences.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == user) ?? new UserPreference();
            if (!preference.Wants(category)) continue;
            // The same visibility rule as the bell, for this member as of now (role, party, personal recipient, suspension).
            var actor = await resolver.ResolveAsync(user, n.RecipientId, null);
            if (actor.WorkspaceId != n.RecipientId || !await NotificationService.Visible(data, actor).AnyAsync(x => x.Id == n.Id)) continue;
            var words = EmailCategories.Words(n.Kind);
            if (!await deliver(email, $"New {words} on Partnerly",
                    $"You have a new {words} on Partnerly. Sign in to see it.\n\nTo change which emails you receive, open Settings → Notifications.",
                    "/Workspace/Notifications"))
                throw new InvalidOperationException("The mail relay did not accept the message.");
            sent++;
        }
        return sent;
    }
}
