using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record NewWorkspaceRequest(string Name, WorkspaceType Type);

/// <summary>Creates a workspace together with its first owner membership.</summary>
public sealed class OnboardingService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal OnboardingService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    /// <summary>Call inside the transaction that created the user so the account never exists without its workspace.</summary>
    public async Task<Result<Guid>> CreateWorkspaceAsync(Guid userId, NewWorkspaceRequest request, string? ip)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > Workspace.NameMax) return Result.Invalid("Enter a workspace name of up to 80 characters.");
        if (!Enum.IsDefined(request.Type)) return Result.Invalid("Choose a workspace type.");
        var now = clock.GetUtcNow().UtcDateTime;
        var workspace = new Workspace { Id = Guid.NewGuid(), Name = name, Type = request.Type, Listed = false, CreatedBy = userId, CreatedUtc = now };
        var membership = new Membership
        {
            Id = Guid.NewGuid(), UserId = userId, WorkspaceId = workspace.Id, RoleId = RoleCatalog.Owner(request.Type).Id,
            Status = MembershipStatus.Active, JoinedUtc = now
        };
        data.Workspaces.Add(workspace);
        data.Memberships.Add(membership);
        audit.Record(userId, workspace.Id, ip, AuditActions.WorkspaceCreated, nameof(Workspace), workspace.Id, $"type={request.Type}");
        await data.SaveChangesAsync();
        return workspace.Id;
    }
}
