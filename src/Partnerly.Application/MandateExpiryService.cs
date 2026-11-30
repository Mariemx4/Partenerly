using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Expiry notices are idempotent per accepted version. Access expiry itself is checked on every request.</summary>
public sealed class MandateExpiryService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    internal MandateExpiryService(IPartnerlyData data, TimeProvider clock) { this.data = data; this.clock = clock; }
    public async Task RunAsync()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var candidates = await (from m in data.Mandates.AsNoTracking()
            join v in data.MandateVersions on m.ActiveVersionId equals v.Id
            where m.Status == MandateStatus.Active && v.EndsUtc != null && v.EndsUtc <= now
                && !data.Notifications.Any(n => n.Kind == NotificationKinds.MandateExpired && n.ResourceId == v.Id)
            select new { m.AgencyId, m.Id }).OrderBy(m => m.Id).Take(100).ToListAsync();
        foreach (var candidate in candidates)
        {
            await using var tx = await data.BeginTransactionAsync();
            await data.LockWorkspaceAsync(candidate.AgencyId);
            var expired = await (from m in data.Mandates.AsNoTracking()
                join v in data.MandateVersions on m.ActiveVersionId equals v.Id
                where m.Id == candidate.Id && m.Status == MandateStatus.Active && v.EndsUtc <= now
                    && !data.Notifications.Any(n => n.Kind == NotificationKinds.MandateExpired && n.ResourceId == v.Id)
                select new { m.AgencyId, m.ClientId, VersionId = v.Id }).SingleOrDefaultAsync();
            if (expired == null) continue;
            foreach (var recipient in new[] { expired.AgencyId, expired.ClientId })
                NotificationService.Workspace(data, recipient, NotificationKinds.MandateExpired, "A representation mandate expired. Existing obligations remain in force.", expired.VersionId, now);
            await data.SaveChangesAsync(); await tx.CommitAsync();
        }
    }
}
