using Partnerly.Application;

namespace Partnerly.Web.Models;

/// <summary>One obligation's details dialog; <see cref="Back"/> is the collaboration to return to (Payments tab), if any.</summary>
public sealed record PaymentView(ObligationDto Obligation, Guid? Back);

/// <summary>The prototype's paymentTable(): rows, where forms return to, and whether to show the collaboration column.</summary>
public sealed record PaymentTableView(IReadOnlyList<ObligationDto> Rows, Guid? Back, bool ShowCampaign);

/// <summary>The "Schedule event" dialog. The service validates every field (time zone list, HTTPS link, duration, future time).</summary>
public sealed class MeetingForm
{
    public string? Title { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly Time { get; set; }
    public int Duration { get; set; }
    public string? TimeZone { get; set; }
    public string? Link { get; set; }
    public string? Agenda { get; set; }

    public Partnerly.Domain.MeetingInput ToInput() => new(Title, Date, Time, Duration, TimeZone, Link, Agenda);
}

/// <summary>One meeting's details dialog and where its forms return to ("calendar" or "collaboration").</summary>
public sealed record MeetingView(MeetingDto Meeting, string From);

/// <summary>The schedule/reschedule fields, prefilled from a meeting version when rescheduling.</summary>
public sealed record MeetingFieldsView(MeetingVersionDto? Current, DateOnly DefaultDate);

/// <summary>Cover + avatar of a profile; <see cref="Large"/> adds the big avatar under the cover (profile pages).</summary>
public sealed record ProfileImagesView(Guid Id, string Name, bool HasAvatar, bool HasCover, int Variant, bool Large);

/// <summary>A directory card; <see cref="Saved"/> is null when the viewer cannot save profiles.</summary>
public sealed record ProfileCardView(DirectoryProfile Profile, int Index, bool? Saved, string? ReturnUrl);
