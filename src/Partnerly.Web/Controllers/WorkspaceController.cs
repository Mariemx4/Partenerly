using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Web.Models;

namespace Partnerly.Web.Controllers;

public sealed class WorkspaceController(IPartnerlyData data, PartnershipService deals) : WorkspacePageController
{
    public async Task<IActionResult> Index()
    {
        var profile = await data.Profiles.SingleAsync(p => p.Id == Actor);
        var visible = deals.VisibleTo(Actor).AsNoTracking();
        return View(new Overview(profile, await data.Campaigns.CountAsync(x => x.OwnerId == Actor),
            await visible.CountAsync(), await data.Notifications.CountAsync(x => x.RecipientId == Actor && !x.IsRead),
            await visible.OrderByDescending(x => x.CreatedUtc).Take(5).ToListAsync()));
    }

    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var p = await data.Profiles.SingleAsync(p => p.Id == Actor);
        return View(new ProfileForm { Name = p.Name, City = p.City, Specialty = p.Specialty, Bio = p.Bio, Listed = p.Listed });
    }

    [HttpPost]
    public async Task<IActionResult> Profile(ProfileForm form)
    {
        if (!ModelState.IsValid) return View(form);
        var p = await data.Profiles.SingleAsync(p => p.Id == Actor);
        p.Name = form.Name.Trim();
        p.City = form.City.Trim();
        p.Specialty = form.Specialty.Trim();
        p.Bio = form.Bio.Trim();
        p.Listed = form.Listed;
        await data.SaveChangesAsync();
        TempData["Status"] = "Your profile was saved.";
        return RedirectToAction(nameof(Profile));
    }

    public async Task<IActionResult> Notifications() => View(await data.Notifications.AsNoTracking()
        .Where(x => x.RecipientId == Actor).OrderByDescending(x => x.CreatedUtc).ThenByDescending(x => x.Id).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> Read(long id)
    {
        var notice = await data.Notifications.SingleOrDefaultAsync(x => x.Id == id && x.RecipientId == Actor);
        if (notice == null) return NotFound();
        notice.IsRead = true;
        await data.SaveChangesAsync();
        return RedirectToAction("Details", "Partnerships", new { id = notice.ProposalId });
    }
}
