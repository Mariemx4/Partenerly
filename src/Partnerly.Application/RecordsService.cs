using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record MeetingDto(Guid ProposalId, string Subject, string CampaignTitle, DateTime StartsUtc);
public sealed record ScheduleMeetingRequest(string Subject, DateTime StartsUtc);
public sealed record ReviewRequest(int Stars, string Comment);

/// <summary>Calendar, agreed fees / external transfers and reviews attached to a partnership.</summary>
public sealed class RecordsService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal RecordsService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    public async Task<Result<IReadOnlyList<MeetingDto>>> CalendarAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.CalendarRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        return await data.Meetings.AsNoTracking()
            .Where(m => m.Proposal.CreatorId == ws || m.Proposal.Campaign.OwnerId == ws).OrderBy(m => m.StartsUtc)
            .Select(m => new MeetingDto(m.ProposalId, m.Subject, m.Proposal.Campaign.Title, m.StartsUtc)).ToListAsync();
    }

    public async Task<Result<IReadOnlyList<ProposalSummary>>> FinanceAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        return await PartnershipQueries.Summaries(PartnershipQueries.VisibleTo(data, actor.Workspace)
            .Where(p => p.Stage == DealStage.Accepted || p.Stage == DealStage.Submitted || p.Stage == DealStage.Completed)
            .OrderByDescending(p => p.CreatedUtc), actor.Workspace).ToListAsync();
    }

    public async Task<Result> ScheduleMeetingAsync(ActorContext actor, Guid proposalId, ScheduleMeetingRequest request)
    {
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, proposalId);
        if (deal == null) return Result.NotFound();
        var subject = request.Subject?.Trim() ?? "";
        var starts = DateTime.SpecifyKind(request.StartsUtc, DateTimeKind.Utc);
        if (deal.Stage is not (DealStage.Submitted or DealStage.Accepted) || subject.Length is 0 or > 120
            || starts <= clock.GetUtcNow().UtcDateTime || starts > clock.GetUtcNow().UtcDateTime.AddYears(5))
            return Result.Invalid("Choose an active partnership, a short title and a future UTC time.");
        data.Meetings.Add(new PartnershipMeeting { ProposalId = deal.Id, Subject = subject, StartsUtc = starts });
        PartnershipService.AddMessage(data, clock, deal, actor.Workspace, $"Meeting scheduled: {subject} · {starts:yyyy-MM-dd HH:mm} UTC",
            $"New message in {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
        return Result.Ok("Meeting added to both calendars.");
    }

    /// <summary>The payer reports the external transfer (payment.report); the payee confirms receipt (payment.confirm).</summary>
    public async Task<Result> RecordPaymentAsync(ActorContext actor, Guid proposalId, int revision)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, proposalId);
        if (deal == null) return Result.NotFound();
        var payer = deal.Campaign.OwnerId == actor.Workspace;
        if (!actor.Has(payer ? Permissions.PaymentReport : Permissions.PaymentConfirm)) return Result.Forbidden();
        if (revision != deal.Revision) return Result.Conflict("The record was updated. Review the current transfer status.");
        try { deal.RecordTransfer(actor.Workspace); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        PartnershipService.AddMessage(data, clock, deal, actor.Workspace,
            $"Transfer {deal.Transfer.ToString().ToLowerInvariant()} for {deal.Fee:N3} {deal.Currency}.", $"New message in {deal.Campaign.Title}.");
        audit.Record(actor, AuditActions.PaymentRecorded, nameof(Proposal), deal.Id, $"transfer={deal.Transfer};amount={deal.Fee:0.###} {deal.Currency}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict("The transfer was already updated."); }
        return Result.Ok("Transfer record saved.");
    }

    public async Task<Result> ReviewAsync(ActorContext actor, Guid proposalId, ReviewRequest request)
    {
        if (!actor.Has(Permissions.ReviewWrite)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, proposalId);
        if (deal == null) return Result.NotFound();
        var comment = request.Comment?.Trim() ?? "";
        if (deal.Stage != DealStage.Completed || request.Stars is < 1 or > 5 || comment.Length is 0 or > 800)
            return Result.Invalid("Reviews need a completed partnership, 1–5 stars and a comment of up to 800 characters.");
        if (await data.Reviews.AnyAsync(r => r.ProposalId == deal.Id && r.AuthorId == actor.Workspace))
            return Result.Conflict("You have already reviewed this partnership.");
        data.Reviews.Add(new PartnershipReview
        {
            ProposalId = deal.Id, AuthorId = actor.Workspace, SubjectId = PartnershipQueries.OtherParty(deal, actor.Workspace),
            Stars = request.Stars, Comment = comment
        });
        PartnershipService.AddMessage(data, clock, deal, actor.Workspace, "A partnership review was published.", $"New message in {deal.Campaign.Title}.");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("You have already reviewed this partnership."); }
        return Result.Ok("Your review was saved.");
    }
}
