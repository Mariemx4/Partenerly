using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Controllers;

public sealed class RecordsController(IPartnerlyData data, PartnershipService deals) : WorkspacePageController
{
    public async Task<IActionResult> Calendar() => View(await data.Meetings.AsNoTracking()
        .Include(x => x.Proposal).ThenInclude(p => p.Campaign)
        .Where(x => x.Proposal.CreatorId == Actor || x.Proposal.Campaign.OwnerId == Actor)
        .OrderBy(x => x.StartsUtc).ToListAsync());

    public async Task<IActionResult> Finance() => View(await deals.VisibleTo(Actor).AsNoTracking()
        .Where(p => p.Stage != DealStage.Declined && p.Stage != DealStage.Proposed)
        .OrderByDescending(p => p.CreatedUtc).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> Meeting(Guid id, string subject, DateTime startsUtc)
    {
        var p = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        if (p.Stage is not (DealStage.Submitted or DealStage.Accepted) || string.IsNullOrWhiteSpace(subject)
            || subject.Length > 120 || startsUtc <= DateTime.UtcNow)
            return Back(id, "Choose an active partnership, a short title and a future UTC time.");
        data.Meetings.Add(new PartnershipMeeting { ProposalId = id, Subject = subject.Trim(),
            StartsUtc = DateTime.SpecifyKind(startsUtc, DateTimeKind.Utc) });
        await deals.SendAsync(p, Actor, $"Meeting scheduled: {subject.Trim()} · {startsUtc:yyyy-MM-dd HH:mm} UTC");
        return Back(id, "Meeting added to both calendars.");
    }

    [HttpPost]
    public async Task<IActionResult> Payment(Guid id, int revision)
    {
        var p = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        try
        {
            if (revision != p.Revision) throw new WorkflowException("The record was updated. Review the current transfer status.");
            p.RecordTransfer(Actor);
            await deals.SendAsync(p, Actor, $"Transfer {p.Transfer.ToString().ToLowerInvariant()} for {p.Fee:N3} TND.");
        }
        catch (WorkflowException ex) { return Back(id, ex.Message); }
        catch (DbUpdateConcurrencyException) { return Back(id, "The transfer was already updated."); }
        return Back(id, "Transfer record saved.");
    }

    [HttpPost]
    public async Task<IActionResult> Review(Guid id, int stars, string comment)
    {
        var p = await deals.VisibleTo(Actor).SingleOrDefaultAsync(x => x.Id == id);
        if (p == null) return NotFound();
        if (p.Stage != DealStage.Completed || stars is < 1 or > 5 || string.IsNullOrWhiteSpace(comment) || comment.Length > 800)
            return Back(id, "Reviews need a completed partnership, 1–5 stars and a comment of up to 800 characters.");
        data.Reviews.Add(new PartnershipReview { ProposalId = id, AuthorId = Actor, SubjectId = Actor == p.CreatorId ? p.Campaign.OwnerId : p.CreatorId,
            Stars = stars, Comment = comment.Trim() });
        try { await deals.SendAsync(p, Actor, "A partnership review was published."); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        { return Back(id, "You have already reviewed this partnership."); }
        return Back(id, "Your review was saved.");
    }

    private IActionResult Back(Guid id, string status)
    {
        TempData["Status"] = status;
        return RedirectToAction("Details", "Partnerships", new { id });
    }
}
