using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// Payment reports, decisions and disputes. Each action carries the permission of its side; the service re-checks it,
/// the side (payer reports, payee confirms/rejects) and that the workspace is payer or payee (otherwise 404).
/// </summary>
public sealed class PaymentsController(PaymentService payments) : PartnerlyController
{
    /// <summary>The payer records an off-platform transfer with an optional proof (same upload rules as every file).</summary>
    [HttpPost, RequirePermission(Permissions.PaymentReport), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Report(Guid id, int revision, PaymentMethod method, string? reference, DateOnly transferredOn, string? note,
        IFormFile? proof, Guid? back) =>
        After(await payments.ReportAsync(Actor, id, revision, new ReportTransferRequest(method, reference, transferredOn, note),
            UploadLimits.Inputs(proof == null ? null : [proof]).SingleOrDefault()), () => Back(back));

    [HttpPost, RequirePermission(Permissions.PaymentConfirm)]
    public async Task<IActionResult> Confirm(Guid id, Guid reportId, int revision, Guid? back) =>
        After(await payments.ConfirmAsync(Actor, id, reportId, revision), () => Back(back));

    [HttpPost, RequirePermission(Permissions.PaymentConfirm)]
    public async Task<IActionResult> Reject(Guid id, Guid reportId, int revision, string? reason, Guid? back) =>
        After(await payments.RejectAsync(Actor, id, reportId, revision, reason), () => Back(back));

    /// <summary>finance.read here; the service requires payment.report (payer) or payment.confirm (payee).</summary>
    [HttpPost, RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Dispute(Guid id, int revision, string? reason, Guid? back) =>
        After(await payments.DisputeAsync(Actor, id, revision, reason), () => Back(back));

    [HttpPost, RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Resolve(Guid id, Guid disputeId, int revision, DisputeOutcome outcome, string? note, Guid? back) =>
        After(await payments.ResolveDisputeAsync(Actor, id, disputeId, revision, outcome, note), () => Back(back));

    /// <summary>Asks the Partnerly team to review the open dispute (the service requires this side's payment permission).</summary>
    [HttpPost, RequirePermission(Permissions.FinanceRead), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Escalate(Guid id, Guid disputeId, string? detail, List<IFormFile>? files, Guid? back) =>
        After(await payments.EscalateAsync(Actor, id, disputeId, detail, UploadLimits.Inputs(files)), _ => Back(back), () => Back(back));

    /// <summary>Illustrative invoice preview, clearly marked "not a tax invoice".</summary>
    [HttpGet, RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Invoice(Guid id) => Show(await payments.InvoiceAsync(Actor, id), invoice =>
    {
        ViewData["Nav"] = "finances";
        return View(invoice);
    });

    /// <summary>Proof of a transfer: only finance.read holders of the payer or payee workspace (else 404).</summary>
    [HttpGet, RequirePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Proof(Guid id, Guid reportId)
    {
        var result = await payments.ProofAsync(Actor, id, reportId);
        return result.Succeeded ? FileResponses.Send(this, result.Value!) : Show(result, _ => NotFound());
    }

    /// <summary>Back to the collaboration's Payments tab when the form came from there, otherwise to Finances.</summary>
    private IActionResult Back(Guid? collaboration) => collaboration is { } id
        ? RedirectToAction("Details", "Collaborations", new { id, tab = "payments" })
        : RedirectToAction("Finance", "Records");
}
