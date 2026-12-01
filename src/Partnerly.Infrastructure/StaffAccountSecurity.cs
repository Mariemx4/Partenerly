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

    public async Task EraseLoginAsync(Guid userId)
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        var email = Partnerly.Domain.AccountDeletionRules.DeletedEmail(userId);
        user.Email = user.UserName = email;
        user.NormalizedEmail = user.NormalizedUserName = email.ToUpperInvariant();
        user.EmailConfirmed = false;
        user.PasswordHash = null;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        user.TwoFactorEnabled = false;
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        db.UserTokens.RemoveRange(await db.UserTokens.Where(t => t.UserId == userId).ToListAsync());
        db.UserLogins.RemoveRange(await db.UserLogins.Where(t => t.UserId == userId).ToListAsync());
        db.UserClaims.RemoveRange(await db.UserClaims.Where(t => t.UserId == userId).ToListAsync());
        db.UserRoles.RemoveRange(await db.UserRoles.Where(t => t.UserId == userId).ToListAsync());
    }

    public async Task<(string? Email, bool EmailConfirmed, bool TwoFactor)> LoginAsync(Guid userId) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new ValueTuple<string?, bool, bool>(u.Email, u.EmailConfirmed, u.TwoFactorEnabled)).SingleAsync();
}
