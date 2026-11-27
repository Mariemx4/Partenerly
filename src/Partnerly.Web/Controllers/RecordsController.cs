using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class RecordsController(RecordsService records) : PartnerlyController
{
    [RequirePermission(Permissions.CalendarRead)]
    public async Task<IActionResult> Calendar() => Show(await records.CalendarAsync(Actor), View);

    [RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Finance() => Show(await records.FinanceAsync(Actor), View);

    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> Meeting(Guid id, string subject, DateTime startsUtc) =>
        After(await records.ScheduleMeetingAsync(Actor, id, new ScheduleMeetingRequest(subject ?? "", startsUtc)), () => Back(id));

    /// <summary>Requires finance.read here; the service requires payment.report (payer) or payment.confirm (payee).</summary>
    [HttpPost, RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Payment(Guid id, int revision) =>
        After(await records.RecordPaymentAsync(Actor, id, revision), () => Back(id));

    [HttpPost, RequirePermission(Permissions.ReviewWrite)]
    public async Task<IActionResult> Review(Guid id, int stars, string comment) =>
        After(await records.ReviewAsync(Actor, id, new ReviewRequest(stars, comment ?? "")), () => Back(id));

    private IActionResult Back(Guid id) => RedirectToAction("Details", "Partnerships", new { id });
}
