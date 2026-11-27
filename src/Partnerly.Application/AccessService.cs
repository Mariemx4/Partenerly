using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record GrantDto(Guid Id, Guid OwnerId, string OwnerName, string DelegateName, GrantKind Kind, bool Accepted, bool IsDelegate);
public sealed record AccessPage(IReadOnlyList<GrantDto> Grants, bool CanInvite, bool CanManage);

/// <summary>
/// Workspace-to-workspace publishing grants (team / agency). A grant lets the delegate workspace publish briefs owned by
/// the granting workspace; nothing else. Managed with mandate.manage on both sides.
/// </summary>
public sealed class AccessService
{
    public const string InviteMessage = "If that account can receive the invitation, it will appear on its workspace access page.";
    private readonly IPartnerlyData data;
    private readonly IAuditLog audit;

    internal AccessService(IPartnerlyData data, IAuditLog audit)
    {
        this.data = data;
        this.audit = audit;
    }

    public async Task<Result<AccessPage>> GetAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var ws = actor.Workspace;
        var canManage = actor.Has(Permissions.MandateManage);
        var grants = canManage
            ? await data.Grants.AsNoTracking().Where(g => g.OwnerId == ws || g.DelegateId == ws).OrderBy(g => g.Owner.Name)
                .Select(g => new GrantDto(g.Id, g.OwnerId, g.Owner.Name, g.Delegate.Name, g.Kind, g.Accepted, g.DelegateId == ws)).ToListAsync()
            : [];
        return new AccessPage(grants, canManage && actor.WorkspaceType != WorkspaceType.Creator, canManage);
    }

    /// <summary>Returns the same message whether or not the email belongs to an eligible account.</summary>
    public async Task<Result> InviteAsync(ActorContext actor, string email, GrantKind kind)
    {
        if (!actor.Has(Permissions.MandateManage) || actor.WorkspaceType == WorkspaceType.Creator) return Result.Forbidden();
        email = email?.Trim() ?? "";
        if (email.Length is 0 or > 254 || !MailAddress.TryCreate(email, out _) || !Enum.IsDefined(kind))
            return Result.Invalid("Enter a valid email address and relationship.");
        var normalized = email.ToUpperInvariant();
        var ws = actor.Workspace;
        // The delegate is a workspace the invited account owns: an agency workspace for an agency mandate.
        var target = await (from a in data.Accounts
                            where a.EmailConfirmed && a.Email != null && a.Email.ToUpper() == normalized
                            join m in data.Memberships on a.Id equals m.UserId
                            where m.Status == MembershipStatus.Active && m.Role.Code == RoleCatalog.OwnerCode
                                && m.WorkspaceId != ws && m.Workspace.Status == WorkspaceStatus.Active
                                && (kind != GrantKind.Agency || m.Workspace.Type == WorkspaceType.Agency)
                            orderby m.JoinedUtc
                            select (Guid?)m.WorkspaceId).FirstOrDefaultAsync();
        if (target != null && !await data.Grants.AnyAsync(g => g.OwnerId == ws && g.DelegateId == target))
        {
            var grant = new CampaignGrant { Id = Guid.NewGuid(), OwnerId = ws, DelegateId = target.Value, Kind = kind };
            data.Grants.Add(grant);
            audit.Record(actor, AuditActions.GrantCreated, nameof(CampaignGrant), grant.Id, $"kind={kind}");
            try { await data.SaveChangesAsync(); }
            catch (DbUpdateException) { /* concurrent duplicate: same outcome for the caller */ }
        }
        return Result.Ok(InviteMessage);
    }

    public async Task<Result> AcceptAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.MandateManage)) return Result.Forbidden();
        var grant = await data.Grants.SingleOrDefaultAsync(g => g.Id == id && g.DelegateId == actor.WorkspaceId && !g.Accepted);
        if (grant == null) return Result.NotFound();
        grant.Accepted = true;
        audit.Record(actor, AuditActions.GrantAccepted, nameof(CampaignGrant), grant.Id);
        await data.SaveChangesAsync();
        return Result.Ok("Publishing access accepted.");
    }

    public async Task<Result> RemoveAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.MandateManage)) return Result.Forbidden();
        var grant = await data.Grants.SingleOrDefaultAsync(g => g.Id == id && (g.OwnerId == actor.WorkspaceId || g.DelegateId == actor.WorkspaceId));
        if (grant == null) return Result.NotFound();
        data.Grants.Remove(grant);
        audit.Record(actor, AuditActions.GrantRemoved, nameof(CampaignGrant), grant.Id, $"owner={grant.OwnerId};delegate={grant.DelegateId}");
        await data.SaveChangesAsync();
        return Result.Ok("Publishing access removed.");
    }
}
