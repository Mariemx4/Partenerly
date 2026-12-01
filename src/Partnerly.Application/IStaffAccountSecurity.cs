namespace Partnerly.Application;

/// <summary>Identity operations used only after governance authorization, within the shared database transaction.</summary>
public interface IStaffAccountSecurity
{
    Task ResetMfaAsync(Guid userId);
    Task RevokeSessionsAsync(Guid userId);
    /// <summary>V4b E1: removes the login (password, email, two-factor, external logins, tokens) and anonymizes the Identity row.</summary>
    Task EraseLoginAsync(Guid userId);
    /// <summary>The account's current sign-in email and two-factor state (for the data export).</summary>
    Task<(string? Email, bool EmailConfirmed, bool TwoFactor)> LoginAsync(Guid userId);
}
