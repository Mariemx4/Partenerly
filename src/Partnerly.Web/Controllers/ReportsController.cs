using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

/// <summary>
/// The Reports page (prototype reports()) for brands, creators and agencies. report.read here; the service applies the
/// mandate's "reports" grant and client assignments for agencies, on every request.
/// </summary>
public sealed class ReportsController(ReportService reports) : PartnerlyController
{
    [HttpGet, RequirePermission(Permissions.ReportRead)]
    public async Task<IActionResult> Index() => Show(await reports.GetAsync(Actor), View);

    /// <summary>CSV of exactly the rows on the page; audited and rate-limited. A POST so it needs the antiforgery token.</summary>
    [HttpPost, RequirePermission(Permissions.ReportRead), EnableRateLimiting(RateLimits.Exports)]
    public async Task<IActionResult> Export()
    {
        var result = await reports.ExportAsync(Actor);
        return result.Succeeded ? File(result.Value!.Content, "text/csv; charset=utf-8", result.Value.FileName) : Show(result, _ => NotFound());
    }
}
