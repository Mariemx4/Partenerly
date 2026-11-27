using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;

namespace Partnerly.Web.Controllers;

public sealed class HomeController(IPartnerlyData data) : Controller
{
    public async Task<IActionResult> Index() => View(await data.Profiles.AsNoTracking()
        .Where(x => x.Listed && !x.HiddenByModerator && x.Photo != null && x.Kind == Partnerly.Domain.WorkspaceKind.Creator)
        .OrderBy(x => x.Name).FirstOrDefaultAsync());

    public IActionResult Error()
    {
        Response.StatusCode = 500;
        return View();
    }
}
