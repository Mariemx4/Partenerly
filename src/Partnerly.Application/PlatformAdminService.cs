using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>Platform-level grants. Only reachable from the server command line (grant-moderator) and the seed.</summary>
public sealed class PlatformAdminService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal PlatformAdminService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    public async Task<Result> GrantAsync(Guid userId, PlatformRole role, Guid? grantedBy)
    {
        var account = await data.Accounts.SingleOrDefaultAsync(a => a.Id == userId);
        if (account is not { EmailConfirmed: true }) return Result.Invalid("A confirmed account is required.");
        var existing = await data.PlatformAdmins.SingleOrDefaultAsync(a => a.UserId == userId);
        if (existing == null)
            data.PlatformAdmins.Add(new PlatformAdmin { UserId = userId, Role = role, GrantedBy = grantedBy, Active = true, GrantedUtc = clock.GetUtcNow().UtcDateTime });
        else
        {
            existing.Role = role;
            existing.Active = true;
            existing.GrantedBy = grantedBy;
            existing.GrantedUtc = clock.GetUtcNow().UtcDateTime;
        }
        audit.Record(grantedBy, null, null, AuditActions.PlatformAdminGranted, nameof(PlatformAdmin), userId, $"role={role.ToString().ToLowerInvariant()}");
        await data.SaveChangesAsync();
        return Result.Ok();
    }
}
