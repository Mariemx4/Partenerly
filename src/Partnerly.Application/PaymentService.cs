using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record PaymentReportDto(Guid Id, PaymentMethod Method, string Reference, DateOnly TransferredOn, string? Note, string ReportedBy,
    DateTime CreatedUtc, FileDto? Proof, PaymentDecision? Decision, string? Reason, string? DecidedBy, DateTime? DecidedUtc, bool SetAside = false);
/// <summary><see cref="SetAside"/>: an unanswered report that a moderator's "back to pending" closed (V4a D3); it can no longer be answered.</summary>
public sealed record PaymentDisputeDto(Guid Id, string OpenedBy, bool ByYou, string Reason, DateTime CreatedUtc, DisputeOutcome? Outcome, string? Note,
    string? ResolvedBy, DateTime? ResolvedUtc, bool Escalated = false);

/// <summary>One payment obligation with its full, immutable report and dispute history, as the viewer may act on it.</summary>
public sealed record ObligationDto(Guid Id, Guid CollaborationId, Guid CampaignId, string CampaignTitle, ObligationKind Kind, string Label, decimal Amount, string Currency,
    DateOnly DueOn, ObligationStatus Status, string PayerName, string PayeeName, bool YouPay, int Revision, DateOnly AgreedOn, bool Late,
    IReadOnlyList<PaymentReportDto> Reports, IReadOnlyList<PaymentDisputeDto> Disputes,
    bool CanReport, bool CanDecide, bool CanDispute, bool CanMarkReceived, bool CanWithdrawDispute, bool CanEscalate = false)
{
    public PaymentReportDto? OpenReport => Reports.FirstOrDefault(r => r.Decision == null && !r.SetAside);
    public PaymentDisputeDto? OpenDispute => Disputes.FirstOrDefault(d => d.Outcome == null);
    public bool HasActions => CanReport || CanDecide || CanDispute || CanMarkReceived || CanWithdrawDispute || CanEscalate;
}

public enum PaymentFilter { All, Pending, Reported, Paid, Disputed }

public sealed record CampaignFinanceDto(Guid CampaignId, string Title, bool IsOwner, decimal? Budget, string Currency, decimal Committed, decimal Paid)
{
    public decimal Outstanding => Committed - Paid;
    public decimal? Remaining => Budget - Committed;
    public int UsedPercent => Budget is > 0 ? (int)Math.Min(100, Committed * 100 / Budget.Value) : 0;
}

/// <summary>
/// <see cref="AgencyFees"/>: what the workspace owes its agencies (direct members only). Kept apart from creator payments:
/// <see cref="Committed"/>, <see cref="Paid"/> and <see cref="Outstanding"/> never include them.
/// </summary>
public sealed record FinanceDto(IReadOnlyList<ObligationDto> Rows, IReadOnlyList<MoneyTotal> Committed, IReadOnlyList<MoneyTotal> Paid,
    IReadOnlyList<MoneyTotal> Outstanding, IReadOnlyList<CampaignFinanceDto> Campaigns, PaymentFilter Filter, Guid? CampaignFilter, int TotalRows,
    bool CanOpenCollaborations, IReadOnlyList<AgencyFeeDto> AgencyFees, AgencyFeeTotals AgencyFeeTotals);

/// <summary>An illustrative invoice preview built from one obligation. It is not a tax invoice and is never stored as one.</summary>
public sealed record InvoicePreviewDto(string Number, string IssuedBy, string BillTo, string Service, string Record, decimal Amount, string Currency,
    DateOnly DueOn, DateOnly IssuedOn, ObligationStatus Status, Guid CollaborationId);

public sealed record ReportTransferRequest(PaymentMethod Method, string? Reference, DateOnly TransferredOn, string? Note);

/// <summary>
/// Payment tracking (Finances for brands, Earnings for creators, and the collaboration Payments tab). Only the payer
/// reports a transfer (payment.report); only the payee confirms or rejects it (payment.confirm); either party may dispute
/// from its own side. Every read needs finance.read and is limited to obligations the workspace is payer or payee of.
/// Reports, decisions, disputes and resolutions are append-only; the obligation row carries the concurrency token.
/// </summary>
public sealed class PaymentService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileService files;
    private readonly AgencyFeeService agencyFees;

    internal PaymentService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, FileService files, AgencyFeeService agencyFees)
    {
        this.agencyFees = agencyFees;
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.files = files;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    private IQueryable<PaymentObligation> VisibleTo(Guid ws) => data.Obligations.Where(o => o.PayerId == ws || o.PayeeId == ws);

    private Task<PaymentObligation?> LoadAsync(ActorContext actor, Guid id) =>
        VisibleTo(actor.Workspace).Include(o => o.Collaboration).ThenInclude(c => c.Proposal).ThenInclude(p => p.Campaign)
            .SingleOrDefaultAsync(o => o.Id == id);

    public async Task<Result<FinanceDto>> FinanceAsync(ActorContext actor, PaymentFilter filter = PaymentFilter.All, Guid? campaign = null)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var all = await ListAsync(actor, VisibleTo(ws));
        // Totals always come from every non-cancelled obligation, never from proposal status or the current filter.
        var live = all.Where(r => r.Status != ObligationStatus.Cancelled).ToList();
        static IReadOnlyList<MoneyTotal> Sum(IEnumerable<ObligationDto> list) =>
            list.GroupBy(r => r.Currency).Select(g => new MoneyTotal(g.Sum(r => r.Amount), g.Key)).OrderBy(t => t.Currency).ToList();
        var byCampaign = await data.Obligations.AsNoTracking().Where(o => (o.PayerId == ws || o.PayeeId == ws) && o.Status != ObligationStatus.Cancelled)
            .GroupBy(o => new { o.Collaboration.Proposal.CampaignId, o.Collaboration.Proposal.Campaign.Title, o.Collaboration.Proposal.Campaign.OwnerId,
                o.Collaboration.Proposal.Campaign.Budget, o.Collaboration.Proposal.Campaign.Currency })
            .Select(g => new { g.Key, Committed = g.Sum(o => o.Amount), Paid = g.Where(o => o.Status == ObligationStatus.Paid).Sum(o => o.Amount) })
            .ToListAsync();
        // The campaign budget is the owner's own figure: shown to the brand that owns the campaign, never to the creator.
        var campaigns = byCampaign.Select(g => new CampaignFinanceDto(g.Key.CampaignId, g.Key.Title, g.Key.OwnerId == ws,
                g.Key.OwnerId == ws ? g.Key.Budget : null, g.Key.Currency, g.Committed, g.Paid))
            .OrderBy(c => c.Title).ToList();
        var campaignIds = campaigns.Select(c => c.CampaignId).ToHashSet();
        var selected = campaign is { } id && campaignIds.Contains(id) ? id : (Guid?)null;
        var rows = all.Where(r => filter switch
            {
                PaymentFilter.Pending => r.Status == ObligationStatus.Pending,
                PaymentFilter.Reported => r.Status == ObligationStatus.Reported,
                PaymentFilter.Paid => r.Status == ObligationStatus.Paid,
                PaymentFilter.Disputed => r.Status == ObligationStatus.Disputed,
                _ => true
            })
            .Where(r => selected == null || r.CampaignId == selected)
            .ToList();
        var fees = await agencyFees.ClientListAsync(actor);
        return new FinanceDto(rows, Sum(live), Sum(live.Where(r => r.Status == ObligationStatus.Paid)), Sum(live.Where(r => r.Status != ObligationStatus.Paid)),
            campaigns, Enum.IsDefined(filter) ? filter : PaymentFilter.All, selected, all.Count, actor.Has(Permissions.CollaborationRead),
            fees, AgencyFeeService.Totals(fees));
    }

    /// <summary>The Payments tab of one collaboration (finance.read; the collaboration must be visible).</summary>
    internal Task<IReadOnlyList<ObligationDto>> ForCollaborationAsync(ActorContext actor, Guid collaborationId) =>
        ListAsync(actor, VisibleTo(actor.Workspace).Where(o => o.CollaborationId == collaborationId));

    private async Task<IReadOnlyList<ObligationDto>> ListAsync(ActorContext actor, IQueryable<PaymentObligation> query)
    {
        var ws = actor.Workspace;
        var rows = await query.AsNoTracking().OrderBy(o => o.DueOn).ThenBy(o => o.Kind)
            .Select(o => new
            {
                Obligation = o, o.Collaboration.OwnerId, OwnerName = o.Collaboration.Owner.Name, CreatorName = o.Collaboration.Creator.Name,
                o.Collaboration.Proposal.CampaignId, Title = o.Collaboration.Proposal.Campaign.Title,
                Agreement = data.Agreements.Where(a => a.Id == o.AgreementId).Select(a => new { a.AcceptedUtc, a.Version.DepositPct }).First()
            }).ToListAsync();
        var ids = rows.Select(r => r.Obligation.Id).ToList();
        var reports = await data.PaymentReports.AsNoTracking().Include(r => r.ProofFile).Where(r => ids.Contains(r.ObligationId))
            .OrderBy(r => r.CreatedUtc).ToListAsync();
        var reportIds = reports.Select(r => r.Id).ToList();
        var decisions = await data.PaymentDecisions.AsNoTracking().Where(d => reportIds.Contains(d.ReportId)).ToDictionaryAsync(d => d.ReportId);
        var disputes = await data.PaymentDisputes.AsNoTracking().Where(d => ids.Contains(d.ObligationId)).OrderBy(d => d.CreatedUtc).ToListAsync();
        var disputeIds = disputes.Select(d => d.Id).ToList();
        var resolutions = await data.DisputeResolutions.AsNoTracking().Where(r => disputeIds.Contains(r.DisputeId)).ToDictionaryAsync(r => r.DisputeId);
        var disputeKeys = disputeIds.Select(d => d.ToString()).ToList();
        var escalated = (await data.ModerationCases.AsNoTracking().Where(c => c.Kind == CaseKind.PaymentDispute && c.SubjectType == nameof(PaymentDispute)
            && disputeKeys.Contains(c.SubjectId!)).Select(c => c.SubjectId!).ToListAsync()).ToHashSet();
        var canReport = actor.Has(Permissions.PaymentReport);
        var canConfirm = actor.Has(Permissions.PaymentConfirm);
        var today = Today;
        return rows.Select(r =>
        {
            var o = r.Obligation;
            string Name(Guid id) => id == r.OwnerId ? r.OwnerName : r.CreatorName;
            var setAsideUntil = SetAsideUntil(disputes.Where(x => x.ObligationId == o.Id).Select(x => resolutions.GetValueOrDefault(x.Id)));
            var history = reports.Where(x => x.ObligationId == o.Id).Select(x =>
            {
                decisions.TryGetValue(x.Id, out var d);
                var proof = x.ProofFile is { } f ? new FileDto(f.Id, f.FileName, f.Kind, f.SizeBytes, Name(x.ReportedByWorkspaceId), f.CreatedUtc) : null;
                return new PaymentReportDto(x.Id, x.Method, x.Reference, x.TransferredOn, x.Note, Name(x.ReportedByWorkspaceId), x.CreatedUtc, proof,
                    d?.Decision, d?.Reason, d == null ? null : Name(d.DecidedByWorkspaceId), d?.DecidedUtc, d == null && x.CreatedUtc <= setAsideUntil);
            }).ToList();
            var disputeHistory = disputes.Where(x => x.ObligationId == o.Id).Select(x =>
            {
                resolutions.TryGetValue(x.Id, out var res);
                return new PaymentDisputeDto(x.Id, Name(x.OpenedByWorkspaceId), x.OpenedByWorkspaceId == ws, x.Reason, x.CreatedUtc, res?.Outcome, res?.Note,
                    res == null ? null : res.ResolvedByWorkspaceId is { } by ? Name(by) : "Partnerly moderation", res?.ResolvedUtc, escalated.Contains(x.Id.ToString()));
            }).ToList();
            var payer = o.PayerId == ws;
            var sidePermission = payer ? canReport : canConfirm;
            var open = disputeHistory.FirstOrDefault(x => x.Outcome == null);
            return new ObligationDto(o.Id, o.CollaborationId, r.CampaignId, r.Title, o.Kind, o.Label(r.Agreement.DepositPct), o.Amount, o.Currency, o.DueOn, o.Status,
                Name(o.PayerId), Name(o.PayeeId), payer, o.Revision, DateOnly.FromDateTime(r.Agreement.AcceptedUtc),
                o.DueOn < today && o.Status is ObligationStatus.Pending, history, disputeHistory,
                CanReport: payer && canReport && o.Status == ObligationStatus.Pending,
                CanDecide: !payer && canConfirm && o.Status == ObligationStatus.Reported,
                CanDispute: sidePermission && o.Status is ObligationStatus.Pending or ObligationStatus.Reported,
                CanMarkReceived: !payer && canConfirm && o.Status == ObligationStatus.Disputed,
                CanWithdrawDispute: sidePermission && open is { ByYou: true } && o.Status == ObligationStatus.Disputed,
                CanEscalate: sidePermission && open is { Escalated: false } && o.Status == ObligationStatus.Disputed);
        }).ToList();
    }

    /// <summary>
    /// Unanswered transfer reports created up to this time were set aside by a moderator's "back to pending": they stay in
    /// the history but can no longer be confirmed or rejected (the payer reports again).
    /// </summary>
    internal static DateTime SetAsideUntil(IEnumerable<PaymentDisputeResolution?> resolutions) =>
        resolutions.Where(r => r is { Outcome: DisputeOutcome.ModeratedPending }).Select(r => r!.ResolvedUtc).DefaultIfEmpty(DateTime.MinValue).Max();

    /// <summary>
    /// A party asks Partnerly to review the open dispute (same side permission as disputing). One case per dispute; the
    /// other party is notified. Staff then decide on the moderation case; nothing about the payment changes here.
    /// </summary>
    public async Task<Result<Guid>> EscalateAsync(ActorContext actor, Guid obligationId, Guid disputeId, string? detail, IReadOnlyList<UploadInput>? evidence = null)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var o = await LoadAsync(actor, obligationId);
        if (o == null) return Result.NotFound();
        if (!actor.Has(o.PayerId == actor.Workspace ? Permissions.PaymentReport : Permissions.PaymentConfirm)) return Result.Forbidden();
        var dispute = await data.PaymentDisputes.AsNoTracking().SingleOrDefaultAsync(d => d.Id == disputeId && d.ObligationId == o.Id);
        if (dispute == null) return Result.NotFound();
        if (await data.DisputeResolutions.AnyAsync(r => r.DisputeId == disputeId) || o.Status != ObligationStatus.Disputed)
            return Result.Conflict("This dispute is already resolved.");
        var key = disputeId.ToString();
        if (await data.ModerationCases.AnyAsync(c => c.Kind == CaseKind.PaymentDispute && c.SubjectType == nameof(PaymentDispute) && c.SubjectId == key))
            return Result.Conflict("This dispute is already with the Partnerly team.");
        var other = o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId;
        ModerationCase c;
        try
        {
            c = CaseRules.Open(CaseKind.PaymentDispute, ReportCategory.PaymentIssue, detail, other, nameof(PaymentDispute), key,
                $"{o.Collaboration.Proposal.Campaign.Title} · {(o.Kind == ObligationKind.Deposit ? "deposit" : "balance")} payment", actor.UserId, actor.Workspace, Now);
        }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var (stored, fileError) = await files.StoreAllAsync(actor, evidence ?? []);
        if (fileError != null) return Result.Invalid(fileError);
        data.ModerationCases.Add(c);
        foreach (var file in stored)
        {
            data.Files.Add(file);
            data.ModerationEvidence.Add(new ModerationEvidence { CaseId = c.Id, FileId = file.Id, AddedByUserId = actor.UserId, AddedUtc = Now });
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id, $"case={c.Id};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        Notify(o, other, NotificationKinds.PaymentEscalated, "a payment dispute was sent to the Partnerly team");
        audit.Record(actor, AuditActions.PaymentDisputeEscalated, nameof(PaymentObligation), o.Id, $"dispute={disputeId};case={c.Id};evidence={stored.Count}");
        if (!await SaveOrDiscardAsync(stored)) return Result.Conflict("This dispute is already with the Partnerly team.");
        return Result<Guid>.Ok(c.Id, "The Partnerly team will review this dispute. Completion stays blocked until it is resolved.");
    }

    /// <summary>The payer (payment.report) records an off-platform transfer, optionally with one proof file (image or PDF).</summary>
    public async Task<Result> ReportAsync(ActorContext actor, Guid obligationId, int revision, ReportTransferRequest request, UploadInput? proof = null)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var o = await LoadAsync(actor, obligationId);
        if (o == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (o.PayerId != actor.Workspace) return Result.Forbidden("Only the payer reports this transfer.");
        if (!actor.Has(Permissions.PaymentReport)) return Result.Forbidden();
        if (o.Revision != revision) return Result.Conflict("This payment changed. Review its current status.");
        if (proof != null && FileRules.KindFromName(proof.FileName) is { } claimed && FileRules.IsVideo(claimed))
            return Result.Invalid("Attach the proof as an image (JPG, PNG, WEBP) or a PDF.");
        var agreed = await data.Agreements.Where(a => a.Id == o.AgreementId).Select(a => a.AcceptedUtc).SingleAsync();
        PaymentReport report;
        var reportUtc = Now;
        var setAside = await SetAsideUntilAsync(o.Id);
        // PostgreSQL stores microseconds. A new report must sort after the resolution even with a frozen/coarse clock.
        if (reportUtc <= setAside) reportUtc = setAside.AddTicks(10);
        try
        {
            report = PaymentRules.Report(o, actor.Workspace, actor.UserId, new TransferDetails(request.Method, request.Reference, request.TransferredOn, request.Note),
                null, Today, DateOnly.FromDateTime(agreed), reportUtc);
        }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        // The proof goes through the same upload rules as every other file (allow-list, signature, size, private storage).
        var (stored, fileError) = await files.StoreAllAsync(actor, proof == null ? [] : [proof]);
        if (fileError != null) return Result.Invalid(fileError);
        var file = stored.SingleOrDefault();
        if (file != null)
        {
            data.Files.Add(file);
            report = new PaymentReport
            {
                Id = report.Id, ObligationId = report.ObligationId, Method = report.Method, Reference = report.Reference, TransferredOn = report.TransferredOn,
                Note = report.Note, ProofFileId = file.Id, ReportedByWorkspaceId = report.ReportedByWorkspaceId, ReportedByUserId = report.ReportedByUserId,
                CreatedUtc = report.CreatedUtc
            };
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id,
                $"collaboration={o.CollaborationId};payment_report={report.Id};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        data.PaymentReports.Add(report);
        Notify(o, o.PayeeId, NotificationKinds.PaymentReported, "a transfer was reported");
        audit.Record(actor, AuditActions.PaymentReported, nameof(PaymentObligation), o.Id,
            $"report={report.Id};kind={o.Kind};amount={o.Amount:0.###} {o.Currency};method={report.Method};proof={(file != null ? "yes" : "no")}");
        if (!await SaveOrDiscardAsync(stored)) return Result.Conflict("This payment was updated at the same time. Review its current status.");
        return Result.Ok("Transfer reported. The payee will confirm or reject it.");
    }

    /// <summary>The payee (payment.confirm) confirms the exact open report. Confirming an already confirmed report is harmless.</summary>
    public Task<Result> ConfirmAsync(ActorContext actor, Guid obligationId, Guid reportId, int revision) =>
        DecideAsync(actor, obligationId, reportId, revision, PaymentDecision.Confirmed, null);

    /// <summary>The payee rejects the exact open report with a reason; the obligation returns to pending and the report stays visible.</summary>
    public Task<Result> RejectAsync(ActorContext actor, Guid obligationId, Guid reportId, int revision, string? reason) =>
        DecideAsync(actor, obligationId, reportId, revision, PaymentDecision.Rejected, reason);

    private async Task<Result> DecideAsync(ActorContext actor, Guid obligationId, Guid reportId, int revision, PaymentDecision decision, string? reason)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var o = await LoadAsync(actor, obligationId);
        if (o == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (o.PayeeId != actor.Workspace) return Result.Forbidden("Only the payee confirms or rejects a transfer report.");
        if (!actor.Has(Permissions.PaymentConfirm)) return Result.Forbidden();
        var report = await data.PaymentReports.SingleOrDefaultAsync(r => r.Id == reportId && r.ObligationId == o.Id);
        if (report == null) return Result.NotFound();
        if (report.CreatedUtc <= await SetAsideUntilAsync(o.Id)) return Result.Conflict("This report was set aside by Partnerly moderation. The payer reports the transfer again.");
        var existing = await data.PaymentDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.ReportId == reportId);
        // A second click on "Confirm receipt" changes nothing and reports success.
        if (existing is { Decision: PaymentDecision.Confirmed } && decision == PaymentDecision.Confirmed) return Result.Ok("This transfer is already confirmed.");
        if (existing != null) return Result.Conflict("This report was already answered. Review the payment's current status.");
        if (o.Revision != revision) return Result.Conflict("This payment changed. Review its current status.");
        PaymentReportDecision answer;
        try { answer = PaymentRules.Decide(o, report, false, actor.Workspace, actor.UserId, decision, reason, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("This report was already answered. Review the payment's current status."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.PaymentDecisions.Add(answer);
        var confirmed = decision == PaymentDecision.Confirmed;
        Notify(o, o.PayerId, confirmed ? NotificationKinds.PaymentConfirmed : NotificationKinds.PaymentRejected, confirmed ? "receipt of a transfer was confirmed" : "a transfer report was rejected");
        audit.Record(actor, confirmed ? AuditActions.PaymentConfirmed : AuditActions.PaymentRejected, nameof(PaymentObligation), o.Id,
            $"report={report.Id};kind={o.Kind};amount={o.Amount:0.###} {o.Currency}");
        if (!await SaveAsync()) return Result.Conflict("This report was answered at the same time. Review the payment's current status.");
        return Result.Ok(confirmed ? "Receipt confirmed." : "Report rejected. The payer can report the transfer again.");
    }

    /// <summary>Either party opens a dispute from its own side (payer: payment.report, payee: payment.confirm). It blocks completion.</summary>
    public async Task<Result> DisputeAsync(ActorContext actor, Guid obligationId, int revision, string? reason)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var o = await LoadAsync(actor, obligationId);
        if (o == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(o.PayerId == actor.Workspace ? Permissions.PaymentReport : Permissions.PaymentConfirm)) return Result.Forbidden();
        if (o.Revision != revision) return Result.Conflict("This payment changed. Review its current status.");
        PaymentDispute dispute;
        try { dispute = PaymentRules.OpenDispute(o, actor.Workspace, actor.UserId, reason, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.PaymentDisputes.Add(dispute);
        Notify(o, o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId, NotificationKinds.PaymentDisputed, "a payment was disputed");
        audit.Record(actor, AuditActions.PaymentDisputed, nameof(PaymentObligation), o.Id, $"dispute={dispute.Id};from={dispute.OpenedFrom}");
        if (!await SaveAsync()) return Result.Conflict("This payment was updated at the same time. Review its current status.");
        return Result.Ok("Dispute opened. Completion stays blocked until it is resolved.");
    }

    /// <summary>Ends the open dispute: the payee confirms receipt, or the party that opened it withdraws it.</summary>
    public async Task<Result> ResolveDisputeAsync(ActorContext actor, Guid obligationId, Guid disputeId, int revision, DisputeOutcome outcome, string? note)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var o = await LoadAsync(actor, obligationId);
        if (o == null) return Result.NotFound();
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(o.PayerId == actor.Workspace ? Permissions.PaymentReport : Permissions.PaymentConfirm)) return Result.Forbidden();
        var dispute = await data.PaymentDisputes.SingleOrDefaultAsync(d => d.Id == disputeId && d.ObligationId == o.Id);
        if (dispute == null) return Result.NotFound();
        var resolved = await data.DisputeResolutions.AnyAsync(r => r.DisputeId == disputeId);
        if (resolved) return Result.Conflict("This dispute was already resolved.");
        if (o.Revision != revision) return Result.Conflict("This payment changed. Review its current status.");
        PaymentDisputeResolution resolution;
        try { resolution = PaymentRules.Resolve(o, dispute, false, actor.Workspace, actor.UserId, outcome, note, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("This dispute was already resolved."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.DisputeResolutions.Add(resolution);
        // A payee confirming receipt also answers the report that was waiting, so the history stays consistent.
        if (outcome is not (DisputeOutcome.Received or DisputeOutcome.Withdrawn)) return Result.Invalid("Choose how the dispute ends.");
        if (outcome == DisputeOutcome.Received)
        {
            var setAside = await SetAsideUntilAsync(o.Id);
            var open = await data.PaymentReports.Where(r => r.ObligationId == o.Id && r.CreatedUtc > setAside && !data.PaymentDecisions.Any(d => d.ReportId == r.Id)).ToListAsync();
            foreach (var r in open)
                data.PaymentDecisions.Add(new PaymentReportDecision
                {
                    ReportId = r.Id, Decision = PaymentDecision.Confirmed, Reason = "Confirmed when the dispute was resolved.",
                    DecidedByWorkspaceId = actor.Workspace, DecidedByUserId = actor.UserId, DecidedUtc = Now
                });
        }
        Notify(o, o.PayerId == actor.Workspace ? o.PayeeId : o.PayerId, NotificationKinds.PaymentDisputeResolved, "a payment dispute was resolved");
        audit.Record(actor, AuditActions.PaymentDisputeResolved, nameof(PaymentObligation), o.Id, $"dispute={dispute.Id};outcome={outcome}");
        if (!await SaveAsync()) return Result.Conflict("This dispute was resolved at the same time. Review the payment's current status.");
        return Result.Ok(outcome == DisputeOutcome.Received ? "Receipt confirmed. The dispute is resolved." : "Dispute withdrawn.");
    }

    /// <summary>Invoice preview of one obligation (finance.read, payer or payee). Illustrative only; not a tax invoice.</summary>
    public async Task<Result<InvoicePreviewDto>> InvoiceAsync(ActorContext actor, Guid obligationId)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var row = await VisibleTo(actor.Workspace).AsNoTracking().Where(o => o.Id == obligationId).Select(o => new
        {
            o.Id, o.CollaborationId, o.Kind, o.Amount, o.Currency, o.DueOn, o.Status, o.CreatedUtc, o.PayerId, o.Collaboration.OwnerId,
            Owner = o.Collaboration.Owner.Name, Creator = o.Collaboration.Creator.Name, Title = o.Collaboration.Proposal.Campaign.Title
        }).SingleOrDefaultAsync();
        if (row == null) return Result.NotFound();
        var payerName = row.PayerId == row.OwnerId ? row.Owner : row.Creator;
        var payeeName = row.PayerId == row.OwnerId ? row.Creator : row.Owner;
        return new InvoicePreviewDto($"PREVIEW-{row.Id.ToString("N")[..8].ToUpperInvariant()}", payeeName, payerName, row.Title,
            row.Kind == ObligationKind.Deposit ? "Deposit" : "Balance", row.Amount, row.Currency, row.DueOn, DateOnly.FromDateTime(row.CreatedUtc), row.Status,
            row.CollaborationId);
    }

    /// <summary>Proof files are downloadable only by finance.read holders of the payer or payee workspace.</summary>
    public async Task<Result<FileDownload>> ProofAsync(ActorContext actor, Guid obligationId, Guid reportId)
    {
        if (!actor.Has(Permissions.FinanceRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var fileId = await data.PaymentReports.Where(r => r.Id == reportId && r.ObligationId == obligationId
                && data.Obligations.Any(o => o.Id == r.ObligationId && (o.PayerId == ws || o.PayeeId == ws)))
            .Select(r => r.ProofFileId).SingleOrDefaultAsync();
        if (fileId is not { } id) return Result.NotFound();
        return await files.OpenAsync(actor, id, $"payment_report={reportId}");
    }

    /// <summary>
    /// Notification without the amount: B3 shows it only to members who may still read finance. The title and kind are
    /// enough to find the record.
    /// </summary>
    private void Notify(PaymentObligation o, Guid recipient, string kind, string text) =>
        PartnershipQueries.Notify(data, recipient, o.CollaborationId, kind, $"{o.Collaboration.Proposal.Campaign.Title}: {text}.");

    private async Task<DateTime> SetAsideUntilAsync(Guid obligationId) =>
        await data.DisputeResolutions.Where(r => r.Outcome == DisputeOutcome.ModeratedPending && data.PaymentDisputes.Any(d => d.Id == r.DisputeId && d.ObligationId == obligationId))
            .Select(r => (DateTime?)r.ResolvedUtc).MaxAsync() ?? DateTime.MinValue;

    private async Task<bool> SaveAsync()
    {
        try
        {
            await data.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException) { return false; }
    }

    private async Task<bool> SaveOrDiscardAsync(IReadOnlyList<StoredFile> stored) => await files.SaveOrDiscardAsync(stored);
}
