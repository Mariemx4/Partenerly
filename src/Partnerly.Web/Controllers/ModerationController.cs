using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;

namespace Partnerly.Web.Controllers;

[Authorize(Roles = "Moderator")]
public sealed class ModerationController(IPartnerlyData data) : Controller
{
    public async Task<IActionResult> Index() => View(await data.Profiles.AsNoTracking().OrderBy(x => x.Name).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> Visibility(Guid id, bool hidden)
    {
        var profile = await data.Profiles.FindAsync(id);
        if (profile == null) return NotFound();
        profile.HiddenByModerator = hidden;
        await data.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }
}
