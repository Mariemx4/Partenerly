using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public enum NotificationLink { Proposal, Thread, Collaboration, Finance, Calendar, Case, Access, Clients, AgencyFinances, Settings, None }

public sealed record NotificationDto(long Id, string Kind, string Text, bool IsRead, DateTime CreatedUtc, NotificationLink Link, Guid ResourceId, string? Tab);

/// <summary>
/// The bell and the Notifications page. Notifications are addressed to a workspace, but each reader sees only the kinds
/// their current role may read (payments need finance.read, proposals proposal.read, …), only while their workspace is
/// still a party to the partnership, and with their own read state. Nothing is decided from what was true when it was sent.
/// </summary>
public sealed class NotificationService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;

    internal NotificationService(IPartnerlyData data, TimeProvider clock)
    {
        this.data = data;
        this.clock = clock;
    }

    /// <summary>Notifications the actor may see right now (role permissions and party check re-applied on every read).</summary>
    internal static IQueryable<Notification> Visible(IPartnerlyData data, ActorContext actor)
    {
        var ws = actor.Workspace;
        var user = actor.UserId;
        var kinds = NotificationKinds.Readable(actor.Permissions);
        var personal = NotificationKinds.Personal.ToArray();
        var direct = actor.IsDirect;
        var agency = actor.WorkspaceType == WorkspaceType.Agency;
        var owner = actor.IsAgencyOwner;
        var membership = actor.MembershipId;
        // Partnership notifications: only while the workspace is still a party. Workspace-level ones (V4a): the kind's
        // permission. Personal ones: only the member they are addressed to.
        return data.Notifications.Where(n => n.RecipientId == ws && kinds.Contains(n.Kind)
            && (n.RecipientUserId == null || n.RecipientUserId == user)
            && (!personal.Contains(n.Kind) || n.RecipientUserId == user)
            && (!n.Kind.StartsWith("mandate.") || (direct && data.Mandates.Any(m => (m.Id == n.ResourceId || data.MandateVersions.Any(v => v.Id == n.ResourceId && v.MandateId == m.Id))
                && (m.ClientId == ws || (m.AgencyId == ws && (owner || data.ClientAssignments.Any(a => a.MembershipId == membership && a.MandateId == m.Id && a.Active)))))))
            && (!n.Kind.StartsWith("agency_fee.") || (direct && data.AgencyFees.Any(f => f.Id == n.ResourceId && (f.ClientId == ws || (agency && f.AgencyId == ws
                && (owner || data.ClientAssignments.Any(a => a.MembershipId == membership && a.MandateId == f.MandateId && a.Active)))))))
            && (n.ProposalId == null || data.Proposals.Any(p => p.Id == n.ProposalId && (p.CreatorId == ws || p.Campaign.OwnerId == ws))));
    }

    /// <summary>
    /// A workspace-level notification (no partnership), added to the caller's unit of work so it exists only if the change
    /// commits. <paramref name="user"/> addresses it to one member (personal kinds). Texts never carry amounts or private content.
    /// </summary>
    internal static void Workspace(IPartnerlyData data, Guid recipient, string kind, string text, Guid? resourceId, DateTime nowUtc, Guid? user = null) =>
        data.Notifications.Add(new Notification
        {
            RecipientId = recipient, RecipientUserId = user, ResourceId = resourceId, Kind = kind, CreatedUtc = nowUtc,
            Text = text.Length > Notification.TextMax ? text[..(Notification.TextMax - 1)] + "…" : text
        });

    internal static Task<int> UnreadAsync(IPartnerlyData data, ActorContext actor) =>
        Visible(data, actor).CountAsync(n => !data.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == actor.UserId));

    public async Task<Result<IReadOnlyList<NotificationDto>>> ListAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var rows = await Visible(data, actor).AsNoTracking().OrderByDescending(n => n.CreatedUtc).ThenByDescending(n => n.Id).Take(200)
            .Select(n => new { n.Id, n.Kind, n.Text, n.CreatedUtc, Resource = n.ProposalId ?? n.ResourceId ?? Guid.Empty,
                Read = data.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == actor.UserId),
                Collaboration = n.ProposalId != null && data.Collaborations.Any(c => c.Id == n.ProposalId) })
            .ToListAsync();
        return rows.Select(n =>
        {
            var (link, tab) = Link(actor, n.Kind, n.Collaboration);
            return new NotificationDto(n.Id, n.Kind, n.Text, n.Read, n.CreatedUtc, link, n.Resource, tab);
        }).ToList();
    }

    /// <summary>Marks one notification read for this user and says where it leads. Someone else's (or a hidden) one is 404.</summary>
    public async Task<Result<NotificationDto>> OpenAsync(ActorContext actor, long id)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var n = await Visible(data, actor).AsNoTracking().SingleOrDefaultAsync(x => x.Id == id);
        if (n == null) return Result.NotFound();
        await MarkAsync(actor, [n.Id]);
        var (link, tab) = Link(actor, n.Kind, n.ProposalId != null && await data.Collaborations.AnyAsync(c => c.Id == n.ProposalId));
        return new NotificationDto(n.Id, n.Kind, n.Text, true, n.CreatedUtc, link, n.ProposalId ?? n.ResourceId ?? Guid.Empty, tab);
    }

    public async Task<Result> MarkAllReadAsync(ActorContext actor)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var unread = await Visible(data, actor).Where(n => !data.NotificationReads.Any(r => r.NotificationId == n.Id && r.UserId == actor.UserId))
            .Select(n => n.Id).ToListAsync();
        await MarkAsync(actor, unread);
        return Result.Ok(unread.Count == 0 ? "Everything was already read." : "Notifications marked as read.");
    }

    private async Task MarkAsync(ActorContext actor, IReadOnlyList<long> ids)
    {
        var already = await data.NotificationReads.Where(r => r.UserId == actor.UserId && ids.Contains(r.NotificationId)).Select(r => r.NotificationId).ToListAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var id in ids.Except(already))
            data.NotificationReads.Add(new NotificationRead { NotificationId = id, UserId = actor.UserId, ReadUtc = now });
        // A double click marks it twice at once; the primary key keeps one row and the second save is harmless.
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { }
    }

    /// <summary>
    /// Where a notification leads for this reader: a role without collaboration.read (e.g. finance) is sent to the page it
    /// can open (Finances, Calendar) instead of a collaboration it would be refused.
    /// </summary>
    private static (NotificationLink, string?) Link(ActorContext actor, string kind, bool collaborationExists)
    {
        var (target, tab) = NotificationKinds.Link(kind);
        return target switch
        {
            NotificationTarget.Thread => (NotificationLink.Thread, null),
            NotificationTarget.Case => (NotificationLink.Case, null),
            NotificationTarget.None => (NotificationLink.None, null),
            NotificationTarget.Settings => (NotificationLink.Settings, tab),
            NotificationTarget.Clients => (NotificationLink.Clients, null),
            // Mandates and agency fees: the agency side manages them on Clients / Finances, the client on Agency access.
            NotificationTarget.Mandates => (actor.HomeWorkspaceType == WorkspaceType.Agency ? NotificationLink.Clients : NotificationLink.Access, null),
            NotificationTarget.AgencyFees => (actor.HomeWorkspaceType == WorkspaceType.Agency ? NotificationLink.AgencyFinances : NotificationLink.Access, null),
            NotificationTarget.Proposal when !collaborationExists || !actor.Has(Permissions.CollaborationRead) => (NotificationLink.Proposal, null),
            NotificationTarget.Proposal => (NotificationLink.Collaboration, null),
            _ when actor.Has(Permissions.CollaborationRead) && collaborationExists => (NotificationLink.Collaboration, tab),
            _ when tab == "payments" => (NotificationLink.Finance, null),
            _ when tab == "meetings" => (NotificationLink.Calendar, null),
            _ => (NotificationLink.Proposal, null)
        };
    }
}
