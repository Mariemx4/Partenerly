using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class RecordsController(RecordsService records, PaymentService payments) : PartnerlyController
{
    [RequirePermission(Permissions.CalendarRead)]
    public async Task<IActionResult> Calendar() => Show(await records.CalendarAsync(Actor), View);

    [RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Finance(PaymentFilter? filter, Guid? campaign, string? tab) =>
        Show(await payments.FinanceAsync(Actor, filter ?? PaymentFilter.All, campaign), f =>
        {
            ViewData["Tab"] = tab is "invoices" or "summary" ? tab : "payments";
            return View(f);
        });

    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> Meeting(Guid id, string subject, DateTime startsUtc, PartnershipsController.Origin from = PartnershipsController.Origin.Proposal) =>
        After(await records.ScheduleMeetingAsync(Actor, id, new ScheduleMeetingRequest(subject ?? "", startsUtc)), () => Back(id, from));

    private IActionResult Back(Guid id, PartnershipsController.Origin from) =>
        from == PartnershipsController.Origin.Collaboration ? RedirectToAction("Details", "Collaborations", new { id }) : RedirectToAction("Details", "Partnerships", new { id });
}
