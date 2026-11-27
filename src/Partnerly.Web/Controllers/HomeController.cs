using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;

namespace Partnerly.Web.Controllers;

[AllowAnonymous]
public sealed class HomeController(DirectoryService directory) : Controller
{
    public async Task<IActionResult> Index() => View(await directory.FeaturedCreatorAsync());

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
