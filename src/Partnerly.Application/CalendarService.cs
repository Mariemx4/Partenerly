using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record RsvpDto(string WorkspaceName, RsvpResponse Response, DateTime RespondedUtc);
public sealed record MeetingVersionDto(int VersionNo, string Title, DateTime StartsUtc, DateTime LocalStart, int DurationMinutes, string TimeZone,
    string? Link, string? Agenda, string AuthorName, DateTime CreatedUtc, IReadOnlyList<RsvpDto> Answers);

/// <summary>A meeting as one party sees it: the current version, every earlier version with its answers, and what it may do.</summary>
public sealed record MeetingDto(Guid Id, Guid CollaborationId, string CampaignTitle, string OrganizerName, string PartnerName, MeetingStatus Status,
    int VersionNo, int Revision, MeetingVersionDto Current, IReadOnlyList<MeetingVersionDto> Versions, RsvpResponse? Answer, bool ProposedByYou,
    DateTime? CancelledUtc, string? CancelledBy, string? CancelReason, bool CanRespond, bool CanReschedule, bool CanCancel)
{
    public string StatusLabel => Status == MeetingStatus.Cancelled ? "Cancelled"
        : Answer switch { RsvpResponse.Accepted => "Confirmed", RsvpResponse.Declined => "Declined", _ => "Invitation pending" };
    public DateOnly LocalDate => DateOnly.FromDateTime(Current.LocalStart);
}

public enum CalendarEventKind { Meeting, Deadline, Publication }

public sealed record CalendarEventDto(DateOnly Date, string? Time, CalendarEventKind Kind, string Title, string CampaignTitle, Guid CollaborationId,
    string Status, Guid? MeetingId);

public sealed record CollaborationOption(Guid Id, string Title, string PartnerName);

public sealed record CalendarDto(int Year, int Month, DateOnly Day, IReadOnlyList<CalendarEventDto> MonthEvents, IReadOnlyList<CalendarEventDto> Agenda,
    IReadOnlyList<MeetingDto> Meetings, IReadOnlyList<CollaborationOption> Schedulable, bool CanManage)
{
    public IEnumerable<CalendarEventDto> On(DateOnly date) => MonthEvents.Where(e => e.Date == date);
}

/// <summary>
/// Calendar (deliverable due dates, publication dates and meetings of the workspace's collaborations) and meetings.
/// Meetings exist only between the two parties of one collaboration: calendar.read to see, calendar.manage to schedule,
/// reschedule, answer or cancel. A reschedule is a new immutable version that needs a new answer; a stale answer is rejected.
/// </summary>
public sealed class CalendarService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal CalendarService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<CalendarDto>> CalendarAsync(ActorContext actor, int? year = null, int? month = null, DateOnly? day = null)
    {
        if (!actor.Has(Permissions.CalendarRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var today = DateOnly.FromDateTime(MeetingRules.Local(Now, MeetingRules.DefaultTimeZone));
        var first = year is >= 2000 and <= 2100 && month is >= 1 and <= 12 ? new DateOnly(year.Value, month.Value, 1)
            : day is { } d ? new DateOnly(d.Year, d.Month, 1) : new DateOnly(today.Year, today.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var selected = day is { } chosen && chosen >= first && chosen <= last ? chosen : today >= first && today <= last ? today : first;

        var collaborations = CollaborationQueries.VisibleTo(data, ws);
        var meetings = await MeetingsAsync(actor, data.Meetings.Where(m => collaborations.Any(c => c.Id == m.CollaborationId)));
        var deliverables = await data.Deliverables.AsNoTracking()
            .Where(x => collaborations.Any(c => c.Id == x.CollaborationId && c.Status != CollaborationStatus.Cancelled) && x.Status != DeliverableStatus.Cancelled)
            .Select(x => new { x.CollaborationId, x.Type, x.Platform, x.Quantity, x.DueOn, x.Status, x.Id, Title = x.Collaboration.Proposal.Campaign.Title })
            .ToListAsync();
        var ids = deliverables.Select(x => x.Id).ToList();
        var publications = (await data.Publications.AsNoTracking().Where(p => ids.Contains(p.DeliverableId)).ToListAsync())
            .GroupBy(p => p.DeliverableId).Select(g => g.OrderByDescending(p => p.CreatedUtc).First()).ToList();
        var byId = deliverables.ToDictionary(x => x.Id);

        var events = new List<CalendarEventDto>();
        foreach (var m in meetings.Where(m => m.Status == MeetingStatus.Scheduled))
            events.Add(new(m.LocalDate, m.Current.LocalStart.ToString("HH:mm"), CalendarEventKind.Meeting, m.Current.Title, m.CampaignTitle, m.CollaborationId,
                m.StatusLabel, m.Id));
        foreach (var x in deliverables)
            events.Add(new(x.DueOn, null, CalendarEventKind.Deadline, $"Due: {x.Quantity} × {x.Type} · {x.Platform}", x.Title, x.CollaborationId,
                x.Status switch { DeliverableStatus.ChangesRequested => "Changes requested", DeliverableStatus.Pending when x.DueOn < today => "Late", _ => x.Status.ToString() }, null));
        foreach (var p in publications)
        {
            var x = byId[p.DeliverableId];
            events.Add(new(p.PublishedOn, null, CalendarEventKind.Publication, $"Published: {x.Quantity} × {x.Type} · {x.Platform}", x.Title, x.CollaborationId, "Published", null));
        }
        var ordered = events.OrderBy(e => e.Date).ThenBy(e => e.Time ?? "").ThenBy(e => e.Title).ToList();
        var agenda = ordered.Where(e => e.Date >= today && e.Kind != CalendarEventKind.Publication
                && (e.Kind == CalendarEventKind.Meeting || e.Status is not ("Approved" or "Published")))
            .Take(40).ToList();
        var canManage = actor.Has(Permissions.CalendarManage);
        var schedulable = canManage
            ? await collaborations.AsNoTracking().Where(c => c.Status == CollaborationStatus.InProgress).OrderBy(c => c.Proposal.Campaign.Title)
                .Select(c => new CollaborationOption(c.Id, c.Proposal.Campaign.Title, c.OwnerId == ws ? c.Creator.Name : c.Owner.Name)).ToListAsync()
            : [];
        var shown = ordered.Where(e => e.Date >= first && e.Date <= last).ToList();
        var dialogIds = shown.Concat(agenda).Where(e => e.MeetingId != null).Select(e => e.MeetingId!.Value).ToHashSet();
        return new CalendarDto(first.Year, first.Month, selected, shown, agenda, meetings.Where(m => dialogIds.Contains(m.Id)).ToList(), schedulable, canManage);
    }

    /// <summary>The meetings of one collaboration (Meetings tab); the caller already checked that the workspace is a party.</summary>
    internal Task<IReadOnlyList<MeetingDto>> ForCollaborationAsync(ActorContext actor, Guid collaborationId) =>
        MeetingsAsync(actor, data.Meetings.Where(m => m.CollaborationId == collaborationId));

    private async Task<IReadOnlyList<MeetingDto>> MeetingsAsync(ActorContext actor, IQueryable<Meeting> query)
    {
        var ws = actor.Workspace;
        var rows = await query.AsNoTracking().OrderBy(m => m.StartsUtc)
            .Select(m => new
            {
                Meeting = m, m.Collaboration.OwnerId, m.Collaboration.CreatorId, Owner = m.Collaboration.Owner.Name, Creator = m.Collaboration.Creator.Name,
                Title = m.Collaboration.Proposal.Campaign.Title, Active = m.Collaboration.Status == CollaborationStatus.InProgress
            }).ToListAsync();
        var ids = rows.Select(r => r.Meeting.Id).ToList();
        var versions = (await data.MeetingVersions.AsNoTracking().Where(v => ids.Contains(v.MeetingId)).ToListAsync()).ToLookup(v => v.MeetingId);
        var answers = (await data.MeetingRsvps.AsNoTracking().Where(r => ids.Contains(r.MeetingId)).ToListAsync()).ToLookup(r => (r.MeetingId, r.VersionNo));
        var manage = actor.Has(Permissions.CalendarManage);
        return rows.Select(r =>
        {
            var m = r.Meeting;
            string Name(Guid id) => id == r.OwnerId ? r.Owner : r.Creator;
            var history = versions[m.Id].OrderBy(v => v.VersionNo).Select(v => new MeetingVersionDto(v.VersionNo, v.Title, v.StartsUtc,
                MeetingRules.Local(v.StartsUtc, v.TimeZone), v.DurationMinutes, v.TimeZone, v.Link, v.Agenda, Name(v.AuthorWorkspaceId), v.CreatedUtc,
                answers[(m.Id, v.VersionNo)].Select(a => new RsvpDto(Name(a.WorkspaceId), a.Response, a.RespondedUtc)).ToList())).ToList();
            var current = history.Single(v => v.VersionNo == m.VersionNo);
            var currentAuthor = versions[m.Id].Single(v => v.VersionNo == m.VersionNo).AuthorWorkspaceId;
            var answer = answers[(m.Id, m.VersionNo)].FirstOrDefault(a => a.WorkspaceId != currentAuthor)?.Response;
            var live = m.Status == MeetingStatus.Scheduled;
            var partner = ws == r.OwnerId ? r.Creator : r.Owner;
            return new MeetingDto(m.Id, m.CollaborationId, r.Title, Name(m.OrganizerWorkspaceId), partner, m.Status, m.VersionNo, m.Revision, current, history,
                answer, currentAuthor == ws, m.CancelledUtc, m.CancelledByWorkspaceId is { } by ? Name(by) : null, m.CancelReason,
                CanRespond: manage && live && currentAuthor != ws && answer == null,
                CanReschedule: manage && live && r.Active,
                CanCancel: manage && live);
        }).ToList();
    }

    private Task<Collaboration?> CollaborationAsync(ActorContext actor, Guid id) =>
        CollaborationQueries.VisibleTo(data, actor.Workspace).Include(c => c.Proposal).ThenInclude(p => p.Campaign).SingleOrDefaultAsync(c => c.Id == id);

    private async Task<(Meeting? Meeting, Collaboration? Collaboration)> LoadAsync(ActorContext actor, Guid meetingId)
    {
        var meeting = await data.Meetings.SingleOrDefaultAsync(m => m.Id == meetingId);
        if (meeting == null) return (null, null);
        var c = await CollaborationAsync(actor, meeting.CollaborationId);
        return c == null ? (null, null) : (meeting, c);
    }

    public async Task<Result<Guid>> ScheduleAsync(ActorContext actor, Guid collaborationId, MeetingInput input)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await CollaborationAsync(actor, collaborationId);
        if (c == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, c.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        (Meeting Meeting, MeetingVersion Version) created;
        try { created = MeetingRules.Schedule(c, actor.Workspace, actor.UserId, input, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.Meetings.Add(created.Meeting);
        data.MeetingVersions.Add(created.Version);
        PartnershipQueries.Notify(data, c.OtherParty(actor.Workspace), c.Id, NotificationKinds.MeetingInvited, $"{c.Proposal.Campaign.Title}: you are invited to “{created.Version.Title}”.");
        audit.Record(actor, AuditActions.MeetingScheduled, nameof(Meeting), created.Meeting.Id, $"collaboration={c.Id};starts={created.Version.StartsUtc:O}");
        await data.SaveChangesAsync();
        return Result<Guid>.Ok(c.Id, "Meeting scheduled. Your partner is invited to accept or decline.");
    }

    public async Task<Result<Guid>> RescheduleAsync(ActorContext actor, Guid meetingId, int revision, MeetingInput input)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var (m, c) = await LoadAsync(actor, meetingId);
        if (m == null || c == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, c.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        if (m.Revision != revision) return Result.Conflict("This meeting changed. Review its current time before rescheduling.");
        MeetingVersion version;
        try { version = MeetingRules.Reschedule(m, c, actor.Workspace, actor.UserId, input, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.MeetingVersions.Add(version);
        PartnershipQueries.Notify(data, c.OtherParty(actor.Workspace), c.Id, NotificationKinds.MeetingRescheduled, $"{c.Proposal.Campaign.Title}: “{version.Title}” was rescheduled. Please answer again.");
        audit.Record(actor, AuditActions.MeetingRescheduled, nameof(Meeting), m.Id, $"version={version.VersionNo};starts={version.StartsUtc:O}");
        return await SaveAsync(c.Id, "Meeting rescheduled. Your partner is asked to answer the new time.");
    }

    public async Task<Result<Guid>> RespondAsync(ActorContext actor, Guid meetingId, int versionNo, RsvpResponse response)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var (m, c) = await LoadAsync(actor, meetingId);
        if (m == null || c == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, c.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        var current = await data.MeetingVersions.AsNoTracking().SingleAsync(v => v.MeetingId == m.Id && v.VersionNo == m.VersionNo);
        var answered = await data.MeetingRsvps.AnyAsync(r => r.MeetingId == m.Id && r.VersionNo == versionNo && r.WorkspaceId == actor.Workspace);
        MeetingRsvp rsvp;
        try { rsvp = MeetingRules.Respond(m, current, c, versionNo, actor.Workspace, actor.UserId, response, answered, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException)
        {
            return Result.Conflict(answered && versionNo == m.VersionNo ? "You already answered this invitation." : "The meeting was rescheduled. Answer the new time.");
        }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.MeetingRsvps.Add(rsvp);
        PartnershipQueries.Notify(data, current.AuthorWorkspaceId, c.Id, NotificationKinds.MeetingAnswered,
            $"{c.Proposal.Campaign.Title}: “{current.Title}” was {(response == RsvpResponse.Accepted ? "accepted" : "declined")}.");
        audit.Record(actor, AuditActions.MeetingAnswered, nameof(Meeting), m.Id, $"version={versionNo};response={response}");
        return await SaveAsync(c.Id, response == RsvpResponse.Accepted ? "Invitation accepted." : "Invitation declined.");
    }

    public async Task<Result<Guid>> CancelAsync(ActorContext actor, Guid meetingId, int revision, string? reason)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var (m, c) = await LoadAsync(actor, meetingId);
        if (m == null || c == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, c.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        if (m.Revision != revision) return Result.Conflict("This meeting changed. Review it before cancelling.");
        try { MeetingRules.Cancel(m, c, actor.Workspace, reason, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        PartnershipQueries.Notify(data, c.OtherParty(actor.Workspace), c.Id, NotificationKinds.MeetingCancelled, $"{c.Proposal.Campaign.Title}: “{m.Title}” was cancelled.");
        audit.Record(actor, AuditActions.MeetingCancelled, nameof(Meeting), m.Id, $"version={m.VersionNo}");
        return await SaveAsync(c.Id, "Meeting cancelled. Its history stays in the collaboration.");
    }

    private async Task<Result<Guid>> SaveAsync(Guid collaborationId, string message)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("This meeting was updated at the same time. Review its current state."); }
        return Result<Guid>.Ok(collaborationId, message);
    }
}
