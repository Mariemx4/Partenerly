using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record MeetingDto(Guid ProposalId, string Subject, string CampaignTitle, DateTime StartsUtc);
public sealed record ScheduleMeetingRequest(string Subject, DateTime StartsUtc);
/// <summary>Calendar and payment obligations across the workspace's collaborations.</summary>
public sealed class RecordsService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal RecordsService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    public async Task<Result<IReadOnlyList<MeetingDto>>> CalendarAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.CalendarRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        return await data.Meetings.AsNoTracking()
            .Where(m => m.Proposal.CreatorId == ws || m.Proposal.Campaign.OwnerId == ws).OrderBy(m => m.StartsUtc)
            .Select(m => new MeetingDto(m.ProposalId, m.Subject, m.Proposal.Campaign.Title, m.StartsUtc)).ToListAsync();
    }

    public async Task<Result> ScheduleMeetingAsync(ActorContext actor, Guid proposalId, ScheduleMeetingRequest request)
    {
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, proposalId);
        if (deal == null) return Result.NotFound();
        var active = await data.Collaborations.AnyAsync(c => c.Id == proposalId && c.Status == CollaborationStatus.InProgress);
        var subject = request.Subject?.Trim() ?? "";
        var starts = DateTime.SpecifyKind(request.StartsUtc, DateTimeKind.Utc);
        if (!active || subject.Length is 0 or > 120
            || starts <= clock.GetUtcNow().UtcDateTime || starts > clock.GetUtcNow().UtcDateTime.AddYears(5))
            return Result.Invalid("Choose an active collaboration, a short title and a future UTC time.");
        data.Meetings.Add(new PartnershipMeeting { ProposalId = deal.Id, Subject = subject, StartsUtc = starts });
        PartnershipService.AddMessage(data, clock, deal, actor.Workspace, $"Meeting scheduled: {subject} · {starts:yyyy-MM-dd HH:mm} UTC",
            $"New message in {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
        return Result.Ok("Meeting added to both calendars.");
    }
}
