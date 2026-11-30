using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record AgencyFeeReportDto(Guid Id, PaymentMethod Method, string Reference, DateOnly TransferredOn, string? Note, DateTime CreatedUtc,
    PaymentDecision? Decision, string? Reason, DateTime? DecidedUtc);

/// <summary>One agency fee as the viewer may act on it (client side: report; agency side: confirm, reject, cancel).</summary>
public sealed record AgencyFeeDto(Guid Id, Guid MandateId, string AgencyName, string ClientName, AgencyFeeKind Kind, string Title, decimal Amount,
    string Currency, DateOnly DueOn, AgencyFeeStatus Status, int Revision, DateTime CreatedUtc, bool Late, IReadOnlyList<AgencyFeeReportDto> Reports,
    bool CanReport, bool CanDecide, bool CanCancel)
{
    public AgencyFeeReportDto? OpenReport => Reports.FirstOrDefault(r => r.Decision == null);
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

    internal AgencyFeeService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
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
        var canReport = !agencySide && actor.Has(Permissions.PaymentReport);
        var canConfirm = agencySide && actor.HasHome(Permissions.PaymentConfirm);
        var canManage = agencySide && actor.HasHome(Permissions.AgencyFeeManage);
        var today = Today;
        return rows.Select(r =>
        {
            var f = r.Fee;
            var history = reports.Where(x => x.FeeId == f.Id).Select(x =>
            {
                decisions.TryGetValue(x.Id, out var d);
                return new AgencyFeeReportDto(x.Id, x.Method, x.Reference, x.TransferredOn, x.Note, x.CreatedUtc, d?.Decision, d?.Reason, d?.DecidedUtc);
            }).ToList();
            return new AgencyFeeDto(f.Id, f.MandateId, r.Agency, r.Client, f.Kind, f.Title, f.Amount, f.Currency, f.DueOn, f.Status, f.Revision, f.CreatedUtc,
                f.DueOn < today && f.Status == AgencyFeeStatus.Pending, history,
                CanReport: canReport && f.Status == AgencyFeeStatus.Pending,
                CanDecide: canConfirm && f.Status == AgencyFeeStatus.Reported,
                CanCancel: canManage && f.Status == AgencyFeeStatus.Pending);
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
        try { report = AgencyFeeRules.Report(fee, ws, actor.UserId, new TransferDetails(request.Method, request.Reference, request.TransferredOn, request.Note), Today, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.AgencyFeeReports.Add(report);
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
