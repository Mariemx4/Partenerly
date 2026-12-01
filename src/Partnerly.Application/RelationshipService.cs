using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record PastPartnerDto(Guid CollaborationId, Guid PartnerId, string PartnerName, string CampaignTitle, DateTime? CompletedUtc, bool PartnerIsPublic);
public sealed record ReviewItemDto(Guid CollaborationId, string CampaignTitle, string OtherName, int Stars, string Comment, DateTime CreatedUtc, bool Given);
public sealed record RelationshipsDto(IReadOnlyList<DirectoryProfile> Saved, IReadOnlyList<PastPartnerDto> PastPartners, IReadOnlyList<ReviewItemDto> Reviews,
    IReadOnlyList<Guid> AwaitingYourReview, bool CanSave, bool CanSeePartnerships);

public sealed record WorkspaceSettingsDto(string Name, WorkspaceType Type, bool Listed, bool ShowRates, string? ContactEmail);
public sealed record PreferencesDto(bool Proposals, bool Content, bool Payments, bool Meetings, bool Messages, bool Account = true);

/// <summary>
/// Relationships (saved profiles + past partners from completed collaborations + reviews given and received), the
/// "Save profile" shortlist (directory.save), notification preferences (per user) and workspace settings (workspace.manage).
/// </summary>
public sealed class RelationshipService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal RelationshipService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<Result<RelationshipsDto>> GetAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var canDirectory = actor.Has(Permissions.DirectoryRead);
        var canCollab = actor.Has(Permissions.CollaborationRead);
        if (!canDirectory && !canCollab) return Result.Forbidden();
        var ws = actor.Workspace;
        // A saved profile that became private disappears from the list (the saved row stays and comes back if it is public again).
        var saved = canDirectory
            ? await data.SavedProfiles.AsNoTracking().Where(s => s.WorkspaceId == ws)
                .Join(data.Workspaces.Where(w => w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active), s => s.SavedWorkspaceId, w => w.Id, (s, w) => new { s.SavedUtc, w })
                .OrderByDescending(x => x.SavedUtc)
                .Select(x => new DirectoryProfile(x.w.Id, x.w.Name, x.w.Type, x.w.City, x.w.Specialty, x.w.Photo, x.w.Bio, null, null, x.w.AvatarFileId != null, x.w.CoverFileId != null))
                .ToListAsync()
            : [];
        IReadOnlyList<PastPartnerDto> partners = [];
        IReadOnlyList<ReviewItemDto> reviews = [];
        IReadOnlyList<Guid> awaiting = [];
        if (canCollab)
        {
            var done = CollaborationQueries.VisibleTo(data, ws).Where(c => c.Status == CollaborationStatus.Completed);
            partners = await done.AsNoTracking().OrderByDescending(c => c.CompletedUtc)
                .Select(c => new PastPartnerDto(c.Id, c.OwnerId == ws ? c.CreatorId : c.OwnerId, c.OwnerId == ws ? c.Creator.Name : c.Owner.Name,
                    c.Proposal.Campaign.Title, c.CompletedUtc,
                    c.OwnerId == ws ? c.Creator.Listed && !c.Creator.HiddenByModerator && c.Creator.Status == WorkspaceStatus.Active
                        : c.Owner.Listed && !c.Owner.HiddenByModerator && c.Owner.Status == WorkspaceStatus.Active))
                .ToListAsync();
            var ids = partners.Select(p => p.CollaborationId).ToList();
            var titles = partners.ToDictionary(p => p.CollaborationId, p => (p.CampaignTitle, p.PartnerName));
            reviews = (await data.Reviews.AsNoTracking().Where(r => ids.Contains(r.ProposalId)).OrderByDescending(r => r.CreatedUtc).ToListAsync())
                .Select(r => new ReviewItemDto(r.ProposalId, titles[r.ProposalId].CampaignTitle, titles[r.ProposalId].PartnerName, r.Stars, r.Comment, r.CreatedUtc, r.AuthorId == ws))
                .ToList();
            awaiting = actor.Has(Permissions.ReviewWrite) ? ids.Where(id => !reviews.Any(r => r.CollaborationId == id && r.Given)).ToList() : [];
        }
        return new RelationshipsDto(saved, partners, reviews, awaiting, actor.Has(Permissions.DirectorySave), canCollab);
    }

    /// <summary>Adds a public profile to the workspace shortlist (directory.save). Saving twice is harmless; private or own → 404.</summary>
    public async Task<Result> SaveAsync(ActorContext actor, Guid target)
    {
        if (!actor.Has(Permissions.DirectorySave)) return Result.Forbidden();
        if (target == actor.Workspace) return Result.NotFound();
        var visible = await data.Workspaces.AnyAsync(w => w.Id == target && w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active);
        if (!visible) return Result.NotFound();
        if (await data.SavedProfiles.AnyAsync(s => s.WorkspaceId == actor.Workspace && s.SavedWorkspaceId == target)) return Result.Ok("Already saved.");
        data.SavedProfiles.Add(new SavedProfile { WorkspaceId = actor.Workspace, SavedWorkspaceId = target, SavedByUserId = actor.UserId, SavedUtc = Now });
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Ok("Already saved."); }
        return Result.Ok("Profile saved to Relationships.");
    }

    public async Task<Result> UnsaveAsync(ActorContext actor, Guid target)
    {
        if (!actor.Has(Permissions.DirectorySave)) return Result.Forbidden();
        var row = await data.SavedProfiles.SingleOrDefaultAsync(s => s.WorkspaceId == actor.Workspace && s.SavedWorkspaceId == target);
        if (row == null) return Result.Ok("Not saved.");
        data.Remove(row);
        await data.SaveChangesAsync();
        return Result.Ok("Removed from saved profiles.");
    }

    public async Task<PreferencesDto> PreferencesAsync(ActorContext actor)
    {
        var p = await data.UserPreferences.AsNoTracking().SingleOrDefaultAsync(x => x.UserId == actor.UserId) ?? new UserPreference();
        return new PreferencesDto(p.EmailProposals, p.EmailContent, p.EmailPayments, p.EmailMeetings, p.EmailMessages, p.EmailAccount);
    }

    /// <summary>The signed-in user's own email preferences (stored now; email delivery of notifications comes later).</summary>
    public async Task<Result> UpdatePreferencesAsync(ActorContext actor, PreferencesDto request)
    {
        var p = await data.UserPreferences.SingleOrDefaultAsync(x => x.UserId == actor.UserId);
        if (p == null) data.UserPreferences.Add(p = new UserPreference { UserId = actor.UserId });
        (p.EmailProposals, p.EmailContent, p.EmailPayments, p.EmailMeetings, p.EmailMessages, p.EmailAccount, p.UpdatedUtc) =
            (request.Proposals, request.Content, request.Payments, request.Meetings, request.Messages, request.Account, Now);
        await data.SaveChangesAsync();
        return Result.Ok("Notification preferences saved. In-app notifications stay on.");
    }

    public async Task<Result<WorkspaceSettingsDto>> WorkspaceSettingsAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        return await data.Workspaces.AsNoTracking().Where(w => w.Id == actor.Workspace)
            .Select(w => new WorkspaceSettingsDto(w.Name, w.Type, w.Listed, w.ShowRates, w.ContactEmail)).SingleAsync();
    }

    /// <summary>Owners and managers (workspace.manage) only: directory visibility, public rates and the private contact email.</summary>
    public async Task<Result> UpdateWorkspaceSettingsAsync(ActorContext actor, bool listed, bool showRates, string? contactEmail)
    {
        if (!actor.Has(Permissions.WorkspaceManage)) return Result.Forbidden();
        var email = string.IsNullOrWhiteSpace(contactEmail) ? null : contactEmail.Trim();
        if (email != null && (email.Length > Workspace.EmailMax || !System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email))
            return Result.Invalid("Enter a valid contact email.");
        var w = await data.Workspaces.SingleAsync(x => x.Id == actor.Workspace);
        (w.Listed, w.ShowRates, w.ContactEmail) = (listed, showRates, email);
        audit.Record(actor, AuditActions.WorkspaceSettingsChanged, nameof(Workspace), w.Id, $"listed={listed};show_rates={showRates};contact={(email != null ? "set" : "none")}");
        await data.SaveChangesAsync();
        return Result.Ok("Workspace settings saved.");
    }
}
