using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Controllers;

/// <summary>The public directory. Explicitly anonymous; the service only returns public profile fields.</summary>
[AllowAnonymous]
public sealed class DiscoverController(DirectoryService directory) : Controller
{
    public async Task<IActionResult> Index(string? q, WorkspaceType? kind) => View(await directory.SearchAsync(q, kind));

    public async Task<IActionResult> Details(Guid id)
    {
        var result = await directory.GetAsync(id);
        return result.Succeeded ? View(result.Value) : NotFound();
    }
}
