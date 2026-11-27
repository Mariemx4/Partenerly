using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public enum CollaborationFilter { All, InProgress, Completed }

public sealed record CollaborationSummary(Guid Id, string CampaignTitle, string OwnerName, string CreatorName, CollaborationStatus Status,
    decimal Fee, string Currency, DateTime CreatedUtc, int Deliverables, int Approved, int InReview, DateOnly? NextDue, bool IsOwner)
{
    public string PartnerName => IsOwner ? CreatorName : OwnerName;
    public int Progress => Deliverables == 0 ? 0 : Approved * 100 / Deliverables;
}
public sealed record AgreementDto(Guid Id, int RevisionNo, DateTime AcceptedUtc, string AcceptedByName, OfferVersionDto Terms);
public sealed record DeliverableDto(Guid Id, string Title, string Type, string Platform, int Quantity, DateOnly DueOn, string? Description,
    DeliverableStatus Status, bool Late, int Revision);
public sealed record ObligationDto(Guid Id, ObligationKind Kind, string Label, decimal Amount, string Currency, DateOnly DueOn, ObligationStatus Status,
    string PayerName, string PayeeName, int Revision, bool CanReport, bool CanConfirm, DateTime? ReportedUtc, DateTime? PaidUtc);
public enum ActivityKind { Terms, Agreement, Content, Payment, Meeting, File, Status }
/// <summary>One line of the read-only activity timeline. Built from records the viewer may see; never raw audit details.</summary>
public sealed record ActivityDto(DateTime AtUtc, ActivityKind Kind, string Text);
public sealed record CollaborationDetails(Guid Id, Guid CampaignId, string CampaignTitle, string Brief, string OwnerName, string CreatorName,
    CollaborationStatus Status, bool IsOwner, int Revision, DateTime CreatedUtc, AgreementDto Agreement, IReadOnlyList<DeliverableDto> Deliverables,
    IReadOnlyList<ObligationDto> Obligations, int MessageCount, bool CanSeeMoney, bool CanSeePayments, bool CanReadMessages, bool CanReadProposal,
    bool CanSchedule, bool CanReview, IReadOnlyList<MeetingDto> Meetings, IReadOnlyList<ActivityDto> Activity, bool CanSeeMeetings, bool CanSeeResults)
{
    public string PartnerName => IsOwner ? CreatorName : OwnerName;
    public int Progress => Deliverables.Count == 0 ? 0
        : Deliverables.Count(d => d.Status is DeliverableStatus.Approved or DeliverableStatus.Published) * 100 / Deliverables.Count;
}

internal static class CollaborationQueries
{
    /// <summary>Collaborations where the workspace is one of the two parties. Everything else is invisible (404).</summary>
    public static IQueryable<Collaboration> VisibleTo(IPartnerlyData data, Guid workspaceId) =>
        data.Collaborations.Where(c => c.OwnerId == workspaceId || c.CreatorId == workspaceId);

    /// <summary>Fees are shown to roles that read money (finance.read) or commercial terms (proposal.read), never to e.g. content managers.</summary>
    public static bool SeesMoney(ActorContext actor) => actor.Has(Permissions.FinanceRead) || actor.Has(Permissions.ProposalRead);

    public static IQueryable<CollaborationSummary> Summaries(IPartnerlyData data, IQueryable<Collaboration> rows, Guid ws) => rows.AsNoTracking()
        .Select(c => new CollaborationSummary(c.Id, c.Proposal.Campaign.Title, c.Owner.Name, c.Creator.Name, c.Status,
            data.Agreements.Where(a => a.CollaborationId == c.Id).OrderByDescending(a => a.RevisionNo).Select(a => a.Version.Fee).FirstOrDefault(),
            c.Proposal.Currency, c.CreatedUtc,
            data.Deliverables.Count(d => d.CollaborationId == c.Id && d.Status != DeliverableStatus.Cancelled),
            data.Deliverables.Count(d => d.CollaborationId == c.Id && (d.Status == DeliverableStatus.Approved || d.Status == DeliverableStatus.Published)),
            data.Deliverables.Count(d => d.CollaborationId == c.Id && d.Status == DeliverableStatus.Submitted),
            data.Deliverables.Where(d => d.CollaborationId == c.Id && (d.Status == DeliverableStatus.Pending || d.Status == DeliverableStatus.ChangesRequested))
                .OrderBy(d => d.DueOn).Select(d => (DateOnly?)d.DueOn).FirstOrDefault(),
            c.OwnerId == ws));
}

/// <summary>The shared collaboration workspace. Every method re-resolves the collaboration for the actor's workspace.</summary>
public sealed class CollaborationService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal CollaborationService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<CollaborationSummary>>> ListAsync(ActorContext actor, CollaborationFilter filter = CollaborationFilter.All)
    {
        if (!actor.Has(Permissions.CollaborationRead)) return Result.Forbidden();
        var visible = CollaborationQueries.VisibleTo(data, actor.Workspace);
        visible = filter switch
        {
            CollaborationFilter.InProgress => visible.Where(c => c.Status == CollaborationStatus.InProgress),
            CollaborationFilter.Completed => visible.Where(c => c.Status == CollaborationStatus.Completed),
            _ => visible
        };
        var rows = await CollaborationQueries.Summaries(data, visible.OrderByDescending(c => c.CreatedUtc), actor.Workspace).ToListAsync();
        return CollaborationQueries.SeesMoney(actor) ? rows : rows.Select(r => r with { Fee = 0 }).ToList();
    }

    public async Task<Result<CollaborationDetails>> GetAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.CollaborationRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var c = await CollaborationQueries.VisibleTo(data, ws).AsNoTracking()
            .Include(x => x.Owner).Include(x => x.Creator).Include(x => x.Proposal).ThenInclude(p => p.Campaign)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (c == null) return Result.NotFound();
        var owner = c.OwnerId == ws;
        var money = CollaborationQueries.SeesMoney(actor);
        var agreement = await data.Agreements.AsNoTracking().Include(a => a.Version).ThenInclude(v => v.Deliverables)
            .Where(a => a.CollaborationId == id).OrderByDescending(a => a.RevisionNo).FirstAsync();
        var terms = PartnershipQueries.ToDto(agreement.Version, agreement.Version.AuthorId == c.CreatorId ? c.Creator.Name : c.Owner.Name,
            agreement.Version.AuthorId == ws);
        if (!money) terms = terms with { Fee = 0 };
        var acceptedBy = agreement.AcceptedByWorkspaceId == c.CreatorId ? c.Creator.Name : c.Owner.Name;
        var today = DateOnly.FromDateTime(Now);
        var deliverables = (await data.Deliverables.AsNoTracking().Where(d => d.CollaborationId == id).OrderBy(d => d.DueOn).ThenBy(d => d.CreatedUtc).ToListAsync())
            .Select(d => new DeliverableDto(d.Id, d.Title, d.Type, d.Platform, d.Quantity, d.DueOn, d.Description, d.Status, d.IsLate(today), d.Revision))
            .ToList();
        var seesPayments = actor.Has(Permissions.FinanceRead);
        var obligations = seesPayments ? await ObligationsAsync(actor, c, agreement.Version.DepositPct) : [];
        var reviewed = await data.Reviews.AnyAsync(r => r.ProposalId == id && r.AuthorId == ws);
        var seesMeetings = actor.Has(Permissions.CalendarRead);
        var meetings = seesMeetings
            ? await data.Meetings.AsNoTracking().Where(m => m.ProposalId == id).OrderBy(m => m.StartsUtc)
                .Select(m => new MeetingDto(m.ProposalId, m.Subject, c.Proposal.Campaign.Title, m.StartsUtc)).ToListAsync()
            : [];
        var activity = await ActivityAsync(actor, c, money, seesPayments, seesMeetings);
        return new CollaborationDetails(c.Id, c.Proposal.CampaignId, c.Proposal.Campaign.Title, c.Proposal.Campaign.Brief, c.Owner.Name, c.Creator.Name,
            c.Status, owner, c.Revision, c.CreatedUtc, new AgreementDto(agreement.Id, agreement.RevisionNo, agreement.AcceptedUtc, acceptedBy, terms),
            deliverables, obligations,
            actor.Has(Permissions.MessageRead) ? await data.Messages.CountAsync(m => m.ProposalId == id) : 0,
            CanSeeMoney: money, CanSeePayments: seesPayments,
            CanReadMessages: actor.Has(Permissions.MessageRead), CanReadProposal: actor.Has(Permissions.ProposalRead),
            CanSchedule: c.Status == CollaborationStatus.InProgress && actor.Has(Permissions.CalendarManage),
            CanReview: c.Status == CollaborationStatus.Completed && !reviewed && actor.Has(Permissions.ReviewWrite),
            meetings, activity, seesMeetings, actor.Has(Permissions.ReportRead));
    }

    /// <summary>
    /// The activity timeline, newest first, from the collaboration's own records. Each source is included only when the
    /// viewer's role may read it (money only with finance.read/proposal.read, payments with finance.read, meetings with
    /// calendar.read). Names are workspaces, never individual users or IP addresses.
    /// </summary>
    private async Task<IReadOnlyList<ActivityDto>> ActivityAsync(ActorContext actor, Collaboration c, bool money, bool payments, bool meetings)
    {
        string Name(Guid id) => id == c.OwnerId ? c.Owner.Name : c.Creator.Name;
        var items = new List<ActivityDto>();
        var versions = await data.OfferVersions.AsNoTracking().Where(v => v.ProposalId == c.Id).OrderBy(v => v.VersionNo)
            .Select(v => new { v.VersionNo, v.AuthorId, v.Fee, v.Currency, v.CreatedUtc }).ToListAsync();
        foreach (var v in versions)
            items.Add(new(v.CreatedUtc, ActivityKind.Terms, (v.VersionNo == 1 ? $"{Name(v.AuthorId)} sent the proposal" : $"{Name(v.AuthorId)} sent counteroffer v{v.VersionNo}")
                + (money ? $" · {v.Fee:N3} {v.Currency}" : "")));
        foreach (var a in await data.Agreements.AsNoTracking().Where(a => a.CollaborationId == c.Id).Select(a => new { a.AcceptedUtc, a.AcceptedByWorkspaceId, a.RevisionNo, a.Version.VersionNo }).ToListAsync())
            items.Add(new(a.AcceptedUtc, ActivityKind.Agreement, $"{Name(a.AcceptedByWorkspaceId)} accepted v{a.VersionNo} · agreement revision {a.RevisionNo}"));
        if (payments)
            foreach (var o in await data.Obligations.AsNoTracking().Where(o => o.CollaborationId == c.Id).ToListAsync())
            {
                if (o.ReportedUtc is { } reported) items.Add(new(reported, ActivityKind.Payment, $"{Name(o.PayerId)} reported the {o.Kind.ToString().ToLowerInvariant()} transfer · {o.Amount:N3} {o.Currency}"));
                if (o.PaidUtc is { } paid) items.Add(new(paid, ActivityKind.Payment, $"{Name(o.PayeeId)} confirmed receipt of the {o.Kind.ToString().ToLowerInvariant()}"));
            }
        if (meetings)
            foreach (var m in await data.Meetings.AsNoTracking().Where(m => m.ProposalId == c.Id).ToListAsync())
                items.Add(new(m.StartsUtc, ActivityKind.Meeting, $"Meeting: {m.Subject}"));
        await AddContentActivityAsync(c, items, Name);
        if (c.CompletedUtc is { } done) items.Add(new(done, ActivityKind.Status, "Collaboration completed"));
        if (c.CancelledUtc is { } cancelled) items.Add(new(cancelled, ActivityKind.Status, "Collaboration cancelled"));
        return items.OrderByDescending(i => i.AtUtc).ToList();
    }

    /// <summary>Content events (submissions, reviews, publications, files) are added by later steps.</summary>
    private static Task AddContentActivityAsync(Collaboration c, List<ActivityDto> items, Func<Guid, string> name) => Task.CompletedTask;

    private async Task<IReadOnlyList<ObligationDto>> ObligationsAsync(ActorContext actor, Collaboration c, decimal depositPct)
    {
        var ws = actor.Workspace;
        var rows = await data.Obligations.AsNoTracking().Where(o => o.CollaborationId == c.Id).OrderBy(o => o.DueOn).ThenBy(o => o.Kind).ToListAsync();
        string Name(Guid id) => id == c.OwnerId ? c.Owner.Name : c.Creator.Name;
        return rows.Select(o => new ObligationDto(o.Id, o.Kind, o.Label(depositPct), o.Amount, o.Currency, o.DueOn, o.Status, Name(o.PayerId), Name(o.PayeeId),
            o.Revision,
            CanReport: o.Status == ObligationStatus.Pending && o.PayerId == ws && actor.Has(Permissions.PaymentReport),
            CanConfirm: o.Status == ObligationStatus.Reported && o.PayeeId == ws && actor.Has(Permissions.PaymentConfirm),
            o.ReportedUtc, o.PaidUtc)).ToList();
    }

    /// <summary>
    /// Interim V2a payment tracking per obligation: the payer reports an off-platform transfer (payment.report) and the
    /// payee confirms receipt (payment.confirm). Confirming twice is harmless. Full reports (method, reference, proof,
    /// rejection, disputes) arrive in V2b.
    /// </summary>
    public async Task<Result<Guid>> RecordPaymentAsync(ActorContext actor, Guid obligationId, int revision)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var o = await data.Obligations.Include(x => x.Collaboration).ThenInclude(c => c.Proposal).ThenInclude(p => p.Campaign)
            .SingleOrDefaultAsync(x => x.Id == obligationId && (x.PayerId == ws || x.PayeeId == ws));
        if (o == null) return Result.NotFound();
        var payer = o.PayerId == ws;
        if (!actor.Has(payer ? Permissions.PaymentReport : Permissions.PaymentConfirm)) return Result.Forbidden();
        if (o.Status == ObligationStatus.Paid && !payer) return Result<Guid>.Ok(o.CollaborationId, "This payment is already confirmed.");
        if (revision != o.Revision) return Result.Conflict("The payment was updated. Review its current status.");
        try
        {
            if (payer) o.Report(ws, actor.UserId, Now);
            else o.Confirm(ws, actor.UserId, Now);
        }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var title = o.Collaboration.Proposal.Campaign.Title;
        PartnershipQueries.Notify(data, payer ? o.PayeeId : o.PayerId, o.CollaborationId,
            payer ? $"{title}: a transfer of {o.Amount:N3} {o.Currency} was reported." : $"{title}: receipt of {o.Amount:N3} {o.Currency} was confirmed.");
        audit.Record(actor, payer ? AuditActions.PaymentReported : AuditActions.PaymentConfirmed, nameof(PaymentObligation), o.Id,
            $"collaboration={o.CollaborationId};kind={o.Kind};amount={o.Amount:0.###} {o.Currency}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict("The payment was already updated."); }
        return Result<Guid>.Ok(o.CollaborationId, payer ? "Transfer reported. The payee will confirm receipt." : "Receipt confirmed.");
    }
}
