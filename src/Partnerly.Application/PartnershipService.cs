using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record ProposalSummary(Guid Id, Guid CampaignId, string CampaignTitle, string CreatorName, string OwnerName, DealStage Stage,
    decimal Fee, string Currency, TransferState Transfer, DateTime CreatedUtc);
public sealed record MessageDto(string SenderName, string Body, DateTime SentUtc);
public sealed record OfferVersionDto(decimal Fee, string Currency, string Scope, string AuthorName);
public sealed record PartnershipDetails(
    Guid Id, Guid CampaignId, string CampaignTitle, string CreatorName, string OwnerName, string Pitch, decimal Fee, string Currency,
    DealStage Stage, string? Delivery, int Revision, TransferState Transfer, bool IsCampaignOwner,
    IReadOnlyList<MessageDto> Messages, IReadOnlyList<OfferVersionDto> Versions,
    bool CanDecide, bool CanCounter, bool CanSubmit, bool CanComplete, bool CanRequestChanges, bool CanMessage, bool CanSchedule,
    bool ShowTransfer, bool CanReportPayment, bool CanConfirmPayment, bool CanReview)
{
    public bool IsClosed => Stage is DealStage.Declined or DealStage.Completed;
}
public sealed record ProposalTerms(string Pitch, decimal Fee);

internal static class PartnershipQueries
{
    /// <summary>Proposals where the workspace is one of the two parties. Everything else is invisible (404).</summary>
    public static IQueryable<Proposal> VisibleTo(IPartnerlyData data, Guid workspaceId) =>
        data.Proposals.Where(p => p.CreatorId == workspaceId || p.Campaign.OwnerId == workspaceId);

    public static IQueryable<ProposalSummary> Summaries(IQueryable<Proposal> proposals) => proposals.AsNoTracking()
        .Select(p => new ProposalSummary(p.Id, p.CampaignId, p.Campaign.Title, p.Creator.Name, p.Campaign.Owner.Name, p.Stage, p.Fee,
            p.Currency, p.Transfer, p.CreatedUtc));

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

    public async Task<Result<IReadOnlyList<ProposalSummary>>> ListAsync(ActorContext actor)
    {
        if (!actor.Has(Permissions.ProposalRead)) return Result.Forbidden();
        return await PartnershipQueries.Summaries(PartnershipQueries.VisibleTo(data, actor.Workspace)
            .OrderByDescending(p => p.CreatedUtc)).ToListAsync();
    }

    public async Task<Result<PartnershipDetails>> GetAsync(ActorContext actor, Guid id)
    {
        if (!actor.Has(Permissions.ProposalRead)) return Result.Forbidden();
        var ws = actor.Workspace;
        var deal = await PartnershipQueries.VisibleTo(data, ws).AsNoTracking()
            .Include(p => p.Campaign).ThenInclude(c => c.Owner).Include(p => p.Creator).SingleOrDefaultAsync(p => p.Id == id);
        if (deal == null) return Result.NotFound();
        var owner = deal.Campaign.OwnerId == ws;
        var messages = actor.Has(Permissions.MessageRead)
            ? await data.Messages.AsNoTracking().Where(m => m.ProposalId == id).OrderBy(m => m.SentUtc).ThenBy(m => m.Id)
                .Select(m => new MessageDto(m.Sender.Name, m.Body, m.SentUtc)).ToListAsync()
            : [];
        var versions = await data.OfferVersions.AsNoTracking().Where(v => v.ProposalId == id).OrderBy(v => v.Id).ToListAsync();
        var reviewed = await data.Reviews.AnyAsync(r => r.ProposalId == id && r.AuthorId == ws);
        var mayDecide = deal.Stage == DealStage.Proposed && deal.MayDecide(ws);
        var active = deal.Stage is not (DealStage.Proposed or DealStage.Declined);
        return new PartnershipDetails(deal.Id, deal.CampaignId, deal.Campaign.Title, deal.Creator.Name, deal.Campaign.Owner.Name, deal.Pitch,
            deal.Fee, deal.Currency, deal.Stage, deal.Delivery, deal.Revision, deal.Transfer, owner, messages,
            versions.Select(v => new OfferVersionDto(v.Fee, v.Currency, v.Scope, v.AuthorId == deal.CreatorId ? deal.Creator.Name : deal.Campaign.Owner.Name)).ToList(),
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
            CanReview: deal.Stage == DealStage.Completed && !reviewed && actor.Has(Permissions.ReviewWrite));
    }

    public async Task<Result<Guid>> ApplyAsync(ActorContext actor, Guid campaignId, ProposalTerms terms)
    {
        if (!actor.Has(Permissions.ApplicationSend)) return Result.Forbidden();
        if (PartnershipQueries.ValidateTerms(terms) is { } invalid) return Result.Invalid(invalid);
        var ws = actor.Workspace;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var campaign = await data.Campaigns.SingleOrDefaultAsync(c => c.Id == campaignId);
        if (campaign == null || (!campaign.AcceptsOffers(today) && campaign.OwnerId != ws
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
        data.OfferVersions.Add(new OfferVersion { ProposalId = proposal.Id, AuthorId = ws, Scope = proposal.Pitch, Fee = terms.Fee, Currency = proposal.Currency });
        PartnershipQueries.Notify(data, campaign.OwnerId, proposal.Id, $"{name} sent a proposal for {campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalStageChanged, nameof(Proposal), proposal.Id, "to=Proposed");
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict("A proposal already exists for this brief."); }
        return proposal.Id;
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
        data.OfferVersions.Add(new OfferVersion { ProposalId = deal.Id, AuthorId = actor.Workspace, Scope = deal.Pitch, Fee = terms.Fee, Currency = deal.Currency });
        PartnershipQueries.Notify(data, PartnershipQueries.OtherParty(deal, actor.Workspace), deal.Id, $"New terms proposed for {deal.Campaign.Title}.");
        audit.Record(actor, AuditActions.ProposalCountered, nameof(Proposal), deal.Id, $"fee={terms.Fee:0.###} {deal.Currency}");
        return await SaveConcurrent("The terms have changed. Review the latest offer.");
    }

    /// <summary>The permission depends on the transition; the domain then checks which party may make it.</summary>
    public static string PermissionFor(DealStage current, DealStage next) => (current, next) switch
    {
        (DealStage.Proposed, _) => Permissions.ProposalAccept,
        (DealStage.Accepted, DealStage.Submitted) => Permissions.ContentSubmit,
        (DealStage.Submitted, DealStage.Completed) => Permissions.CollaborationComplete,
        (DealStage.Submitted, DealStage.Accepted) => Permissions.ContentApprove,
        _ => Permissions.ProposalAccept
    };

    public async Task<Result> ChangeStageAsync(ActorContext actor, Guid id, DealStage next, string? url, int revision)
    {
        if (!actor.Has(Permissions.ProposalRead)) return Result.Forbidden();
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
        return await SaveConcurrent("Someone updated this partnership. Review its current stage.");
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

    private async Task<Result> SaveConcurrent(string conflictMessage)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return Result.Conflict(conflictMessage); }
        return Result.Ok();
    }
}
