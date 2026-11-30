using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// The agency Finances page (prototype financeV3: Overview, Agency fees, Creator payments, Client budgets, Invoices) and the
/// agency fee flow. Agency actions use the member's own agency role (home permissions); the client's "Report transfer"
/// uses the client's direct permissions. Every service re-checks side, visibility and permission.
/// </summary>
public sealed class FinancesController(AgencyService agency, AgencyFeeService fees) : PartnerlyController
{
    private static readonly string[] Tabs = ["overview", "fees", "creators", "budgets", "invoices"];

    [RequireHomePermission(Permissions.FinanceRead)]
    public async Task<IActionResult> Index(string? tab) => Show(await agency.FinancesAsync(Actor), f =>
    {
        ViewData["Tab"] = tab != null && Tabs.Contains(tab) ? tab : "overview";
        return View(f);
    });

    /// <summary>The agency records a fee under one visible, active mandate. The amount is fixed from then on.</summary>
    [HttpPost, RequireHomePermission(Permissions.AgencyFeeManage)]
    public async Task<IActionResult> Record(Guid mandateId, AgencyFeeKind kind, string? title, decimal amount, DateOnly dueOn) =>
        After(await fees.CreateAsync(Actor, mandateId, new AgencyFeeInput(kind, title, amount, dueOn)), _ => ToFees(), ToFees);

    [HttpPost, RequireHomePermission(Permissions.PaymentConfirm)]
    public async Task<IActionResult> Confirm(Guid id, Guid reportId, int revision) =>
        After(await fees.ConfirmAsync(Actor, id, reportId, revision), ToFees);

    [HttpPost, RequireHomePermission(Permissions.PaymentConfirm)]
    public async Task<IActionResult> Reject(Guid id, Guid reportId, int revision, string? reason) =>
        After(await fees.RejectAsync(Actor, id, reportId, revision, reason), ToFees);

    [HttpPost, RequireHomePermission(Permissions.AgencyFeeManage)]
    public async Task<IActionResult> Cancel(Guid id, int revision) => After(await fees.CancelAsync(Actor, id, revision), ToFees);

    /// <summary>The client (payer) reports the transfer of an agency fee. An agency acting for the client gets 404.</summary>
    [HttpPost, RequirePermission(Permissions.PaymentReport)]
    public async Task<IActionResult> Report(Guid id, int revision, PaymentMethod method, string? reference, DateOnly transferredOn, string? note) =>
        After(await fees.ReportAsync(Actor, id, revision, new ReportTransferRequest(method, reference, transferredOn, note)), ToClientFees);

    /// <summary>Either side disputes a fee (client: payment.report; agency: its own payment.confirm). The service decides the side.</summary>
    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> Dispute(Guid id, int revision, string? reason) =>
        After(await fees.DisputeAsync(Actor, id, revision, reason), Return);

    [HttpPost, RequireWorkspace]
    public async Task<IActionResult> Resolve(Guid id, Guid disputeId, int revision, DisputeOutcome outcome, string? note) =>
        After(await fees.ResolveDisputeAsync(Actor, id, disputeId, revision, outcome, note), Return);

    [HttpPost, RequireWorkspace, EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Escalate(Guid id, Guid disputeId, string? detail, List<IFormFile>? files) =>
        After(await fees.EscalateAsync(Actor, id, disputeId, detail, UploadLimits.Inputs(files)), _ => Return(), Return);

    /// <summary>Illustrative invoice preview of an agency fee (agency or client side), marked "not a tax invoice".</summary>
    [HttpGet, RequireWorkspace]
    public async Task<IActionResult> Invoice(Guid id) => Show(await fees.InvoiceAsync(Actor, id), invoice =>
    {
        ViewData["Nav"] = "finances";
        return View(invoice);
    });

    private IActionResult ToFees() => RedirectToAction(nameof(Index), new { tab = "fees" });
    private IActionResult ToClientFees() => RedirectToAction("Finance", "Records", new { tab = "agency" });
    private IActionResult Return() => Actor.HomeWorkspaceType == WorkspaceType.Agency ? ToFees() : ToClientFees();
}
