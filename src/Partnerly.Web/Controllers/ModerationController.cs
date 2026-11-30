using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record ModerationHome(QueuePage Queue, IReadOnlyList<ModerationRow> Directory);
public sealed record CasePage(CaseDetails Case, DisputeSummaryDto? Dispute);

/// <summary>
/// Platform staff (PlatformAdmins + two-factor sign-in). Platform oversight (landing), the moderation queue ("Disputes" in
/// the menu: reports, verification requests, payment and agency-fee disputes, cancellation conflicts, agency issues), the
/// case page with internal notes, assignment and decisions, staff-only evidence downloads, and directory visibility.
/// Every method is checked again in the services.
/// </summary>
[RequirePlatformModerator]
public sealed class ModerationController(ModerationService moderation, CaseService cases, DisputeCaseService disputes) : PartnerlyController
{
    public async Task<IActionResult> Index()
    {
        var queue = await cases.QueueAsync(Actor, null, null);
        var directory = await moderation.ListAsync(Actor);
        if (!queue.Succeeded || !directory.Succeeded) return Forbid();
        ViewData["Title"] = "Platform oversight";
        ViewData["Nav"] = "moderation";
        return View(new ModerationHome(queue.Value!, directory.Value!));
    }

    [HttpGet]
    public async Task<IActionResult> Disputes(CaseKind? kind, CaseStatus? status)
    {
        ViewData["Title"] = "Disputes";
        ViewData["Nav"] = "disputes";
        return Show(await cases.QueueAsync(Actor, kind, status), View);
    }

    [HttpGet]
    public async Task<IActionResult> Case(Guid id)
    {
        ViewData["Title"] = "Case";
        ViewData["Nav"] = "disputes";
        var c = await cases.CaseAsync(Actor, id);
        if (!c.Succeeded) return Show(c, _ => NotFound());
        var dispute = c.Value!.Kind is CaseKind.PaymentDispute or CaseKind.AgencyFeeDispute ? (await disputes.SummaryAsync(Actor, id)).Value : null;
        return View(new CasePage(c.Value, dispute));
    }

    /// <summary>Ends an escalated payment or agency-fee dispute with a new resolution record (never an edit).</summary>
    [HttpPost]
    public async Task<IActionResult> Resolve(Guid id, CaseOutcome outcome, string? reason, Guid? acceptedReportId, int revision) =>
        After(await disputes.ResolveAsync(Actor, id, outcome, reason, acceptedReportId, revision), () => RedirectToAction(nameof(Case), new { id }));

    /// <summary>The transfer proof of a report in an escalated payment dispute: staff only, audited.</summary>
    [HttpGet]
    public async Task<IActionResult> Proof(Guid id, Guid reportId)
    {
        var result = await disputes.ProofAsync(Actor, id, reportId);
        if (!result.Succeeded) return Show(result, _ => NotFound());
        return FileResponses.Send(this, result.Value!);
    }

    [HttpPost]
    public async Task<IActionResult> Assign(Guid id, Guid? staff, int revision) =>
        After(await cases.AssignAsync(Actor, id, staff, revision), () => RedirectToAction(nameof(Case), new { id }));

    [HttpPost]
    public async Task<IActionResult> Note(Guid id, string? text) =>
        After(await cases.NoteAsync(Actor, id, text), () => RedirectToAction(nameof(Case), new { id }));

    [HttpPost]
    public async Task<IActionResult> Decide(Guid id, CaseOutcome outcome, string? reason, int revision) =>
        After(await cases.DecideReportAsync(Actor, id, outcome, reason, revision), () => RedirectToAction(nameof(Case), new { id }));

    /// <summary>Private evidence: staff only, audited (file.downloaded with the case id).</summary>
    [HttpGet]
    public async Task<IActionResult> Evidence(Guid id, Guid fileId)
    {
        var result = await cases.EvidenceAsync(Actor, id, fileId);
        if (!result.Succeeded) return Show(result, _ => NotFound());
        return FileResponses.Send(this, result.Value!);
    }

    [HttpPost]
    public async Task<IActionResult> Visibility(Guid id, bool hidden) =>
        After(await moderation.SetVisibilityAsync(Actor, id, hidden), () => RedirectToAction(nameof(Index)));
}
