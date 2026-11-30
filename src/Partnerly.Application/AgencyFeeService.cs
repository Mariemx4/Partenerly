using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record AgencyFeeReportDto(Guid Id, PaymentMethod Method, string Reference, DateOnly TransferredOn, string? Note, DateTime CreatedUtc,
    PaymentDecision? Decision, string? Reason, DateTime? DecidedUtc, bool SetAside = false);

public sealed record AgencyFeeDisputeDto(Guid Id, string OpenedBy, bool ByYou, string Reason, DateTime CreatedUtc, DisputeOutcome? Outcome, string? Note,
    string? ResolvedBy, DateTime? ResolvedUtc, bool Escalated);

/// <summary>One agency fee as the viewer may act on it (client side: report; agency side: confirm, reject, cancel; both: dispute, V4a D3).</summary>
public sealed record AgencyFeeDto(Guid Id, Guid MandateId, string AgencyName, string ClientName, AgencyFeeKind Kind, string Title, decimal Amount,
    string Currency, DateOnly DueOn, AgencyFeeStatus Status, int Revision, DateTime CreatedUtc, bool Late, IReadOnlyList<AgencyFeeReportDto> Reports,
    bool CanReport, bool CanDecide, bool CanCancel, IReadOnlyList<AgencyFeeDisputeDto>? Disputes = null,
    bool CanDispute = false, bool CanMarkReceived = false, bool CanWithdrawDispute = false, bool CanEscalate = false)
{
    public AgencyFeeReportDto? OpenReport => Reports.FirstOrDefault(r => r.Decision == null && !r.SetAside);
    public AgencyFeeDisputeDto? OpenDispute => Disputes?.FirstOrDefault(d => d.Outcome == null);
    public string KindLabel => Kind switch { AgencyFeeKind.ServiceFee => "Service fee", AgencyFeeKind.Commission => "Commission", _ => "Other" };
}

/// <summary>Agency fee totals. They are agency revenue: never added to creator payments or to client budgets.</summary>
public sealed record AgencyFeeTotals(IReadOnlyList<MoneyTotal> Recorded, IReadOnlyList<MoneyTotal> Received, IReadOnlyList<MoneyTotal> Outstanding);

public sealed record AgencyFeeInvoiceDto(string Number, string IssuedBy, string BillTo, string Service, decimal Amount, string Currency,
    DateOnly DueOn, DateOnly IssuedOn, AgencyFeeStatus Status);

/// <summary>
/// Agency fees: the agency records what a client owes it under a mandate (agency_fee.manage); only the client (payer,
/// a direct member with payment.report) reports the transfer; only the agency (payee, payment.confirm of the member's own
/// agency role) confirms or rejects it. Agency members see the fees of the mandates they may see (owners: all; others:
/// assigned). An agency acting for the client never sees or answers the client side. Commission is never subtracted from
/// anything: a fee is its own record.
/// </summary>
public sealed class AgencyFeeService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileService files;

    internal AgencyFeeService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, FileService files)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.files = files;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    private static bool AgencySide(ActorContext actor) => actor.HomeWorkspaceType == WorkspaceType.Agency && actor.HasHome(Permissions.FinanceRead);

    /// <summary>A direct member of the client (never an agency acting for it) with finance.read.</summary>
    private static bool ClientSide(ActorContext actor) =>
        actor.IsDirect && actor.WorkspaceType is WorkspaceType.Brand or WorkspaceType.Creator && actor.Has(Permissions.FinanceRead);

    /// <summary>The agency's fees this member may see: those of mandates visible to it (owners: all; others: assigned).</summary>
    private IQueryable<AgencyFee> AgencyVisible(ActorContext actor)
    {
        var agency = actor.Home;
        var mandates = MandateService.VisibleToMember(data, actor).Select(m => m.Id);
        return data.AgencyFees.Where(f => f.AgencyId == agency && mandates.Contains(f.MandateId));
    }

    /// <summary>The agency side of Finances (finance.read of the member's own role).</summary>
    public async Task<Result<IReadOnlyList<AgencyFeeDto>>> AgencyListAsync(ActorContext actor)
    {
        if (!AgencySide(actor)) return Result.Forbidden();
        return Result<IReadOnlyList<AgencyFeeDto>>.Ok(await ListAsync(AgencyVisible(actor), actor, agencySide: true));
    }

    /// <summary>The client side: fees its agencies recorded for it. Empty for anyone who is not a direct member with finance.read.</summary>
    internal async Task<IReadOnlyList<AgencyFeeDto>> ClientListAsync(ActorContext actor)
    {
        if (!ClientSide(actor)) return [];
        var ws = actor.Workspace;
        return await ListAsync(data.AgencyFees.Where(f => f.ClientId == ws), actor, agencySide: false);
    }

    public static AgencyFeeTotals Totals(IEnumerable<AgencyFeeDto> fees)
    {
        var live = fees.Where(f => f.Status != AgencyFeeStatus.Cancelled).ToList();
        static IReadOnlyList<MoneyTotal> Sum(IEnumerable<AgencyFeeDto> list) =>
            list.GroupBy(f => f.Currency).Select(g => new MoneyTotal(g.Sum(f => f.Amount), g.Key)).OrderBy(t => t.Currency).ToList();
        return new AgencyFeeTotals(Sum(live), Sum(live.Where(f => f.Status == AgencyFeeStatus.Paid)), Sum(live.Where(f => f.Status != AgencyFeeStatus.Paid)));
    }

    private async Task<IReadOnlyList<AgencyFeeDto>> ListAsync(IQueryable<AgencyFee> query, ActorContext actor, bool agencySide)
    {
        var rows = await query.AsNoTracking().OrderBy(f => f.DueOn).ThenBy(f => f.CreatedUtc)
            .Select(f => new
            {
                Fee = f,
                Agency = data.Workspaces.Where(w => w.Id == f.AgencyId).Select(w => w.Name).First(),
                Client = data.Workspaces.Where(w => w.Id == f.ClientId).Select(w => w.Name).First()
            }).ToListAsync();
        var ids = rows.Select(r => r.Fee.Id).ToList();
        var reports = await data.AgencyFeeReports.AsNoTracking().Where(r => ids.Contains(r.FeeId)).OrderBy(r => r.CreatedUtc).ToListAsync();
        var reportIds = reports.Select(r => r.Id).ToList();
        var decisions = await data.AgencyFeeDecisions.AsNoTracking().Where(d => reportIds.Contains(d.ReportId)).ToDictionaryAsync(d => d.ReportId);
        var disputes = await data.AgencyFeeDisputes.AsNoTracking().Where(d => ids.Contains(d.FeeId)).OrderBy(d => d.CreatedUtc).ToListAsync();
        var disputeIds = disputes.Select(d => d.Id).ToList();
        var resolutions = await data.AgencyFeeDisputeResolutions.AsNoTracking().Where(r => disputeIds.Contains(r.DisputeId)).ToDictionaryAsync(r => r.DisputeId);
        var disputeKeys = disputeIds.Select(d => d.ToString()).ToList();
        var escalated = (await data.ModerationCases.AsNoTracking().Where(c => c.Kind == CaseKind.AgencyFeeDispute && disputeKeys.Contains(c.SubjectId!))
            .Select(c => c.SubjectId!).ToListAsync()).ToHashSet();
        var ws = actor.Workspace;
        var home = actor.HomeWorkspaceId;
        var canReport = !agencySide && actor.Has(Permissions.PaymentReport);
        var canConfirm = agencySide && actor.HasHome(Permissions.PaymentConfirm);
        var canManage = agencySide && actor.HasHome(Permissions.AgencyFeeManage);
        var today = Today;
        return rows.Select(r =>
        {
            var f = r.Fee;
            string Name(Guid id) => id == f.AgencyId ? r.Agency : r.Client;
            var setAside = disputes.Where(x => x.FeeId == f.Id).Select(x => resolutions.GetValueOrDefault(x.Id))
                .Where(x => x is { Outcome: DisputeOutcome.ModeratedPending }).Select(x => x!.ResolvedUtc).DefaultIfEmpty(DateTime.MinValue).Max();
            var history = reports.Where(x => x.FeeId == f.Id).Select(x =>
            {
                decisions.TryGetValue(x.Id, out var d);
                return new AgencyFeeReportDto(x.Id, x.Method, x.Reference, x.TransferredOn, x.Note, x.CreatedUtc, d?.Decision, d?.Reason, d?.DecidedUtc,
                    d == null && x.CreatedUtc <= setAside);
            }).ToList();
            var mine = agencySide ? home : ws;
            var disputeHistory = disputes.Where(x => x.FeeId == f.Id).Select(x =>
            {
                resolutions.TryGetValue(x.Id, out var res);
                return new AgencyFeeDisputeDto(x.Id, Name(x.OpenedByWorkspaceId), x.OpenedByWorkspaceId == mine, x.Reason, x.CreatedUtc, res?.Outcome, res?.Note,
                    res == null ? null : res.ResolvedByWorkspaceId is { } by ? Name(by) : "Partnerly moderation", res?.ResolvedUtc, escalated.Contains(x.Id.ToString()));
            }).ToList();
            var side = agencySide ? canConfirm : canReport;
            var open = disputeHistory.FirstOrDefault(x => x.Outcome == null);
            return new AgencyFeeDto(f.Id, f.MandateId, r.Agency, r.Client, f.Kind, f.Title, f.Amount, f.Currency, f.DueOn, f.Status, f.Revision, f.CreatedUtc,
                f.DueOn < today && f.Status == AgencyFeeStatus.Pending, history,
                CanReport: canReport && f.Status == AgencyFeeStatus.Pending,
                CanDecide: canConfirm && f.Status == AgencyFeeStatus.Reported,
                CanCancel: canManage && f.Status == AgencyFeeStatus.Pending,
                Disputes: disputeHistory,
                CanDispute: side && f.Status is AgencyFeeStatus.Pending or AgencyFeeStatus.Reported,
                CanMarkReceived: canConfirm && f.Status == AgencyFeeStatus.Disputed,
                CanWithdrawDispute: side && open is { ByYou: true } && f.Status == AgencyFeeStatus.Disputed,
                CanEscalate: side && open is { Escalated: false } && f.Status == AgencyFeeStatus.Disputed);
        }).ToList();
    }

    /// <summary>The agency records a fee under one of the mandates the member may see. The amount is fixed from then on.</summary>
    public async Task<Result<Guid>> CreateAsync(ActorContext actor, Guid mandateId, AgencyFeeInput input)
    {
        if (actor.HomeWorkspaceType != WorkspaceType.Agency || !actor.HasHome(Permissions.AgencyFeeManage)) return Result.Forbidden();
        var mandate = await MandateService.VisibleToMember(data, actor).SingleOrDefaultAsync(m => m.Id == mandateId);
        if (mandate == null) return Result.NotFound();
        var active = mandate.ActiveVersionId is { } v ? await data.MandateVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == v) : null;
        AgencyFee fee;
        try { fee = AgencyFeeRules.Create(mandate, active, actor.Home, actor.UserId, input, Today, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.AgencyFees.Add(fee);
        NotificationService.Workspace(data, fee.ClientId, NotificationKinds.AgencyFeeRecorded, "Your agency recorded a fee. Review it in your finances.", fee.Id, Now);
        audit.Record(actor, AuditActions.AgencyFeeRecorded, nameof(AgencyFee), fee.Id,
            $"mandate={mandate.Id};version={fee.MandateVersionId};client={fee.ClientId};kind={fee.Kind};amount={fee.Amount:0.###} {fee.Currency}");
        await data.SaveChangesAsync();
        return Result<Guid>.Ok(fee.Id, "Agency fee recorded. The client reports the transfer when it is made.");
    }

    /// <summary>The client (payer) reports the transfer of the exact revision shown.</summary>
    public async Task<Result> ReportAsync(ActorContext actor, Guid feeId, int revision, ReportTransferRequest request)
    {
        if (!ClientSide(actor)) return Result.NotFound();
        var ws = actor.Workspace;
        var fee = await data.AgencyFees.SingleOrDefaultAsync(f => f.Id == feeId && f.ClientId == ws);
        if (fee == null) return Result.NotFound();
        if (await MemberOfAsync(actor.UserId, fee.AgencyId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.Has(Permissions.PaymentReport)) return Result.Forbidden();
        if (fee.Revision != revision) return Result.Conflict("This fee changed. Review its current status.");
        AgencyFeeReport report;
        var reportUtc = Now;
        var setAside = await SetAsideUntilAsync(fee.Id);
        if (reportUtc <= setAside) reportUtc = setAside.AddTicks(10);
        try { report = AgencyFeeRules.Report(fee, ws, actor.UserId, new TransferDetails(request.Method, request.Reference, request.TransferredOn, request.Note), Today, reportUtc); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.AgencyFeeReports.Add(report);
        NotificationService.Workspace(data, fee.AgencyId, NotificationKinds.AgencyFeeReported, "A client reported an agency-fee transfer.", fee.Id, Now);
        audit.Record(actor, AuditActions.AgencyFeeReported, nameof(AgencyFee), fee.Id, $"report={report.Id};amount={fee.Amount:0.###} {fee.Currency};method={report.Method}");
        if (!await SaveAsync()) return Result.Conflict("This fee was updated at the same time. Review its current status.");
        return Result.Ok("Transfer reported. The agency will confirm or reject it.");
    }

    public Task<Result> ConfirmAsync(ActorContext actor, Guid feeId, Guid reportId, int revision) =>
        DecideAsync(actor, feeId, reportId, revision, PaymentDecision.Confirmed, null);

    public Task<Result> RejectAsync(ActorContext actor, Guid feeId, Guid reportId, int revision, string? reason) =>
        DecideAsync(actor, feeId, reportId, revision, PaymentDecision.Rejected, reason);

    private async Task<Result> DecideAsync(ActorContext actor, Guid feeId, Guid reportId, int revision, PaymentDecision decision, string? reason)
    {
        if (!AgencySide(actor)) return Result.NotFound();
        var fee = await AgencyVisible(actor).SingleOrDefaultAsync(f => f.Id == feeId);
        if (fee == null) return Result.NotFound();
        if (await MemberOfAsync(actor.UserId, fee.ClientId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!actor.HasHome(Permissions.PaymentConfirm)) return Result.Forbidden();
        var report = await data.AgencyFeeReports.SingleOrDefaultAsync(r => r.Id == reportId && r.FeeId == fee.Id);
        if (report == null) return Result.NotFound();
        if (report.CreatedUtc <= await SetAsideUntilAsync(fee.Id)) return Result.Conflict("This report was set aside by Partnerly moderation. The client reports the transfer again.");
        var existing = await data.AgencyFeeDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.ReportId == reportId);
        if (existing is { Decision: PaymentDecision.Confirmed } && decision == PaymentDecision.Confirmed) return Result.Ok("This transfer is already confirmed.");
        if (existing != null) return Result.Conflict("This report was already answered. Review the fee's current status.");
        if (fee.Revision != revision) return Result.Conflict("This fee changed. Review its current status.");
        AgencyFeeDecision answer;
        try { answer = AgencyFeeRules.Decide(fee, report, false, actor.Home, actor.UserId, decision, reason, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("This report was already answered. Review the fee's current status."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.AgencyFeeDecisions.Add(answer);
        var confirmed = decision == PaymentDecision.Confirmed;
        NotificationService.Workspace(data, fee.ClientId, confirmed ? NotificationKinds.AgencyFeeConfirmed : NotificationKinds.AgencyFeeRejected,
            confirmed ? "Your agency confirmed receipt of a fee transfer." : "Your agency rejected a fee transfer report. Review it in your finances.", fee.Id, Now);
        audit.Record(actor, confirmed ? AuditActions.AgencyFeeConfirmed : AuditActions.AgencyFeeRejected, nameof(AgencyFee), fee.Id,
            $"report={report.Id};amount={fee.Amount:0.###} {fee.Currency}");
        if (!await SaveAsync()) return Result.Conflict("This report was answered at the same time. Review the fee's current status.");
        return Result.Ok(confirmed ? "Receipt confirmed." : "Report rejected. The client can report the transfer again.");
    }

    /// <summary>The agency cancels a pending record entered by mistake (agency_fee.manage). Reported or paid fees stay.</summary>
    public async Task<Result> CancelAsync(ActorContext actor, Guid feeId, int revision)
    {
        if (!AgencySide(actor)) return Result.NotFound();
        var fee = await AgencyVisible(actor).SingleOrDefaultAsync(f => f.Id == feeId);
        if (fee == null) return Result.NotFound();
        if (!actor.HasHome(Permissions.AgencyFeeManage)) return Result.Forbidden();
        if (fee.Revision != revision) return Result.Conflict("This fee changed. Review its current status.");
        try { AgencyFeeRules.Cancel(fee, actor.Home, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        audit.Record(actor, AuditActions.AgencyFeeCancelled, nameof(AgencyFee), fee.Id, $"amount={fee.Amount:0.###} {fee.Currency}");
        if (!await SaveAsync()) return Result.Conflict("This fee was updated at the same time. Review its current status.");
        return Result.Ok("Fee record cancelled.");
    }

    /// <summary>Invoice preview of one agency fee, for the agency (visible fee) or the client (direct member). Not a tax invoice.</summary>
    public async Task<Result<AgencyFeeInvoiceDto>> InvoiceAsync(ActorContext actor, Guid feeId)
    {
        IQueryable<AgencyFee> q;
        if (ClientSide(actor)) { var ws = actor.Workspace; q = data.AgencyFees.Where(f => f.ClientId == ws); }
        else if (AgencySide(actor)) q = AgencyVisible(actor);
        else return Result.NotFound();
        var row = (await ListAsync(q.Where(f => f.Id == feeId), actor, agencySide: !ClientSide(actor))).SingleOrDefault();
        if (row == null) return Result.NotFound();
        return new AgencyFeeInvoiceDto($"PREVIEW-AF-{row.Id.ToString("N")[..8].ToUpperInvariant()}", row.AgencyName, row.ClientName,
            $"{row.KindLabel} · {row.Title}", row.Amount, row.Currency, row.DueOn, DateOnly.FromDateTime(row.CreatedUtc), row.Status);
    }

    /// <summary>The fee as seen by one of its parties: the client (direct member) or the agency (visible mandate). Null otherwise.</summary>
    private async Task<(AgencyFee Fee, bool AgencySide)?> LoadForPartyAsync(ActorContext actor, Guid feeId)
    {
        if (ClientSide(actor))
        {
            var ws = actor.Workspace;
            var f = await data.AgencyFees.SingleOrDefaultAsync(x => x.Id == feeId && x.ClientId == ws);
            if (f != null) return (f, false);
        }
        if (AgencySide(actor) && !actor.IsDelegated)
        {
            var f = await AgencyVisible(actor).SingleOrDefaultAsync(x => x.Id == feeId);
            if (f != null) return (f, true);
        }
        return null;
    }

    private static bool SideAllowed(ActorContext actor, bool agencySide) =>
        agencySide ? actor.HasHome(Permissions.PaymentConfirm) : actor.Has(Permissions.PaymentReport);

    /// <summary>Either party disputes a pending or reported fee from its own side (client: payment.report; agency: payment.confirm).</summary>
    public async Task<Result> DisputeAsync(ActorContext actor, Guid feeId, int revision, string? reason)
    {
        if (await LoadForPartyAsync(actor, feeId) is not { } loaded) return Result.NotFound();
        var (fee, agencySide) = loaded;
        var self = agencySide ? actor.Home : actor.Workspace;
        var other = agencySide ? fee.ClientId : fee.AgencyId;
        if (await MemberOfAsync(actor.UserId, other)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!SideAllowed(actor, agencySide)) return Result.Forbidden();
        if (fee.Revision != revision) return Result.Conflict("This fee changed. Review its current status.");
        AgencyFeeDispute dispute;
        try { dispute = AgencyFeeRules.OpenDispute(fee, self, actor.UserId, reason, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.AgencyFeeDisputes.Add(dispute);
        NotificationService.Workspace(data, other, NotificationKinds.AgencyFeeDisputed, $"An agency fee (“{fee.Title}”) was disputed.", fee.Id, Now);
        audit.Record(actor, AuditActions.AgencyFeeDisputed, nameof(AgencyFee), fee.Id, $"dispute={dispute.Id};from={dispute.OpenedFrom}");
        if (!await SaveAsync()) return Result.Conflict("This fee was updated at the same time. Review its current status.");
        return Result.Ok("Dispute opened. The fee stays open until it is resolved.");
    }

    /// <summary>The agency confirms receipt, or the party that opened the dispute withdraws it.</summary>
    public async Task<Result> ResolveDisputeAsync(ActorContext actor, Guid feeId, Guid disputeId, int revision, DisputeOutcome outcome, string? note)
    {
        if (await LoadForPartyAsync(actor, feeId) is not { } loaded) return Result.NotFound();
        var (fee, agencySide) = loaded;
        var self = agencySide ? actor.Home : actor.Workspace;
        var other = agencySide ? fee.ClientId : fee.AgencyId;
        if (await MemberOfAsync(actor.UserId, other)) return Result.Forbidden(PartnershipQueries.DualMessage);
        if (!SideAllowed(actor, agencySide)) return Result.Forbidden();
        if (outcome is not (DisputeOutcome.Received or DisputeOutcome.Withdrawn)) return Result.Invalid("Choose how the dispute ends.");
        var dispute = await data.AgencyFeeDisputes.SingleOrDefaultAsync(d => d.Id == disputeId && d.FeeId == fee.Id);
        if (dispute == null) return Result.NotFound();
        if (await data.AgencyFeeDisputeResolutions.AnyAsync(r => r.DisputeId == disputeId)) return Result.Conflict("This dispute was already resolved.");
        if (fee.Revision != revision) return Result.Conflict("This fee changed. Review its current status.");
        AgencyFeeDisputeResolution resolution;
        try { resolution = AgencyFeeRules.Resolve(fee, dispute, false, self, actor.UserId, outcome, note, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("This dispute was already resolved."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.AgencyFeeDisputeResolutions.Add(resolution);
        if (outcome == DisputeOutcome.Received)
        {
            var setAside = await SetAsideUntilAsync(fee.Id);
            foreach (var r in await data.AgencyFeeReports.Where(r => r.FeeId == fee.Id && r.CreatedUtc > setAside && !data.AgencyFeeDecisions.Any(d => d.ReportId == r.Id)).ToListAsync())
                data.AgencyFeeDecisions.Add(new AgencyFeeDecision
                {
                    ReportId = r.Id, Decision = PaymentDecision.Confirmed, Reason = "Confirmed when the dispute was resolved.",
                    DecidedByWorkspaceId = self, DecidedByUserId = actor.UserId, DecidedUtc = Now
                });
        }
        NotificationService.Workspace(data, other, NotificationKinds.AgencyFeeDisputeResolved, $"The dispute about the agency fee “{fee.Title}” was resolved.", fee.Id, Now);
        audit.Record(actor, AuditActions.AgencyFeeDisputeResolved, nameof(AgencyFee), fee.Id, $"dispute={dispute.Id};outcome={outcome}");
        if (!await SaveAsync()) return Result.Conflict("This dispute was resolved at the same time. Review the fee's current status.");
        return Result.Ok(outcome == DisputeOutcome.Received ? "Receipt confirmed. The dispute is resolved." : "Dispute withdrawn.");
    }

    /// <summary>A party asks Partnerly to review the open dispute (one case per dispute), optionally with private evidence.</summary>
    public async Task<Result<Guid>> EscalateAsync(ActorContext actor, Guid feeId, Guid disputeId, string? detail, IReadOnlyList<UploadInput>? evidence = null)
    {
        if (await LoadForPartyAsync(actor, feeId) is not { } loaded) return Result.NotFound();
        var (fee, agencySide) = loaded;
        var self = agencySide ? actor.Home : actor.Workspace;
        var other = agencySide ? fee.ClientId : fee.AgencyId;
        if (!SideAllowed(actor, agencySide)) return Result.Forbidden();
        var dispute = await data.AgencyFeeDisputes.AsNoTracking().SingleOrDefaultAsync(d => d.Id == disputeId && d.FeeId == fee.Id);
        if (dispute == null) return Result.NotFound();
        if (fee.Status != AgencyFeeStatus.Disputed || await data.AgencyFeeDisputeResolutions.AnyAsync(r => r.DisputeId == disputeId))
            return Result.Conflict("This dispute is already resolved.");
        var key = disputeId.ToString();
        if (await data.ModerationCases.AnyAsync(c => c.Kind == CaseKind.AgencyFeeDispute && c.SubjectId == key))
            return Result.Conflict("This dispute is already with the Partnerly team.");
        ModerationCase c;
        try
        {
            c = CaseRules.Open(CaseKind.AgencyFeeDispute, ReportCategory.PaymentIssue, detail, other, nameof(AgencyFeeDispute), key,
                $"Agency fee · {fee.Title}", actor.UserId, self, Now);
        }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        // The evidence belongs to the escalating party's own workspace (never the client when an agency member acts for it).
        var owner = actor.IsDelegated ? actor with { WorkspaceId = actor.Home } : actor;
        var (stored, fileError) = await files.StoreAllAsync(owner, evidence ?? []);
        if (fileError != null) return Result.Invalid(fileError);
        data.ModerationCases.Add(c);
        foreach (var file in stored)
        {
            data.Files.Add(file);
            data.ModerationEvidence.Add(new ModerationEvidence { CaseId = c.Id, FileId = file.Id, AddedByUserId = actor.UserId, AddedUtc = Now });
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id, $"case={c.Id};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        NotificationService.Workspace(data, other, NotificationKinds.AgencyFeeDisputed, $"The dispute about the agency fee “{fee.Title}” was sent to the Partnerly team.", fee.Id, Now);
        audit.Record(actor, AuditActions.AgencyFeeDisputeEscalated, nameof(AgencyFee), fee.Id, $"dispute={disputeId};case={c.Id};evidence={stored.Count}");
        if (!await files.SaveOrDiscardAsync(stored)) return Result.Conflict("This dispute is already with the Partnerly team.");
        return Result<Guid>.Ok(c.Id, "The Partnerly team will review this dispute.");
    }

    private async Task<DateTime> SetAsideUntilAsync(Guid feeId) =>
        await data.AgencyFeeDisputeResolutions.Where(r => r.Outcome == DisputeOutcome.ModeratedPending && data.AgencyFeeDisputes.Any(d => d.Id == r.DisputeId && d.FeeId == feeId))
            .Select(r => (DateTime?)r.ResolvedUtc).MaxAsync() ?? DateTime.MinValue;

    private Task<bool> MemberOfAsync(Guid userId, Guid workspace) =>
        data.Memberships.AnyAsync(m => m.UserId == userId && m.WorkspaceId == workspace && m.Status == MembershipStatus.Active);

    private async Task<bool> SaveAsync()
    {
        try
        {
            await data.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException) { return false; }
    }
}
