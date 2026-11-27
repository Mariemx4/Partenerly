using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record ModerationRow(Guid Id, string Name, WorkspaceType Type, bool Listed, bool HiddenByModerator);

/// <summary>Directory moderation for platform admins and moderators (PlatformAdmins), never for workspace roles.</summary>
public sealed class ModerationService
{
    private readonly IPartnerlyData data;
    private readonly IAuditLog audit;

    internal ModerationService(IPartnerlyData data, IAuditLog audit)
    {
        this.data = data;
        this.audit = audit;
    }

    public async Task<Result<IReadOnlyList<ModerationRow>>> ListAsync(ActorContext actor)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        return await data.Workspaces.AsNoTracking().OrderBy(w => w.Name)
            .Select(w => new ModerationRow(w.Id, w.Name, w.Type, w.Listed, w.HiddenByModerator)).ToListAsync();
    }

    public async Task<Result> SetVisibilityAsync(ActorContext actor, Guid workspaceId, bool hidden)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var workspace = await data.Workspaces.SingleOrDefaultAsync(w => w.Id == workspaceId);
        if (workspace == null) return Result.NotFound();
        workspace.HiddenByModerator = hidden;
        audit.Record(actor.UserId, workspaceId, actor.IpAddress, AuditActions.ModerationVisibility, nameof(Workspace), workspaceId, $"hidden={hidden}");
        await data.SaveChangesAsync();
        return Result.Ok(hidden ? "The profile is hidden from the directory." : "The restriction was lifted.");
    }
}
