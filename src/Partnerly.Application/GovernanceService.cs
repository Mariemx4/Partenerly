using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record StaffMandate(string ClientName, WorkspaceType Type, DateTime StartsUtc, DateTime? EndsUtc);
public sealed record StaffWorkspace(Guid Id, string Name, WorkspaceType Type, WorkspaceStatus Status, VerificationStatus Verification, int Revision, int ActiveMandates)
{
    public IReadOnlyList<StaffMandate> Mandates { get; init; } = [];
}
public sealed record StaffAccount(Guid Id, string Email, bool Confirmed, bool Mfa, bool Suspended, int Revision, IReadOnlyList<StaffWorkspace> Workspaces);
public sealed record AuditRow(long Id, Guid? Actor, Guid? Workspace, string Action, string EntityType, string? EntityId, DateTime At);
public sealed record AuditFilter(Guid? Actor = null, Guid? Workspace = null, string? Action = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>Staff governance. No commercial actions and no general browsing of private business content.</summary>
public sealed class GovernanceService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly FileService files;
    private readonly CaseService cases;
    private readonly IStaffAccountSecurity security;
    internal GovernanceService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, FileService files, CaseService cases, IStaffAccountSecurity security)
    { this.data = data; this.clock = clock; this.audit = audit; this.files = files; this.cases = cases; this.security = security; }
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<bool> UserSuspendedAsync(Guid id) => data.UserAccessStates.AnyAsync(u => u.UserId == id && (u.Suspended || u.DeletedUtc != null));

    public async Task<Result<IReadOnlyList<StaffAccount>>> AccountsAsync(ActorContext actor, string? query, bool? suspended = null)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var q = data.Accounts;
        var term = query?.Trim();
        if (term is { Length: > 100 }) term = term[..100];
        if (!string.IsNullOrEmpty(term)) q = q.Where(u => u.Email != null && u.Email.ToLower().Contains(term.ToLower()));
        if (suspended != null) q = q.Where(u => data.UserAccessStates.Any(s => s.UserId == u.Id && s.Suspended) == suspended);
        var users = await q.OrderBy(u => u.Email).Take(200).ToListAsync();
        var rows = new List<StaffAccount>();
        foreach (var u in users)
        {
            var state = await data.UserAccessStates.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == u.Id);
            var ids = data.Memberships.Where(m => m.UserId == u.Id && m.Status == MembershipStatus.Active).Select(m => m.WorkspaceId);
            rows.Add(new(u.Id, u.Email ?? "", u.EmailConfirmed, u.TwoFactorEnabled, state?.Suspended ?? false, state?.Revision ?? 0,
                await Workspaces(data.Workspaces.Where(w => ids.Contains(w.Id))).ToListAsync()));
        }
        return rows;
    }

    private IQueryable<StaffWorkspace> Workspaces(IQueryable<Workspace> q) => q.OrderBy(w => w.Name).Select(w => new StaffWorkspace(w.Id, w.Name, w.Type, w.Status, w.Verification, w.GovernanceRevision,
        data.Mandates.Count(m => m.AgencyId == w.Id && m.Status == MandateStatus.Active && data.MandateVersions.Any(v => v.Id == m.ActiveVersionId && v.StartsUtc <= Now && (v.EndsUtc == null || v.EndsUtc > Now)))));

    public async Task<Result<IReadOnlyList<StaffWorkspace>>> AgenciesAsync(ActorContext actor)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var rows = await Workspaces(data.Workspaces.AsNoTracking().Where(w => w.Type == WorkspaceType.Agency)).ToListAsync();
        for (var i = 0; i < rows.Count; i++)
        {
            var id = rows[i].Id;
            var mandates = await (from m in data.Mandates.AsNoTracking()
                join v in data.MandateVersions on m.ActiveVersionId equals v.Id
                where m.AgencyId == id && m.Status == MandateStatus.Active && v.StartsUtc <= Now && (v.EndsUtc == null || v.EndsUtc > Now)
                orderby m.Client.Name
                select new StaffMandate(m.Client.Name, m.ClientType, v.StartsUtc, v.EndsUtc)).ToListAsync();
            rows[i] = rows[i] with { Mandates = mandates };
        }
        return rows;
    }

    public async Task<Result> SuspendUserAsync(ActorContext actor, Guid id, bool suspended, string? reason, int revision)
    {
        if (!actor.IsModerator || !actor.Reauthenticated) return Result.Forbidden();
        var text = Reason(reason); if (text == null) return Result.Invalid("Give a reason (10 to 1,000 characters).");
        if (id == actor.UserId) return Result.Forbidden("You cannot suspend your own account.");
        await using var tx = await data.BeginTransactionAsync();
        await data.LockPlatformAsync();
        if (!await data.Accounts.AnyAsync(u => u.Id == id)) return Result.NotFound();
        var state = await data.UserAccessStates.SingleOrDefaultAsync(u => u.UserId == id);
        if ((state?.Revision ?? 0) != revision) return Result.Conflict("The account changed. Reload and try again.");
        if (suspended && await data.PlatformAdmins.AnyAsync(a => a.UserId == id && a.Active && a.Role == PlatformRole.Admin)
            && !await data.PlatformAdmins.AnyAsync(a => a.UserId != id && a.Active && a.Role == PlatformRole.Admin && !data.UserAccessStates.Any(s => s.UserId == a.UserId && s.Suspended)))
            return Result.Forbidden("The last active administrator cannot be suspended.");
        if (state == null) { state = new UserAccessState { UserId = id }; data.UserAccessStates.Add(state); }
        state.Suspended = suspended; state.Revision++;
        await security.RevokeSessionsAsync(id);
        Record(actor, suspended ? "user.suspended" : "user.restored", text, null, id);
        foreach (var ws in await data.Memberships.Where(m => m.UserId == id && m.Status == MembershipStatus.Active).Select(m => m.WorkspaceId).Distinct().ToListAsync())
            NotificationService.Workspace(data, ws, NotificationKinds.CaseDecision, suspended ? "A member's account was suspended by Partnerly." : "A member's account access was restored by Partnerly.", null, Now);
        await data.SaveChangesAsync(); await tx.CommitAsync();
        return Result.Ok(suspended ? "Account suspended. All memberships are blocked on the next request." : "Account access restored.");
    }

    public async Task<Result> SuspendWorkspaceAsync(ActorContext actor, Guid id, bool suspended, string? reason, int revision)
    {
        if (!actor.IsModerator || !actor.Reauthenticated) return Result.Forbidden();
        var text = Reason(reason); if (text == null) return Result.Invalid("Give a reason (10 to 1,000 characters).");
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(id);
        var w = await data.Workspaces.SingleOrDefaultAsync(w => w.Id == id);
        if (w == null) return Result.NotFound();
        if (w.GovernanceRevision != revision) return Result.Conflict("The workspace changed. Reload and try again.");
        if (await data.Memberships.AnyAsync(m => m.UserId == actor.UserId && m.WorkspaceId == id && m.Status == MembershipStatus.Active))
            return Result.Forbidden("Another staff member must decide about your workspace.");
        w.Status = suspended ? WorkspaceStatus.Suspended : WorkspaceStatus.Active; w.GovernanceRevision++;
        Record(actor, suspended ? "workspace.suspended" : "workspace.restored", text, id, null);
        NotificationService.Workspace(data, id, suspended ? NotificationKinds.WorkspaceSuspended : NotificationKinds.WorkspaceRestored,
            suspended ? "Partnerly suspended this workspace. Contact support to discuss the decision." : "Partnerly restored access to this workspace.", null, Now);
        await data.SaveChangesAsync(); await tx.CommitAsync();
        return Result.Ok(suspended ? "Workspace suspended. History is retained for counterparties." : "Workspace access restored.");
    }

    public async Task<Result> ResetMfaAsync(ActorContext actor, Guid id, string? reason)
    {
        if (!actor.IsModerator || !actor.Reauthenticated) return Result.Forbidden();
        var text = Reason(reason); if (text == null) return Result.Invalid("Give a reason (10 to 1,000 characters).");
        if (id == actor.UserId) return Result.Forbidden("Use your own Security settings to change your authenticator.");
        if (!await data.Accounts.AnyAsync(u => u.Id == id)) return Result.NotFound();
        await using var tx = await data.BeginTransactionAsync();
        await data.LockPlatformAsync();
        await security.ResetMfaAsync(id);
        Record(actor, "account.mfa_reset", text, null, id);
        await data.SaveChangesAsync(); await tx.CommitAsync();
        return Result.Ok("Authenticator and recovery codes reset. Staff access requires a new MFA enrolment and sign-in.");
    }

    public async Task<Result<Guid>> RequestVerificationAsync(ActorContext actor, string? detail, IReadOnlyList<UploadInput> evidence)
    {
        if (!actor.IsDirect || !actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        if (evidence.Count == 0) return Result.Invalid("Upload at least one verification document.");
        if (evidence.Any(f => FileRules.KindFromName(f.FileName) is { } kind && FileRules.IsVideo(kind)))
            return Result.Invalid("Verification documents must be images or PDF files.");
        await using var tx = await data.BeginTransactionAsync(); await data.LockWorkspaceAsync(actor.Workspace);
        var w = await data.Workspaces.SingleAsync(w => w.Id == actor.Workspace);
        var c = await data.ModerationCases.SingleOrDefaultAsync(c => c.Kind == CaseKind.Verification && c.SubjectWorkspaceId == w.Id && (c.Status == CaseStatus.Open || c.Status == CaseStatus.InReview));
        if (c != null && w.Verification != VerificationStatus.MoreInformation) return Result.Conflict("A verification request is already open.");
        if (w.Verification == VerificationStatus.Verified) return Result.Conflict("This workspace is already verified.");
        try { c ??= CaseRules.Open(CaseKind.Verification, null, detail, w.Id, nameof(Workspace), w.Id.ToString(), w.Name, actor.UserId, w.Id, Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var (stored, error) = await files.StoreAllAsync(actor, evidence);
        if (error != null) return Result.Invalid(error);
        if (!await data.ModerationCases.AnyAsync(x => x.Id == c.Id)) data.ModerationCases.Add(c);
        foreach (var f in stored)
        {
            data.Files.Add(f); data.ModerationEvidence.Add(new ModerationEvidence { CaseId = c.Id, FileId = f.Id, AddedByUserId = actor.UserId, AddedUtc = Now });
            audit.Record(actor, AuditActions.FileUploaded, nameof(StoredFile), f.Id, $"case={c.Id};verification");
        }
        w.Verification = VerificationStatus.Pending; w.GovernanceRevision++;
        audit.Record(actor, "verification.requested", nameof(ModerationCase), c.Id);
        if (!await files.SaveOrDiscardAsync(stored)) return Result.Conflict("The verification request could not be saved.");
        await tx.CommitAsync(); return Result<Guid>.Ok(c.Id, "Your verification request was sent.");
    }

    public async Task<Result> VerifyAsync(ActorContext actor, Guid id, CaseOutcome outcome, string? reason, int revision)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var c = await data.ModerationCases.SingleOrDefaultAsync(c => c.Id == id && c.Kind == CaseKind.Verification);
        if (c == null) return Result.NotFound();
        if (await cases.ConflictedAsync(actor.UserId, c)) return Result.Forbidden(CaseService.ConflictMessage);
        if (c.Revision != revision) return Result.Conflict(CaseService.StaleMessage);
        var w = await data.Workspaces.SingleAsync(w => w.Id == c.SubjectWorkspaceId);
        ModerationDecision d;
        try { d = CaseRules.Decide(c, actor.UserId, outcome, reason, Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        w.Verification = outcome == CaseOutcome.Verified ? VerificationStatus.Verified : outcome == CaseOutcome.MoreInformation ? VerificationStatus.MoreInformation : VerificationStatus.Unverified;
        w.GovernanceRevision++;
        data.ModerationDecisions.Add(d);
        NotificationService.Workspace(data, w.Id, NotificationKinds.VerificationDecided, $"Partnerly reviewed your verification request: {CaseService.Snake(outcome)}. {d.Reason}", null, Now);
        audit.Record(actor, "verification.decided", nameof(ModerationCase), id, $"decision={d.Id};outcome={outcome}");
        try { await data.SaveChangesAsync(); } catch (DbUpdateConcurrencyException) { return Result.Conflict(CaseService.StaleMessage); }
        return Result.Ok("Verification decision recorded.");
    }

    public async Task<Result<IReadOnlyList<AuditRow>>> AuditAsync(ActorContext actor, AuditFilter filter)
    {
        if (!actor.IsModerator) return Result.Forbidden();
        var q = data.AuditEntries.AsNoTracking();
        if (filter.Actor is { } u) q = q.Where(a => a.UserId == u);
        if (filter.Workspace is { } w) q = q.Where(a => a.WorkspaceId == w);
        if (!string.IsNullOrWhiteSpace(filter.Action)) q = q.Where(a => a.Action == filter.Action);
        if (filter.From is { } f) { var start = f.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc); q = q.Where(a => a.OccurredUtc >= start); }
        if (filter.To is { } t) { var end = t.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc); q = q.Where(a => a.OccurredUtc <= end); }
        // No raw Details, IPs, tokens or message bodies enter this read model.
        var rows = await q.OrderByDescending(a => a.Id).Take(300).Select(a => new AuditRow(a.Id, a.UserId, a.WorkspaceId, a.Action, a.EntityType, a.EntityId, a.OccurredUtc)).ToListAsync();
        audit.Record(actor, "audit.viewed", nameof(AuditEntry), null); await data.SaveChangesAsync();
        return rows;
    }
    private static string? Reason(string? value) => value?.Trim() is { Length: >= 10 and <= 1000 } text ? text : null;
    private void Record(ActorContext actor, string action, string reason, Guid? workspace, Guid? user)
    {
        var d = new GovernanceDecision { Id = Guid.NewGuid(), StaffUserId = actor.UserId, WorkspaceId = workspace, SubjectUserId = user, Action = action, Reason = reason, CreatedUtc = Now };
        data.GovernanceDecisions.Add(d);
        audit.Record(actor.UserId, workspace, actor.IpAddress, action, nameof(GovernanceDecision), d.Id, $"subject_user={user}");
    }
}
