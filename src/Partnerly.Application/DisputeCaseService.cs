using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record DisputedReportDto(Guid Id, PaymentMethod Method, string Reference, DateOnly TransferredOn, string? Note, DateTime CreatedUtc,
    PaymentDecision? Decision, bool HasProof, string? ProofName);

/// <summary>What a moderator sees of an escalated payment or agency-fee dispute. Amounts are shown, never editable.</summary>
public sealed record DisputeSummaryDto(CaseKind Kind, string Record, string PayerName, string PayeeName, decimal Amount, string Currency, string Status,
    string OpenedBy, string Reason, DateTime OpenedUtc, bool Resolved, DisputeOutcome? Outcome, string? ResolutionNote, IReadOnlyList<DisputedReportDto> Reports,
    bool CaseHasEvidence);

/// <summary>
/// Staff resolution of escalated payment and agency-fee disputes (V4a D3). A moderator (PlatformAdmins + MFA) records a
/// new resolution: "resolved as paid" only with the exact transfer report accepted, a proof (the report's file or case
/// evidence) and a recorded reason; or "back to pending" with a reason. Nothing is edited: no amount, no payee decision is
/// written, the dispute's resolution and a moderation decision are new rows. Staff who belong to either party cannot decide.
/// Both parties are notified; completion stays blocked while the dispute is open (the obligation is not paid).
/// </summary>
public sealed class DisputeCaseService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly CaseService cases;
    private readonly FileService files;

    internal DisputeCaseService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, CaseService cases, FileService files)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.cases = cases;
        this.files = files;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<DisputeSummaryDto>> SummaryAsync(ActorContext actor, Guid caseId)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == caseId);
        if (c is not { IsDispute: true } || !Guid.TryParse(c.SubjectId, out var disputeId)) return Result.NotFound();
        var evidence = await data.ModerationEvidence.AnyAsync(e => e.CaseId == caseId);
        if (c.Kind == CaseKind.PaymentDispute)
        {
            var d = await data.PaymentDisputes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == disputeId);
            if (d == null) return Result.NotFound();
            var o = await data.Obligations.AsNoTracking().Where(x => x.Id == d.ObligationId).Select(x => new
            {
                x.Id, x.Kind, x.Amount, x.Currency, x.Status, x.PayerId, x.PayeeId, Title = x.Collaboration.Proposal.Campaign.Title,
                Payer = data.Workspaces.Where(w => w.Id == x.PayerId).Select(w => w.Name).First(), Payee = data.Workspaces.Where(w => w.Id == x.PayeeId).Select(w => w.Name).First()
            }).SingleAsync();
            var res = await data.DisputeResolutions.AsNoTracking().SingleOrDefaultAsync(r => r.DisputeId == disputeId);
            var reports = await data.PaymentReports.AsNoTracking().Where(r => r.ObligationId == o.Id).OrderBy(r => r.CreatedUtc)
                .Select(r => new DisputedReportDto(r.Id, r.Method, r.Reference, r.TransferredOn, r.Note, r.CreatedUtc,
                    data.PaymentDecisions.Where(x => x.ReportId == r.Id).Select(x => (PaymentDecision?)x.Decision).FirstOrDefault(),
                    r.ProofFileId != null, r.ProofFile != null ? r.ProofFile.FileName : null)).ToListAsync();
            return new DisputeSummaryDto(c.Kind, $"{o.Title} · {(o.Kind == ObligationKind.Deposit ? "Deposit" : "Balance")}", o.Payer, o.Payee, o.Amount, o.Currency,
                o.Status.ToString(), o.PayerId == d.OpenedByWorkspaceId ? o.Payer : o.Payee, d.Reason, d.CreatedUtc, res != null, res?.Outcome, res?.Note, reports, evidence);
        }
        var fd = await data.AgencyFeeDisputes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == disputeId);
        if (fd == null) return Result.NotFound();
        var fee = await data.AgencyFees.AsNoTracking().Where(x => x.Id == fd.FeeId).Select(x => new
        {
            x.Id, x.Title, x.Amount, x.Currency, x.Status, x.AgencyId, x.ClientId,
            Agency = data.Workspaces.Where(w => w.Id == x.AgencyId).Select(w => w.Name).First(), Client = data.Workspaces.Where(w => w.Id == x.ClientId).Select(w => w.Name).First()
        }).SingleAsync();
        var fres = await data.AgencyFeeDisputeResolutions.AsNoTracking().SingleOrDefaultAsync(r => r.DisputeId == disputeId);
        var feeReports = await data.AgencyFeeReports.AsNoTracking().Where(r => r.FeeId == fee.Id).OrderBy(r => r.CreatedUtc)
            .Select(r => new DisputedReportDto(r.Id, r.Method, r.Reference, r.TransferredOn, r.Note, r.CreatedUtc,
                data.AgencyFeeDecisions.Where(x => x.ReportId == r.Id).Select(x => (PaymentDecision?)x.Decision).FirstOrDefault(), false, null)).ToListAsync();
        return new DisputeSummaryDto(c.Kind, $"Agency fee · {fee.Title}", fee.Client, fee.Agency, fee.Amount, fee.Currency, fee.Status.ToString(),
            fd.OpenedByWorkspaceId == fee.AgencyId ? fee.Agency : fee.Client, fd.Reason, fd.CreatedUtc, fres != null, fres?.Outcome, fres?.Note, feeReports, evidence);
    }

    /// <summary>
    /// Ends the escalated dispute: <see cref="CaseOutcome.ResolvedAsPaid"/> (accepted report + proof + reason),
    /// <see cref="CaseOutcome.BackToPending"/> (reason), or <see cref="CaseOutcome.Dismissed"/> (no intervention; the parties
    /// keep resolving it themselves).
    /// </summary>
    public async Task<Result> ResolveAsync(ActorContext actor, Guid caseId, CaseOutcome outcome, string? reason, Guid? acceptedReportId, int revision)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.SingleOrDefaultAsync(x => x.Id == caseId);
        if (c is not { IsDispute: true } || !Guid.TryParse(c.SubjectId, out var disputeId)) return Result.NotFound();
        if (await cases.ConflictedAsync(actor.UserId, c)) return Result.Forbidden(CaseService.ConflictMessage);
        if (c.Revision != revision) return Result.Conflict(CaseService.StaleMessage);
        if (outcome is not (CaseOutcome.ResolvedAsPaid or CaseOutcome.BackToPending or CaseOutcome.Dismissed)) return Result.Invalid("Choose a decision that fits this case.");
        var evidence = await data.ModerationEvidence.AnyAsync(e => e.CaseId == caseId);
        ModerationDecision decision;
        try
        {
            if (outcome != CaseOutcome.Dismissed)
            {
                var paid = outcome == CaseOutcome.ResolvedAsPaid;
                if (c.Kind == CaseKind.PaymentDispute) await ModeratePaymentAsync(actor, c, disputeId, paid, reason, acceptedReportId, evidence);
                else await ModerateFeeAsync(actor, c, disputeId, paid, reason, acceptedReportId, evidence);
            }
            decision = CaseRules.Decide(c, actor.UserId, outcome, reason, Now);
        }
        catch (StaleVersionException) { return Result.Conflict("The parties already resolved this dispute. Dismiss the case instead."); }
        catch (WorkflowException e) { return Result.Invalid(e.Message); }
        data.ModerationDecisions.Add(decision);
        cases.NotifyReporter(c, outcome switch
        {
            CaseOutcome.ResolvedAsPaid => "was resolved: the payment is marked as paid",
            CaseOutcome.BackToPending => "was resolved: the payment is back to pending",
            _ => "was reviewed; Partnerly did not intervene"
        });
        audit.Record(actor, AuditActions.CaseDecided, nameof(ModerationCase), c.Id,
            $"outcome={CaseService.Snake(outcome)};decision={decision.Id};dispute={disputeId}{(acceptedReportId is { } r && outcome == CaseOutcome.ResolvedAsPaid ? $";accepted_report={r}" : "")}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict("The payment or the case changed at the same time. Reload and try again."); }
        catch (DbUpdateException) { return Result.Conflict("The parties already resolved this dispute. Dismiss the case instead."); }
        return Result.Ok("The resolution was recorded and both parties were notified.");
    }

    private async Task ModeratePaymentAsync(ActorContext actor, ModerationCase c, Guid disputeId, bool paid, string? reason, Guid? acceptedReportId, bool evidence)
    {
        var dispute = await data.PaymentDisputes.SingleOrDefaultAsync(d => d.Id == disputeId) ?? throw new WorkflowException("The dispute no longer exists.");
        var o = await data.Obligations.Include(x => x.Collaboration).ThenInclude(x => x.Proposal).ThenInclude(p => p.Campaign).SingleAsync(x => x.Id == dispute.ObligationId);
        var resolved = await data.DisputeResolutions.AnyAsync(r => r.DisputeId == disputeId);
        var report = acceptedReportId is { } id ? await data.PaymentReports.SingleOrDefaultAsync(r => r.Id == id && r.ObligationId == o.Id) : null;
        var resolution = PaymentRules.Moderate(o, dispute, resolved, actor.UserId, c.Id, paid, reason, report, evidence, Now);
        data.DisputeResolutions.Add(resolution);
        var text = $"{o.Collaboration.Proposal.Campaign.Title}: Partnerly moderation resolved a payment dispute.";
        PartnershipQueries.Notify(data, o.PayerId, o.CollaborationId, NotificationKinds.PaymentDisputeResolved, text);
        PartnershipQueries.Notify(data, o.PayeeId, o.CollaborationId, NotificationKinds.PaymentDisputeResolved, text);
        audit.Record(actor, AuditActions.PaymentDisputeResolved, nameof(PaymentObligation), o.Id,
            $"dispute={disputeId};outcome={resolution.Outcome};case={c.Id}{(resolution.AcceptedReportId is { } r ? $";accepted_report={r}" : "")}");
    }

    private async Task ModerateFeeAsync(ActorContext actor, ModerationCase c, Guid disputeId, bool paid, string? reason, Guid? acceptedReportId, bool evidence)
    {
        var dispute = await data.AgencyFeeDisputes.SingleOrDefaultAsync(d => d.Id == disputeId) ?? throw new WorkflowException("The dispute no longer exists.");
        var fee = await data.AgencyFees.SingleAsync(f => f.Id == dispute.FeeId);
        var resolved = await data.AgencyFeeDisputeResolutions.AnyAsync(r => r.DisputeId == disputeId);
        var report = acceptedReportId is { } id ? await data.AgencyFeeReports.SingleOrDefaultAsync(r => r.Id == id && r.FeeId == fee.Id) : null;
        var resolution = AgencyFeeRules.Moderate(fee, dispute, resolved, actor.UserId, c.Id, paid, reason, report, evidence, Now);
        data.AgencyFeeDisputeResolutions.Add(resolution);
        var text = $"Partnerly moderation resolved the dispute about the agency fee “{fee.Title}”.";
        NotificationService.Workspace(data, fee.ClientId, NotificationKinds.AgencyFeeDisputeResolved, text, fee.Id, Now);
        NotificationService.Workspace(data, fee.AgencyId, NotificationKinds.AgencyFeeDisputeResolved, text, fee.Id, Now);
        audit.Record(actor, AuditActions.AgencyFeeDisputeResolved, nameof(AgencyFee), fee.Id,
            $"dispute={disputeId};outcome={resolution.Outcome};case={c.Id}{(resolution.AcceptedReportId is { } r ? $";accepted_report={r}" : "")}");
    }

    /// <summary>A payment proof attached to a report of the disputed obligation: staff only, audited.</summary>
    public async Task<Result<FileDownload>> ProofAsync(ActorContext actor, Guid caseId, Guid reportId)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == caseId);
        if (c is not { Kind: CaseKind.PaymentDispute } || !Guid.TryParse(c.SubjectId, out var disputeId)) return Result.NotFound();
        var fileId = await data.PaymentReports.Where(r => r.Id == reportId && data.PaymentDisputes.Any(d => d.Id == disputeId && d.ObligationId == r.ObligationId))
            .Select(r => r.ProofFileId).SingleOrDefaultAsync();
        if (fileId is not { } id) return Result.NotFound();
        return await files.OpenAsync(actor, id, $"case={caseId};payment_report={reportId}");
    }
}
