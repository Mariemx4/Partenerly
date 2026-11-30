using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record ReportTarget(CaseKind Kind, string SubjectId, string Label, string? SubjectName);
public sealed record ReportRequest(CaseKind Kind, string SubjectId, ReportCategory Category, string? Detail);
public sealed record MyCaseRow(Guid Id, CaseKind Kind, string Label, CaseStatus Status, DateTime CreatedUtc);
public sealed record CaseDecisionDto(CaseOutcome Outcome, string Reason, DateTime CreatedUtc, string? StaffEmail);
public sealed record MyCaseDetails(Guid Id, CaseKind Kind, ReportCategory? Category, string Label, string Detail, CaseStatus Status, DateTime CreatedUtc,
    IReadOnlyList<CaseDecisionDto> Decisions, IReadOnlyList<string> EvidenceNames);
public sealed record QueueRow(Guid Id, CaseKind Kind, string Label, string? SubjectName, CaseStatus Status, string? Assignee, DateTime CreatedUtc);
public sealed record QueuePage(IReadOnlyList<QueueRow> Rows, CaseKind? Kind, CaseStatus? Status, int Open, int InReview, int Disputes, int Verifications);
public sealed record StaffMember(Guid UserId, string Email);
public sealed record EvidenceDto(Guid FileId, string FileName, FileKind Kind, long SizeBytes);
public sealed record NoteDto(string Author, string Text, DateTime CreatedUtc);
public sealed record CaseDetails(Guid Id, CaseKind Kind, ReportCategory? Category, string Label, string Detail, Guid? SubjectWorkspaceId, string? SubjectName,
    bool SubjectPublic, WorkspaceStatus? SubjectStatus, string ReporterEmail, string? ReporterWorkspace, CaseStatus Status, Guid? AssigneeUserId, string? AssigneeEmail,
    DateTime CreatedUtc, int Revision, IReadOnlyList<EvidenceDto> Evidence, IReadOnlyList<NoteDto> Notes, IReadOnlyList<CaseDecisionDto> Decisions,
    IReadOnlyList<StaffMember> Staff, bool Conflicted, string? SubjectType, string? SubjectId);

/// <summary>
/// Reports and the moderation queue (V4a D2). Members with case.report report a profile, campaign, message,
/// collaboration or agency they can see (anything else is 404), with private evidence files. Reporters see only their own
/// reports and the decisions' reasons, never staff notes. Platform staff (PlatformAdmins + MFA, checked again here) work
/// the queue: assignment, internal notes, decisions. Staff who are members of a workspace involved in a case may read it
/// but not take or decide it. Notes, decisions and evidence are append-only; a case keeps its reporter and subject.
/// </summary>
public sealed class CaseService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileService files;

    internal CaseService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, FileService files)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.files = files;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static readonly CaseKind[] ReportKinds = [CaseKind.ProfileReport, CaseKind.CampaignReport, CaseKind.MessageReport, CaseKind.CollaborationReport, CaseKind.AgencyReport];

    // ---------------------------------------------------------------- members: reporting

    /// <summary>What the report form is about, if the actor can see it (404 otherwise; your own records cannot be reported).</summary>
    public async Task<Result<ReportTarget>> TargetAsync(ActorContext actor, CaseKind kind, string? subjectId)
    {
        if (!actor.Has(Permissions.CaseReport)) return Result.Forbidden();
        var target = await ResolveAsync(actor, kind, subjectId);
        return target == null ? Result.NotFound() : new ReportTarget(target.Value.Kind, target.Value.SubjectId, target.Value.Label, target.Value.SubjectName);
    }

    public async Task<Result<Guid>> ReportAsync(ActorContext actor, ReportRequest request, IReadOnlyList<UploadInput> evidence)
    {
        if (!actor.Has(Permissions.CaseReport)) return Result.Forbidden();
        var target = await ResolveAsync(actor, request.Kind, request.SubjectId);
        if (target == null) return Result.NotFound();
        var t = target.Value;
        var since = Now.AddDays(-1);
        if (await data.ModerationCases.CountAsync(c => c.ReporterUserId == actor.UserId && c.CreatedUtc >= since) >= CaseRules.ReportsPerDay)
            return Result.Conflict("You have sent the maximum number of reports for today. Try again tomorrow.");
        if (await data.ModerationCases.AnyAsync(c => c.ReporterUserId == actor.UserId && c.Kind == t.Kind && c.SubjectType == t.SubjectType && c.SubjectId == t.SubjectId
                && (c.Status == CaseStatus.Open || c.Status == CaseStatus.InReview)))
            return Result.Conflict("You already reported this. We will tell you when it has been reviewed.");
        ModerationCase report;
        try
        {
            report = CaseRules.Report(t.Kind, request.Category, request.Detail, t.SubjectWorkspace, t.SubjectType, t.SubjectId, t.Label, actor.UserId, actor.Workspace, Now);
        }
        catch (WorkflowException e) { return Result.Invalid(e.Message); }
        var (stored, error) = await files.StoreAllAsync(actor, evidence);
        if (error != null) return Result.Invalid(error);
        data.ModerationCases.Add(report);
        foreach (var file in stored)
        {
            data.Files.Add(file);
            data.ModerationEvidence.Add(new ModerationEvidence { CaseId = report.Id, FileId = file.Id, AddedByUserId = actor.UserId, AddedUtc = Now });
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), file.Id, $"case={report.Id};kind={file.Kind};bytes={file.SizeBytes};sha256={file.Sha256[..16]}");
        }
        audit.Record(actor, AuditActions.CaseReported, nameof(ModerationCase), report.Id, $"kind={Snake(report.Kind)};category={Snake(request.Category)};evidence={stored.Count}");
        if (!await files.SaveOrDiscardAsync(stored)) return Result.Conflict("The report could not be saved. Try again.");
        return Result<Guid>.Ok(report.Id, "Thank you. Your report was sent to the Partnerly team.");
    }

    /// <summary>The actor's own reports (never anyone else's).</summary>
    public async Task<Result<IReadOnlyList<MyCaseRow>>> MineAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        return await data.ModerationCases.AsNoTracking().Where(c => c.ReporterUserId == actor.UserId && c.Kind != CaseKind.Verification)
            .OrderByDescending(c => c.CreatedUtc).Take(200)
            .Select(c => new MyCaseRow(c.Id, c.Kind, c.SubjectLabel, c.Status, c.CreatedUtc)).ToListAsync();
    }

    /// <summary>One of the actor's own reports: status and the decisions' reasons. No staff notes, no staff names. Others: 404.</summary>
    public async Task<Result<MyCaseDetails>> MyCaseAsync(ActorContext actor, Guid id)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await data.ModerationCases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.ReporterUserId == actor.UserId);
        if (c == null) return Result.NotFound();
        var decisions = await data.ModerationDecisions.AsNoTracking().Where(d => d.CaseId == id).OrderBy(d => d.CreatedUtc)
            .Select(d => new CaseDecisionDto(d.Outcome, d.Reason, d.CreatedUtc, null)).ToListAsync();
        var evidence = await data.ModerationEvidence.AsNoTracking().Where(e => e.CaseId == id).Select(e => e.File.FileName).ToListAsync();
        return new MyCaseDetails(c.Id, c.Kind, c.Category, c.SubjectLabel, c.Detail, c.Status, c.CreatedUtc, decisions, evidence);
    }

    private readonly record struct Target(CaseKind Kind, Guid? SubjectWorkspace, string SubjectType, string SubjectId, string Label, string? SubjectName);

    private async Task<Target?> ResolveAsync(ActorContext actor, CaseKind kind, string? subjectId)
    {
        var ws = actor.Workspace;
        switch (kind)
        {
            case CaseKind.ProfileReport or CaseKind.AgencyReport when Guid.TryParse(subjectId, out var id) && id != ws:
            {
                var w = await data.Workspaces.AsNoTracking().Where(x => x.Id == id
                        && ((x.Listed && !x.HiddenByModerator && x.Status == WorkspaceStatus.Active)
                            || data.Proposals.Any(p => (p.CreatorId == ws && p.Campaign.OwnerId == x.Id) || (p.CreatorId == x.Id && p.Campaign.OwnerId == ws))
                            || data.Mandates.Any(m => (m.AgencyId == x.Id && m.ClientId == ws) || (m.AgencyId == ws && m.ClientId == x.Id))))
                    .Select(x => new { x.Id, x.Name, x.Type }).SingleOrDefaultAsync();
                if (w == null) return null;
                var k = w.Type == WorkspaceType.Agency ? CaseKind.AgencyReport : CaseKind.ProfileReport;
                return new Target(k, w.Id, nameof(Workspace), w.Id.ToString(), w.Name, w.Name);
            }
            case CaseKind.CampaignReport when Guid.TryParse(subjectId, out var id):
            {
                var today = DateOnly.FromDateTime(Now);
                var c = await data.Campaigns.AsNoTracking().Where(x => x.Id == id && x.OwnerId != ws && !x.IsDraft
                        && ((x.IsOpen && x.Deadline >= today) || PartnershipQueries.VisibleTo(data, ws).Any(p => p.CampaignId == x.Id)))
                    .Select(x => new { x.Id, x.Title, x.OwnerId, Owner = x.Owner.Name }).SingleOrDefaultAsync();
                return c == null ? null : new Target(kind, c.OwnerId, nameof(Campaign), c.Id.ToString(), c.Title, c.Owner);
            }
            case CaseKind.MessageReport when long.TryParse(subjectId, out var id):
            {
                var m = await data.Messages.AsNoTracking().Where(x => x.Id == id && x.SenderId != ws && PartnershipQueries.VisibleTo(data, ws).Any(p => p.Id == x.ProposalId))
                    .Select(x => new { x.Id, x.SenderId, Sender = x.Sender.Name, Title = data.Proposals.Where(p => p.Id == x.ProposalId).Select(p => p.Campaign.Title).Single() })
                    .SingleOrDefaultAsync();
                if (m == null || !actor.Has(Permissions.MessageRead)) return null;
                return new Target(kind, m.SenderId, "Message", m.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Message from {m.Sender} · {m.Title}", m.Sender);
            }
            case CaseKind.CollaborationReport or CaseKind.CancellationConflict when Guid.TryParse(subjectId, out var id):
            {
                if (kind == CaseKind.CancellationConflict && !await data.CancellationRequests.AnyAsync(r => r.CollaborationId == id
                    && (!data.CancellationDecisions.Any(d => d.RequestId == r.Id) || data.CancellationDecisions.Any(d => d.RequestId == r.Id && d.Answer == CancellationAnswer.Declined))))
                    return null;
                var c = await CollaborationQueries.VisibleTo(data, ws).AsNoTracking().Where(x => x.Id == id)
                    .Select(x => new { x.Id, x.OwnerId, x.CreatorId, Owner = x.Owner.Name, Creator = x.Creator.Name, x.Proposal.Campaign.Title }).SingleOrDefaultAsync();
                if (c == null) return null;
                var other = c.OwnerId == ws ? (c.CreatorId, c.Creator) : (c.OwnerId, c.Owner);
                return new Target(kind, other.Item1, nameof(Collaboration), c.Id.ToString(), $"{c.Title} · {other.Item2}", other.Item2);
            }
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- staff: queue and decisions

    public async Task<Result<QueuePage>> QueueAsync(ActorContext actor, CaseKind? kind, CaseStatus? status)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        kind = kind is { } k && Enum.IsDefined(k) ? k : null;
        status = status is { } s && Enum.IsDefined(s) ? s : null;
        var q = data.ModerationCases.AsNoTracking();
        if (kind != null) q = q.Where(c => c.Kind == kind);
        if (status != null) q = q.Where(c => c.Status == status);
        var rows = await q.OrderBy(c => c.Status == CaseStatus.Resolved || c.Status == CaseStatus.Dismissed).ThenByDescending(c => c.CreatedUtc).Take(300)
            .Select(c => new QueueRow(c.Id, c.Kind, c.SubjectLabel, data.Workspaces.Where(w => w.Id == c.SubjectWorkspaceId).Select(w => w.Name).FirstOrDefault(),
                c.Status, data.Accounts.Where(a => a.Id == c.AssigneeUserId).Select(a => a.Email).FirstOrDefault(), c.CreatedUtc))
            .ToListAsync();
        var all = data.ModerationCases.AsNoTracking();
        return new QueuePage(rows, kind, status,
            await all.CountAsync(c => c.Status == CaseStatus.Open), await all.CountAsync(c => c.Status == CaseStatus.InReview),
            await all.CountAsync(c => (c.Kind == CaseKind.PaymentDispute || c.Kind == CaseKind.AgencyFeeDispute) && (c.Status == CaseStatus.Open || c.Status == CaseStatus.InReview)),
            await all.CountAsync(c => c.Kind == CaseKind.Verification && (c.Status == CaseStatus.Open || c.Status == CaseStatus.InReview)));
    }

    public async Task<Result<CaseDetails>> CaseAsync(ActorContext actor, Guid id)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (c == null) return Result.NotFound();
        var subject = c.SubjectWorkspaceId == null ? null
            : await data.Workspaces.AsNoTracking().Where(w => w.Id == c.SubjectWorkspaceId).Select(w => new { w.Name, w.Listed, w.HiddenByModerator, w.Status }).SingleOrDefaultAsync();
        var reporter = await data.Accounts.Where(a => a.Id == c.ReporterUserId).Select(a => a.Email).SingleOrDefaultAsync() ?? "—";
        var reporterWs = c.ReporterWorkspaceId == null ? null : await data.Workspaces.Where(w => w.Id == c.ReporterWorkspaceId).Select(w => w.Name).SingleOrDefaultAsync();
        var assignee = c.AssigneeUserId == null ? null : await data.Accounts.Where(a => a.Id == c.AssigneeUserId).Select(a => a.Email).SingleOrDefaultAsync();
        var evidence = await data.ModerationEvidence.AsNoTracking().Where(e => e.CaseId == id).OrderBy(e => e.AddedUtc)
            .Select(e => new EvidenceDto(e.FileId, e.File.FileName, e.File.Kind, e.File.SizeBytes)).ToListAsync();
        var notes = await (from n in data.ModerationNotes.AsNoTracking()
                           where n.CaseId == id
                           orderby n.CreatedUtc
                           select new NoteDto(data.Accounts.Where(a => a.Id == n.AuthorUserId).Select(a => a.Email).FirstOrDefault() ?? "—", n.Text, n.CreatedUtc)).ToListAsync();
        var decisions = await (from d in data.ModerationDecisions.AsNoTracking()
                               where d.CaseId == id
                               orderby d.CreatedUtc
                               select new CaseDecisionDto(d.Outcome, d.Reason, d.CreatedUtc, data.Accounts.Where(a => a.Id == d.StaffUserId).Select(a => a.Email).FirstOrDefault())).ToListAsync();
        var staff = await (from a in data.PlatformAdmins.AsNoTracking()
                           where a.Active
                           join u in data.Accounts on a.UserId equals u.Id
                           orderby u.Email
                           select new StaffMember(a.UserId, u.Email ?? "—")).ToListAsync();
        return new CaseDetails(c.Id, c.Kind, c.Category, c.SubjectLabel, c.Detail, c.SubjectWorkspaceId, subject?.Name,
            subject is { Listed: true, HiddenByModerator: false, Status: WorkspaceStatus.Active }, subject?.Status, reporter, reporterWs, c.Status,
            c.AssigneeUserId, assignee, c.CreatedUtc, c.Revision, evidence, notes, decisions, staff, await ConflictedAsync(actor.UserId, c), c.SubjectType, c.SubjectId);
    }

    /// <summary>Assigns the case to a staff member (or clears it). Taking a case moves it to "in review".</summary>
    public async Task<Result> AssignAsync(ActorContext actor, Guid id, Guid? staffUserId, int revision)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.SingleOrDefaultAsync(x => x.Id == id);
        if (c == null) return Result.NotFound();
        if (c.Revision != revision) return Result.Conflict(StaleMessage);
        if (staffUserId is { } target)
        {
            if (!await data.PlatformAdmins.AnyAsync(a => a.UserId == target && a.Active)) return Result.Invalid("Choose a member of the platform team.");
            if (await ConflictedAsync(target, c)) return Result.Forbidden("This staff member belongs to a workspace involved in the case.");
        }
        try { c.Assign(staffUserId, Now); }
        catch (WorkflowException e) { return Result.Invalid(e.Message); }
        audit.Record(actor, AuditActions.CaseAssigned, nameof(ModerationCase), c.Id, staffUserId is { } u ? $"assignee={u}" : "assignee=none");
        return await SaveAsync(staffUserId == null ? "The case is unassigned." : "The case is assigned.");
    }

    /// <summary>An internal staff note (never shown to the reporter or the subject).</summary>
    public async Task<Result> NoteAsync(ActorContext actor, Guid id, string? text)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (c == null) return Result.NotFound();
        ModerationNote note;
        try { note = CaseRules.Note(c, actor.UserId, text, Now); }
        catch (WorkflowException e) { return Result.Invalid(e.Message); }
        data.ModerationNotes.Add(note);
        audit.Record(actor, AuditActions.CaseNoteAdded, nameof(ModerationCase), c.Id, $"note={note.Id}");
        await data.SaveChangesAsync();
        return Result.Ok("Note added.");
    }

    /// <summary>
    /// Decides a report case: Resolved (action taken) or Dismissed, with the reason the reporter sees. The reporter is
    /// notified of the outcome; the reported workspace, only when action was taken, and never of who reported it.
    /// Verification and dispute cases have their own decision flows.
    /// </summary>
    public async Task<Result> DecideReportAsync(ActorContext actor, Guid id, CaseOutcome outcome, string? reason, int revision)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.SingleOrDefaultAsync(x => x.Id == id);
        if (c == null) return Result.NotFound();
        if (!c.IsReport) return Result.Invalid("Decide this case with its own form.");
        if (await ConflictedAsync(actor.UserId, c)) return Result.Forbidden(ConflictMessage);
        if (c.Revision != revision) return Result.Conflict(StaleMessage);
        ModerationDecision decision;
        try { decision = CaseRules.Decide(c, actor.UserId, outcome, reason, Now); }
        catch (WorkflowException e) { return Result.Invalid(e.Message); }
        data.ModerationDecisions.Add(decision);
        NotifyReporter(c, outcome == CaseOutcome.Resolved ? "was reviewed and action was taken" : "was reviewed; no action was needed");
        if (outcome == CaseOutcome.Resolved && c.SubjectWorkspaceId is { } subject)
            NotificationService.Workspace(data, subject, NotificationKinds.CaseDecision, $"Partnerly moderation took a decision about your workspace: {decision.Reason}", null, Now);
        audit.Record(actor, AuditActions.CaseDecided, nameof(ModerationCase), c.Id, $"outcome={Snake(outcome)};decision={decision.Id}");
        return await SaveAsync("The decision was recorded.");
    }

    /// <summary>A private evidence file of a case: platform staff only, audited. Nobody else, including the subject, can open it.</summary>
    public async Task<Result<FileDownload>> EvidenceAsync(ActorContext actor, Guid caseId, Guid fileId)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        if (!await data.ModerationEvidence.AnyAsync(e => e.CaseId == caseId && e.FileId == fileId)) return Result.NotFound();
        return await files.OpenAsync(actor, fileId, $"case={caseId};source=evidence");
    }

    // ---------------------------------------------------------------- shared helpers (also used by D3/D4 flows)

    internal const string StaleMessage = "Someone else changed this case. Reload it and try again.";
    internal const string ConflictMessage = "You belong to a workspace involved in this case, so another team member must decide it.";

    /// <summary>The staff member is an active member of the subject's or the reporter's workspace (or a party of the disputed record).</summary>
    internal async Task<bool> ConflictedAsync(Guid staffUserId, ModerationCase c)
    {
        var involved = new List<Guid>();
        if (c.SubjectWorkspaceId is { } s) involved.Add(s);
        if (c.ReporterWorkspaceId is { } r) involved.Add(r);
        return involved.Count > 0 && await data.Memberships.AnyAsync(m => m.UserId == staffUserId && m.Status == MembershipStatus.Active && involved.Contains(m.WorkspaceId));
    }

    internal void NotifyReporter(ModerationCase c, string what)
    {
        if (c.ReporterWorkspaceId is not { } ws) return;
        NotificationService.Workspace(data, ws, NotificationKinds.CaseOutcome, $"Your report about “{c.SubjectLabel}” {what}.", c.Id, Now, c.ReporterUserId);
    }

    private async Task<Result> SaveAsync(string message)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict(StaleMessage); }
        return Result.Ok(message);
    }

    internal static string Snake<T>(T value) where T : struct, Enum =>
        string.Concat(value.ToString().Select((ch, i) => i > 0 && char.IsUpper(ch) ? "_" + char.ToLowerInvariant(ch) : char.ToLowerInvariant(ch).ToString()));
}
