using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;

namespace Partnerly.Web.Controllers;

public sealed class CampaignsController(IPartnerlyData data, PartnershipService deals) : WorkspacePageController
{
    private Task<Profile> Viewer() => data.Profiles.SingleAsync(x => x.Id == Actor);

    public async Task<IActionResult> Index()
    {
        ViewBag.CanPublish = (await Viewer()).Kind != WorkspaceKind.Creator;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return View(await data.Campaigns.Include(c => c.Owner).AsNoTracking()
            .Where(c => c.OwnerId == Actor || (c.IsOpen && c.Deadline >= today))
            .OrderBy(c => c.Deadline).ThenBy(c => c.Title).ToListAsync());
    }

    // Resolve the owner again on POST so revocation takes effect even with an open form.
    private async Task<bool> CanPublish(Guid? client) => client.HasValue
        ? await data.Grants.AnyAsync(g => g.OwnerId == client && g.DelegateId == Actor && g.Accepted)
        : (await Viewer()).Kind != WorkspaceKind.Creator;

    [HttpGet]
    public async Task<IActionResult> Create(Guid? client) => await CanPublish(client)
        ? View(new CampaignForm { Client = client }) : Forbid();

    [HttpPost]
    public async Task<IActionResult> Create(CampaignForm form)
    {
        if (!await CanPublish(form.Client)) return Forbid();
        if (form.Deadline < DateOnly.FromDateTime(DateTime.UtcNow)) ModelState.AddModelError(nameof(form.Deadline), "Choose today or later.");
        if (!ModelState.IsValid) return View(form);
        var campaign = new Campaign { Id = Guid.NewGuid(), OwnerId = form.Client ?? Actor, Title = form.Title.Trim(),
            Brief = form.Brief.Trim(), Deadline = form.Deadline, Budget = form.Budget };
        data.Campaigns.Add(campaign);
        await data.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = campaign.Id });
    }

    public async Task<IActionResult> Details(Guid id)
    {
        var c = await data.Campaigns.Include(x => x.Owner).SingleOrDefaultAsync(x => x.Id == id);
        if (c == null) return NotFound();
        var offers = await deals.VisibleTo(Actor).Where(x => x.CampaignId == id).OrderByDescending(x => x.CreatedUtc).ToListAsync();
        return View(new CampaignPage(c, await Viewer(), offers.SingleOrDefault(x => x.CreatorId == Actor), offers));
    }

    [HttpPost]
    public async Task<IActionResult> Close(Guid id)
    {
        var c = await data.Campaigns.SingleOrDefaultAsync(x => x.Id == id && x.OwnerId == Actor);
        if (c == null) return NotFound();
        c.IsOpen = false;
        await data.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Apply(Guid id, OfferForm form)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var proposalId = await deals.ApplyAsync(Actor, id, form.Pitch, form.Fee);
                return RedirectToAction("Details", "Partnerships", new { id = proposalId });
            }
            catch (WorkflowException ex) { TempData["Status"] = ex.Message; }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            { TempData["Status"] = "A proposal already exists for this brief."; }
        }
        else TempData["Status"] = "Enter a pitch of up to 3,000 characters and a positive fee (up to 999,999,999 TND).";
        return RedirectToAction(nameof(Details), new { id });
    }
}
