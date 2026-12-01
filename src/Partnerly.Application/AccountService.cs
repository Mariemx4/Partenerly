using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>The current versions of the terms of use and the privacy policy (configuration "Legal").</summary>
public sealed record LegalVersions(string Terms, string Privacy);

public sealed record ExportLink(Guid Id, string Token, DateTime ExpiresUtc, long SizeBytes);
public sealed record ExportDownload(byte[] Content, string FileName);
public sealed record DeletionCheck(IReadOnlyList<string> Blockers)
{
    public bool Allowed => Blockers.Count == 0;
}

/// <summary>
/// The person's own account (V4b E1): terms and privacy acceptance by version, a ZIP export of their OWN data, and account
/// deletion. Export and deletion need a password confirmation from the last 5 minutes (<see cref="ActorContext.Reauthenticated"/>),
/// checked here as well as in the web filter, and are audited. Deletion keeps every business record other parties rely on
/// (workspaces, agreements, payments, reviews, moderation and audit history), with the person anonymized.
/// </summary>
public sealed class AccountService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    public const int ExportsPerDay = 3;

    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly IFileStore store;
    private readonly IStaffAccountSecurity identity;
    private readonly LegalVersions versions;

    internal AccountService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, IFileStore store, IStaffAccountSecurity identity, LegalVersions versions)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.store = store;
        this.identity = identity;
        this.versions = versions;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public LegalVersions Versions => versions;

    // ---------------------------------------------------------------- terms and privacy

    /// <summary>True when the person accepted the current terms AND privacy versions.</summary>
    public async Task<bool> AcceptedCurrentAsync(Guid userId) =>
        await data.TermsAcceptances.CountAsync(t => t.UserId == userId
            && ((t.DocumentType == LegalDocuments.Terms && t.Version == versions.Terms) || (t.DocumentType == LegalDocuments.Privacy && t.Version == versions.Privacy))) == 2;

    /// <summary>Records acceptance of the current versions (idempotent). Registration calls it inside its own transaction.</summary>
    public async Task AcceptCurrentAsync(Guid userId, string? ip)
    {
        var now = Now;
        foreach (var (type, version) in new[] { (LegalDocuments.Terms, versions.Terms), (LegalDocuments.Privacy, versions.Privacy) })
        {
            if (await data.TermsAcceptances.AnyAsync(t => t.UserId == userId && t.DocumentType == type && t.Version == version)) continue;
            data.TermsAcceptances.Add(new TermsAcceptance { UserId = userId, DocumentType = type, Version = version, AcceptedUtc = now, IpAddress = ip is { Length: > 64 } ? ip[..64] : ip });
            audit.Record(userId, null, ip, AuditActions.TermsAccepted, nameof(TermsAcceptance), userId, $"{type}={version}");
        }
        await data.SaveChangesAsync();
    }

    // ---------------------------------------------------------------- data export

    /// <summary>
    /// Builds the ZIP of the person's own data and returns a single-use link valid 15 minutes. Contents: account (email,
    /// confirmation, two-factor), terms acceptances, notification preferences, memberships, messages they wrote, metadata of
    /// files they uploaded, reports they filed, and their own audit entries (without free-text details, which can name other
    /// parties). Never other members' or other workspaces' private records.
    /// </summary>
    public async Task<Result<ExportLink>> CreateExportAsync(ActorContext actor)
    {
        if (!actor.Reauthenticated) return Result.Forbidden("Confirm your password first.");
        var user = actor.UserId;
        var since = Now.AddDays(-1);
        if (await data.DataExports.CountAsync(e => e.UserId == user && e.CreatedUtc >= since) >= ExportsPerDay)
            return Result.Conflict("You can download your data up to 3 times a day. Try again tomorrow.");

        var login = await identity.LoginAsync(user);
        var files = new Dictionary<string, object>
        {
            ["account.json"] = new { userId = user, login.Email, emailConfirmed = login.EmailConfirmed, twoFactorEnabled = login.TwoFactor, exportedUtc = Now },
            ["terms.json"] = await data.TermsAcceptances.AsNoTracking().Where(t => t.UserId == user).OrderBy(t => t.AcceptedUtc)
                .Select(t => new { t.DocumentType, t.Version, t.AcceptedUtc }).ToListAsync(),
            ["preferences.json"] = await data.UserPreferences.AsNoTracking().Where(p => p.UserId == user)
                .Select(p => new { p.EmailProposals, p.EmailContent, p.EmailPayments, p.EmailMeetings, p.EmailMessages, p.UpdatedUtc }).ToListAsync(),
            ["memberships.json"] = await data.Memberships.AsNoTracking().Where(m => m.UserId == user).OrderBy(m => m.JoinedUtc)
                .Select(m => new { workspace = m.Workspace.Name, type = m.Workspace.Type.ToString(), role = m.Role.Name, status = m.Status.ToString(), m.JoinedUtc, m.RevokedUtc }).ToListAsync(),
            ["messages.json"] = await data.Messages.AsNoTracking().Where(m => m.SentByUserId == user).OrderBy(m => m.SentUtc)
                .Select(m => new { m.Id, m.Body, m.SentUtc, sentAs = m.Sender.Name, campaign = data.Proposals.Where(p => p.Id == m.ProposalId).Select(p => p.Campaign.Title).FirstOrDefault() }).ToListAsync(),
            ["uploads.json"] = await data.Files.AsNoTracking().Where(f => f.UploadedByUserId == user).OrderBy(f => f.CreatedUtc)
                .Select(f => new { f.Id, f.FileName, kind = f.Kind.ToString(), f.SizeBytes, f.Sha256, f.CreatedUtc, f.ErasedUtc }).ToListAsync(),
            ["reports.json"] = await data.ModerationCases.AsNoTracking().Where(c => c.ReporterUserId == user).OrderBy(c => c.CreatedUtc)
                .Select(c => new { c.Id, kind = c.Kind.ToString(), c.SubjectLabel, c.Detail, status = c.Status.ToString(), c.CreatedUtc }).ToListAsync(),
            ["audit.json"] = await data.AuditEntries.AsNoTracking().Where(a => a.UserId == user).OrderBy(a => a.Id).Take(20_000)
                .Select(a => new { a.OccurredUtc, a.Action, a.EntityType, a.EntityId, a.IpAddress }).ToListAsync(),
        };
        byte[] zip;
        using (var buffer = new MemoryStream())
        {
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                var readme = archive.CreateEntry("README.txt");
                await using (var w = new StreamWriter(readme.Open(), new UTF8Encoding(false)))
                    await w.WriteAsync("Your Partnerly data. Each JSON file holds records about you only. Messages sent before December 2026 were not attributed to a person and are not included.\n");
                foreach (var (name, content) in files)
                {
                    var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                    await using var s = entry.Open();
                    await JsonSerializer.SerializeAsync(s, content, Json);
                    if (buffer.Length > DataExport.MaxBytes) return Result.Invalid("Your data is larger than the export limit. Contact Partnerly support.");
                }
            }
            zip = buffer.ToArray();
        }
        if (zip.LongLength > DataExport.MaxBytes) return Result.Invalid("Your data is larger than the export limit. Contact Partnerly support.");

        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        await using (var content = new MemoryStream(zip)) await store.SaveAsync(key, content);
        var export = new DataExport
        {
            Id = Guid.NewGuid(), UserId = user, StorageKey = key, TokenHash = Hash(token), SizeBytes = zip.LongLength, CreatedUtc = Now, ExpiresUtc = Now + DataExport.Lifetime
        };
        data.DataExports.Add(export);
        audit.Record(actor, AuditActions.DataExported, nameof(DataExport), export.Id, $"bytes={export.SizeBytes}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException)
        {
            await store.DeleteAsync(key);
            throw;
        }
        return Result<ExportLink>.Ok(new ExportLink(export.Id, token, export.ExpiresUtc, export.SizeBytes), "Your data is ready. The link works once, for 15 minutes.");
    }

    /// <summary>
    /// Hands the ZIP out once: same user, matching token, not expired, not used. The "used" mark is set with a conditional
    /// update, so two simultaneous clicks cannot both download it. The blob is deleted afterwards. Anything else is 404.
    /// </summary>
    public async Task<Result<ExportDownload>> DownloadExportAsync(ActorContext actor, Guid id, string? token)
    {
        var export = await data.DataExports.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id && e.UserId == actor.UserId);
        if (export == null || string.IsNullOrEmpty(token)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(export.TokenHash), Encoding.ASCII.GetBytes(Hash(token))))
            return Result.NotFound();
        var now = Now;
        if (export.ExpiresUtc <= now || export.DownloadedUtc != null) return Result.NotFound();
        var claimed = await data.DataExports.Where(e => e.Id == id && e.DownloadedUtc == null && e.ExpiresUtc > now)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.DownloadedUtc, now));
        if (claimed != 1) return Result.NotFound();
        await using var stream = await store.OpenAsync(export.StorageKey);
        if (stream == null) return Result.NotFound();
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        await stream.DisposeAsync();
        await store.DeleteAsync(export.StorageKey);
        await audit.RecordNowAsync(actor.UserId, actor.WorkspaceId, actor.IpAddress, AuditActions.DataExportDownloaded, nameof(DataExport), id);
        return new ExportDownload(copy.ToArray(), $"partnerly-data-{now:yyyyMMdd}.zip");
    }

    // ---------------------------------------------------------------- account deletion

    /// <summary>
    /// Deletion is blocked while the person is the last active owner of a workspace that others still depend on (open
    /// collaborations, unpaid or disputed payments and agency fees, active mandates), or the last active platform admin.
    /// </summary>
    public async Task<DeletionCheck> CheckDeletionAsync(Guid userId)
    {
        var blockers = new List<string>();
        var owned = await data.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active && m.Role.Code == RoleCatalog.OwnerCode
                && !data.Memberships.Any(o => o.WorkspaceId == m.WorkspaceId && o.UserId != userId && o.Status == MembershipStatus.Active && o.Role.Code == RoleCatalog.OwnerCode))
            .Select(m => new { m.WorkspaceId, m.Workspace.Name }).ToListAsync();
        foreach (var w in owned)
        {
            var ws = w.WorkspaceId;
            var collabs = await data.Collaborations.CountAsync(c => (c.OwnerId == ws || c.CreatorId == ws) && c.Status == CollaborationStatus.InProgress);
            var payments = await data.Obligations.CountAsync(o => (o.PayerId == ws || o.PayeeId == ws)
                && (o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.Reported || o.Status == ObligationStatus.Disputed));
            var fees = await data.AgencyFees.CountAsync(f => (f.AgencyId == ws || f.ClientId == ws)
                && (f.Status == AgencyFeeStatus.Pending || f.Status == AgencyFeeStatus.Reported || f.Status == AgencyFeeStatus.Disputed));
            var mandates = await data.Mandates.CountAsync(m => (m.AgencyId == ws || m.ClientId == ws) && m.Status == MandateStatus.Active);
            var open = new List<string>();
            if (collabs > 0) open.Add($"{collabs} open collaboration(s)");
            if (payments > 0) open.Add($"{payments} open payment(s)");
            if (fees > 0) open.Add($"{fees} open agency fee(s)");
            if (mandates > 0) open.Add($"{mandates} active agency mandate(s)");
            if (open.Count > 0)
                blockers.Add($"You are the last owner of {w.Name}, which has {string.Join(", ", open)}. Invite another owner in Team, or finish or cancel this work first.");
        }
        var admin = await data.PlatformAdmins.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId && a.Active);
        if (admin is { Role: PlatformRole.Admin } && !await data.PlatformAdmins.AnyAsync(a => a.UserId != userId && a.Active && a.Role == PlatformRole.Admin))
            blockers.Add("You are the last platform admin. Grant another admin first.");
        return new DeletionCheck(blockers);
    }

    /// <summary>
    /// Deletes the account: memberships end, workspaces it alone owned (with nothing open) are archived and leave Discover,
    /// staff grants end, preferences and exports are removed, files only this person relied on are erased, and the login is
    /// removed and anonymized. Agreements, payments, reviews, moderation records and the audit log stay for the other
    /// parties, pointing at an anonymized account. Access ends on the next request (access state) and every session is
    /// invalidated (security stamp). Returns the storage keys whose blobs the caller deletes after commit... (done here).
    /// </summary>
    public async Task<Result> DeleteAsync(ActorContext actor, string? confirmation)
    {
        if (!actor.Reauthenticated) return Result.Forbidden("Confirm your password first.");
        if (!AccountDeletionRules.Confirmed(confirmation)) return Result.Invalid($"Type {AccountDeletionRules.Confirmation} to confirm.");
        var user = actor.UserId;
        var blobs = new List<string>();
        await using (var tx = await data.BeginTransactionAsync())
        {
            var memberships = await data.Memberships.Include(m => m.Role).Where(m => m.UserId == user && m.Status != MembershipStatus.Revoked).ToListAsync();
            foreach (var ws in memberships.Select(m => m.WorkspaceId).Distinct()) await data.LockWorkspaceAsync(ws);
            var check = await CheckDeletionAsync(user);
            if (!check.Allowed) return Result.Conflict(string.Join(" ", check.Blockers));
            var now = Now;
            var archived = new List<Guid>();
            foreach (var m in memberships)
            {
                var lastOwner = m.Status == MembershipStatus.Active && m.Role.Code == RoleCatalog.OwnerCode
                    && !await data.Memberships.AnyAsync(o => o.WorkspaceId == m.WorkspaceId && o.UserId != user && o.Status == MembershipStatus.Active && o.Role.Code == RoleCatalog.OwnerCode);
                if (lastOwner)
                {
                    var w = await data.Workspaces.SingleAsync(x => x.Id == m.WorkspaceId);
                    w.Status = WorkspaceStatus.Archived;
                    w.Listed = false;
                    archived.Add(w.Id);
                    audit.Record(user, w.Id, actor.IpAddress, AuditActions.WorkspaceArchived, nameof(Workspace), w.Id, "reason=owner_deleted_account");
                }
                m.Revoke(now);
            }
            foreach (var a in await data.ClientAssignments.Where(a => a.Active && memberships.Select(m => m.Id).Contains(a.MembershipId)).ToListAsync()) a.Active = false;
            foreach (var admin in await data.PlatformAdmins.Where(a => a.UserId == user && a.Active).ToListAsync()) admin.Active = false;
            var state = await data.UserAccessStates.SingleOrDefaultAsync(s => s.UserId == user);
            if (state == null) data.UserAccessStates.Add(new UserAccessState { UserId = user, DeletedUtc = now });
            else { state.DeletedUtc = now; state.Revision++; }
            foreach (var p in await data.UserPreferences.Where(p => p.UserId == user).ToListAsync()) data.Remove(p);
            foreach (var e in await data.DataExports.Where(e => e.UserId == user).ToListAsync())
            {
                blobs.Add(e.StorageKey);
                data.Remove(e);
            }
            // Files only this person relied on: not shared in a collaboration, not attached to a submission, not a payment
            // proof, not moderation evidence, not the image of a workspace that stays active.
            var erasable = await data.Files.Where(f => f.UploadedByUserId == user && f.ErasedUtc == null
                && !data.CollaborationFiles.Any(x => x.FileId == f.Id) && !data.SubmissionFiles.Any(x => x.FileId == f.Id)
                && !data.PaymentReports.Any(x => x.ProofFileId == f.Id) && !data.ModerationEvidence.Any(x => x.FileId == f.Id)
                && !data.Workspaces.Any(w => (w.AvatarFileId == f.Id || w.CoverFileId == f.Id) && w.Status == WorkspaceStatus.Active && !archived.Contains(w.Id))
                && !data.PortfolioItems.Any(p => p.FileId == f.Id && data.Workspaces.Any(w => w.Id == p.WorkspaceId && w.Status == WorkspaceStatus.Active && !archived.Contains(w.Id))))
                .ToListAsync();
            foreach (var f in erasable)
            {
                blobs.Add(f.StorageKey);
                f.FileName = StoredFile.ErasedName;
                f.ErasedUtc = now;
            }
            await identity.EraseLoginAsync(user);
            audit.Record(user, null, actor.IpAddress, AuditActions.AccountDeleted, "Account", user,
                $"memberships={memberships.Count};archived={archived.Count};files_erased={erasable.Count}");
            await data.SaveChangesAsync();
            await tx.CommitAsync();
        }
        foreach (var key in blobs) await store.DeleteAsync(key);
        return Result.Ok("Your account was deleted.");
    }

    private static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
