namespace Partnerly.Domain;

public enum MeetingStatus { Scheduled, Cancelled }
public enum RsvpResponse { Accepted, Declined }

/// <summary>
/// A meeting between the two parties of a collaboration. The row holds the current state (version number, status and a
/// copy of the current title/time for calendar queries) behind a concurrency token; every schedule is an immutable
/// <see cref="MeetingVersion"/> and every answer an immutable <see cref="MeetingRsvp"/>. Cancelling keeps all of it.
/// </summary>
public sealed class Meeting
{
    public Guid Id { get; init; }
    public Guid CollaborationId { get; init; }
    public Collaboration Collaboration { get; init; } = null!;
    public Guid OrganizerWorkspaceId { get; init; }
    public Guid? OrganizerUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
    public int VersionNo { get; private set; } = 1;
    public string Title { get; private set; } = "";
    public DateTime StartsUtc { get; private set; }
    public DateTime EndsUtc { get; private set; }
    public string TimeZone { get; private set; } = MeetingRules.DefaultTimeZone;
    public MeetingStatus Status { get; private set; } = MeetingStatus.Scheduled;
    public DateTime? CancelledUtc { get; private set; }
    public Guid? CancelledByWorkspaceId { get; private set; }
    public string? CancelReason { get; private set; }
    public int Revision { get; private set; }

    internal void Apply(MeetingVersion v)
    {
        (VersionNo, Title, StartsUtc, EndsUtc, TimeZone) = (v.VersionNo, v.Title, v.StartsUtc, v.StartsUtc.AddMinutes(v.DurationMinutes), v.TimeZone);
        Revision++;
    }

    internal void Cancel(Guid by, string? reason, DateTime nowUtc)
    {
        (Status, CancelledUtc, CancelledByWorkspaceId, CancelReason) = (MeetingStatus.Cancelled, nowUtc, by, reason);
        Revision++;
    }

    internal void Touch() => Revision++;
}

/// <summary>One immutable schedule of a meeting. Rescheduling adds the next version and asks the partner to answer again.</summary>
public sealed class MeetingVersion
{
    public Guid MeetingId { get; init; }
    public int VersionNo { get; init; }
    public string Title { get; init; } = "";
    public DateTime StartsUtc { get; init; }
    public int DurationMinutes { get; init; }
    public string TimeZone { get; init; } = MeetingRules.DefaultTimeZone;
    public string? Link { get; init; }
    public string? Agenda { get; init; }
    /// <summary>The party that proposed this time; the other party answers it.</summary>
    public Guid AuthorWorkspaceId { get; init; }
    public Guid? AuthorUserId { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>A party's immutable answer to one exact version (key: meeting, version, workspace).</summary>
public sealed class MeetingRsvp
{
    public Guid MeetingId { get; init; }
    public int VersionNo { get; init; }
    public Guid WorkspaceId { get; init; }
    public RsvpResponse Response { get; init; }
    public Guid? UserId { get; init; }
    public DateTime RespondedUtc { get; init; }
}

/// <summary>What the "Schedule event" dialog sends: a local date and time in the chosen time zone.</summary>
public sealed record MeetingInput(string? Title, DateOnly Date, TimeOnly Time, int DurationMinutes, string? TimeZone, string? Link, string? Agenda);

public static class MeetingRules
{
    public const string DefaultTimeZone = "Africa/Tunis";
    public const int TitleMax = 120, AgendaMax = 2000, ReasonMax = 500, MinMinutes = 15, MaxMinutes = 480;
    public static readonly string[] TimeZones = [DefaultTimeZone, "Europe/Paris", "UTC"];

    public static TimeZoneInfo Zone(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);

    /// <summary>A UTC instant shown in the meeting's own time zone.</summary>
    public static DateTime Local(DateTime utc, string zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone(TimeZones.Contains(zone) ? zone : DefaultTimeZone));

    /// <summary>Validates the dialog and converts the local time to UTC. The link must be HTTPS (never fetched by the server).</summary>
    public static (string Title, DateTime StartsUtc, int Minutes, string Zone, string? Link, string? Agenda) Check(MeetingInput input, DateTime nowUtc)
    {
        var title = input.Title?.Trim() ?? "";
        if (title.Length is 0 or > TitleMax || title.Any(char.IsControl)) throw new WorkflowException("Give the meeting a title of up to 120 characters.");
        var zone = input.TimeZone?.Trim() ?? "";
        if (!TimeZones.Contains(zone)) throw new WorkflowException("Choose one of the listed time zones.");
        if (input.DurationMinutes is < MinMinutes or > MaxMinutes) throw new WorkflowException("Meetings last between 15 minutes and 8 hours.");
        DateTime starts;
        try
        {
            var local = DateTime.SpecifyKind(input.Date.ToDateTime(input.Time), DateTimeKind.Unspecified);
            starts = TimeZoneInfo.ConvertTimeToUtc(local, Zone(zone));
        }
        catch (ArgumentException) { throw new WorkflowException("That time does not exist in this time zone (clock change). Pick another time."); }
        if (starts <= nowUtc) throw new WorkflowException("Choose a time in the future.");
        if (starts > nowUtc.AddYears(2)) throw new WorkflowException("Plan meetings within the next two years.");
        string? link = null;
        if (!string.IsNullOrWhiteSpace(input.Link))
        {
            var (url, error) = ContentRules.Https(input.Link, "meeting");
            link = url ?? throw new WorkflowException(error!);
        }
        var agenda = string.IsNullOrWhiteSpace(input.Agenda) ? null : input.Agenda.Trim();
        if (agenda is { Length: > AgendaMax }) throw new WorkflowException("The agenda can be up to 2,000 characters.");
        return (title, starts, input.DurationMinutes, zone, link, agenda);
    }

    public static (Meeting Meeting, MeetingVersion Version) Schedule(Collaboration c, Guid actor, Guid? userId, MeetingInput input, DateTime nowUtc)
    {
        if (!c.IsParty(actor)) throw new SideException("Only the two parties schedule meetings in a collaboration.");
        if (c.Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        var (title, starts, minutes, zone, link, agenda) = Check(input, nowUtc);
        var meeting = new Meeting { Id = Guid.NewGuid(), CollaborationId = c.Id, OrganizerWorkspaceId = actor, OrganizerUserId = userId, CreatedUtc = nowUtc };
        var version = new MeetingVersion
        {
            MeetingId = meeting.Id, VersionNo = 1, Title = title, StartsUtc = starts, DurationMinutes = minutes, TimeZone = zone, Link = link, Agenda = agenda,
            AuthorWorkspaceId = actor, AuthorUserId = userId, CreatedUtc = nowUtc
        };
        meeting.Apply(version);
        return (meeting, version);
    }

    /// <summary>Either party proposes a new time. The new version needs a new answer from the other party; old answers stay.</summary>
    public static MeetingVersion Reschedule(Meeting m, Collaboration c, Guid actor, Guid? userId, MeetingInput input, DateTime nowUtc)
    {
        if (!c.IsParty(actor) || m.CollaborationId != c.Id) throw new SideException("Only the two parties reschedule a meeting.");
        if (m.Status == MeetingStatus.Cancelled) throw new WorkflowException("This meeting was cancelled.");
        if (c.Status != CollaborationStatus.InProgress) throw new WorkflowException("This collaboration is no longer in progress.");
        var (title, starts, minutes, zone, link, agenda) = Check(input, nowUtc);
        var version = new MeetingVersion
        {
            MeetingId = m.Id, VersionNo = m.VersionNo + 1, Title = title, StartsUtc = starts, DurationMinutes = minutes, TimeZone = zone, Link = link,
            Agenda = agenda, AuthorWorkspaceId = actor, AuthorUserId = userId, CreatedUtc = nowUtc
        };
        m.Apply(version);
        return version;
    }

    /// <summary>The party that did not propose the current version accepts or declines exactly that version.</summary>
    public static MeetingRsvp Respond(Meeting m, MeetingVersion current, Collaboration c, int versionNo, Guid actor, Guid? userId, RsvpResponse response,
        bool alreadyAnswered, DateTime nowUtc)
    {
        if (!c.IsParty(actor) || m.CollaborationId != c.Id) throw new SideException("Only the invited party answers.");
        if (current.AuthorWorkspaceId == actor) throw new SideException("You proposed this time; your partner answers it.");
        if (m.Status == MeetingStatus.Cancelled) throw new WorkflowException("This meeting was cancelled.");
        if (versionNo != m.VersionNo || current.VersionNo != m.VersionNo || alreadyAnswered) throw new StaleVersionException();
        if (!Enum.IsDefined(response)) throw new WorkflowException("Accept or decline the invitation.");
        m.Touch();
        return new MeetingRsvp { MeetingId = m.Id, VersionNo = versionNo, WorkspaceId = actor, Response = response, UserId = userId, RespondedUtc = nowUtc };
    }

    public static void Cancel(Meeting m, Collaboration c, Guid actor, string? reason, DateTime nowUtc)
    {
        if (!c.IsParty(actor) || m.CollaborationId != c.Id) throw new SideException("Only the two parties cancel a meeting.");
        if (m.Status == MeetingStatus.Cancelled) throw new WorkflowException("This meeting is already cancelled.");
        var text = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (text is { Length: > ReasonMax }) throw new WorkflowException("The reason can be up to 500 characters.");
        m.Cancel(actor, text, nowUtc);
    }
}
