using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Controllers;

public sealed class DiscoverController(IPartnerlyData data) : Controller
{
    public async Task<IActionResult> Index(string? q, WorkspaceKind? kind)
    {
        var profiles = data.Profiles.AsNoTracking().Where(x => x.Listed && !x.HiddenByModerator);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLowerInvariant();
            profiles = profiles.Where(x => x.Name.ToLower().Contains(term) || x.City.ToLower().Contains(term)
                || x.Specialty.ToLower().Contains(term));
        }
        if (kind.HasValue) profiles = profiles.Where(x => x.Kind == kind);
        ViewBag.Query = q;
        ViewBag.Kind = kind;
        return View(await profiles.OrderBy(x => x.Name).ToListAsync());
    }

    public async Task<IActionResult> Details(Guid id)
    {
        var profile = await data.Profiles.AsNoTracking().SingleOrDefaultAsync(x => x.Listed && !x.HiddenByModerator && x.Id == id);
        if (profile != null)
            ViewBag.Reviews = await data.Reviews.AsNoTracking().Include(x => x.Author).Where(x => x.SubjectId == id)
                .OrderByDescending(x => x.Id).ToListAsync();
        return profile is null ? NotFound() : View(profile);
    }
}
