using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>One client card. Budget is null unless the mandate grants finance AND the member's role has finance.read.</summary>
public sealed record ClientCardDto(Guid MandateId, Guid ClientId, string Name, WorkspaceType Type, string Specialty, string StatusLabel, MandateStatus Status,
    bool Usable, string? AccountManager, IReadOnlyList<string> Permissions, decimal? Budget, bool BudgetVisible, bool CanSwitch, bool CanEdit,
    decimal? CommissionPct, bool RequiresApproval);

public sealed record MemberOption(Guid MembershipId, string Label);
public sealed record ClientBudgetDto(decimal? Budget, IReadOnlyList<MoneyTotal> Allocated, decimal? AgencyFee, string Currency);

public sealed record ClientDetailDto(ClientCardDto Card, MandateDto Mandate, string? ContactEmail, Guid? AccountManagerMembershipId, int DetailsRevision, decimal? AgencyFee,
    IReadOnlyList<CampaignSummary>? Campaigns, IReadOnlyList<CollaborationSummary>? Collaborations, ClientBudgetDto? Budget,
    IReadOnlyList<MemberOption> Managers, IReadOnlyList<MandateCapability> Granted, IReadOnlyList<MandateCapability> NotGranted);

public sealed record AgencyOverviewDto(string AgencyName, int AuthorizedClients, int ActiveCollaborations, IReadOnlyList<MoneyTotal> VisibleBudgets,
    int AwaitingApproval, IReadOnlyList<ClientCardDto> Clients, IReadOnlyList<CollaborationSummary> Active, IReadOnlyList<UpcomingMeetingDto> Upcoming,
    bool CanInvite);

public sealed record NetworkEntryDto(Guid CreatorId, string Name, string City, string Specialty, string? Representation, bool Public);
public sealed record CreatorsPageDto(IReadOnlyList<ClientCardDto> Represented, IReadOnlyList<NetworkEntryDto> Network, bool CanInvite, bool CanManageNetwork);

public sealed record CreatorPaymentRow(Guid ClientId, string ClientName, ObligationDto Payment);
public sealed record ClientBudgetRow(Guid MandateId, string ClientName, decimal? Budget, decimal? PlannedFee, string Currency);
public sealed record FeeClientOption(Guid MandateId, string Name);
/// <summary>
/// The agency Finances page. Three separate figures that are never added together: agency fees (agency revenue),
/// creator payments (the clients' obligations, read through each mandate) and client budgets (agency planning notes).
/// </summary>
public sealed record AgencyFinanceDto(string AgencyName, IReadOnlyList<AgencyFeeDto> Fees, AgencyFeeTotals FeeTotals,
    IReadOnlyList<CreatorPaymentRow> CreatorPayments, IReadOnlyList<MoneyTotal> CreatorCommitted, IReadOnlyList<MoneyTotal> CreatorPaid,
    IReadOnlyList<ClientBudgetRow> Budgets, IReadOnlyList<MoneyTotal> BudgetTotal, IReadOnlyList<FeeClientOption> FeeClients, bool CanRecordFees,
    int HiddenClients);

public sealed record EditClientRequest(string? ContactEmail, Guid? AccountManagerMembershipId, decimal? Budget, decimal? AgencyFee);

/// <summary>
/// The agency's own pages (C3): Overview, Clients, Client detail and Creators. They always work on the member's home
/// agency, whatever client scope is selected. Owners see every client; everyone else only clients they are assigned to,
/// in lists, counts, metrics and totals alike. Client data inside (campaigns, collaborations, budget) is read through a
/// resolver-built client actor, so the mandate's permissions and the member's role both apply.
/// </summary>
public sealed class AgencyService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly ActorResolver resolver;
    private readonly MandateService mandates;
    private readonly CampaignService campaigns;
    private readonly CollaborationService collaborations;
    private readonly PaymentService payments;
    private readonly AgencyFeeService fees;

    internal AgencyService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, ActorResolver resolver, MandateService mandates,
        CampaignService campaigns, CollaborationService collaborations, PaymentService payments, AgencyFeeService fees)
    {
        this.fees = fees;
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.resolver = resolver;
        this.mandates = mandates;
        this.campaigns = campaigns;
        this.collaborations = collaborations;
        this.payments = payments;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static bool IsAgencyMember(ActorContext actor) => actor.HomeWorkspaceType == WorkspaceType.Agency;
    private static bool CanEdit(ActorContext actor) => actor.IsAgencyOwner && actor.HasHome(Permissions.MandateManage);

    /// <summary>What this member may do for a client under the mandate's accepted version (empty unless usable).</summary>
    internal static IReadOnlySet<string> Effective(ActorContext actor, MandateDto m) =>
        m.Usable && m.Active is { } v
            ? MandateRules.Effective(actor.HomePermissions, v.Capabilities.SelectMany(k => MandateRules.Capability(k)!.Codes).Concat(MandateRules.Baseline))
            : new HashSet<string>();

    private async Task<IReadOnlyList<(MandateDto Mandate, ClientCardDto Card)>> CardsAsync(ActorContext actor, IQueryable<Mandate> visible)
    {
        var list = await mandates.AgencyMandatesAsync(actor, visible);
        var clientIds = list.Select(m => m.ClientId).ToList();
        var agency = actor.Home;
        var details = await data.ClientDetails.AsNoTracking().Where(d => d.AgencyId == agency && clientIds.Contains(d.ClientId)).ToDictionaryAsync(d => d.ClientId);
        var managerIds = details.Values.Where(d => d.AccountManagerMembershipId != null).Select(d => d.AccountManagerMembershipId!.Value).ToList();
        var managers = await Members(agency, managerIds).ToDictionaryAsync(m => m.MembershipId, m => m.Label);
        var specialties = await data.Workspaces.AsNoTracking().Where(w => clientIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Specialty);
        var edit = CanEdit(actor);
        return list.Select(m =>
        {
            details.TryGetValue(m.ClientId, out var d);
            var effective = Effective(actor, m);
            var budgetVisible = effective.Contains(Permissions.FinanceRead);
            var v = m.Current;
            var card = new ClientCardDto(m.Id, m.ClientId, m.ClientName, m.ClientType, specialties.GetValueOrDefault(m.ClientId) ?? "", m.StatusLabel, m.Status, m.Usable,
                d?.AccountManagerMembershipId is { } mid ? managers.GetValueOrDefault(mid) : null, v?.CapabilityLabels ?? [],
                budgetVisible ? d?.Budget : null, budgetVisible, CanSwitch: m.Usable, CanEdit: edit && m.Status is MandateStatus.Pending or MandateStatus.Active,
                v?.CommissionPct, v?.RequiresApproval ?? true);
            return (m, card);
        }).ToList();
    }

    /// <summary>Active members of the agency as "email · role" (account manager choices).</summary>
    private IQueryable<MemberOption> Members(Guid agency, IReadOnlyCollection<Guid>? only = null) =>
        from m in data.Memberships.AsNoTracking()
        where m.WorkspaceId == agency && m.Status == MembershipStatus.Active && (only == null || only.Contains(m.Id))
        join a in data.Accounts on m.UserId equals a.Id
        orderby a.Email
        select new MemberOption(m.Id, a.Email + " · " + m.Role.Name);

    public async Task<Result<IReadOnlyList<ClientCardDto>>> ClientsAsync(ActorContext actor)
    {
        if (!IsAgencyMember(actor)) return Result.Forbidden();
        return (await CardsAsync(actor, MandateService.VisibleToMember(data, actor))).Select(x => x.Card).ToList();
    }

    public async Task<Result<ClientDetailDto>> ClientAsync(ActorContext actor, Guid mandateId)
    {
        if (!IsAgencyMember(actor)) return Result.Forbidden();
        var found = (await CardsAsync(actor, MandateService.VisibleToMember(data, actor).Where(m => m.Id == mandateId))).SingleOrDefault();
        if (found.Mandate == null) return Result.NotFound();
        var (m, card) = found;
        var details = await data.ClientDetails.AsNoTracking().SingleOrDefaultAsync(d => d.AgencyId == actor.Home && d.ClientId == m.ClientId);
        // Client records are read as the client, through the resolver: mandate, dates, assignment and role all apply again.
        IReadOnlyList<CampaignSummary>? clientCampaigns = null;
        IReadOnlyList<CollaborationSummary>? clientCollaborations = null;
        ClientBudgetDto? budget = null;
        if (m.Usable && actor.MembershipId != null)
        {
            var scoped = await resolver.ResolveAsync(actor.UserId, actor.Home, m.ClientId, actor.IpAddress);
            if (scoped.IsDelegated && scoped.WorkspaceId == m.ClientId)
            {
                if (await campaigns.ListAsync(scoped) is { Succeeded: true } c) clientCampaigns = c.Value!.Campaigns;
                if (await collaborations.ListAsync(scoped) is { Succeeded: true } k) clientCollaborations = k.Value;
                if (card.BudgetVisible && await payments.FinanceAsync(scoped) is { Succeeded: true } f)
                    budget = new ClientBudgetDto(details?.Budget, f.Value!.Committed, details?.AgencyFee, Money.DefaultCurrency);
            }
        }
        var granted = m.Active?.Capabilities ?? m.Pending?.Capabilities ?? [];
        return new ClientDetailDto(card, m, details?.ContactEmail, details?.AccountManagerMembershipId, details?.Revision ?? 0,
            card.BudgetVisible ? details?.AgencyFee : null, clientCampaigns, clientCollaborations, budget,
            CanEdit(actor) ? await Members(actor.Home).ToListAsync() : [],
            MandateRules.Capabilities.Where(c => granted.Contains(c.Key)).ToList(), MandateRules.Capabilities.Where(c => !granted.Contains(c.Key)).ToList());
    }

    /// <summary>Edit details (owner only): agency-side notes that never change the mandate.</summary>
    public async Task<Result> EditClientAsync(ActorContext actor, Guid mandateId, int revision, EditClientRequest request)
    {
        if (!IsAgencyMember(actor)) return Result.Forbidden();
        var mandate = await MandateService.VisibleToMember(data, actor).SingleOrDefaultAsync(m => m.Id == mandateId);
        if (mandate == null) return Result.NotFound();
        if (!CanEdit(actor)) return Result.Forbidden("Only an agency owner edits client details.");
        // Budget and agency fee are client financial records: changed only when this member may see them (finance in the
        // mandate AND finance.read); otherwise they are kept as they are.
        var card = (await CardsAsync(actor, MandateService.VisibleToMember(data, actor).Where(m => m.Id == mandateId))).Single().Card;
        var email = string.IsNullOrWhiteSpace(request.ContactEmail) ? null : request.ContactEmail.Trim();
        if (email != null && (email.Length > ClientDetails.EmailMax || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email))
            return Result.Invalid("Enter a valid contact email.");
        if (request.Budget is { } b && (b < 0 || b > Money.Max || decimal.Round(b, 3) != b)) return Result.Invalid("Enter a budget between 0 and 999,999,999 TND.");
        if (request.AgencyFee is { } f && (f < 0 || f > Money.Max || decimal.Round(f, 3) != f)) return Result.Invalid("Enter an agency fee between 0 and 999,999,999 TND.");
        if (request.AccountManagerMembershipId is { } manager
            && !await data.Memberships.AnyAsync(m => m.Id == manager && m.WorkspaceId == actor.Home && m.Status == MembershipStatus.Active))
            return Result.Invalid("Choose an active member of your agency as account manager.");
        var details = await data.ClientDetails.SingleOrDefaultAsync(d => d.AgencyId == actor.Home && d.ClientId == mandate.ClientId);
        if (details == null) data.ClientDetails.Add(details = new ClientDetails { AgencyId = actor.Home, ClientId = mandate.ClientId });
        else if (details.Revision != revision) return Result.Conflict("Someone else changed these details. Review them again.");
        (details.ContactEmail, details.AccountManagerMembershipId, details.UpdatedByUserId, details.UpdatedUtc) =
            (email, request.AccountManagerMembershipId, actor.UserId, Now);
        if (card.BudgetVisible) (details.Budget, details.AgencyFee) = (request.Budget, request.AgencyFee);
        details.Revision++;
        audit.Record(actor, AuditActions.ClientDetailsChanged, nameof(ClientDetails), mandate.ClientId, $"mandate={mandate.Id}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("Someone else changed these details. Review them again."); }
        return Result.Ok("Client details saved. The mandate is unchanged.");
    }

    /// <summary>The agency Overview: only clients the member may see, and only what each mandate and the member's role allow.</summary>
    /// <summary>
    /// The agency Finances page (finance.read of the member's own role). Creator payments and client budgets appear only for
    /// clients whose usable mandate grants finance AND that this member may see (owners: all; others: assigned); each
    /// client is read through the resolver as that client, so a revoked or expired mandate drops out on the next request.
    /// </summary>
    public async Task<Result<AgencyFinanceDto>> FinancesAsync(ActorContext actor)
    {
        if (!IsAgencyMember(actor) || !actor.HasHome(Permissions.FinanceRead)) return Result.Forbidden();
        var feeList = (await fees.AgencyListAsync(actor)).Value!;
        var cards = await CardsAsync(actor, MandateService.VisibleToMember(data, actor));
        var details = await data.ClientDetails.AsNoTracking().Where(d => d.AgencyId == actor.Home).ToDictionaryAsync(d => d.ClientId);
        var creatorPayments = new List<CreatorPaymentRow>();
        var budgets = new List<ClientBudgetRow>();
        var hidden = 0;
        foreach (var (m, card) in cards.Where(x => x.Mandate.Usable))
        {
            if (!card.BudgetVisible) { hidden++; continue; }
            details.TryGetValue(m.ClientId, out var d);
            budgets.Add(new ClientBudgetRow(m.Id, m.ClientName, d?.Budget, d?.AgencyFee, d?.Currency ?? Money.DefaultCurrency));
            var scoped = await resolver.ResolveAsync(actor.UserId, actor.Home, m.ClientId, actor.IpAddress);
            if (scoped.IsDelegated && scoped.WorkspaceId == m.ClientId && await payments.FinanceAsync(scoped) is { Succeeded: true } f)
                creatorPayments.AddRange(f.Value!.Rows.Select(r => new CreatorPaymentRow(m.ClientId, m.ClientName, r)));
        }
        static IReadOnlyList<MoneyTotal> Sum(IEnumerable<(decimal Amount, string Currency)> list) =>
            list.GroupBy(x => x.Currency).Select(g => new MoneyTotal(g.Sum(x => x.Amount), g.Key)).OrderBy(t => t.Currency).ToList();
        var live = creatorPayments.Where(r => r.Payment.Status != ObligationStatus.Cancelled).ToList();
        var canRecord = actor.HasHome(Permissions.AgencyFeeManage);
        var name = await data.Workspaces.Where(w => w.Id == actor.Home).Select(w => w.Name).SingleAsync();
        return new AgencyFinanceDto(name, feeList, AgencyFeeService.Totals(feeList), creatorPayments.OrderBy(r => r.Payment.DueOn).ToList(),
            Sum(live.Select(r => (r.Payment.Amount, r.Payment.Currency))),
            Sum(live.Where(r => r.Payment.Status == ObligationStatus.Paid).Select(r => (r.Payment.Amount, r.Payment.Currency))),
            budgets.OrderBy(b => b.ClientName).ToList(), Sum(budgets.Where(b => b.Budget != null).Select(b => (b.Budget!.Value, b.Currency))),
            canRecord ? cards.Where(x => x.Mandate.Usable).Select(x => new FeeClientOption(x.Mandate.Id, x.Mandate.ClientName)).OrderBy(o => o.Name).ToList() : [],
            canRecord, hidden);
    }

    public async Task<Result<AgencyOverviewDto>> OverviewAsync(ActorContext actor)
    {
        if (!IsAgencyMember(actor)) return Result.Forbidden();
        var cards = await CardsAsync(actor, MandateService.VisibleToMember(data, actor));
        var usable = cards.Where(x => x.Mandate.Usable).ToList();
        var read = usable.Select(x => (x.Card.ClientId, Effective: Effective(actor, x.Mandate))).ToList();
        var collabClients = read.Where(x => x.Effective.Contains(Permissions.CollaborationRead)).Select(x => x.ClientId).ToList();
        var proposalClients = read.Where(x => x.Effective.Contains(Permissions.ProposalRead)).Select(x => x.ClientId).ToList();
        var calendarClients = read.Where(x => x.Effective.Contains(Permissions.CalendarRead)).Select(x => x.ClientId).ToList();
        var active = new List<CollaborationSummary>();
        foreach (var client in collabClients)
        {
            var rows = CollaborationQueries.VisibleTo(data, client).Where(c => c.Status == CollaborationStatus.InProgress).OrderByDescending(c => c.CreatedUtc);
            var list = await CollaborationQueries.Summaries(data, rows, client).ToListAsync();
            var money = read.Single(x => x.ClientId == client).Effective;
            active.AddRange(money.Contains(Permissions.FinanceRead) || money.Contains(Permissions.ProposalRead) ? list : list.Select(r => r with { Fee = 0 }));
        }
        var awaiting = await data.Proposals.CountAsync(p => p.Stage == DealStage.ClientApproval
            && (p.OwnerMadeLatestOffer ? proposalClients.Contains(p.Campaign.OwnerId) : proposalClients.Contains(p.CreatorId)));
        var now = Now;
        var upcoming = await data.Meetings.AsNoTracking()
            .Where(m => m.Status == MeetingStatus.Scheduled && m.StartsUtc >= now
                && (calendarClients.Contains(m.Collaboration.OwnerId) || calendarClients.Contains(m.Collaboration.CreatorId)))
            .OrderBy(m => m.StartsUtc).Take(5)
            .Select(m => new UpcomingMeetingDto(m.CollaborationId, m.Title, m.Collaboration.Proposal.Campaign.Title, m.StartsUtc, m.TimeZone)).ToListAsync();
        var budgets = cards.Where(x => x.Card.BudgetVisible && x.Card.Budget != null).Sum(x => x.Card.Budget!.Value);
        var name = await data.Workspaces.Where(w => w.Id == actor.Home).Select(w => w.Name).SingleAsync();
        return new AgencyOverviewDto(name, usable.Count, active.Count, [new MoneyTotal(budgets, Money.DefaultCurrency)], awaiting,
            cards.Select(x => x.Card).ToList(), active.OrderByDescending(a => a.CreatedUtc).Take(6).ToList(), upcoming,
            actor.HasHome(Permissions.MandateManage));
    }

    /// <summary>Creators: represented creators (creator mandates the member may see) and the agency's network (no authority).</summary>
    public async Task<Result<CreatorsPageDto>> CreatorsAsync(ActorContext actor)
    {
        if (!IsAgencyMember(actor)) return Result.Forbidden();
        var represented = (await CardsAsync(actor, MandateService.VisibleToMember(data, actor).Where(m => m.ClientType == WorkspaceType.Creator)))
            .Select(x => x.Card).ToList();
        var agency = actor.Home;
        var all = await data.Mandates.AsNoTracking().Where(m => m.AgencyId == agency && m.ClientType == WorkspaceType.Creator)
            .GroupBy(m => m.ClientId).Select(g => new { g.Key, Status = g.OrderByDescending(m => m.CreatedUtc).Select(m => m.Status).First() }).ToDictionaryAsync(x => x.Key, x => x.Status);
        var network = await data.CreatorNetwork.AsNoTracking().Where(n => n.AgencyId == agency).OrderByDescending(n => n.AddedUtc)
            .Join(data.Workspaces, n => n.CreatorId, w => w.Id, (n, w) => new { w.Id, w.Name, w.City, w.Specialty, Public = w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active })
            .ToListAsync();
        return new CreatorsPageDto(represented,
            network.Select(n => new NetworkEntryDto(n.Id, n.Name, n.City, n.Specialty,
                all.TryGetValue(n.Id, out var st) ? st switch { MandateStatus.Active => "Represented", MandateStatus.Pending => "Invitation pending", _ => st.ToString() } : null,
                n.Public)).ToList(),
            actor.HasHome(Permissions.MandateManage), actor.HasHome(Permissions.DirectorySave));
    }

    /// <summary>Adds a public creator to the network (directory.save of the member's agency role). Grants nothing.</summary>
    public async Task<Result> AddToNetworkAsync(ActorContext actor, Guid creatorId)
    {
        if (!IsAgencyMember(actor) || !actor.HasHome(Permissions.DirectorySave)) return Result.Forbidden();
        var creator = await data.Workspaces.AnyAsync(w => w.Id == creatorId && w.Type == WorkspaceType.Creator && w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active);
        if (!creator) return Result.NotFound();
        if (await data.CreatorNetwork.AnyAsync(n => n.AgencyId == actor.Home && n.CreatorId == creatorId)) return Result.Ok("Already in your network.");
        data.CreatorNetwork.Add(new CreatorNetworkEntry { AgencyId = actor.Home, CreatorId = creatorId, AddedByUserId = actor.UserId, AddedUtc = Now });
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Ok("Already in your network."); }
        return Result.Ok("Added to your creator network. This gives no access to the creator's workspace.");
    }

    public async Task<Result> RemoveFromNetworkAsync(ActorContext actor, Guid creatorId)
    {
        if (!IsAgencyMember(actor) || !actor.HasHome(Permissions.DirectorySave)) return Result.Forbidden();
        var entry = await data.CreatorNetwork.SingleOrDefaultAsync(n => n.AgencyId == actor.Home && n.CreatorId == creatorId);
        if (entry == null) return Result.NotFound();
        data.Remove(entry);
        await data.SaveChangesAsync();
        return Result.Ok("Removed from your network.");
    }
}
