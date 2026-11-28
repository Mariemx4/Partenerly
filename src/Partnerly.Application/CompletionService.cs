using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record CompletionDto(bool YouConfirmed, bool PartnerConfirmed, DateTime? YourConfirmationUtc, IReadOnlyList<string> Blockers, bool CanConfirm);
public sealed record CancellationDto(Guid Id, string RequestedBy, bool ByYou, string Reason, DateTime CreatedUtc, CancellationAnswer? Answer, string? AnsweredBy,
    DateTime? AnsweredUtc, bool CanAnswer);
public sealed record CollaborationReviewDto(string AuthorName, string SubjectName, int Stars, string Comment, DateTime CreatedUtc, bool ByYou);

/// <summary>
/// End of a collaboration: each party confirms completion (collaboration.complete) once every deliverable is approved or
/// published and every payment obligation is paid; either party may request cancellation and the other accepts or declines
/// (collaboration.cancel). Decisions are append-only records; the collaboration row carries the concurrency token.
/// </summary>
public sealed class CompletionService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;

    internal CompletionService(IPartnerlyData data, TimeProvider clock, IAuditLog audit)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private Task<Collaboration?> LoadAsync(ActorContext actor, Guid id) =>
        CollaborationQueries.VisibleTo(data, actor.Workspace).Include(c => c.Proposal).ThenInclude(p => p.Campaign).SingleOrDefaultAsync(c => c.Id == id);

    internal async Task<bool> PendingCancellationAsync(Guid id) =>
        await data.CancellationRequests.AnyAsync(r => r.CollaborationId == id && !data.CancellationDecisions.Any(d => d.RequestId == r.Id));

    internal async Task<IReadOnlyList<string>> BlockersAsync(Guid id) => CompletionRules.Blockers(
        await data.Deliverables.AsNoTracking().Where(d => d.CollaborationId == id).ToListAsync(),
        await data.Obligations.AsNoTracking().Where(o => o.CollaborationId == id).ToListAsync(),
        await PendingCancellationAsync(id));

    public async Task<Result> ConfirmAsync(ActorContext actor, Guid id, int revision)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await LoadAsync(actor, id);
        if (c == null) return Result.NotFound();
        if (!actor.Has(Permissions.CollaborationComplete)) return Result.Forbidden();
        if (c.Revision != revision) return Result.Conflict("The collaboration changed. Review its current status.");
        var confirmed = await data.CompletionDecisions.Where(d => d.CollaborationId == id).Select(d => d.PartyWorkspaceId).ToListAsync();
        CompletionDecision decision;
        try { decision = CompletionRules.Confirm(c, actor.Workspace, actor.UserId, await BlockersAsync(id), confirmed, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.CompletionDecisions.Add(decision);
        var both = confirmed.Count == 1;
        if (both) c.Complete(Now);
        else c.Touch();
        var title = c.Proposal.Campaign.Title;
        PartnershipQueries.Notify(data, c.OtherParty(actor.Workspace), id, both ? NotificationKinds.CollaborationCompleted : NotificationKinds.CompletionConfirmed,
            both ? $"{title} is complete. You can now leave a review." : $"{title}: your partner confirmed completion. Confirm it too to close the collaboration.");
        audit.Record(actor, AuditActions.CompletionConfirmed, nameof(Collaboration), id, both ? "both=true;status=completed" : "both=false");
        return await Save("The collaboration changed at the same time. Review its current status.",
            both ? "Collaboration completed. Thank you both!" : "Completion confirmed. Waiting for your partner.");
    }

    public async Task<Result> RequestCancellationAsync(ActorContext actor, Guid id, int revision, string? reason)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await LoadAsync(actor, id);
        if (c == null) return Result.NotFound();
        if (!actor.Has(Permissions.CollaborationCancel)) return Result.Forbidden();
        if (c.Revision != revision) return Result.Conflict("The collaboration changed. Review its current status.");
        CancellationRequest request;
        try { request = CompletionRules.RequestCancellation(c, actor.Workspace, actor.UserId, reason ?? "", await PendingCancellationAsync(id), Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.CancellationRequests.Add(request);
        PartnershipQueries.Notify(data, c.OtherParty(actor.Workspace), id, NotificationKinds.CancellationRequested, $"{c.Proposal.Campaign.Title}: your partner asked to cancel the collaboration.");
        audit.Record(actor, AuditActions.CancellationRequested, nameof(CancellationRequest), request.Id, $"collaboration={id}");
        return await Save("The collaboration changed at the same time. Review its current status.", "Cancellation requested. Your partner will accept or decline.");
    }

    public async Task<Result> AnswerCancellationAsync(ActorContext actor, Guid id, Guid requestId, int revision, CancellationAnswer answer)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await LoadAsync(actor, id);
        if (c == null) return Result.NotFound();
        var request = await data.CancellationRequests.SingleOrDefaultAsync(r => r.Id == requestId && r.CollaborationId == id);
        if (request == null) return Result.NotFound();
        if (!actor.Has(Permissions.CollaborationCancel)) return Result.Forbidden();
        if (c.Revision != revision) return Result.Conflict("The collaboration changed. Review its current status.");
        var decided = await data.CancellationDecisions.AnyAsync(d => d.RequestId == requestId);
        CancellationDecision decision;
        try { decision = CompletionRules.Answer(c, request, decided, actor.Workspace, actor.UserId, answer, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("This request was already answered."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.CancellationDecisions.Add(decision);
        var accepted = answer == CancellationAnswer.Accepted;
        PartnershipQueries.Notify(data, request.RequestedByWorkspaceId, id, NotificationKinds.CancellationAnswered,
            $"{c.Proposal.Campaign.Title}: your cancellation request was {(accepted ? "accepted. The collaboration is cancelled" : "declined")}.");
        audit.Record(actor, AuditActions.CancellationAnswered, nameof(CancellationRequest), request.Id, $"collaboration={id};answer={(accepted ? "accepted" : "declined")}");
        return await Save("The collaboration changed at the same time. Review its current status.",
            accepted ? "The collaboration is cancelled. Its history and payment records are kept." : "Cancellation declined. The collaboration continues.");
    }

    /// <summary>One review per side after completion; the reviewee is always the other party (no self-review).</summary>
    public async Task<Result> ReviewAsync(ActorContext actor, Guid id, int stars, string? comment)
    {
        if (!actor.HasWorkspace) return Result.Forbidden();
        var c = await LoadAsync(actor, id);
        if (c == null) return Result.NotFound();
        if (!actor.Has(Permissions.ReviewWrite)) return Result.Forbidden();
        var reviewed = await data.Reviews.AnyAsync(r => r.ProposalId == id && r.AuthorId == actor.Workspace);
        PartnershipReview review;
        try { review = CompletionRules.Review(c, actor.Workspace, actor.UserId, stars, comment, reviewed, Now); }
        catch (SideException ex) { return Result.Forbidden(ex.Message); }
        catch (StaleVersionException) { return Result.Conflict("You have already reviewed this collaboration."); }
        catch (WorkflowException ex) { return Result.Invalid(ex.Message); }
        data.Reviews.Add(review);
        PartnershipQueries.Notify(data, review.SubjectId, id, NotificationKinds.ReviewReceived, $"{c.Proposal.Campaign.Title}: your partner left you a review.");
        audit.Record(actor, AuditActions.ReviewWritten, nameof(PartnershipReview), id, $"stars={stars}");
        // (ProposalId, AuthorId) is unique: a simultaneous duplicate is a conflict.
        return await Save("You have already reviewed this collaboration.", "Your review was published on your partner's profile.");
    }

    private async Task<Result> Save(string conflict, string success)
    {
        try { await data.SaveChangesAsync(); }
        catch (DbUpdateException) { return Result.Conflict(conflict); }
        return Result.Ok(success);
    }
}
