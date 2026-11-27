using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Partnerly.Application;
using Partnerly.Domain;
using Partnerly.Web.Models;

namespace Partnerly.Web.Controllers;

public sealed class PartnershipsController(IPartnerlyData data, PartnershipService deals) : WorkspacePageController
{
    public async Task<IActionResult> Index() => View(await deals.VisibleTo(Actor).AsNoTracking()
        .OrderByDescending(x => x.CreatedUtc).ToListAsync());

    public async Task<IActionResult> Details(Guid id)
    {
        var deal = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (deal == null) return NotFound();
        var messages = await data.Messages.Include(x => x.Sender).AsNoTracking().Where(x => x.ProposalId == id)
            .OrderBy(x => x.SentUtc).ThenBy(x => x.Id).ToListAsync();
        ViewBag.Versions = await data.OfferVersions.AsNoTracking().Where(x => x.ProposalId == id).OrderBy(x => x.Id).ToListAsync();
        ViewBag.Reviewed = await data.Reviews.AnyAsync(x => x.AuthorId == Actor && x.ProposalId == id);
        return View(new DealPage(deal, Actor, messages));
    }

    [HttpPost]
    public async Task<IActionResult> Counter(Guid id, int revision, OfferForm form)
    {
        var deal = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (deal == null) return NotFound();
        if (!ModelState.IsValid) TempData["Status"] = "Enter a positive fee and the proposed scope.";
        else
        {
            try { await deals.CounterAsync(deal, Actor, form.Pitch, form.Fee, revision); }
            catch (WorkflowException ex) { TempData["Status"] = ex.Message; }
            catch (DbUpdateConcurrencyException) { TempData["Status"] = "The terms have changed. Review the latest offer."; }
        }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Change(Guid id, DealStage next, int revision, string? url)
    {
        var deal = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (deal == null) return NotFound();
        try { await deals.ChangeStageAsync(deal, Actor, next, url, revision); }
        catch (WorkflowException ex) { TempData["Status"] = ex.Message; }
        catch (DbUpdateConcurrencyException) { TempData["Status"] = "Someone updated this partnership. Review its current stage."; }
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Message(Guid id, string body)
    {
        var deal = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (deal == null) return NotFound();
        try { await deals.SendAsync(deal, Actor, body); }
        catch (WorkflowException ex) { TempData["Status"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id });
    }
}
