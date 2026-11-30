using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record StaffAccountsPage(IReadOnlyList<StaffAccount> Accounts, string? Query, bool? Suspended);
public sealed record StaffAuditPage(IReadOnlyList<AuditRow> Rows, AuditFilter Filter);

[RequirePlatformModerator]
public sealed class GovernanceController(GovernanceService governance) : PartnerlyController
{
    [HttpGet]
    public async Task<IActionResult> Users(string? query, bool? suspended)
    {
        ViewData["Nav"] = "users"; ViewData["Title"] = "User accounts";
        return Show(await governance.AccountsAsync(Actor, query, suspended), rows => View(new StaffAccountsPage(rows, query, suspended)));
    }
    [HttpGet]
    public async Task<IActionResult> Agencies()
    {
        ViewData["Nav"] = "agencies"; ViewData["Title"] = "Agency oversight";
        return Show(await governance.AgenciesAsync(Actor), View);
    }
    [HttpGet]
    public async Task<IActionResult> Audit(Guid? actor, Guid? workspace, [FromQuery(Name = "action")] string? actionName, DateOnly? from, DateOnly? to)
    {
        ViewData["Nav"] = "audit"; ViewData["Title"] = "Audit log";
        var filter = new AuditFilter(actor, workspace, actionName, from, to);
        return Show(await governance.AuditAsync(Actor, filter), rows => View(new StaffAuditPage(rows, filter)));
    }
    [HttpPost, RequireRecentPassword]
    public async Task<IActionResult> SuspendUser(Guid id, bool suspended, string? reason, int revision) =>
        After(await governance.SuspendUserAsync(Actor, id, suspended, reason, revision), () => RedirectToAction(nameof(Users)));
    [HttpPost, RequireRecentPassword]
    public async Task<IActionResult> SuspendWorkspace(Guid id, bool suspended, string? reason, int revision) =>
        After(await governance.SuspendWorkspaceAsync(Actor, id, suspended, reason, revision), () => RedirectToAction(nameof(Users)));
    [HttpPost, RequireRecentPassword]
    public async Task<IActionResult> ResetMfa(Guid id, string? reason) =>
        After(await governance.ResetMfaAsync(Actor, id, reason), () => RedirectToAction(nameof(Users)));
    [HttpPost]
    public async Task<IActionResult> Verify(Guid id, CaseOutcome outcome, string? reason, int revision) =>
        After(await governance.VerifyAsync(Actor, id, outcome, reason, revision), () => RedirectToAction("Case", "Moderation", new { id }));
}

public sealed class VerificationController(GovernanceService governance) : PartnerlyController
{
    [HttpGet, RequirePermission(Permissions.WorkspaceManage)]
    public IActionResult Index() { ViewData["Nav"] = "settings"; return View(); }
    [HttpPost, RequirePermission(Permissions.WorkspaceManage), EnableRateLimiting(RateLimits.Uploads)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Submit(string? detail, List<IFormFile>? files) =>
        After(await governance.RequestVerificationAsync(Actor, detail, UploadLimits.Inputs(files)), _ => RedirectToAction("Index", "Settings", new { tab = "workspace" }), () => RedirectToAction(nameof(Index)));
}
