using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record ReportFormPage(ReportTarget Target, ReportCategory? Category, string? Detail);

/// <summary>
/// Members report a profile, campaign, message, collaboration or agency they can see (case.report), with optional private
/// evidence files, and follow their own reports. The service re-checks visibility (404) and the permission.
/// </summary>
public sealed class CasesController(CaseService cases) : PartnerlyController
{
    [HttpGet, RequireWorkspace]
    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "My reports";
        ViewData["Nav"] = "reports-sent";
        return Show(await cases.MineAsync(Actor), View);
    }

    [HttpGet, RequireWorkspace]
    public async Task<IActionResult> Details(Guid id)
    {
        ViewData["Title"] = "Report";
        ViewData["Nav"] = "reports-sent";
        return Show(await cases.MyCaseAsync(Actor, id), View);
    }

    [HttpGet, RequirePermission(Permissions.CaseReport)]
    public async Task<IActionResult> Report(CaseKind kind, string? id)
    {
        ViewData["Title"] = "Report a problem";
        return Show(await cases.TargetAsync(Actor, kind, id), t => View(new ReportFormPage(t, null, null)));
    }

    [HttpPost, RequirePermission(Permissions.CaseReport), EnableRateLimiting(RateLimits.Reports)]
    [RequestSizeLimit(UploadLimits.MaxRequestBytes), RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxRequestBytes)]
    public async Task<IActionResult> Report(CaseKind kind, string? id, ReportCategory category, string? detail, List<IFormFile>? files)
    {
        var result = await cases.ReportAsync(Actor, new ReportRequest(kind, id ?? "", category, detail), UploadLimits.Inputs(files));
        if (result.Succeeded)
        {
            TempData["Status"] = result.Message;
            return RedirectToAction(nameof(Details), new { id = result.Value });
        }
        if (result.Status == ResultStatus.NotFound) return NotFound();
        if (result.Status == ResultStatus.Forbidden) return Forbid();
        // Validation problems: the form again, with what the member typed.
        ViewData["Title"] = "Report a problem";
        TempData["Status"] = result.Message;
        var target = await cases.TargetAsync(Actor, kind, id);
        return Show(target, t => View(new ReportFormPage(t, category, detail)));
    }
}
