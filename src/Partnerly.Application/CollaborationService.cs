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
public sealed record SubmissionDto(Guid Id, int VersionNo, string SubmittedBy, string? Link, string Note, DateTime CreatedUtc, bool Late,
    ReviewDecision? Decision, string? Feedback, DateTime? ReviewedUtc, IReadOnlyList<FileDto> Files);
public sealed record PublicationDto(string Url, DateOnly PublishedOn, DateTime RecordedUtc);
public sealed record ResultsDto(int VersionNo, long? Views, long? Reach, long? Likes, long? Comments, long? Saves, long? Clicks, DateOnly MeasuredOn,
    DateTime RecordedUtc);
public sealed record DeliverableDto(Guid Id, string Title, string Type, string Platform, int Quantity, DateOnly DueOn, string? Description,
    DeliverableStatus Status, bool Late, int Revision, IReadOnlyList<SubmissionDto> Submissions, PublicationDto? Publication,
    IReadOnlyList<ResultsDto> Results, int RevisionLimit, int SubmissionsLeft, bool CanSubmit, bool CanReview, bool CanPublish, bool CanReport)
{
    public SubmissionDto? Latest => Submissions.Count == 0 ? null : Submissions[^1];
    /// <summary>Changes requested now would leave the creator no included round to resubmit.</summary>
    public bool LastRound => SubmissionsLeft == 0;
    public bool RoundsUsedUp => Status == DeliverableStatus.ChangesRequested && SubmissionsLeft == 0;
}
public sealed record ObligationDto(Guid Id, ObligationKind Kind, string Label, decimal Amount, string Currency, DateOnly DueOn, ObligationStatus Status,
    string PayerName, string PayeeName, int Revision, bool CanReport, bool CanConfirm, DateTime? ReportedUtc, DateTime? PaidUtc);
public enum ActivityKind { Terms, Agreement, Content, Payment, Meeting, File, Status }
/// <summary>One line of the read-only activity timeline. Built from records the viewer may see; never raw audit details.</summary>
public sealed record ActivityDto(DateTime AtUtc, ActivityKind Kind, string Text);
public sealed record CollaborationDetails(Guid Id, Guid CampaignId, string CampaignTitle, string Brief, string OwnerName, string CreatorName,
    CollaborationStatus Status, bool IsOwner, int Revision, DateTime CreatedUtc, AgreementDto Agreement, IReadOnlyList<DeliverableDto> Deliverables,
    IReadOnlyList<ObligationDto> Obligations, int MessageCount, bool CanSeeMoney, bool CanSeePayments, bool CanReadMessages, bool CanReadProposal,
    bool CanSchedule, bool CanReview, IReadOnlyList<MeetingDto> Meetings, IReadOnlyList<ActivityDto> Activity, bool CanSeeMeetings, bool CanSeeResults,
    IReadOnlyList<FileDto> Files, bool CanShareFiles, CompletionDto Completion, IReadOnlyList<CancellationDto> Cancellations, bool CanRequestCancellation,
    IReadOnlyList<CollaborationReviewDto> Reviews)
{
    public CancellationDto? PendingCancellation => Cancellations.FirstOrDefault(r => r.Answer == null);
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
        var deliverables = await DeliverablesAsync(actor, c, agreement.Version.RevisionLimit, today);
        var seesPayments = actor.Has(Permissions.FinanceRead);
        var obligations = seesPayments ? await ObligationsAsync(actor, c, agreement.Version.DepositPct) : [];
        var reviewed = await data.Reviews.AnyAsync(r => r.ProposalId == id && r.AuthorId == ws);
        var (completion, cancellations, reviews) = await EndingAsync(actor, c);
        var seesMeetings = actor.Has(Permissions.CalendarRead);
        var meetings = seesMeetings
            ? await data.Meetings.AsNoTracking().Where(m => m.ProposalId == id).OrderBy(m => m.StartsUtc)
                .Select(m => new MeetingDto(m.ProposalId, m.Subject, c.Proposal.Campaign.Title, m.StartsUtc)).ToListAsync()
            : [];
        var activity = await ActivityAsync(actor, c, money, seesPayments, seesMeetings);
        var shared = await data.CollaborationFiles.AsNoTracking().Where(f => f.CollaborationId == id).OrderByDescending(f => f.SharedUtc)
            .Select(f => new { f.File, f.SharedByWorkspaceId }).ToListAsync();
        var sharedFiles = shared.Select(f => new FileDto(f.File.Id, f.File.FileName, f.File.Kind, f.File.SizeBytes,
            f.SharedByWorkspaceId == c.CreatorId ? c.Creator.Name : c.Owner.Name, f.File.CreatedUtc)).ToList();
        return new CollaborationDetails(c.Id, c.Proposal.CampaignId, c.Proposal.Campaign.Title, c.Proposal.Campaign.Brief, c.Owner.Name, c.Creator.Name,
            c.Status, owner, c.Revision, c.CreatedUtc, new AgreementDto(agreement.Id, agreement.RevisionNo, agreement.AcceptedUtc, acceptedBy, terms),
            deliverables, obligations,
            actor.Has(Permissions.MessageRead) ? await data.Messages.CountAsync(m => m.ProposalId == id) : 0,
            CanSeeMoney: money, CanSeePayments: seesPayments,
            CanReadMessages: actor.Has(Permissions.MessageRead), CanReadProposal: actor.Has(Permissions.ProposalRead),
            CanSchedule: c.Status == CollaborationStatus.InProgress && actor.Has(Permissions.CalendarManage),
            CanReview: c.Status == CollaborationStatus.Completed && !reviewed && actor.Has(Permissions.ReviewWrite),
            meetings, activity, seesMeetings, actor.Has(Permissions.ReportRead), sharedFiles,
            CanShareFiles: c.Status == CollaborationStatus.InProgress && actor.Has(Permissions.FileShare),
            completion, cancellations,
            CanRequestCancellation: c.Status == CollaborationStatus.InProgress && actor.Has(Permissions.CollaborationCancel) && cancellations.All(r => r.Answer != null),
            reviews);
    }

    private async Task<(CompletionDto, IReadOnlyList<CancellationDto>, IReadOnlyList<CollaborationReviewDto>)> EndingAsync(ActorContext actor, Collaboration c)
    {
        var ws = actor.Workspace;
        string Name(Guid id) => id == c.OwnerId ? c.Owner.Name : c.Creator.Name;
        var confirmations = await data.CompletionDecisions.AsNoTracking().Where(d => d.CollaborationId == c.Id).ToListAsync();
        var requests = await data.CancellationRequests.AsNoTracking().Where(r => r.CollaborationId == c.Id).OrderByDescending(r => r.CreatedUtc).ToListAsync();
        var requestIds = requests.Select(r => r.Id).ToList();
        var answers = await data.CancellationDecisions.AsNoTracking().Where(d => requestIds.Contains(d.RequestId)).ToDictionaryAsync(d => d.RequestId);
        var active = c.Status == CollaborationStatus.InProgress;
        var cancellations = requests.Select(r =>
        {
            answers.TryGetValue(r.Id, out var a);
            return new CancellationDto(r.Id, Name(r.RequestedByWorkspaceId), r.RequestedByWorkspaceId == ws, r.Reason, r.CreatedUtc, a?.Answer,
                a == null ? null : Name(a.DecidedByWorkspaceId), a?.DecidedUtc,
                CanAnswer: active && a == null && r.RequestedByWorkspaceId != ws && actor.Has(Permissions.CollaborationCancel));
        }).ToList();
        var blockers = active
            ? CompletionRules.Blockers(await data.Deliverables.AsNoTracking().Where(d => d.CollaborationId == c.Id).ToListAsync(),
                await data.Obligations.AsNoTracking().Where(o => o.CollaborationId == c.Id).ToListAsync(), cancellations.Any(r => r.Answer == null))
            : [];
        var mine = confirmations.SingleOrDefault(d => d.PartyWorkspaceId == ws);
        var completion = new CompletionDto(mine != null, confirmations.Any(d => d.PartyWorkspaceId != ws), mine?.ConfirmedUtc, blockers,
            CanConfirm: active && mine == null && blockers.Count == 0 && actor.Has(Permissions.CollaborationComplete));
        var reviews = await data.Reviews.AsNoTracking().Where(r => r.ProposalId == c.Id).OrderBy(r => r.Id).ToListAsync();
        return (completion, cancellations,
            reviews.Select(r => new CollaborationReviewDto(Name(r.AuthorId), Name(r.SubjectId), r.Stars, r.Comment, r.CreatedUtc, r.AuthorId == ws)).ToList());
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
        await AddContentActivityAsync(actor, c, items, Name);
        foreach (var d in await data.CompletionDecisions.AsNoTracking().Where(d => d.CollaborationId == c.Id).ToListAsync())
            items.Add(new(d.ConfirmedUtc, ActivityKind.Status, $"{Name(d.PartyWorkspaceId)} confirmed completion"));
        var requests = await data.CancellationRequests.AsNoTracking().Where(r => r.CollaborationId == c.Id).ToListAsync();
        foreach (var r in requests)
            items.Add(new(r.CreatedUtc, ActivityKind.Status, $"{Name(r.RequestedByWorkspaceId)} requested cancellation"));
        var requestIds = requests.Select(r => r.Id).ToList();
        foreach (var a in await data.CancellationDecisions.AsNoTracking().Where(d => requestIds.Contains(d.RequestId)).ToListAsync())
            items.Add(new(a.DecidedUtc, ActivityKind.Status, $"{Name(a.DecidedByWorkspaceId)} {(a.Answer == CancellationAnswer.Accepted ? "accepted" : "declined")} the cancellation request"));
        if (c.CompletedUtc is { } done) items.Add(new(done, ActivityKind.Status, "Collaboration completed"));
        if (c.CancelledUtc is { } cancelled) items.Add(new(cancelled, ActivityKind.Status, "Collaboration cancelled"));
        return items.OrderByDescending(i => i.AtUtc).ToList();
    }

    private async Task AddContentActivityAsync(ActorContext actor, Collaboration c, List<ActivityDto> items, Func<Guid, string> name)
    {
        var deliverables = await data.Deliverables.AsNoTracking().Where(d => d.CollaborationId == c.Id).ToListAsync();
        var titles = deliverables.ToDictionary(d => d.Id, d => d.Title);
        var ids = titles.Keys.ToList();
        var submissions = await data.Submissions.AsNoTracking().Where(s => ids.Contains(s.DeliverableId)).ToListAsync();
        foreach (var s in submissions)
            items.Add(new(s.CreatedUtc, ActivityKind.Content, $"{name(s.SubmittedByWorkspaceId)} submitted {titles[s.DeliverableId]} v{s.VersionNo}"));
        var byId = submissions.ToDictionary(s => s.Id);
        var submissionIds = byId.Keys.ToList();
        foreach (var r in await data.ContentReviews.AsNoTracking().Where(r => submissionIds.Contains(r.SubmissionId)).ToListAsync())
        {
            var s = byId[r.SubmissionId];
            items.Add(new(r.CreatedUtc, ActivityKind.Content, r.Decision == ReviewDecision.Approved
                ? $"{name(r.ReviewerWorkspaceId)} approved {titles[s.DeliverableId]} v{s.VersionNo}"
                : $"{name(r.ReviewerWorkspaceId)} requested changes on {titles[s.DeliverableId]} v{s.VersionNo}"));
        }
        foreach (var p in await data.Publications.AsNoTracking().Where(p => ids.Contains(p.DeliverableId)).ToListAsync())
            items.Add(new(p.CreatedUtc, ActivityKind.Content, $"{name(c.CreatorId)} recorded the publication of {titles[p.DeliverableId]}"));
        foreach (var f in await data.CollaborationFiles.AsNoTracking().Where(f => f.CollaborationId == c.Id).Select(f => new { f.SharedUtc, f.SharedByWorkspaceId, f.File.FileName }).ToListAsync())
            items.Add(new(f.SharedUtc, ActivityKind.File, $"{name(f.SharedByWorkspaceId)} shared {f.FileName}"));
        if (actor.Has(Permissions.ReportRead))
            foreach (var r in await data.PerformanceReports.AsNoTracking().Where(r => ids.Contains(r.DeliverableId)).ToListAsync())
                items.Add(new(r.CreatedUtc, ActivityKind.Content, $"{name(c.CreatorId)} recorded results for {titles[r.DeliverableId]} (measured {r.MeasuredOn:yyyy-MM-dd})"));
    }

    /// <summary>Deliverables with every submission (old ones stay visible), its review, the publication and the results history.</summary>
    private async Task<IReadOnlyList<DeliverableDto>> DeliverablesAsync(ActorContext actor, Collaboration c, int revisionLimit, DateOnly today)
    {
        var ws = actor.Workspace;
        var active = c.Status == CollaborationStatus.InProgress;
        var rows = await data.Deliverables.AsNoTracking().Where(d => d.CollaborationId == c.Id).OrderBy(d => d.DueOn).ThenBy(d => d.CreatedUtc).ToListAsync();
        var ids = rows.Select(d => d.Id).ToList();
        var submissions = await data.Submissions.AsNoTracking().Where(s => ids.Contains(s.DeliverableId)).OrderBy(s => s.VersionNo).ToListAsync();
        var submissionIds = submissions.Select(s => s.Id).ToList();
        var reviews = await data.ContentReviews.AsNoTracking().Where(r => submissionIds.Contains(r.SubmissionId)).ToDictionaryAsync(r => r.SubmissionId);
        var attached = (await data.SubmissionFiles.AsNoTracking().Where(f => submissionIds.Contains(f.SubmissionId)).Select(f => new { f.SubmissionId, f.File }).ToListAsync())
            .GroupBy(f => f.SubmissionId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<FileDto>)g.Select(f => new FileDto(f.File.Id, f.File.FileName, f.File.Kind, f.File.SizeBytes, c.Creator.Name, f.File.CreatedUtc)).ToList());
        var publications = (await data.Publications.AsNoTracking().Where(p => ids.Contains(p.DeliverableId)).ToListAsync())
            .GroupBy(p => p.DeliverableId).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.CreatedUtc).First());
        var seesResults = actor.Has(Permissions.ReportRead);
        var results = seesResults
            ? (await data.PerformanceReports.AsNoTracking().Where(r => ids.Contains(r.DeliverableId)).OrderBy(r => r.VersionNo).ToListAsync())
                .GroupBy(r => r.DeliverableId).ToDictionary(g => g.Key, g => g.ToList())
            : [];
        var creatorSide = c.CreatorId == ws;
        var ownerSide = c.OwnerId == ws;
        return rows.Select(d =>
        {
            var own = submissions.Where(s => s.DeliverableId == d.Id).Select(s =>
            {
                reviews.TryGetValue(s.Id, out var r);
                return new SubmissionDto(s.Id, s.VersionNo, s.SubmittedByWorkspaceId == c.CreatorId ? c.Creator.Name : c.Owner.Name, s.Link, s.Note, s.CreatedUtc,
                    DateOnly.FromDateTime(s.CreatedUtc) > d.DueOn, r?.Decision, r?.Feedback, r?.CreatedUtc,
                    attached.TryGetValue(s.Id, out var fs) ? fs : []);
            }).ToList();
            var left = 1 + revisionLimit - own.Count;
            publications.TryGetValue(d.Id, out var publication);
            var history = results.TryGetValue(d.Id, out var list)
                ? list.Select(r => new ResultsDto(r.VersionNo, r.Views, r.Reach, r.Likes, r.Comments, r.Saves, r.Clicks, r.MeasuredOn, r.CreatedUtc)).ToList()
                : [];
            return new DeliverableDto(d.Id, d.Title, d.Type, d.Platform, d.Quantity, d.DueOn, d.Description, d.Status, d.IsLate(today), d.Revision,
                own, publication == null ? null : new PublicationDto(publication.Url, publication.PublishedOn, publication.CreatedUtc), history,
                revisionLimit, Math.Max(0, left),
                CanSubmit: active && creatorSide && left > 0 && d.Status is DeliverableStatus.Pending or DeliverableStatus.ChangesRequested && actor.Has(Permissions.ContentSubmit),
                CanReview: active && ownerSide && d.Status == DeliverableStatus.Submitted && actor.Has(Permissions.ContentApprove),
                CanPublish: active && creatorSide && d.Status is DeliverableStatus.Approved or DeliverableStatus.Published && actor.Has(Permissions.ContentSubmit),
                CanReport: creatorSide && d.Status == DeliverableStatus.Published && actor.Has(Permissions.ReportSubmit));
        }).ToList();
    }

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
