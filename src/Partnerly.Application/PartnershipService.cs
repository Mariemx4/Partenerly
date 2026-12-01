using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public enum ProposalFilter { All, Received, Sent, Accepted, Declined }

public sealed record ProposalSummary(Guid Id, Guid CampaignId, string CampaignTitle, string CreatorName, string OwnerName, DealStage Stage,
    decimal Fee, string Currency, DateTime CreatedUtc, int VersionNo, bool Expired, bool AwaitingYou = false, bool SentByYou = false, bool IsOwner = false)
{
    public string PartnerName => IsOwner ? CreatorName : OwnerName;
}
public sealed record MessageDto(string SenderName, string Body, DateTime SentUtc, bool Mine = false, long Id = 0);
public sealed record DeliverableSpecDto(string Type, string Platform, int Quantity, DateOnly DueOn, string? Description)
{
    public string Title => $"{Quantity} × {Type} · {Platform}";
}
public sealed record OfferVersionDto(int VersionNo, string AuthorName, bool ByYou, decimal Fee, string Currency, DateOnly StartsOn, DateOnly EndsOn,
    string UsageRights, int UsageDays, decimal DepositPct, int RevisionLimit, string Message, DateTime? ExpiresUtc, DateTime CreatedUtc,
    IReadOnlyList<DeliverableSpecDto> Deliverables)
{
    public decimal Deposit => AgreementFactory.Split(Fee, DepositPct).Deposit;
    public decimal Balance => AgreementFactory.Split(Fee, DepositPct).Balance;
}
public sealed record PartnershipDetails(
    Guid Id, Guid CampaignId, string CampaignTitle, string CreatorName, string OwnerName, DealStage Stage, bool Expired, int Revision, int VersionNo,
    bool IsCampaignOwner, OfferVersionDto Latest, IReadOnlyList<OfferVersionDto> Versions, IReadOnlyList<MessageDto> Messages,
    bool CanAccept, bool CanDecline, bool CanCounter, bool CanWithdraw, bool AwaitingPartner, bool CanReadMessages, bool CanOpenCollaboration,
    bool AwaitingClientApproval = false, bool CanApproveRelease = false, string? PreparedByAgency = null)
{
    public bool IsClosed => Stage is DealStage.Declined or DealStage.Withdrawn || Expired;
    public bool IsCollaboration => Stage == DealStage.Accepted;
    public string PartnerName => IsCampaignOwner ? CreatorName : OwnerName;
}
/// <summary><see cref="Terms"/> is null when the form could not be read; the service still answers 404 first for invisible records.</summary>
public sealed record ProposeRequest(Guid CampaignId, Guid CreatorId, OfferTerms? Terms);
public sealed record ThreadSummary(Guid ProposalId, string CampaignTitle, string PartnerName, DealStage Stage, string? LastBody, DateTime? LastSentUtc,
    int Count);
public sealed record ConversationDto(Guid ProposalId, string CampaignTitle, string PartnerName, DealStage Stage, IReadOnlyList<MessageDto> Messages,
    bool CanSend, bool CanOpenProposal);

internal static class PartnershipQueries
{
    /// <summary>
    /// Proposals where the workspace is one of the two parties. Everything else is invisible (404). A first version that an
    /// agency prepared and its client has not released yet does not exist for the counterparty.
    /// </summary>
    public static IQueryable<Proposal> VisibleTo(IPartnerlyData data, Guid workspaceId) =>
        data.Proposals.Where(p => (p.CreatorId == workspaceId || p.Campaign.OwnerId == workspaceId)
            && !(p.Stage == DealStage.ClientApproval && p.VersionNo == 1 && (p.OwnerMadeLatestOffer ? p.CreatorId == workspaceId : p.Campaign.OwnerId == workspaceId)));

    /// <summary>
    /// No dual representation (V3 rule 6): an agency acting for one party may not act on a partnership whose other party it
    /// also represents, and one person may not act for a party while being a member of the other party.
    /// </summary>
    public static async Task<bool> DualRepresentationAsync(IPartnerlyData data, ActorContext actor, Guid otherParty)
    {
        if (actor.Delegation is { } d && await data.Mandates.AnyAsync(m => m.AgencyId == d.AgencyId && m.ClientId == otherParty && m.Status == MandateStatus.Active))
            return true;
        return await data.Memberships.AnyAsync(m => m.UserId == actor.UserId && m.WorkspaceId == otherParty && m.Status == MembershipStatus.Active);
    }

    public const string DualMessage = "You cannot act for both sides of the same partnership.";

    /// <summary>Who prepared a new version and whether it waits for the client: only an agency under a "requires approval" mandate.</summary>
    public static (Guid? Agency, bool NeedsApproval) Preparation(ActorContext actor) =>
        actor.Delegation is { } d ? (d.AgencyId, d.RequiresApproval) : (null, false);

    /// <summary>Summaries as seen by <paramref name="workspaceId"/> (whose turn it is, who sent the latest offer).</summary>
    public static IQueryable<ProposalSummary> Summaries(IQueryable<Proposal> proposals, Guid workspaceId, DateTime nowUtc) => proposals.AsNoTracking()
        .Select(p => new ProposalSummary(p.Id, p.CampaignId, p.Campaign.Title, p.Creator.Name, p.Campaign.Owner.Name,
            // The counterparty never sees a version waiting for the other side's client: it sees the last released terms.
            p.Stage == DealStage.ClientApproval && (p.OwnerMadeLatestOffer ? p.CreatorId == workspaceId : p.Campaign.OwnerId == workspaceId) ? DealStage.Proposed : p.Stage,
            p.Stage == DealStage.ClientApproval && (p.OwnerMadeLatestOffer ? p.CreatorId == workspaceId : p.Campaign.OwnerId == workspaceId) ? p.ReleasedFee : p.Fee,
            p.Currency, p.CreatedUtc,
            p.Stage == DealStage.ClientApproval && (p.OwnerMadeLatestOffer ? p.CreatorId == workspaceId : p.Campaign.OwnerId == workspaceId) ? p.VersionNo - 1 : p.VersionNo,
            p.Stage == DealStage.Proposed && p.ExpiresUtc != null && p.ExpiresUtc <= nowUtc,
            (p.Stage == DealStage.Proposed && (p.ExpiresUtc == null || p.ExpiresUtc > nowUtc)
                && (p.OwnerMadeLatestOffer ? p.CreatorId == workspaceId : p.Campaign.OwnerId == workspaceId))
                || (p.Stage == DealStage.ClientApproval && (p.OwnerMadeLatestOffer ? p.Campaign.OwnerId == workspaceId : p.CreatorId == workspaceId)),
            p.OwnerMadeLatestOffer ? p.Campaign.OwnerId == workspaceId : p.CreatorId == workspaceId,
            p.Campaign.OwnerId == workspaceId));

    public static Task<Proposal?> LoadForUpdate(IPartnerlyData data, Guid workspaceId, Guid id) =>
        VisibleTo(data, workspaceId).Include(p => p.Campaign).SingleOrDefaultAsync(p => p.Id == id);

    /// <summary>Adds a notification to the current unit of work: it commits with the change it describes, or not at all.</summary>
    public static void Notify(IPartnerlyData data, Guid recipient, Guid proposalId, string kind, string text) =>
        data.Notifications.Add(new Notification { RecipientId = recipient, ProposalId = proposalId, Kind = kind, CreatedUtc = DateTime.UtcNow,
            Text = text.Length > Notification.TextMax ? text[..(Notification.TextMax - 1)] + "…" : text });

    public static OfferVersionDto ToDto(OfferVersion v, string authorName, bool byYou) => new(v.VersionNo, authorName, byYou, v.Fee, v.Currency,
        v.StartsOn, v.EndsOn, v.UsageRights, v.UsageDays, v.DepositPct, v.RevisionLimit, v.Message, v.ExpiresUtc, v.CreatedUtc,
        v.Deliverables.OrderBy(d => d.Position).Select(d => new DeliverableSpecDto(d.Type, d.Platform, d.Quantity, d.DueOn, d.Description)).ToList());

    /// <summary>Validated, normalized terms, or the reason they are rejected.</summary>
    public static (OfferTerms? Terms, string? Error) Check(OfferTerms? terms, DateOnly today)
    {
        if (terms == null) return (null, "Complete the commercial terms.");
        var normalized = terms.Normalized();
        return normalized.Validate(today) is { } error ? (null, error) : (normalized, null);
    }
}

/// <summary>Proposal negotiation and conversation. Every method re-resolves the proposal for the actor's workspace.</summary>
public sealed class PartnershipService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    private readonly Entitlements plans;

    internal PartnershipService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, Entitlements plans)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.plans = plans;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Now);

    public async Task<Result<IReadOnlyList<ProposalSummary>>> ListAsync(ActorContext actor, ProposalFilter filter = ProposalFilter.All)
    {
        if (!actor.Has(Permissions.ProposalRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var visible = PartnershipQueries.VisibleTo(data, ws);
        visible = filter switch
        {
            // Received: offers whose latest terms came from the partner. Sent: the actor's own latest terms.
            ProposalFilter.Received => visible.Where(p => p.OwnerMadeLatestOffer ? p.CreatorId == ws : p.Campaign.OwnerId == ws),
            ProposalFilter.Sent => visible.Where(p => p.OwnerMadeLatestOffer ? p.Campaign.OwnerId == ws : p.CreatorId == ws),
            ProposalFilter.Accepted => visible.Where(p => p.Stage == DealStage.Accepted),
            ProposalFilter.Declined => visible.Where(p => p.Stage == DealStage.Declined || p.Stage == DealStage.Withdrawn),
            _ => visible
        };
        return await PartnershipQueries.Summaries(visible.OrderByDescending(p => p.CreatedUtc), ws, Now).ToListAsync();
    }

    public async Task<Result<PartnershipDetails>> GetAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.ProposalRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var deal = await PartnershipQueries.VisibleTo(data, ws).AsNoTracking()
            .Include(p => p.Campaign).ThenInclude(c => c.Owner).Include(p => p.Creator).SingleOrDefaultAsync(p => p.Id == id);
        if (deal == null) return Result.NotFound();
        var owner = deal.OwnerId == ws;
        var canReadMessages = actor.Has(Permissions.MessageRead);
        var messages = canReadMessages
            ? await data.Messages.AsNoTracking().Where(m => m.ProposalId == id).OrderBy(m => m.SentUtc).ThenBy(m => m.Id)
                .Select(m => new MessageDto(m.Sender.Name, m.Body, m.SentUtc, m.SenderId == ws, m.Id)).ToListAsync()
            : [];
        var hidden = deal.HiddenFrom(ws);
        var rows = await data.OfferVersions.AsNoTracking().Include(v => v.Deliverables).Where(v => v.ProposalId == id)
            .Where(v => !hidden || v.VersionNo < deal.VersionNo).OrderBy(v => v.VersionNo).ToListAsync();
        var versions = rows.Select(v => PartnershipQueries.ToDto(v, v.AuthorId == deal.CreatorId ? deal.Creator.Name : deal.Campaign.Owner.Name, v.AuthorId == ws)).ToList();
        var awaitingClient = deal.Stage == DealStage.ClientApproval && !hidden;
        var preparedBy = rows.LastOrDefault()?.PreparedByAgencyId is { } agencyId
            ? await data.Workspaces.Where(w => w.Id == agencyId).Select(w => w.Name).SingleOrDefaultAsync() : null;
        var now = Now;
        var expired = deal.IsExpired(now);
        var open = deal.Stage == DealStage.Proposed && !expired;
        var mayDecide = open && deal.MayDecide(ws);
        return new PartnershipDetails(deal.Id, deal.CampaignId, deal.Campaign.Title, deal.Creator.Name, deal.Campaign.Owner.Name,
            hidden ? DealStage.Proposed : deal.Stage, expired, deal.Revision, hidden ? deal.VersionNo - 1 : deal.VersionNo, owner, versions[^1], versions, messages,
            CanAccept: mayDecide && actor.Has(Permissions.ProposalAccept),
            CanDecline: mayDecide && actor.Has(Permissions.ProposalAccept),
            CanCounter: mayDecide && actor.Has(Permissions.ProposalSend),
            CanWithdraw: open && deal.MadeLatestOffer(ws) && actor.Has(Permissions.ProposalSend),
            AwaitingPartner: open && deal.MadeLatestOffer(ws),
            CanReadMessages: canReadMessages,
            CanOpenCollaboration: deal.Stage == DealStage.Accepted && actor.Has(Permissions.CollaborationRead),
            AwaitingClientApproval: awaitingClient || hidden,
            CanApproveRelease: awaitingClient && actor.IsDirect && actor.Has(Permissions.ProposalSend),
            PreparedByAgency: preparedBy);
    }

    /// <summary>A creator applies to an open campaign with full terms (application.send). The campaign owner decides first.</summary>
    public async Task<Result<Guid>> ApplyAsync(ActorContext actor, Guid campaignId, OfferTerms? terms)
    {
        if (!actor.Has(Permissions.ApplicationSend)) return Result.Forbidden();
        var ws = actor.Workspace;
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId);
        if (campaign == null || (campaign.IsDraft && campaign.OwnerId != ws) || (!campaign.AcceptsOffers(Today) && campaign.OwnerId != ws
                && !await data.Proposals.AnyAsync(p => p.CampaignId == campaignId && p.CreatorId == ws)))
            return Result.NotFound();
        var (valid, error) = PartnershipQueries.Check(terms, Today);
        if (valid == null) return Result.Invalid(error!);
        if (!campaign.AcceptsOffers(Today)) return Result.Invalid("This brief is closed.");
        if (campaign.OwnerId == ws) return Result.Invalid("This workspace cannot apply to its own brief.");
        if (await data.Proposals.AnyAsync(p => p.CreatorId == ws && p.CampaignId == campaignId))
            return Result.Conflict("You already submitted a proposal for this brief.");
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, campaign.OwnerId)) return Result.Forbidden(PartnershipQueries.DualMessage);
        var name = await data.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).SingleAsync();
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(ws);
        if (await plans.CheckAsync(ws, PlanFeatures.ProposalsPerMonth) is { } full) return full;
        var (agency, needsApproval) = PartnershipQueries.Preparation(actor);
        var (proposal, version) = Proposal.ApplicationFromCreator(Guid.NewGuid(), campaign, ws, valid, actor.UserId, Now, agency, needsApproval);
        data.Proposals.Add(proposal);
        data.OfferVersions.Add(version);
        if (needsApproval)
            PartnershipQueries.Notify(data, ws, proposal.Id, NotificationKinds.ProposalApprovalNeeded, $"Your agency prepared an application for {campaign.Title}. Approve it to send it.");
        else
            PartnershipQueries.Notify(data, campaign.OwnerId, proposal.Id, NotificationKinds.ProposalReceived, $"{name} sent a proposal for {campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), proposal.Id, $"to={proposal.Stage};version=1;fee={valid.Fee:0.###}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("A proposal already exists for this brief."); }
        await tx.CommitAsync();
        return Result<Guid>.Ok(proposal.Id, needsApproval ? "Application prepared. The client approves it before it is sent." : "Your application was sent.");
    }

    /// <summary>
    /// A campaign owner sends terms to a creator on one of its open campaigns (proposal.send). The creator decides first.
    /// The creator must be a public, active creator workspace; any other id is treated as not found.
    /// </summary>
    public async Task<Result<Guid>> ProposeAsync(ActorContext actor, ProposeRequest request)
    {
        if (!actor.Has(Permissions.ProposalSend)) return Result.Forbidden();
        var ws = actor.Workspace;
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == request.CampaignId && c.OwnerId == ws);
        if (campaign == null) return Result.NotFound();
        var creator = await data.Workspaces.AsNoTracking()
            .Where(w => w.Id == request.CreatorId && w.Type == WorkspaceType.Creator && w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active)
            .Select(w => new { w.Id, w.Name }).SingleOrDefaultAsync();
        if (creator == null) return Result.NotFound();
        var (valid, error) = PartnershipQueries.Check(request.Terms, Today);
        if (valid == null) return Result.Invalid(error!);
        if (!campaign.AcceptsOffers(Today)) return Result.Invalid("Publish an open campaign before sending proposals for it.");
        if (await data.Proposals.AnyAsync(p => p.CreatorId == creator.Id && p.CampaignId == campaign.Id))
            return Result.Conflict($"{creator.Name} already has a proposal for this campaign.");
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, creator.Id)) return Result.Forbidden(PartnershipQueries.DualMessage);
        await using var tx = await data.BeginTransactionAsync();
        await data.LockWorkspaceAsync(ws);
        if (await plans.CheckAsync(ws, PlanFeatures.ProposalsPerMonth) is { } full) return full;
        var (agency, needsApproval) = PartnershipQueries.Preparation(actor);
        Proposal proposal;
        OfferVersion version;
        try { (proposal, version) = Proposal.OfferFromOwner(Guid.NewGuid(), campaign, creator.Id, valid, actor.UserId, Now, agency, needsApproval); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.Proposals.Add(proposal);
        data.OfferVersions.Add(version);
        var name = await data.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).SingleAsync();
        if (needsApproval)
            PartnershipQueries.Notify(data, ws, proposal.Id, NotificationKinds.ProposalApprovalNeeded, $"Your agency prepared a proposal to {creator.Name} for {campaign.Title}. Approve it to send it.");
        else
            PartnershipQueries.Notify(data, creator.Id, proposal.Id, NotificationKinds.ProposalReceived, $"{name} sent you a proposal for {campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), proposal.Id, $"to={proposal.Stage};by=owner;version=1;fee={valid.Fee:0.###}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict($"{creator.Name} already has a proposal for this campaign."); }
        await tx.CommitAsync();
        return Result<Guid>.Ok(proposal.Id, needsApproval ? $"Proposal prepared. {name} approves it before it is sent to {creator.Name}." : $"Proposal sent to {creator.Name}.");
    }

    /// <summary>A counteroffer adds version N+1. It must answer the latest version (<paramref name="version"/>).</summary>
    public async Task<Result> CounterAsync(ActorContext actor, Guid id, int version, int revision, OfferTerms? terms)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (!actor.Has(Permissions.ProposalSend)) return Result.Forbidden();
        var (valid, error) = PartnershipQueries.Check(terms, Today);
        if (valid == null) return Result.Invalid(error!);
        if (deal.Revision != revision) return Result.Conflict("Review the latest terms before countering.");
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, deal.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        var (agency, needsApproval) = PartnershipQueries.Preparation(actor);
        OfferVersion added;
        try { added = deal.Counter(actor.Workspace, actor.UserId, valid, version, Now, agency, needsApproval); }
        catch (StaleVersionException ex) { return Result.Conflict(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.OfferVersions.Add(added);
        if (needsApproval)
            PartnershipQueries.Notify(data, actor.Workspace, deal.Id, NotificationKinds.ProposalApprovalNeeded, $"Your agency prepared new terms (version {added.VersionNo}) for {deal.Campaign.Title}. Approve them to send them.");
        else
            PartnershipQueries.Notify(data, deal.OtherParty(actor.Workspace), deal.Id, NotificationKinds.ProposalCountered, $"New terms (version {added.VersionNo}) proposed for {deal.Campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalCountered, nameof(Proposal), deal.Id, $"version={added.VersionNo};fee={valid.Fee:0.###} {deal.Currency};stage={deal.Stage}");
        return await SaveConcurrent("The terms have changed. Review the latest offer.",
            needsApproval ? $"Counteroffer prepared (version {added.VersionNo}). The client approves it before it is sent." : $"Counteroffer sent (version {added.VersionNo}).");
    }

    /// <summary>
    /// The client (a direct member with proposal.send, never the agency) releases or refuses the version its agency prepared.
    /// Releasing sends it to the counterparty; refusing ends the negotiation. The answer is an immutable record.
    /// </summary>
    public async Task<Result> ApproveAsync(ActorContext actor, Guid id, int version, int revision, bool approve)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (!actor.IsDirect) return Result.Forbidden("Only the client itself approves what its agency prepared.");
        if (!actor.Has(Permissions.ProposalSend)) return Result.Forbidden();
        if (deal.Revision != revision) return Result.Conflict("The terms changed. Review them before deciding.");
        var latest = await data.OfferVersions.SingleAsync(v => v.ProposalId == id && v.VersionNo == deal.VersionNo);
        try
        {
            if (approve) deal.ReleaseByClient(actor.Workspace, version);
            else deal.RefuseByClient(actor.Workspace, version);
        }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException ex) { return Result.Conflict(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.OfferApprovals.Add(new OfferApproval { VersionId = latest.Id, Approved = approve, DecidedByWorkspaceId = actor.Workspace, DecidedByUserId = actor.UserId, DecidedUtc = Now });
        var name = await data.Workspaces.Where(w => w.Id == actor.Workspace).Select(w => w.Name).SingleAsync();
        var other = deal.OtherParty(actor.Workspace);
        if (approve)
            PartnershipQueries.Notify(data, other, deal.Id, deal.VersionNo == 1 ? NotificationKinds.ProposalReceived : NotificationKinds.ProposalCountered,
                deal.VersionNo == 1 ? $"{name} sent you a proposal for {deal.Campaign.Title}." : $"New terms (version {deal.VersionNo}) proposed for {deal.Campaign.Title}.");
        else if (deal.VersionNo > 1)
            PartnershipQueries.Notify(data, other, deal.Id, NotificationKinds.ProposalDeclined, $"{deal.Campaign.Title}: the proposal was declined.");
        audit.Record(actor, approve ? AuditActions.ProposalReleased : AuditActions.ProposalRefused, nameof(Proposal), deal.Id, $"version={deal.VersionNo};agency={latest.PreparedByAgencyId}");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("Someone decided on these terms first. Review the current stage."); }
        return Result.Ok(approve ? "Approved and sent." : "Declined. Nothing was sent.");
    }

    /// <summary>
    /// Accepts the exact latest version (proposal.accept). In one transaction: the proposal stage, the immutable agreement,
    /// the collaboration, its deliverables and its payment obligations. Of two simultaneous decisions, exactly one wins.
    /// </summary>
    public async Task<Result> AcceptAsync(ActorContext actor, Guid id, int version, int revision)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (!actor.Has(Permissions.ProposalAccept)) return Result.Forbidden();
        if (deal.Revision != revision) return Result.Conflict("The offer changed. Review the latest version before accepting.");
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, deal.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        // V4b E2: a new collaboration must fit both parties' plans. Both workspaces are locked in a fixed order.
        await using var planTx = await data.BeginTransactionAsync();
        foreach (var party in new[] { deal.CreatorId, deal.Campaign.OwnerId }.Order()) await data.LockWorkspaceAsync(party);
        foreach (var party in new[] { deal.CreatorId, deal.Campaign.OwnerId })
            if (await plans.CheckAsync(party, PlanFeatures.ActiveCollaborations) is { } full)
                return party == actor.Workspace ? full : Result.Conflict("The other party's plan has no room for a new collaboration right now.");
        var now = Now;
        try { deal.Accept(actor.Workspace, version, now); }
        catch (StaleVersionException ex) { return Result.Conflict(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        var latest = await data.OfferVersions.Include(v => v.Deliverables).SingleAsync(v => v.ProposalId == id && v.VersionNo == deal.VersionNo);
        var created = AgreementFactory.Accept(deal, latest, actor.Workspace, actor.UserId, now);
        data.Collaborations.Add(created.Collaboration);
        data.Agreements.Add(created.Agreement);
        data.Deliverables.AddRange(created.Deliverables);
        data.Obligations.AddRange(created.Obligations);
        PartnershipQueries.Notify(data, deal.OtherParty(actor.Workspace), deal.Id, NotificationKinds.ProposalAccepted, $"{deal.Campaign.Title}: version {latest.VersionNo} was accepted.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), deal.Id, $"from=Proposed;to=Accepted;version={latest.VersionNo}");
        audit.Record(actor, AuditActions.AgreementCreated, nameof(Agreement), created.Agreement.Id,
            $"collaboration={deal.Id};version={latest.VersionNo};total={latest.Fee:0.###};" +
            string.Join(";", created.Obligations.Select(o => $"{o.Kind.ToString().ToLowerInvariant()}={o.Amount:0.###}")));
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("Someone else decided on this offer first. Review its current stage."); }
        await planTx.CommitAsync();
        return Result.Ok("Agreement accepted. The collaboration is open for both of you.");
    }

    /// <summary>Decline (proposal.accept, the deciding party) or withdraw (proposal.send, the author of the latest offer).</summary>
    public async Task<Result> ChangeStageAsync(ActorContext actor, Guid id, DealStage next, int revision)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (next is not (DealStage.Declined or DealStage.Withdrawn)) return Result.Invalid("This action is unavailable at the current stage.");
        if (!actor.Has(next == DealStage.Declined ? Permissions.ProposalAccept : Permissions.ProposalSend)) return Result.Forbidden();
        if (deal.Revision != revision) return Result.Conflict("The partnership changed. Check the latest details.");
        if (await PartnershipQueries.DualRepresentationAsync(data, actor, deal.OtherParty(actor.Workspace))) return Result.Forbidden(PartnershipQueries.DualMessage);
        try
        {
            if (next == DealStage.Declined) deal.Decline(actor.Workspace, Now);
            else deal.Withdraw(actor.Workspace, Now);
        }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        PartnershipQueries.Notify(data, deal.OtherParty(actor.Workspace), deal.Id, next == DealStage.Withdrawn ? NotificationKinds.ProposalWithdrawn : NotificationKinds.ProposalDeclined,
            $"{deal.Campaign.Title}: the proposal was {(next == DealStage.Withdrawn ? "withdrawn" : "declined")}.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), deal.Id, $"from=Proposed;to={next};version={deal.VersionNo}");
        return await SaveConcurrent("Someone updated this partnership. Review its current stage.",
            next == DealStage.Declined ? "Proposal declined." : "Offer withdrawn.");
    }

    /// <summary>One conversation per partnership the workspace is a party to, most recent activity first.</summary>
    public async Task<Result<IReadOnlyList<ThreadSummary>>> ThreadsAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.MessageRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var threads = await PartnershipQueries.VisibleTo(data, ws).AsNoTracking()
            .Select(p => new
            {
                p.Id, p.Campaign.Title, Partner = p.Campaign.OwnerId == ws ? p.Creator.Name : p.Campaign.Owner.Name, p.Stage, p.CreatedUtc,
                Last = data.Messages.Where(m => m.ProposalId == p.Id).OrderByDescending(m => m.SentUtc).ThenByDescending(m => m.Id)
                    .Select(m => new { m.Body, m.SentUtc }).FirstOrDefault(),
                Count = data.Messages.Count(m => m.ProposalId == p.Id)
            }).ToListAsync();
        return threads.OrderByDescending(t => t.Last?.SentUtc ?? t.CreatedUtc)
            .Select(t => new ThreadSummary(t.Id, t.Title, t.Partner, t.Stage, t.Last?.Body, t.Last?.SentUtc, t.Count)).ToList();
    }

    public async Task<Result<ConversationDto>> ConversationAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.MessageRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var deal = await PartnershipQueries.VisibleTo(data, ws).AsNoTracking()
            .Select(p => new { p.Id, p.Campaign.Title, Partner = p.Campaign.OwnerId == ws ? p.Creator.Name : p.Campaign.Owner.Name, p.Stage })
            .SingleOrDefaultAsync(p => p.Id == id);
        if (deal == null) return Result.NotFound();
        var messages = await data.Messages.AsNoTracking().Where(m => m.ProposalId == id).OrderBy(m => m.SentUtc).ThenBy(m => m.Id)
            .Select(m => new MessageDto(m.Sender.Name, m.Body, m.SentUtc, m.SenderId == ws, m.Id)).ToListAsync();
        return new ConversationDto(deal.Id, deal.Title, deal.Partner, deal.Stage, messages, actor.Has(Permissions.MessageSend),
            actor.Has(Permissions.ProposalRead) || (deal.Stage == DealStage.Accepted && actor.Has(Permissions.CollaborationRead)));
    }

    public async Task<Result> SendMessageAsync(ActorContext actor, Guid id, string body)
    {
        if (!actor.Has(Permissions.MessageSend)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 2000)
            return Result.Invalid("Write a message between 1 and 2,000 characters.");
        AddMessage(data, clock, deal, actor.Workspace, actor.UserId, body.Trim(), $"New message in {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
        return Result.Ok();
    }

    internal static void AddMessage(IPartnerlyData data, TimeProvider clock, Proposal deal, Guid sender, Guid? senderUser, string body, string notice)
    {
        data.Messages.Add(new WorkspaceMessage { ProposalId = deal.Id, SenderId = sender, SentByUserId = senderUser, Body = body, SentUtc = clock.GetUtcNow().UtcDateTime });
        PartnershipQueries.Notify(data, deal.OtherParty(sender), deal.Id, NotificationKinds.MessageReceived, notice);
    }

    private async Task<Result> SaveConcurrent(string conflictMessage, string? success = null)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict(conflictMessage); }
        return Result.Ok(success);
    }
}
