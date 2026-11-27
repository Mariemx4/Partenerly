using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public enum ProposalFilter { All, Received, Sent, Accepted, Declined }
public enum CollaborationFilter { All, InProgress, Completed }

public sealed record ProposalSummary(Guid Id, Guid CampaignId, string CampaignTitle, string CreatorName, string OwnerName, DealStage Stage,
    decimal Fee, string Currency, TransferState Transfer, DateTime CreatedUtc, bool AwaitingYou = false, bool SentByYou = false, bool IsOwner = false)
{
    public string PartnerName => IsOwner ? CreatorName : OwnerName;
}
public sealed record MessageDto(string SenderName, string Body, DateTime SentUtc, bool Mine = false);
public sealed record OfferVersionDto(decimal Fee, string Currency, string Scope, string AuthorName, DateTime CreatedUtc = default);
public sealed record PartnershipDetails(
    Guid Id, Guid CampaignId, string CampaignTitle, string CreatorName, string OwnerName, string Pitch, decimal Fee, string Currency,
    DealStage Stage, string? Delivery, int Revision, TransferState Transfer, bool IsCampaignOwner,
    IReadOnlyList<MessageDto> Messages, IReadOnlyList<OfferVersionDto> Versions,
    bool CanDecide, bool CanCounter, bool CanSubmit, bool CanComplete, bool CanRequestChanges, bool CanMessage, bool CanSchedule,
    bool ShowTransfer, bool CanReportPayment, bool CanConfirmPayment, bool CanReview, bool CanWithdraw = false, bool AwaitingPartner = false,
    bool CanReadMessages = false, bool CanReadProposal = true, bool CanSeeFee = true)
{
    public bool IsClosed => Stage is DealStage.Declined or DealStage.Completed or DealStage.Withdrawn;
    public bool IsCollaboration => PartnershipQueries.IsCollaboration(Stage);
    public string PartnerName => IsCampaignOwner ? CreatorName : OwnerName;
}
public sealed record ProposalTerms(string Pitch, decimal Fee);
public sealed record ProposeRequest(Guid CampaignId, Guid CreatorId, string Pitch, decimal Fee);
public sealed record ThreadSummary(Guid ProposalId, string CampaignTitle, string PartnerName, DealStage Stage, string? LastBody, DateTime? LastSentUtc,
    int Count);
public sealed record ConversationDto(Guid ProposalId, string CampaignTitle, string PartnerName, DealStage Stage, IReadOnlyList<MessageDto> Messages,
    bool CanSend, bool CanOpenProposal);

internal static class PartnershipQueries
{
    public static bool IsCollaboration(DealStage stage) => stage is DealStage.Accepted or DealStage.Submitted or DealStage.Completed;

    /// <summary>Proposals where the workspace is one of the two parties. Everything else is invisible (404).</summary>
    public static IQueryable<Proposal> VisibleTo(IPartnerlyData data, Guid workspaceId) =>
        data.Proposals.Where(p => p.CreatorId == workspaceId || p.Campaign.OwnerId == workspaceId);

    /// <summary>Summaries as seen by <paramref name="workspaceId"/> (whose turn it is, who sent the latest offer).</summary>
    public static IQueryable<ProposalSummary> Summaries(IQueryable<Proposal> proposals, Guid workspaceId) => proposals.AsNoTracking()
        .Select(p => new ProposalSummary(p.Id, p.CampaignId, p.Campaign.Title, p.Creator.Name, p.Campaign.Owner.Name, p.Stage, p.Fee,
            p.Currency, p.Transfer, p.CreatedUtc,
            p.Stage == DealStage.Proposed && (p.OwnerMadeLatestOffer ? p.CreatorId == workspaceId : p.Campaign.OwnerId == workspaceId),
            p.OwnerMadeLatestOffer ? p.Campaign.OwnerId == workspaceId : p.CreatorId == workspaceId,
            p.Campaign.OwnerId == workspaceId));

    public static Task<Proposal?> LoadForUpdate(IPartnerlyData data, Guid workspaceId, Guid id) =>
        VisibleTo(data, workspaceId).Include(p => p.Campaign).SingleOrDefaultAsync(p => p.Id == id);

    public static Guid OtherParty(Proposal deal, Guid workspaceId) =>
        workspaceId == deal.CreatorId ? deal.Campaign.OwnerId : deal.CreatorId;

    public static void Notify(IPartnerlyData data, Guid recipient, Guid proposalId, string text) =>
        data.Notifications.Add(new Notification { RecipientId = recipient, ProposalId = proposalId, Text = text });

    public static string? ValidateTerms(ProposalTerms terms) =>
        string.IsNullOrWhiteSpace(terms.Pitch) || terms.Pitch.Trim().Length > 3000 || !Money.IsValidAmount(terms.Fee)
            ? "Enter a pitch of up to 3,000 characters and a positive fee (up to 999,999,999 TND, 3 decimals)."
            : null;
}

/// <summary>Proposal negotiation, delivery and conversation. Every method re-resolves the proposal for the actor's workspace.</summary>
public sealed class PartnershipService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal PartnershipService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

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
            ProposalFilter.Accepted => visible.Where(p => p.Stage == DealStage.Accepted || p.Stage == DealStage.Submitted || p.Stage == DealStage.Completed),
            ProposalFilter.Declined => visible.Where(p => p.Stage == DealStage.Declined || p.Stage == DealStage.Withdrawn),
            _ => visible
        };
        return await PartnershipQueries.Summaries(visible.OrderByDescending(p => p.CreatedUtc), ws).ToListAsync();
    }

    public Task<Result<PartnershipDetails>> GetAsync(ActorContext actor, Guid id) =>
        actor.Has(Permissions.ProposalRead) ? LoadDetailsAsync(actor, id, collaborationOnly: false) : Task.FromResult<Result<PartnershipDetails>>(Result.Forbidden());

    /// <summary>Accepted partnerships (accepted, submitted, completed) with collaboration.read. Open offers are not collaborations (404).</summary>
    public async Task<Result<IReadOnlyList<ProposalSummary>>> CollaborationsAsync(ActorContext actor, CollaborationFilter filter = CollaborationFilter.All)
    {
        if (!actor.Has(Permissions.CollaborationRead)) return Result.Forbidden();
        var visible = PartnershipQueries.VisibleTo(data, actor.Workspace);
        visible = filter switch
        {
            CollaborationFilter.InProgress => visible.Where(p => p.Stage == DealStage.Accepted || p.Stage == DealStage.Submitted),
            CollaborationFilter.Completed => visible.Where(p => p.Stage == DealStage.Completed),
            _ => visible.Where(p => p.Stage == DealStage.Accepted || p.Stage == DealStage.Submitted || p.Stage == DealStage.Completed)
        };
        var rows = await PartnershipQueries.Summaries(visible.OrderByDescending(p => p.CreatedUtc), actor.Workspace).ToListAsync();
        // Roles that read collaborations but not money (e.g. content manager) never receive the fee.
        return SeesFee(actor) ? rows : rows.Select(r => r with { Fee = 0 }).ToList();
    }

    private static bool SeesFee(ActorContext actor) => actor.Has(Permissions.FinanceRead) || actor.Has(Permissions.ProposalRead);

    public Task<Result<PartnershipDetails>> CollaborationAsync(ActorContext actor, Guid id) =>
        actor.Has(Permissions.CollaborationRead) ? LoadDetailsAsync(actor, id, collaborationOnly: true) : Task.FromResult<Result<PartnershipDetails>>(Result.Forbidden());

    private async Task<Result<PartnershipDetails>> LoadDetailsAsync(ActorContext actor, Guid id, bool collaborationOnly)
    {
        var ws = actor.Workspace;
        var deal = await PartnershipQueries.VisibleTo(data, ws).AsNoTracking()
            .Include(p => p.Campaign).ThenInclude(c => c.Owner).Include(p => p.Creator).SingleOrDefaultAsync(p => p.Id == id);
        if (deal == null || (collaborationOnly && !PartnershipQueries.IsCollaboration(deal.Stage))) return Result.NotFound();
        var owner = deal.Campaign.OwnerId == ws;
        var canReadMessages = actor.Has(Permissions.MessageRead);
        var messages = canReadMessages
            ? await data.Messages.AsNoTracking().Where(m => m.ProposalId == id).OrderBy(m => m.SentUtc).ThenBy(m => m.Id)
                .Select(m => new MessageDto(m.Sender.Name, m.Body, m.SentUtc, m.SenderId == ws)).ToListAsync()
            : [];
        var seesFee = SeesFee(actor);
        var versions = seesFee ? await data.OfferVersions.AsNoTracking().Where(v => v.ProposalId == id).OrderBy(v => v.Id).ToListAsync() : [];
        var reviewed = await data.Reviews.AnyAsync(r => r.ProposalId == id && r.AuthorId == ws);
        var proposed = deal.Stage == DealStage.Proposed;
        var mayDecide = proposed && deal.MayDecide(ws);
        var active = PartnershipQueries.IsCollaboration(deal.Stage);
        return new PartnershipDetails(deal.Id, deal.CampaignId, deal.Campaign.Title, deal.Creator.Name, deal.Campaign.Owner.Name, deal.Pitch,
            seesFee ? deal.Fee : 0, deal.Currency, deal.Stage, deal.Delivery, deal.Revision, deal.Transfer, owner, messages,
            versions.Select(v => new OfferVersionDto(v.Fee, v.Currency, v.Scope, v.AuthorId == deal.CreatorId ? deal.Creator.Name : deal.Campaign.Owner.Name, v.CreatedUtc)).ToList(),
            CanDecide: mayDecide && actor.Has(Permissions.ProposalAccept),
            CanCounter: mayDecide && actor.Has(Permissions.ProposalSend),
            CanSubmit: !owner && deal.Stage == DealStage.Accepted && actor.Has(Permissions.ContentSubmit),
            CanComplete: owner && deal.Stage == DealStage.Submitted && actor.Has(Permissions.CollaborationComplete),
            CanRequestChanges: owner && deal.Stage == DealStage.Submitted && actor.Has(Permissions.ContentApprove),
            CanMessage: actor.Has(Permissions.MessageSend),
            CanSchedule: deal.Stage is DealStage.Accepted or DealStage.Submitted && actor.Has(Permissions.CalendarManage),
            ShowTransfer: active && actor.Has(Permissions.FinanceRead),
            CanReportPayment: active && owner && deal.Transfer == TransferState.Pending && actor.Has(Permissions.PaymentReport),
            CanConfirmPayment: active && !owner && deal.Transfer == TransferState.Reported && actor.Has(Permissions.PaymentConfirm),
            CanReview: deal.Stage == DealStage.Completed && !reviewed && actor.Has(Permissions.ReviewWrite),
            CanWithdraw: proposed && deal.MadeLatestOffer(ws) && actor.Has(Permissions.ProposalSend),
            AwaitingPartner: proposed && deal.MadeLatestOffer(ws),
            CanReadMessages: canReadMessages,
            CanReadProposal: actor.Has(Permissions.ProposalRead),
            CanSeeFee: seesFee);
    }

    public async Task<Result<Guid>> ApplyAsync(ActorContext actor, Guid campaignId, ProposalTerms terms)
    {
        if (!actor.Has(Permissions.ApplicationSend)) return Result.Forbidden();
        if (PartnershipQueries.ValidateTerms(terms) is { } invalid) return Result.Invalid(invalid);
        var ws = actor.Workspace;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId);
        if (campaign == null || (campaign.IsDraft && campaign.OwnerId != ws) || (!campaign.AcceptsOffers(today) && campaign.OwnerId != ws
                && !await data.Proposals.AnyAsync(p => p.CampaignId == campaignId && p.CreatorId == ws)))
            return Result.NotFound();
        if (!campaign.AcceptsOffers(today)) return Result.Invalid("This brief is closed.");
        if (campaign.OwnerId == ws) return Result.Invalid("This workspace cannot apply to its own brief.");
        if (await data.Proposals.AnyAsync(p => p.CreatorId == ws && p.CampaignId == campaignId))
            return Result.Conflict("You already submitted a proposal for this brief.");
        var name = await data.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).SingleAsync();
        var proposal = new Proposal
        {
            Id = Guid.NewGuid(), CreatorId = ws, CampaignId = campaignId, Pitch = terms.Pitch.Trim(), Fee = terms.Fee,
            Currency = campaign.Currency, CreatedUtc = clock.GetUtcNow().UtcDateTime
        };
        data.Proposals.Add(proposal);
        data.OfferVersions.Add(new OfferVersion { ProposalId = proposal.Id, AuthorId = ws, Scope = proposal.Pitch, Fee = terms.Fee, Currency = proposal.Currency, CreatedUtc = proposal.CreatedUtc });
        PartnershipQueries.Notify(data, campaign.OwnerId, proposal.Id, $"{name} sent a proposal for {campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), proposal.Id, "to=Proposed");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("A proposal already exists for this brief."); }
        return Result<Guid>.Ok(proposal.Id, "Your application was sent.");
    }

    /// <summary>
    /// A campaign owner sends terms to a creator on one of its open campaigns (proposal.send). The creator decides first.
    /// The creator must be a public, active creator workspace; any other id is treated as not found.
    /// </summary>
    public async Task<Result<Guid>> ProposeAsync(ActorContext actor, ProposeRequest request)
    {
        if (!actor.Has(Permissions.ProposalSend)) return Result.Forbidden();
        var terms = new ProposalTerms(request.Pitch ?? "", request.Fee);
        if (PartnershipQueries.ValidateTerms(terms) is { } invalid) return Result.Invalid(invalid);
        var ws = actor.Workspace;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == request.CampaignId && c.OwnerId == ws);
        if (campaign == null) return Result.NotFound();
        var creator = await data.Workspaces.AsNoTracking()
            .Where(w => w.Id == request.CreatorId && w.Type == WorkspaceType.Creator && w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active)
            .Select(w => new { w.Id, w.Name }).SingleOrDefaultAsync();
        if (creator == null) return Result.NotFound();
        if (!campaign.AcceptsOffers(today)) return Result.Invalid("Publish an open campaign before sending proposals for it.");
        if (await data.Proposals.AnyAsync(p => p.CreatorId == creator.Id && p.CampaignId == campaign.Id))
            return Result.Conflict($"{creator.Name} already has a proposal for this campaign.");
        var now = clock.GetUtcNow().UtcDateTime;
        Proposal proposal;
        try { proposal = Proposal.OfferFromOwner(Guid.NewGuid(), campaign, creator.Id, terms.Pitch.Trim(), terms.Fee, now); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.Proposals.Add(proposal);
        data.OfferVersions.Add(new OfferVersion { ProposalId = proposal.Id, AuthorId = ws, Scope = proposal.Pitch, Fee = terms.Fee, Currency = proposal.Currency, CreatedUtc = now });
        var name = await data.Workspaces.Where(w => w.Id == ws).Select(w => w.Name).SingleAsync();
        PartnershipQueries.Notify(data, creator.Id, proposal.Id, $"{name} sent you a proposal for {campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), proposal.Id, "to=Proposed;by=owner");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict($"{creator.Name} already has a proposal for this campaign."); }
        return Result<Guid>.Ok(proposal.Id, $"Proposal sent to {creator.Name}.");
    }

    public async Task<Result> CounterAsync(ActorContext actor, Guid id, int revision, ProposalTerms terms)
    {
        if (!actor.Has(Permissions.ProposalSend)) return Result.Forbidden();
        if (PartnershipQueries.ValidateTerms(terms) is { } invalid) return Result.Invalid(invalid);
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (deal.Revision != revision) return Result.Conflict("Review the latest terms before countering.");
        try { deal.Counter(actor.Workspace, terms.Pitch.Trim(), terms.Fee); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.OfferVersions.Add(new OfferVersion { ProposalId = deal.Id, AuthorId = actor.Workspace, Scope = deal.Pitch, Fee = terms.Fee, Currency = deal.Currency, CreatedUtc = clock.GetUtcNow().UtcDateTime });
        PartnershipQueries.Notify(data, PartnershipQueries.OtherParty(deal, actor.Workspace), deal.Id, $"New terms proposed for {deal.Campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalCountered, nameof(Proposal), deal.Id, $"fee={terms.Fee:0.###} {deal.Currency}");
        return await SaveConcurrent("The terms have changed. Review the latest offer.", "Counteroffer sent.");
    }

    /// <summary>The permission depends on the transition; the domain then checks which party may make it.</summary>
    public static string PermissionFor(DealStage current, DealStage next) => (current, next) switch
    {
        (DealStage.Proposed, DealStage.Withdrawn) => Permissions.ProposalSend,
        (DealStage.Proposed, _) => Permissions.ProposalAccept,
        (DealStage.Accepted, DealStage.Submitted) => Permissions.ContentSubmit,
        (DealStage.Submitted, DealStage.Completed) => Permissions.CollaborationComplete,
        (DealStage.Submitted, DealStage.Accepted) => Permissions.ContentApprove,
        _ => Permissions.ProposalAccept
    };

    /// <summary>
    /// The only permission checked is the transition's own (accept, submit, approve, complete); proposal.read is not
    /// required, so a content manager can review work on a collaboration they can see.
    /// </summary>
    public async Task<Result> ChangeStageAsync(ActorContext actor, Guid id, DealStage next, string? url, int revision)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (!Enum.IsDefined(next)) return Result.Invalid("This action is unavailable at the current stage.");
        if (!actor.Has(PermissionFor(deal.Stage, next))) return Result.Forbidden();
        if (deal.Revision != revision) return Result.Conflict("The partnership changed. Check the latest details.");
        var from = deal.Stage;
        try { deal.Transition(actor.Workspace, next, url); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        PartnershipQueries.Notify(data, PartnershipQueries.OtherParty(deal, actor.Workspace), deal.Id, $"{deal.Campaign.Title} · {next}");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), deal.Id, $"from={from};to={next}");
        // The transition, its notification and its audit entry commit in one transaction.
        return await SaveConcurrent("Someone updated this partnership. Review its current stage.", next switch
        {
            DealStage.Accepted when from == DealStage.Proposed => "Agreement accepted. The collaboration is open for both of you.",
            DealStage.Declined => "Proposal declined.",
            DealStage.Withdrawn => "Offer withdrawn.",
            DealStage.Submitted => "Work submitted for review.",
            DealStage.Completed => "Collaboration completed.",
            _ => null
        });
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
            .Select(m => new MessageDto(m.Sender.Name, m.Body, m.SentUtc, m.SenderId == ws)).ToListAsync();
        return new ConversationDto(deal.Id, deal.Title, deal.Partner, deal.Stage, messages, actor.Has(Permissions.MessageSend),
            actor.Has(Permissions.ProposalRead) || (PartnershipQueries.IsCollaboration(deal.Stage) && actor.Has(Permissions.CollaborationRead)));
    }

    public async Task<Result> SendMessageAsync(ActorContext actor, Guid id, string body)
    {
        if (!actor.Has(Permissions.MessageSend)) return Result.Forbidden();
        var deal = await PartnershipQueries.LoadForUpdate(data, actor.Workspace, id);
        if (deal == null) return Result.NotFound();
        if (string.IsNullOrWhiteSpace(body) || body.Trim().Length > 2000)
            return Result.Invalid("Write a message between 1 and 2,000 characters.");
        AddMessage(data, clock, deal, actor.Workspace, body.Trim(), $"New message in {deal.Campaign.Title}.");
        await data.SaveChangesAsync();
        return Result.Ok();
    }

    internal static void AddMessage(IPartnerlyData data, TimeProvider clock, Proposal deal, Guid sender, string body, string notice)
    {
        data.Messages.Add(new WorkspaceMessage { ProposalId = deal.Id, SenderId = sender, Body = body, SentUtc = clock.GetUtcNow().UtcDateTime });
        PartnershipQueries.Notify(data, PartnershipQueries.OtherParty(deal, sender), deal.Id, notice);
    }

    private async Task<Result> SaveConcurrent(string conflictMessage, string? success = null)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict(conflictMessage); }
        return Result.Ok(success);
    }
}
