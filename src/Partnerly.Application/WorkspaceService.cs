using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record CurrentWorkspaceDto(Guid Id, string Name, WorkspaceType Type, string Role, IReadOnlyList<string> Permissions);
public sealed record MyWorkspacesDto(CurrentWorkspaceDto? Current, IReadOnlyList<WorkspaceChoice> Workspaces, bool IsPlatformModerator);
public enum NextStepKind { ReviewWork, AnswerOffer, SubmitWork, FindPartners, PublishCampaign }
public sealed record NextStep(NextStepKind Kind, Guid? ProposalId, string? CampaignTitle, string? PartnerName);
public sealed record OverviewDto(CurrentWorkspaceDto Workspace, int Briefs, int Deals, int Unread, IReadOnlyList<ProposalSummary> Recent,
    int ActiveCollaborations, IReadOnlyList<MoneyTotal> Agreed, int AwaitingResponse, int ToReview, int ToSubmit, NextStep Next,
    IReadOnlyList<MeetingDto> Upcoming, IReadOnlyList<ProposalSummary> Active, bool CanSeeMoney, bool CanSeeProposals, bool CanSeeCollaborations,
    bool CanSeeCalendar);
public sealed record MoneyTotal(decimal Amount, string Currency);
public sealed record WorkspaceProfileDto(string Name, string City, string Specialty, string Bio, bool Listed);
public sealed record UpdateProfileRequest(string Name, string City, string Specialty, string Bio, bool Listed);
public sealed record FrameDto(string? WorkspaceName, WorkspaceType? Type, string? RoleName, IReadOnlyList<WorkspaceChoice> Workspaces, int Unread);
public sealed record NotificationDto(long Id, string Text, bool IsRead, DateTime CreatedUtc);

/// <summary>The current workspace: identity, overview, profile and notifications.</summary>
public sealed class WorkspaceService
{
    private readonly IPartnerlyData data;
    private readonly ActorResolver actors;
    private readonly TimeProvider clock;

    internal WorkspaceService(IPartnerlyData data, ActorResolver actors, TimeProvider clock)
    {
        this.data = data;
        this.actors = actors;
        this.clock = clock;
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

    /// <summary>What the signed-in frame shows: workspace name, role, the switcher choices and the unread count.</summary>
    public async Task<FrameDto> FrameAsync(ActorContext actor)
    {
        var choices = await actors.ListWorkspacesAsync(actor.UserId);
        if (!actor.HasWorkspace) return new FrameDto(null, null, null, choices, 0);
        var current = choices.SingleOrDefault(c => c.WorkspaceId == actor.WorkspaceId);
        var unread = await data.Notifications.CountAsync(n => n.RecipientId == actor.WorkspaceId && !n.IsRead);
        return new FrameDto(current?.Name, actor.WorkspaceType, current?.RoleName, choices, unread);
    }

    /// <summary>The overview: every figure is scoped to the current workspace and to what the role may read.</summary>
    public async Task<Result<OverviewDto>> OverviewAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var ws = actor.Workspace;
        var current = (await CurrentAsync(actor))!;
        var briefs = actor.Has(Permissions.CampaignRead) ? await data.Campaigns.CountAsync(c => c.OwnerId == ws) : 0;
        var visible = PartnershipQueries.VisibleTo(data, ws);
        var canRead = actor.Has(Permissions.ProposalRead);
        var canCollab = actor.Has(Permissions.CollaborationRead);
        var canMoney = actor.Has(Permissions.FinanceRead) || canRead;
        var deals = canRead ? await visible.CountAsync() : 0;
        var recent = canRead ? await PartnershipQueries.Summaries(visible.OrderByDescending(p => p.CreatedUtc).Take(5), ws).ToListAsync() : [];
        var unread = await data.Notifications.CountAsync(n => n.RecipientId == ws && !n.IsRead);

        var running = visible.Where(p => p.Stage == DealStage.Accepted || p.Stage == DealStage.Submitted);
        var active = canCollab ? await PartnershipQueries.Summaries(running.OrderByDescending(p => p.CreatedUtc).Take(6), ws).ToListAsync() : [];
        var activeCount = canCollab ? await running.CountAsync() : 0;
        var agreed = canMoney
            ? (await visible.Where(p => p.Stage == DealStage.Accepted || p.Stage == DealStage.Submitted || p.Stage == DealStage.Completed)
                .GroupBy(p => p.Currency).Select(g => new { g.Key, Sum = g.Sum(p => p.Fee) }).ToListAsync())
                .Select(g => new MoneyTotal(g.Sum, g.Key)).OrderBy(g => g.Currency).ToList()
            : [];
        var awaiting = canRead
            ? await visible.CountAsync(p => p.Stage == DealStage.Proposed && (p.OwnerMadeLatestOffer ? p.CreatorId == ws : p.Campaign.OwnerId == ws))
            : 0;
        var toReview = canCollab ? await visible.CountAsync(p => p.Stage == DealStage.Submitted && p.Campaign.OwnerId == ws) : 0;
        var toSubmit = canCollab ? await visible.CountAsync(p => p.Stage == DealStage.Accepted && p.CreatorId == ws) : 0;

        var next = await NextStepAsync(actor, visible, canRead, canCollab);
        var now = clock.GetUtcNow().UtcDateTime;
        var upcoming = actor.Has(Permissions.CalendarRead)
            ? await data.Meetings.AsNoTracking().Where(m => (m.Proposal.CreatorId == ws || m.Proposal.Campaign.OwnerId == ws) && m.StartsUtc >= now)
                .OrderBy(m => m.StartsUtc).Take(3).Select(m => new MeetingDto(m.ProposalId, m.Subject, m.Proposal.Campaign.Title, m.StartsUtc)).ToListAsync()
            : [];
        return new OverviewDto(current, briefs, deals, unread, recent, activeCount, agreed, awaiting, toReview, toSubmit, next, upcoming, active,
            canMoney, canRead, canCollab, actor.Has(Permissions.CalendarRead));
    }

    /// <summary>The single most useful next action, in the prototype's "next priority" card.</summary>
    private async Task<NextStep> NextStepAsync(ActorContext actor, IQueryable<Proposal> visible, bool canRead, bool canCollab)
    {
        var ws = actor.Workspace;
        async Task<NextStep?> First(NextStepKind kind, IQueryable<Proposal> query) =>
            await query.OrderBy(p => p.CreatedUtc)
                .Select(p => new NextStep(kind, p.Id, p.Campaign.Title, p.Campaign.OwnerId == ws ? p.Creator.Name : p.Campaign.Owner.Name))
                .FirstOrDefaultAsync();
        if (canCollab && await First(NextStepKind.ReviewWork, visible.Where(p => p.Stage == DealStage.Submitted && p.Campaign.OwnerId == ws)) is { } review)
            return review;
        if (canRead && await First(NextStepKind.AnswerOffer, visible.Where(p => p.Stage == DealStage.Proposed
                && (p.OwnerMadeLatestOffer ? p.CreatorId == ws : p.Campaign.OwnerId == ws))) is { } answer)
            return answer;
        if (canCollab && await First(NextStepKind.SubmitWork, visible.Where(p => p.Stage == DealStage.Accepted && p.CreatorId == ws)) is { } submit)
            return submit;
        if (actor.Has(Permissions.CampaignCreate) && actor.WorkspaceType != WorkspaceType.Creator
            && !await data.Campaigns.AnyAsync(c => c.OwnerId == ws && c.IsOpen && !c.IsDraft))
            return new NextStep(NextStepKind.PublishCampaign, null, null, null);
        return new NextStep(NextStepKind.FindPartners, null, null, null);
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
