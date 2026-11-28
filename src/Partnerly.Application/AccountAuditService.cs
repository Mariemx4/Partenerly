namespace Partnerly.Application;

/// <summary>Audit entries for account events decided in the web layer (Identity sign-in happens there).</summary>
public sealed class AccountAuditService
{
    private readonly IAuditLog audit;

    internal AccountAuditService(IAuditLog audit) => this.audit = audit;

    /// <summary>A demo button signed someone in without a password (Development only). Committed immediately.</summary>
    public Task RecordDemoSignInAsync(Guid userId, Guid? workspaceId, string? ip, string account) =>
        audit.RecordNowAsync(userId, workspaceId, ip, AuditActions.DemoSignIn, "Account", userId, $"account={account}");

    /// <summary>Password changed / email change requested / email changed (Identity runs in the web layer). Never the values.</summary>
    public Task RecordAccountChangeAsync(Guid userId, Guid? workspaceId, string? ip, string action) =>
        audit.RecordNowAsync(userId, workspaceId, ip, action, "Account", userId);
}
