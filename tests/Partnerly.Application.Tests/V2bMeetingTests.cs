using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step B2: versioned meetings with RSVP, rescheduling and cancellation; the calendar month/day/agenda data.</summary>
public sealed class V2bMeetingTests(World w) : IClassFixture<World>
{
    private static ActorContext Without(ActorContext actor, string permission) =>
        actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };

    private Task<T> Cal<T>(Func<CalendarService, Task<T>> f) => w.Call(f);

    private async Task<MeetingDto> MeetingAs(Guid collaboration, Guid meeting, ActorContext actor) =>
        (await w.Collaboration(collaboration, actor)).Meetings.Single(m => m.Id == meeting);

    [Fact]
    public async Task Only_parties_with_calendar_manage_schedule_and_the_partner_is_invited()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.Equal(ResultStatus.Forbidden, (await Cal(s => s.ScheduleAsync(w.BrandViewer, id, w.Meeting()))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Cal(s => s.ScheduleAsync(Without(w.Brand, Permissions.CalendarManage), id, w.Meeting()))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Cal(s => s.ScheduleAsync(w.Outsider, id, w.Meeting()))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Cal(s => s.ScheduleAsync(w.Agency, id, w.Meeting()))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Cal(s => s.ScheduleAsync(w.Brand, Guid.NewGuid(), w.Meeting()))).Status);
        var meeting = await w.ScheduleAsync(w.BrandContent, id);
        var brand = await MeetingAs(id, meeting, w.Brand);
        Assert.Equal(("Invitation pending", true, false), (brand.StatusLabel, brand.ProposedByYou, brand.CanRespond));
        var creator = await MeetingAs(id, meeting, w.Creator);
        Assert.Equal(("Maison Test", true), (creator.OrganizerName, creator.CanRespond));
        Assert.Equal(new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc), creator.Current.StartsUtc); // 10:00 Africa/Tunis
        Assert.Equal(10, creator.Current.LocalStart.Hour);
        Assert.Contains(await w.Db.Data(d => d.Notifications.Where(n => n.RecipientId == w.Creator.Workspace).Select(n => n.Text).ToListAsync()),
            t => t.Contains("invited to “Kick-off”"));
        // An outsider never sees it, even by id.
        Assert.Equal(ResultStatus.NotFound, (await Cal(s => s.RespondAsync(w.Outsider, meeting, 1, RsvpResponse.Accepted))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Cal(s => s.CancelAsync(w.Outsider, meeting, brand.Revision, null))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Cal(s => s.RescheduleAsync(w.Outsider, meeting, brand.Revision, w.Meeting()))).Status);
    }

    [Fact]
    public async Task Inputs_are_validated_https_only_future_listed_zones()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        foreach (var bad in new[]
        {
            w.Meeting(link: "http://meet.example.test/a"),
            w.Meeting(link: "javascript:alert(1)"),
            w.Meeting(link: "https://user:pass@meet.example.test"),
            w.Meeting(zone: "Mars/Olympus"),
            w.Meeting(daysAhead: -1),
            w.Meeting(daysAhead: 900),
            w.Meeting(title: " "),
            w.Meeting() with { DurationMinutes = 0 },
            w.Meeting() with { DurationMinutes = 600 },
            w.Meeting() with { Agenda = new string('a', 2001) },
        })
            Assert.Equal(ResultStatus.ValidationFailed, (await Cal(s => s.ScheduleAsync(w.Brand, id, bad))).Status);
        var meeting = await w.ScheduleAsync(w.Brand, id, w.Meeting(zone: "Europe/Paris", link: "https://meet.example.test/room"));
        var m = await MeetingAs(id, meeting, w.Creator);
        Assert.Equal(("https://meet.example.test/room", "Europe/Paris"), (m.Current.Link, m.Current.TimeZone));
    }

    [Fact]
    public async Task Reschedule_creates_a_version_and_old_answers_are_stale()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = await w.ScheduleAsync(w.Brand, id);
        // The organizer cannot answer its own invitation.
        Assert.Equal(ResultStatus.Forbidden, (await Cal(s => s.RespondAsync(w.Brand, meeting, 1, RsvpResponse.Accepted))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Cal(s => s.RespondAsync(w.BrandViewer, meeting, 1, RsvpResponse.Accepted))).Status);
        Assert.True((await Cal(s => s.RespondAsync(w.Creator, meeting, 1, RsvpResponse.Accepted))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Cal(s => s.RespondAsync(w.Creator, meeting, 1, RsvpResponse.Declined))).Status);
        Assert.Equal("Confirmed", (await MeetingAs(id, meeting, w.Brand)).StatusLabel);

        // The creator proposes a new time: version 2, the brand answers now.
        var m = await MeetingAs(id, meeting, w.Creator);
        Assert.Equal(ResultStatus.Conflict, (await Cal(s => s.RescheduleAsync(w.Creator, meeting, m.Revision - 1, w.Meeting(daysAhead: 3)))).Status);
        Assert.True((await Cal(s => s.RescheduleAsync(w.Creator, meeting, m.Revision, w.Meeting("Kick-off (moved)", daysAhead: 3)))).Succeeded);
        var brand = await MeetingAs(id, meeting, w.Brand);
        Assert.Equal((2, "Invitation pending", true, "Kick-off (moved)"), (brand.VersionNo, brand.StatusLabel, brand.CanRespond, brand.Current.Title));
        Assert.Single(brand.Versions[0].Answers);
        // An answer to version 1 is rejected; version 2 is answered.
        Assert.Equal(ResultStatus.Conflict, (await Cal(s => s.RespondAsync(w.Brand, meeting, 1, RsvpResponse.Accepted))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Cal(s => s.RespondAsync(w.Creator, meeting, 2, RsvpResponse.Accepted))).Status);
        Assert.True((await Cal(s => s.RespondAsync(w.Brand, meeting, 2, RsvpResponse.Accepted))).Succeeded);
        Assert.Equal("Confirmed", (await MeetingAs(id, meeting, w.Creator)).StatusLabel);
        Assert.Equal(2, await w.Db.Data(d => d.MeetingRsvps.CountAsync(r => r.MeetingId == meeting)));
    }

    [Fact]
    public async Task Answer_racing_a_reschedule_has_one_winner()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = await w.ScheduleAsync(w.Brand, id);
        var m = await MeetingAs(id, meeting, w.Brand);
        var results = await Task.WhenAll(
            Task.Run(() => Cal(s => s.RespondAsync(w.Creator, meeting, 1, RsvpResponse.Accepted))),
            Task.Run(() => Cal(s => s.RescheduleAsync(w.Brand, meeting, m.Revision, w.Meeting(daysAhead: 4)))));
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Status == ResultStatus.Conflict);
    }

    [Fact]
    public async Task Cancel_keeps_history_and_blocks_further_changes()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = await w.ScheduleAsync(w.Brand, id);
        Assert.True((await Cal(s => s.RespondAsync(w.Creator, meeting, 1, RsvpResponse.Declined))).Succeeded);
        var m = await MeetingAs(id, meeting, w.Creator);
        Assert.Equal("Declined", m.StatusLabel);
        Assert.Equal(ResultStatus.Forbidden, (await Cal(s => s.CancelAsync(w.BrandViewer, meeting, m.Revision, null))).Status);
        Assert.True((await Cal(s => s.CancelAsync(w.Creator, meeting, m.Revision, "Moving to email"))).Succeeded);
        m = await MeetingAs(id, meeting, w.Brand);
        Assert.Equal(("Cancelled", "Lina Test", "Moving to email", false, false), (m.StatusLabel, m.CancelledBy, m.CancelReason, m.CanReschedule, m.CanCancel));
        Assert.Single(m.Versions);
        Assert.Single(m.Versions[0].Answers);
        Assert.Equal(ResultStatus.ValidationFailed, (await Cal(s => s.RescheduleAsync(w.Brand, meeting, m.Revision, w.Meeting()))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Cal(s => s.CancelAsync(w.Brand, meeting, m.Revision, null))).Status);
        Assert.Contains((await w.Collaboration(id)).Activity, a => a.Text == "Lina Test cancelled “Kick-off”");
        // Cancelled meetings leave the calendar.
        Assert.DoesNotContain((await Cal(s => s.CalendarAsync(w.Brand))).Value!.MonthEvents, e => e.MeetingId == meeting);
    }

    [Fact]
    public async Task Meeting_history_is_append_only()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = await w.ScheduleAsync(w.Brand, id);
        Assert.True((await Cal(s => s.RespondAsync(w.Creator, meeting, 1, RsvpResponse.Accepted))).Succeeded);
        foreach (var sql in new[]
        {
            $"""UPDATE "MeetingVersions" SET "Title" = 'X' WHERE "MeetingId" = '{meeting}'""",
            $"""DELETE FROM "MeetingRsvps" WHERE "MeetingId" = '{meeting}'""",
            $"""UPDATE "MeetingRsvps" SET "Response" = 'declined' WHERE "MeetingId" = '{meeting}'""",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.MessageText);
        }
    }

    [Fact]
    public async Task Calendar_shows_meetings_deadlines_and_publications_of_own_collaborations_only()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = await w.ScheduleAsync(w.Brand, id, w.Meeting(daysAhead: 5));
        var day = w.Today.AddDays(5);
        var cal = (await Cal(s => s.CalendarAsync(w.Creator, null, null, day))).Value!;
        Assert.Equal(day, cal.Day);
        Assert.Contains(cal.On(day), e => e.Kind == CalendarEventKind.Meeting && e.MeetingId == meeting && e.Time == "10:00");
        Assert.Contains(cal.Meetings, m => m.Id == meeting);
        var due = w.Today.AddDays(10); // the reel of World.Terms()
        var month = (await Cal(s => s.CalendarAsync(w.Brand, due.Year, due.Month, null))).Value!;
        Assert.Contains(month.MonthEvents, e => e.Kind == CalendarEventKind.Deadline && e.Date == due && e.CollaborationId == id);
        Assert.Contains(month.Agenda, e => e.CollaborationId == id && e.Kind == CalendarEventKind.Deadline);
        Assert.Contains(month.Schedulable, c => c.Id == id);
        // Viewers read the calendar but cannot schedule from it.
        var viewer = (await Cal(s => s.CalendarAsync(w.BrandViewer))).Value!;
        Assert.False(viewer.CanManage);
        Assert.Empty(viewer.Schedulable);
        // Another workspace sees none of it; a day outside the month falls back safely.
        var outsider = (await Cal(s => s.CalendarAsync(w.Outsider, 2026, 12, null))).Value!;
        Assert.DoesNotContain(outsider.MonthEvents.Concat(outsider.Agenda), e => e.CollaborationId == id);
        Assert.Equal(new DateOnly(2026, 12, 1), (await Cal(s => s.CalendarAsync(w.Brand, 2026, 12, new DateOnly(2027, 3, 4)))).Value!.Day);
        Assert.Equal(new DateOnly(2026, 11, 27), (await Cal(s => s.CalendarAsync(w.Brand, 1, 99, null))).Value!.Day);
    }

    [Fact]
    public async Task No_meetings_in_finished_collaborations()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = await w.ScheduleAsync(w.Brand, id);
        Assert.True((await w.Call<CompletionService, Result>(async s => await s.RequestCancellationAsync(w.Creator, id, (await w.Collaboration(id)).Revision, "Stop"))).Succeeded);
        var c = await w.Collaboration(id);
        Assert.True((await w.Call<CompletionService, Result>(s => s.AnswerCancellationAsync(w.Brand, id, c.PendingCancellation!.Id, c.Revision, CancellationAnswer.Accepted))).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await Cal(s => s.ScheduleAsync(w.Brand, id, w.Meeting()))).Status);
        var m = await MeetingAs(id, meeting, w.Brand);
        Assert.False(m.CanReschedule);
        Assert.True(m.CanCancel);
    }
}
