using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>Calendar and meetings, and the Finances/Earnings page. Every action re-checks access in its service.</summary>
public sealed class RecordsController(CalendarService calendar, PaymentService payments) : PartnerlyController
{
    [RequirePermission(Permissions.CalendarRead)]
    public async Task<IActionResult> Calendar(int? year, int? month, DateOnly? day, string? view) =>
        Show(await calendar.CalendarAsync(Actor, year, month, day), c =>
        {
            ViewData["View"] = view == "agenda" ? "agenda" : "month";
            return View(c);
        });

    [RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Finance(PaymentFilter? filter, Guid? campaign, string? tab) =>
        Show(await payments.FinanceAsync(Actor, filter ?? PaymentFilter.All, campaign), f =>
        {
            ViewData["Tab"] = tab is "invoices" or "summary" || (tab == "agency" && f.AgencyFees.Count > 0) ? tab : "payments";
            return View(f);
        });

    /// <summary>Schedules a meeting in one collaboration (id) and invites the other party.</summary>
    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> Meeting(Guid id, MeetingForm form, string? from) =>
        After(await calendar.ScheduleAsync(Actor, id, form.ToInput()), c => Back(c, from, form.Date), () => Back(id, from, form.Date));

    /// <summary>A new version of the meeting (id); the partner answers again.</summary>
    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> Reschedule(Guid id, int revision, MeetingForm form, string? from, Guid collaboration) =>
        After(await calendar.RescheduleAsync(Actor, id, revision, form.ToInput()), c => Back(c, from, form.Date), () => Back(collaboration, from, null));

    /// <summary>Accept or decline the exact version shown; an answer to an older version is rejected.</summary>
    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> Rsvp(Guid id, int version, RsvpResponse response, string? from, Guid collaboration) =>
        After(await calendar.RespondAsync(Actor, id, version, response), c => Back(c, from, null), () => Back(collaboration, from, null));

    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> CancelMeeting(Guid id, int revision, string? reason, string? from, Guid collaboration) =>
        After(await calendar.CancelAsync(Actor, id, revision, reason), c => Back(c, from, null), () => Back(collaboration, from, null));

    /// <summary>The collaboration id from a form is used only to pick the page to return to; it grants nothing.</summary>
    private IActionResult Back(Guid collaboration, string? from, DateOnly? day) => from == "collaboration" && collaboration != Guid.Empty
        ? RedirectToAction("Details", "Collaborations", new { id = collaboration, tab = "meetings" })
        : day is { } d && d != default ? RedirectToAction(nameof(Calendar), new { day = d.ToString("yyyy-MM-dd") }) : RedirectToAction(nameof(Calendar));
}
