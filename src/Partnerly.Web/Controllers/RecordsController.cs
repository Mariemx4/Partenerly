using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed class RecordsController(RecordsService records, CollaborationService collaborations) : PartnerlyController
{
    [RequirePermission(Permissions.CalendarRead)]
    public async Task<IActionResult> Calendar() => Show(await records.CalendarAsync(Actor), View);

    [RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Finance() => Show(await records.FinanceAsync(Actor), View);

    [HttpPost, RequirePermission(Permissions.CalendarManage)]
    public async Task<IActionResult> Meeting(Guid id, string subject, DateTime startsUtc, PartnershipsController.Origin from = PartnershipsController.Origin.Proposal) =>
        After(await records.ScheduleMeetingAsync(Actor, id, new ScheduleMeetingRequest(subject ?? "", startsUtc)), () => Back(id, from));

    /// <summary>Requires finance.read here; the service requires payment.report (payer) or payment.confirm (payee).</summary>
    [HttpPost, RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Payment(Guid obligationId, int revision, PartnershipsController.Origin from = PartnershipsController.Origin.Proposal) =>
        After(await collaborations.RecordPaymentAsync(Actor, obligationId, revision),
            collaboration => from == PartnershipsController.Origin.Collaboration
                ? RedirectToAction("Details", "Collaborations", new { id = collaboration, tab = "payments" })
                : RedirectToAction(nameof(Finance)),
            () => RedirectToAction(nameof(Finance)));

    [HttpPost, RequirePermission(Permissions.ReviewWrite)]
    public async Task<IActionResult> Review(Guid id, int stars, string comment, PartnershipsController.Origin from = PartnershipsController.Origin.Proposal) =>
        After(await records.ReviewAsync(Actor, id, new ReviewRequest(stars, comment ?? "")), () => Back(id, from));

    private IActionResult Back(Guid id, PartnershipsController.Origin from) =>
        from == PartnershipsController.Origin.Collaboration ? RedirectToAction("Details", "Collaborations", new { id }) : RedirectToAction("Details", "Partnerships", new { id });
}
