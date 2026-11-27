using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Security;

namespace Partnerly.Web.Controllers;

public sealed record LandingPage(DirectoryProfile? Featured, PlatformStats Stats, WorkspaceType Audience, int Step, WorkspaceType Plan, bool Annual, bool Demo);

[AllowAnonymous]
public sealed class HomeController(DirectoryService directory, TimeProvider clock, IOptions<DemoOptions> demo) : Controller
{
    /// <summary>The landing page. Its tabs (audience, journey step, plan, billing) are links, so they work without JavaScript.</summary>
    public async Task<IActionResult> Index(WorkspaceType? audience, int? step, WorkspaceType? plan, string? billing)
    {
        static WorkspaceType Valid(WorkspaceType? t) => t is { } v && Enum.IsDefined(v) ? v : WorkspaceType.Brand;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return View(new LandingPage(await directory.FeaturedCreatorAsync(), await directory.StatsAsync(today), Valid(audience),
            Math.Clamp(step ?? 0, 0, 3), Valid(plan), billing == "year", demo.Value.Enabled));
    }

    /// <summary>Generic error page: no exception details, only a correlation id to quote to support.</summary>
    public IActionResult Error()
    {
        Response.StatusCode = StatusCodes.Status500InternalServerError;
        ViewBag.CorrelationId = Activity.Current?.TraceId.ToString() ?? HttpContext.TraceIdentifier;
        return View();
    }

    [Route("/Home/Status/{code:int}")]
    public IActionResult Status(int code)
    {
        Response.StatusCode = code is >= 400 and < 600 ? code : 500;
        return View("Status", code);
    }
}
