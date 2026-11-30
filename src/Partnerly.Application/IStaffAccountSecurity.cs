namespace Partnerly.Application;

/// <summary>Identity operations used only after governance authorization, within the shared database transaction.</summary>
public interface IStaffAccountSecurity
{
    Task ResetMfaAsync(Guid userId);
    Task RevokeSessionsAsync(Guid userId);
}
