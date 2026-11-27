using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record CurrentWorkspaceDto(Guid Id, string Name, WorkspaceType Type, string Role, IReadOnlyList<string> Permissions);
public sealed record MyWorkspacesDto(CurrentWorkspaceDto? Current, IReadOnlyList<WorkspaceChoice> Workspaces, bool IsPlatformModerator);
public sealed record OverviewDto(CurrentWorkspaceDto Workspace, int Briefs, int Deals, int Unread, IReadOnlyList<ProposalSummary> Recent);
public sealed record WorkspaceProfileDto(string Name, string City, string Specialty, string Bio, bool Listed);
public sealed record UpdateProfileRequest(string Name, string City, string Specialty, string Bio, bool Listed);
public sealed record NotificationDto(long Id, string Text, bool IsRead, DateTime CreatedUtc);

/// <summary>The current workspace: identity, overview, profile and notifications.</summary>
public sealed class WorkspaceService
{
    private readonly IPartnerlyData data;
    private readonly ActorResolver actors;

    internal WorkspaceService(IPartnerlyData data, ActorResolver actors)
    {
        this.data = data;
        this.actors = actors;
    }

    /// <summary>Used by both the web workspace page and GET /api/v1/workspaces/me.</summary>
    public async Task<MyWorkspacesDto> MineAsync(ActorContext actor)
    {
        var choices = await actors.ListWorkspacesAsync(actor.UserId);
        return new MyWorkspacesDto(await CurrentAsync(actor), choices, actor.IsModerator);
    }

    private async Task<CurrentWorkspaceDto?> CurrentAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return null;
        var role = await data.Roles.AsNoTracking().Where(r => r.Code == actor.RoleCode && r.WorkspaceType == actor.WorkspaceType)
            .Select(r => r.Name).SingleAsync();
        var name = await data.Workspaces.AsNoTracking().Where(w => w.Id == actor.WorkspaceId).Select(w => w.Name).SingleAsync();
        return new CurrentWorkspaceDto(actor.Workspace, name, actor.WorkspaceType!.Value, role, actor.Permissions.Order().ToList());
    }

    public async Task<Result<OverviewDto>> OverviewAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var ws = actor.Workspace;
        var current = (await CurrentAsync(actor))!;
        var briefs = actor.Has(Permissions.CampaignRead) ? await data.Campaigns.CountAsync(c => c.OwnerId == ws) : 0;
        var visible = PartnershipQueries.VisibleTo(data, ws);
        var canRead = actor.Has(Permissions.ProposalRead);
        var deals = canRead ? await visible.CountAsync() : 0;
        var recent = canRead ? await PartnershipQueries.Summaries(visible.OrderByDescending(p => p.CreatedUtc).Take(5)).ToListAsync() : [];
        var unread = await data.Notifications.CountAsync(n => n.RecipientId == ws && !n.IsRead);
        return new OverviewDto(current, briefs, deals, unread, recent);
    }

    public async Task<Result<WorkspaceProfileDto>> GetProfileAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        return await data.Workspaces.AsNoTracking().Where(w => w.Id == actor.WorkspaceId)
            .Select(w => new WorkspaceProfileDto(w.Name, w.City, w.Specialty, w.Bio, w.Listed)).SingleAsync();
    }

    public async Task<Result> UpdateProfileAsync(ActorContext actor, UpdateProfileRequest request)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        var name = request.Name?.Trim() ?? "";
        var city = request.City?.Trim() ?? "";
        var specialty = request.Specialty?.Trim() ?? "";
        var bio = request.Bio?.Trim() ?? "";
        if (name.Length is 0 or > Workspace.NameMax || city.Length is 0 or > Workspace.CityMax
            || specialty.Length is 0 or > Workspace.SpecialtyMax || bio.Length is 0 or > Workspace.BioMax)
            return Result.Invalid("Complete every field within its length limit.");
        var workspace = await data.Workspaces.SingleAsync(w => w.Id == actor.WorkspaceId);
        (workspace.Name, workspace.City, workspace.Specialty, workspace.Bio, workspace.Listed) = (name, city, specialty, bio, request.Listed);
        await data.SaveChangesAsync();
        return Result.Ok("Your profile was saved.");
    }

    public async Task<Result<IReadOnlyList<NotificationDto>>> NotificationsAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var list = await data.Notifications.AsNoTracking().Where(n => n.RecipientId == actor.WorkspaceId)
            .OrderByDescending(n => n.CreatedUtc).ThenByDescending(n => n.Id).Take(200)
            .Select(n => new NotificationDto(n.Id, n.Text, n.IsRead, n.CreatedUtc)).ToListAsync();
        return list;
    }

    /// <summary>Marks a notification read and returns the partnership it points to.</summary>
    public async Task<Result<Guid>> OpenNotificationAsync(ActorContext actor, long id)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var notice = await data.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.RecipientId == actor.WorkspaceId);
        if (notice == null) return Result.NotFound();
        notice.IsRead = true;
        await data.SaveChangesAsync();
        return notice.ProposalId;
    }
}
