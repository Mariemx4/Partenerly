using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record MeetingDto(Guid ProposalId, string Subject, string CampaignTitle, DateTime StartsUtc);
public sealed record ScheduleMeetingRequest(string Subject, DateTime StartsUtc);
public sealed record ReviewRequest(int Stars, string Comment);
public sealed record FinanceRow(Guid ObligationId, Guid CollaborationId, string CampaignTitle, string PayerName, string PayeeName, ObligationKind Kind,
    decimal Amount, string Currency, DateOnly DueOn, ObligationStatus Status, int Revision, bool CanReport, bool CanConfirm);
public sealed record FinanceDto(IReadOnlyList<FinanceRow> Rows, IReadOnlyList<MoneyTotal> Committed, IReadOnlyList<MoneyTotal> Paid,
    IReadOnlyList<MoneyTotal> Outstanding, bool CanOpenCollaborations);

/// <summary>Calendar, payment obligations and reviews attached to a partnership.</summary>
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

    /// <summary>Every payment obligation the workspace is payer or payee of. Totals come from obligations, never proposal status.</summary>
    public async Task<Result<FinanceDto>> FinanceAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var rows = await data.Obligations.AsNoTracking().Where(o => o.PayerId == ws || o.PayeeId == ws)
            .OrderBy(o => o.DueOn).ThenBy(o => o.Kind)
            .Select(o => new FinanceRow(o.Id, o.CollaborationId, o.Collaboration.Proposal.Campaign.Title,
                o.PayerId == o.Collaboration.OwnerId ? o.Collaboration.Owner.Name : o.Collaboration.Creator.Name,
                o.PayeeId == o.Collaboration.OwnerId ? o.Collaboration.Owner.Name : o.Collaboration.Creator.Name,
                o.Kind, o.Amount, o.Currency, o.DueOn, o.Status, o.Revision,
                o.Status == ObligationStatus.Pending && o.PayerId == ws, o.Status == ObligationStatus.Reported && o.PayeeId == ws))
            .ToListAsync();
        rows = rows.Select(r => r with
        {
            CanReport = r.CanReport && actor.Has(Permissions.PaymentReport), CanConfirm = r.CanConfirm && actor.Has(Permissions.PaymentConfirm)
        }).ToList();
        static IReadOnlyList<MoneyTotal> Sum(IEnumerable<FinanceRow> list) =>
            list.GroupBy(r => r.Currency).Select(g => new MoneyTotal(g.Sum(r => r.Amount), g.Key)).OrderBy(t => t.Currency).ToList();
        var live = rows.Where(r => r.Status != ObligationStatus.Cancelled).ToList();
        return new FinanceDto(rows, Sum(live), Sum(live.Where(r => r.Status == ObligationStatus.Paid)),
            Sum(live.Where(r => r.Status != ObligationStatus.Paid)), actor.Has(Permissions.CollaborationRead));
    }

    public async Task<Result> ScheduleMeetingAsync(ActorContext actor, Guid proposalId, ScheduleMeetingRequest request)
    {
        if (!actor.Has(Permissions.CalendarManage)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, proposalId);
        if (deal == null) return Result.NotFound();
        var active = await data.Collaborations.AnyAsync(c => c.Id == proposalId && c.Status == CollaborationStatus.InProgress);
        var subject = request.Subject?.Trim() ?? "";
        var starts = DateTime.SpecifyKind(request.StartsUtc, DateTimeKind.Utc);
        if (!active || subject.Length is 0 or > 120
            || starts <= clock.GetUtcNow().UtcDateTime || starts > clock.GetUtcNow().UtcDateTime.AddYears(5))
            return Result.Invalid("Choose an active collaboration, a short title and a future UTC time.");
        data.Meetings.Add(new PartnershipMeeting { ProposalId = deal.Id, Subject = subject, StartsUtc = starts });
        PartnershipService.AddMessage(data, clock, deal, actor.Workspace, $"Meeting scheduled: {subject} · {starts:yyyy-MM-dd HH:mm} UTC",
            $"New message in {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
        return Result.Ok("Meeting added to both calendars.");
    }

    public async Task<Result> ReviewAsync(ActorContext actor, Guid proposalId, ReviewRequest request)
    {
        if (!actor.Has(Permissions.ReviewWrite)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, proposalId);
        if (deal == null) return Result.NotFound();
        var completed = await data.Collaborations.AnyAsync(c => c.Id == proposalId && c.Status == CollaborationStatus.Completed);
        var comment = request.Comment?.Trim() ?? "";
        if (!completed || request.Stars is < 1 or > 5 || comment.Length is 0 or > 800)
            return Result.Invalid("Reviews need a completed collaboration, 1–5 stars and a comment of up to 800 characters.");
        if (await data.Reviews.AnyAsync(r => r.ProposalId == deal.Id && r.AuthorId == actor.Workspace))
            return Result.Conflict("You have already reviewed this partnership.");
        data.Reviews.Add(new PartnershipReview
        {
            ProposalId = deal.Id, AuthorId = actor.Workspace, SubjectId = deal.OtherParty(actor.Workspace), Stars = request.Stars, Comment = comment
        });
        PartnershipService.AddMessage(data, clock, deal, actor.Workspace, "A partnership review was published.", $"New message in {deal.Campaign.Title}.");
        audit.Record(actor, AuditActions.ReviewWritten, nameof(PartnershipReview), deal.Id, $"stars={request.Stars}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("You have already reviewed this partnership."); }
        return Result.Ok("Your review was saved.");
    }
}
