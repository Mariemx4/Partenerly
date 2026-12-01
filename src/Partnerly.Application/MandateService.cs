using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record MandateVersionDto(Guid Id, int VersionNo, IReadOnlyList<string> Capabilities, IReadOnlyList<string> CapabilityLabels,
    bool RequiresApproval, decimal? CommissionPct, decimal? ServiceFee, string Currency, DateOnly StartsOn, DateOnly? EndsOn, string? Note,
    DateTime CreatedUtc, MandateAnswer? Answer, DateTime? DecidedUtc, bool IsActive, bool IsSuperseded);

/// <summary>A mandate as the agency or the client sees it, with what this actor may do.</summary>
public sealed record MandateDto(Guid Id, Guid AgencyId, string AgencyName, Guid ClientId, string ClientName, WorkspaceType ClientType, MandateStatus Status,
    string StatusLabel, int Revision, MandateVersionDto? Active, MandateVersionDto? Pending, IReadOnlyList<MandateVersionDto> Versions, DateTime? RevokedUtc,
    bool CanAnswer, bool CanRevoke, bool CanRequestChanges, bool Usable)
{
    public MandateVersionDto? Current => Active ?? Pending;
}

public sealed record ClientAccessPage(IReadOnlyList<MandateDto> Mandates, bool CanManage);
public sealed record AgencyClientsPage(IReadOnlyList<MandateDto> Mandates, bool CanInvite);

/// <summary>
/// Agency mandates (C1). The agency owner (mandate.manage in an agency) invites a brand or creator workspace with proposed
/// terms or requests new terms; a direct member of the client with mandate.manage authorizes, declines or revokes. Agency
/// staff acting for a client can never do any of this (mandate.manage is not delegable and every method requires a direct
/// actor). Versions, their permissions and decisions are append-only; the mandate row carries the concurrency token.
/// </summary>
public sealed class MandateService
{
    public const string InviteMessage = "If that workspace can be represented, the invitation is waiting on its Agency access page.";
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    private readonly Entitlements plans;

    internal MandateService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, Entitlements plans)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.plans = plans;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>A member of an agency whose own role holds mandate.manage (whatever client scope is selected).</summary>
    private static bool AgencyManager(ActorContext actor) =>
        actor.HomeWorkspaceType == WorkspaceType.Agency && actor.HasHome(Permissions.MandateManage);

    private bool ClientManager(ActorContext actor) =>
        actor.IsDirect && actor.WorkspaceType is WorkspaceType.Brand or WorkspaceType.Creator && actor.Has(Permissions.MandateManage);

    /// <summary>
    /// The agency invites an existing brand or creator by the email of one of its owners or its business contact email. The
    /// answer is the same whether or not such a workspace exists (no workspace discovery).
    /// </summary>
    public async Task<Result> InviteAsync(ActorContext actor, string? email, MandateTerms terms)
    {
        if (!AgencyManager(actor)) return Result.Forbidden();
        var address = email?.Trim() ?? "";
        if (address.Length is 0 or > 254 || !MailAddress.TryCreate(address, out _)) return Result.Invalid("Enter the client's email address.");
        var agency = await data.Workspaces.SingleAsync(w => w.Id == actor.Home);
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(agency.Id);
        // V4b E2: pending and active mandates count against the plan's client workspaces (5 / 15 in the draft catalog).
        if (await plans.CheckAsync(agency.Id, PlanFeatures.AgencyClients) is { } full) return full;
        try { MandateRules.Version(Guid.Empty, 1, terms, actor.UserId, Today, Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var normalized = address.ToUpperInvariant();
        var ownerOf = from a in data.Accounts
                      where a.EmailConfirmed && a.Email != null && a.Email.ToUpper() == normalized
                      join m in data.Memberships on a.Id equals m.UserId
                      where m.Status == MembershipStatus.Active && m.Role.Code == RoleCatalog.OwnerCode
                      select m.WorkspaceId;
        var client = await data.Workspaces
            .Where(w => w.Id != agency.Id && w.Status == WorkspaceStatus.Active && (w.Type == WorkspaceType.Brand || w.Type == WorkspaceType.Creator)
                && (ownerOf.Contains(w.Id) || (w.ContactEmail != null && w.ContactEmail.ToUpper() == normalized)))
            .OrderBy(w => w.CreatedUtc).FirstOrDefaultAsync();
        if (client == null) return Result.Ok(InviteMessage);
        if (await CreateAsync(actor, agency, client, terms)) await tx.CommitAsync();
        return Result.Ok(InviteMessage);
    }

    /// <summary>"Request representation" for a public creator (from the Creators page): the creator decides on its Representation page.</summary>
    public async Task<Result> InviteCreatorAsync(ActorContext actor, Guid creatorId, MandateTerms terms)
    {
        if (!AgencyManager(actor)) return Result.Forbidden();
        var creator = await data.Workspaces.SingleOrDefaultAsync(w => w.Id == creatorId && w.Type == WorkspaceType.Creator && w.Listed && !w.HiddenByModerator
            && w.Status == WorkspaceStatus.Active);
        if (creator == null) return Result.NotFound();
        var agency = await data.Workspaces.SingleAsync(w => w.Id == actor.Home);
        try { MandateRules.Version(Guid.Empty, 1, terms, actor.UserId, Today, Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(agency.Id);
        if (await plans.CheckAsync(agency.Id, PlanFeatures.AgencyClients) is { } full) return full;
        if (!await CreateAsync(actor, agency, creator, terms))
            return Result.Invalid($"{creator.Name} already has an open invitation or representation with your agency.");
        await tx.CommitAsync();
        return Result.Ok($"Representation requested. {creator.Name} decides on its Representation page.");
    }

    private async Task<bool> CreateAsync(ActorContext actor, Workspace agency, Workspace client, MandateTerms terms)
    {
        if (await data.Mandates.AnyAsync(m => m.AgencyId == agency.Id && m.ClientId == client.Id
                && (m.Status == MandateStatus.Pending || m.Status == MandateStatus.Active)))
            return false;
        var mandate = MandateRules.Invite(agency, client, actor.UserId, Now);
        var version = MandateRules.Version(mandate.Id, 1, terms, actor.UserId, Today, Now);
        data.Mandates.Add(mandate);
        data.MandateVersions.Add(version);
        NotificationService.Workspace(data, client.Id, NotificationKinds.MandateProposed, "An agency proposed a representation mandate. Review the terms before authorizing it.", mandate.Id, Now);
        audit.Record(actor, AuditActions.MandateProposed, nameof(Mandate), mandate.Id, $"client={client.Id};version=1;{Describe(version)}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return false; /* a simultaneous invitation for the same pair */ }
        return true;
    }

    /// <summary>New terms on an active mandate (request-permissions dialog). The accepted version stays in force until the client answers.</summary>
    public async Task<Result> RequestChangesAsync(ActorContext actor, Guid mandateId, int revision, MandateTerms terms)
    {
        if (!AgencyManager(actor)) return Result.Forbidden();
        var m = await data.Mandates.SingleOrDefaultAsync(x => x.Id == mandateId && x.AgencyId == actor.Home);
        if (m == null) return Result.NotFound();
        if (m.Status != MandateStatus.Active) return Result.Invalid("Terms can change only while the client has authorized the agency.");
        if (m.Revision != revision) return Result.Conflict("These terms changed. Review the current mandate.");
        var latest = await data.MandateVersions.Where(v => v.MandateId == m.Id).OrderByDescending(v => v.VersionNo).FirstAsync();
        if (!await data.MandateDecisions.AnyAsync(d => d.VersionId == latest.Id)) return Result.Invalid("A change is already waiting for the client.");
        MandateVersion version;
        try { version = MandateRules.Version(m.Id, latest.VersionNo + 1, terms, actor.UserId, Today, Now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.MandateVersions.Add(version);
        m.Touch();
        NotificationService.Workspace(data, m.ClientId, NotificationKinds.MandateProposed, "Your agency proposed new mandate terms for review.", m.Id, Now);
        audit.Record(actor, AuditActions.MandateProposed, nameof(Mandate), m.Id, $"client={m.ClientId};version={version.VersionNo};{Describe(version)}");
        return await SaveAsync("Changes requested. The client reviews them on its Agency access page.");
    }

    /// <summary>The client's page (Agency access / Representation): every mandate with versions, newest first.</summary>
    public async Task<Result<ClientAccessPage>> ClientPageAsync(ActorContext actor)
    {
        if (!actor.IsDirect || actor.WorkspaceType is not (WorkspaceType.Brand or WorkspaceType.Creator)) return Result.Forbidden();
        if (!actor.Has(Permissions.MandateManage)) return new ClientAccessPage([], false);
        var list = await ListAsync(actor, data.Mandates.Where(m => m.ClientId == actor.Workspace), clientSide: true);
        return new ClientAccessPage(list, true);
    }

    /// <summary>
    /// The agency's client list. Owners see every mandate of their agency; other members see only mandates they are assigned
    /// to (client assignments). Works in any scope: it always lists the member's home agency.
    /// </summary>
    public async Task<Result<AgencyClientsPage>> AgencyPageAsync(ActorContext actor)
    {
        if (actor.HomeWorkspaceType != WorkspaceType.Agency) return Result.Forbidden();
        var list = await ListAsync(actor, VisibleToMember(data, actor), clientSide: false);
        return new AgencyClientsPage(list, AgencyManager(actor));
    }

    /// <summary>Mandates of the member's agency it may see: all for owners, assigned ones for everyone else.</summary>
    internal static IQueryable<Mandate> VisibleToMember(IPartnerlyData data, ActorContext actor)
    {
        var agency = actor.Home;
        var all = data.Mandates.Where(m => m.AgencyId == agency);
        if (actor.IsAgencyOwner) return all;
        var membership = actor.MembershipId;
        return all.Where(m => data.ClientAssignments.Any(a => a.MandateId == m.Id && a.MembershipId == membership && a.Active));
    }

    /// <summary>Mandates of the actor's agency (owners: all; other members: assigned ones).</summary>
    internal async Task<IReadOnlyList<MandateDto>> AgencyMandatesAsync(ActorContext actor, IQueryable<Mandate> mandates) =>
        await ListAsync(actor, mandates, clientSide: false);

    private async Task<IReadOnlyList<MandateDto>> ListAsync(ActorContext actor, IQueryable<Mandate> mandates, bool clientSide)
    {
        var rows = await mandates.AsNoTracking().OrderByDescending(m => m.CreatedUtc)
            .Select(m => new { Mandate = m, Agency = m.Agency.Name, Client = m.Client.Name }).ToListAsync();
        var ids = rows.Select(r => r.Mandate.Id).ToList();
        var versions = (await data.MandateVersions.AsNoTracking().Include(v => v.Permissions).Where(v => ids.Contains(v.MandateId)).ToListAsync())
            .ToLookup(v => v.MandateId);
        var versionIds = versions.SelectMany(g => g).Select(v => v.Id).ToList();
        var decisions = await data.MandateDecisions.AsNoTracking().Where(d => versionIds.Contains(d.VersionId)).ToDictionaryAsync(d => d.VersionId);
        var now = Now;
        var manage = clientSide ? actor.Has(Permissions.MandateManage) && actor.IsDirect : AgencyManager(actor);
        return rows.Select(r =>
        {
            var m = r.Mandate;
            var accepted = versions[m.Id].Where(v => decisions.TryGetValue(v.Id, out var d) && d.Answer == MandateAnswer.Accepted).Select(v => v.VersionNo).ToList();
            var history = versions[m.Id].OrderByDescending(v => v.VersionNo).Select(v =>
            {
                decisions.TryGetValue(v.Id, out var d);
                var codes = v.Permissions.Select(p => p.PermissionCode).ToList();
                var granted = MandateRules.Granted(codes);
                return new MandateVersionDto(v.Id, v.VersionNo, granted.Select(c => c.Key).ToList(), granted.Select(c => c.Label).ToList(), v.RequiresApproval,
                    v.CommissionPct, v.ServiceFee, v.Currency, DateOnly.FromDateTime(v.StartsUtc), v.EndsUtc is { } e ? DateOnly.FromDateTime(e) : null, v.Note,
                    v.CreatedUtc, d?.Answer, d?.DecidedUtc, v.Id == m.ActiveVersionId && m.Status == MandateStatus.Active,
                    d?.Answer == MandateAnswer.Accepted && v.Id != m.ActiveVersionId);
            }).ToList();
            var active = history.FirstOrDefault(v => v.IsActive);
            var pending = history.FirstOrDefault(v => v.Answer == null);
            var activeVersion = versions[m.Id].FirstOrDefault(v => v.Id == m.ActiveVersionId);
            var usable = m.IsUsable(activeVersion, now);
            var label = m.Status switch
            {
                MandateStatus.Active when activeVersion?.EndsUtc is { } end && end <= now => "Expired",
                MandateStatus.Active when activeVersion != null && activeVersion.StartsUtc > now => "Scheduled",
                MandateStatus.Active => r.Mandate.ClientType == WorkspaceType.Creator ? "Represented" : "Authorized",
                MandateStatus.Pending => "Invitation pending",
                _ => m.Status.ToString()
            };
            var open = m.Status is MandateStatus.Pending or MandateStatus.Active;
            return new MandateDto(m.Id, m.AgencyId, r.Agency, m.ClientId, r.Client, m.ClientType, m.Status, label, m.Revision, active, pending, history, m.RevokedUtc,
                CanAnswer: clientSide && manage && open && pending != null,
                CanRevoke: clientSide && manage && m.Status == MandateStatus.Active,
                CanRequestChanges: !clientSide && manage && m.Status == MandateStatus.Active && pending == null, usable);
        }).ToList();
    }

    /// <summary>The client authorizes the exact latest version (with the confirm checkbox) or declines it.</summary>
    public async Task<Result> AnswerAsync(ActorContext actor, Guid mandateId, int versionNo, int revision, MandateAnswer answer, bool confirmed)
    {
        if (!ClientManager(actor)) return Result.Forbidden();
        var m = await data.Mandates.Include(x => x.Agency).SingleOrDefaultAsync(x => x.Id == mandateId && x.ClientId == actor.Workspace);
        if (m == null) return Result.NotFound();
        if (m.Revision != revision) return Result.Conflict("These terms changed. Review the current version.");
        var latest = await data.MandateVersions.Where(v => v.MandateId == m.Id).OrderByDescending(v => v.VersionNo).FirstAsync();
        var answered = await data.MandateDecisions.AnyAsync(d => d.VersionId == latest.Id);
        // One active agency per client (secure default): another agency must be revoked first.
        if (answer == MandateAnswer.Accepted && m.Status == MandateStatus.Pending
            && await data.Mandates.AnyAsync(x => x.ClientId == m.ClientId && x.Id != m.Id && x.Status == MandateStatus.Active))
            return Result.Invalid("Another agency already acts for this workspace. Revoke it before authorizing a new one.");
        MandateDecision decision;
        try { decision = MandateRules.Answer(m, latest, versionNo, answered, actor.Workspace, actor.UserId, answer, confirmed, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("These terms were already answered or replaced. Review the current version."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.MandateDecisions.Add(decision);
        NotificationService.Workspace(data, m.AgencyId, answer == MandateAnswer.Accepted ? NotificationKinds.MandateAuthorized : NotificationKinds.MandateDeclined,
            answer == MandateAnswer.Accepted ? "A client authorized your mandate terms." : "A client declined your mandate terms.", m.Id, Now);
        audit.Record(actor, answer == MandateAnswer.Accepted ? AuditActions.MandateAuthorized : AuditActions.MandateDeclined, nameof(Mandate), m.Id,
            $"agency={m.AgencyId};version={latest.VersionNo}");
        return await SaveAsync(answer == MandateAnswer.Accepted ? $"{m.Agency.Name} is authorized under version {latest.VersionNo}." : "Terms declined.",
            "These terms were answered at the same time. Review the current version.");
    }

    /// <summary>The client revokes. Delegated access stops on the next request; history and obligations stay.</summary>
    public async Task<Result> RevokeAsync(ActorContext actor, Guid mandateId, int revision, bool confirmed)
    {
        if (!ClientManager(actor)) return Result.Forbidden();
        var m = await data.Mandates.Include(x => x.Agency).SingleOrDefaultAsync(x => x.Id == mandateId && x.ClientId == actor.Workspace);
        if (m == null) return Result.NotFound();
        if (m.Revision != revision) return Result.Conflict("This access changed. Review it before revoking.");
        try { MandateRules.Revoke(m, actor.Workspace, actor.UserId, confirmed, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        audit.Record(actor, AuditActions.MandateRevoked, nameof(Mandate), m.Id, $"agency={m.AgencyId};version={m.ActiveVersionId}");
        NotificationService.Workspace(data, m.AgencyId, NotificationKinds.MandateRevoked, "A client revoked your mandate. Existing obligations remain in force.", m.Id, Now);
        return await SaveAsync($"{m.Agency.Name} no longer acts for this workspace. Existing commercial obligations remain in force.");
    }

    private static string Describe(MandateVersion v) =>
        $"permissions={string.Join(",", MandateRules.Granted(v.Permissions.Select(p => p.PermissionCode)).Select(c => c.Key))};approval={v.RequiresApproval};" +
        $"commission={v.CommissionPct?.ToString("0.##") ?? "-"};fee={v.ServiceFee?.ToString("0.###") ?? "-"}";

    private async Task<Result> SaveAsync(string message, string conflict = "This mandate changed at the same time. Review it again.")
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict(conflict); }
        return Result.Ok(message);
    }
}
