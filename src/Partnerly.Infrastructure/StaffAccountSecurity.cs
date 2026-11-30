using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;

namespace Partnerly.Infrastructure;

internal sealed class StaffAccountSecurity(PartnerlyDbContext db) : IStaffAccountSecurity
{
    public async Task ResetMfaAsync(Guid userId)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.TwoFactorEnabled = false;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        var tokens = await db.UserTokens.Where(t => t.UserId == userId && t.LoginProvider == "[AspNetUserStore]"
            && (t.Name == "AuthenticatorKey" || t.Name == "RecoveryCodes")).ToListAsync();
        db.UserTokens.RemoveRange(tokens);
    }
    public async Task RevokeSessionsAsync(Guid userId)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
    }
}
