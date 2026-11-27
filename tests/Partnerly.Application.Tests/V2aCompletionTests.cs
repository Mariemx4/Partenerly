using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step A5: completion by both sides, cancellation requests, and one review per side.</summary>
public sealed class V2aCompletionTests(World w) : IClassFixture<World>
{
    private Task<Result> End(Func<CompletionService, Task<Result>> f) => w.Call(f);
    private async Task<int> Rev(Guid id) => (await w.Collaboration(id)).Revision;
    private async Task<Result> Confirm(Guid id, ActorContext actor) => await End(async s => await s.ConfirmAsync(actor, id, await Rev(id)));

    private async Task ApproveAllAsync(Guid id)
    {
        foreach (var d in (await w.Collaboration(id)).Deliverables)
        {
            Assert.True((await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, d.Id, d.Revision, new SubmitContentRequest("https://example.test/" + d.Id, ""))))
                .Succeeded);
            var latest = (await w.Collaboration(id)).Deliverables.Single(x => x.Id == d.Id);
            Assert.True((await w.Call<ContentService, Result>(s => s.ReviewAsync(w.Brand, id, d.Id, latest.Revision, new ReviewContentRequest(latest.Latest!.Id, ReviewDecision.Approved, null))))
                .Succeeded);
        }
    }

    private async Task PayAllAsync(Guid id)
    {
        foreach (var o in (await w.Collaboration(id)).Obligations)
        {
            Assert.True((await w.Call<CollaborationService, Result<Guid>>(s => s.RecordPaymentAsync(w.Brand, o.Id, o.Revision))).Succeeded);
            Assert.True((await w.Call<CollaborationService, Result<Guid>>(s => s.RecordPaymentAsync(w.Creator, o.Id, o.Revision + 1))).Succeeded);
        }
    }

    private async Task<Guid> CompletedAsync()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        await ApproveAllAsync(id);
        await PayAllAsync(id);
        Assert.True((await Confirm(id, w.Brand)).Succeeded);
        Assert.True((await Confirm(id, w.Creator)).Succeeded);
        return id;
    }

    [Fact]
    public async Task Completion_is_blocked_while_deliverables_or_payments_are_open()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var blocked = await Confirm(id, w.Brand);
        Assert.Equal(ResultStatus.ValidationFailed, blocked.Status);
        Assert.Contains("2 deliverable(s) not yet approved", blocked.Message);
        Assert.Contains("2 payment(s) not yet confirmed", blocked.Message);
        await ApproveAllAsync(id);
        Assert.Contains("payment(s) not yet confirmed", (await Confirm(id, w.Creator)).Message);
        Assert.False((await w.Collaboration(id)).Completion.CanConfirm);
        await PayAllAsync(id);
        Assert.True((await w.Collaboration(id)).Completion.CanConfirm);
        Assert.Empty(await w.Db.Data(d => d.CompletionDecisions.Where(x => x.CollaborationId == id).ToListAsync()));
    }

    [Fact]
    public async Task Both_sides_confirm_then_it_is_completed_and_double_confirm_is_refused()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        await ApproveAllAsync(id);
        await PayAllAsync(id);
        Assert.True((await Confirm(id, w.Brand)).Succeeded);
        var brandView = await w.Collaboration(id);
        Assert.Equal((CollaborationStatus.InProgress, true, false), (brandView.Status, brandView.Completion.YouConfirmed, brandView.Completion.PartnerConfirmed));
        Assert.Equal(ResultStatus.ValidationFailed, (await Confirm(id, w.Brand)).Status);
        Assert.True((await Confirm(id, w.Creator)).Succeeded);
        var done = await w.Collaboration(id, w.Creator);
        Assert.Equal(CollaborationStatus.Completed, done.Status);
        Assert.Contains(done.Activity, a => a.Text == "Collaboration completed");
        Assert.Equal(ResultStatus.ValidationFailed, (await Confirm(id, w.Creator)).Status);
        Assert.Equal(2, await w.Db.Data(d => d.CompletionDecisions.CountAsync(x => x.CollaborationId == id)));
    }

    [Fact]
    public async Task Completion_needs_collaboration_complete_and_a_party()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        await ApproveAllAsync(id);
        await PayAllAsync(id);
        Assert.Equal(ResultStatus.Forbidden, (await Confirm(id, w.BrandViewer)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Confirm(id, w.BrandContent)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Confirm(id, w.BrandMarketing)).Status);
        Assert.Equal(ResultStatus.NotFound, (await End(s => s.ConfirmAsync(w.Outsider, id, 0))).Status);
        Assert.Equal(ResultStatus.NotFound, (await End(s => s.ConfirmAsync(w.Agency, id, 0))).Status);
    }

    [Fact]
    public async Task Cancellation_is_requested_then_declined_or_accepted_by_the_other_side_and_history_is_kept()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.Equal(ResultStatus.ValidationFailed, (await End(async s => await s.RequestCancellationAsync(w.Creator, id, await Rev(id), " "))).Status);
        Assert.True((await End(async s => await s.RequestCancellationAsync(w.Creator, id, await Rev(id), "Travel conflict"))).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await End(async s => await s.RequestCancellationAsync(w.Brand, id, await Rev(id), "Me too"))).Status);
        var request = (await w.Collaboration(id)).PendingCancellation!;
        Assert.Contains("cancellation request is waiting", (await Confirm(id, w.Brand)).Message);
        // The requester cannot answer their own request; viewers and outsiders cannot either.
        Assert.Equal(ResultStatus.Forbidden, (await End(async s => await s.AnswerCancellationAsync(w.Creator, id, request.Id, await Rev(id), CancellationAnswer.Accepted))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await End(async s => await s.AnswerCancellationAsync(w.BrandViewer, id, request.Id, await Rev(id), CancellationAnswer.Accepted))).Status);
        Assert.Equal(ResultStatus.NotFound, (await End(s => s.AnswerCancellationAsync(w.Outsider, id, request.Id, 0, CancellationAnswer.Accepted))).Status);
        Assert.True((await End(async s => await s.AnswerCancellationAsync(w.Brand, id, request.Id, await Rev(id), CancellationAnswer.Declined))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await End(async s => await s.AnswerCancellationAsync(w.Brand, id, request.Id, await Rev(id), CancellationAnswer.Accepted))).Status);
        Assert.Equal(CollaborationStatus.InProgress, (await w.Collaboration(id)).Status);

        Assert.True((await End(async s => await s.RequestCancellationAsync(w.Brand, id, await Rev(id), "Budget cut"))).Succeeded);
        var second = (await w.Collaboration(id)).PendingCancellation!;
        Assert.True((await End(async s => await s.AnswerCancellationAsync(w.Creator, id, second.Id, await Rev(id), CancellationAnswer.Accepted))).Succeeded);
        var cancelled = await w.Collaboration(id);
        Assert.Equal(CollaborationStatus.Cancelled, cancelled.Status);
        Assert.Equal(2, cancelled.Cancellations.Count);
        // Payment records and the agreement are preserved; nothing can be submitted or completed any more.
        Assert.Equal(2, cancelled.Obligations.Count);
        Assert.Equal(900m, cancelled.Obligations.Sum(o => o.Amount));
        Assert.All(cancelled.Deliverables, d => Assert.False(d.CanSubmit));
        Assert.Equal(ResultStatus.ValidationFailed, (await Confirm(id, w.Brand)).Status);
        Assert.Contains((await w.Call<RecordsService, Result<FinanceDto>>(s => s.FinanceAsync(w.Brand))).Value!.Rows, r => r.CollaborationId == id);
    }

    [Fact]
    public async Task Simultaneous_answers_to_a_cancellation_have_one_winner()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await End(async s => await s.RequestCancellationAsync(w.Creator, id, await Rev(id), "Change of plans"))).Succeeded);
        var c = await w.Collaboration(id);
        var request = c.PendingCancellation!.Id;
        var results = await Task.WhenAll(
            Task.Run(() => End(s => s.AnswerCancellationAsync(w.Brand, id, request, c.Revision, CancellationAnswer.Accepted))),
            Task.Run(() => End(s => s.AnswerCancellationAsync(w.Brand, id, request, c.Revision, CancellationAnswer.Declined))));
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Status == ResultStatus.Conflict);
        Assert.Equal(1, await w.Db.Data(d => d.CancellationDecisions.CountAsync(x => x.RequestId == request)));
    }

    [Fact]
    public async Task One_review_per_side_after_completion_shown_on_the_profile()
    {
        var open = await w.NewDealAsync(DealStage.Accepted);
        Assert.Equal(ResultStatus.ValidationFailed, (await End(s => s.ReviewAsync(w.Brand, open, 5, "Too early"))).Status);
        var id = await CompletedAsync();
        Assert.Equal(ResultStatus.Forbidden, (await End(s => s.ReviewAsync(w.BrandViewer, id, 5, "Nice"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await End(s => s.ReviewAsync(w.Outsider, id, 5, "Nice"))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await End(s => s.ReviewAsync(w.Brand, id, 6, "Too many stars"))).Status);
        Assert.True((await End(s => s.ReviewAsync(w.Brand, id, 5, "Clear, on time, lovely light."))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await End(s => s.ReviewAsync(w.BrandMarketing with { Permissions = w.Brand.Permissions }, id, 4, "Again"))).Status);
        Assert.True((await End(s => s.ReviewAsync(w.Creator, id, 4, "Precise brief."))).Succeeded);

        var reviews = (await w.Collaboration(id)).Reviews;
        Assert.Equal(2, reviews.Count);
        Assert.Contains(reviews, r => r.AuthorName == "Maison Test" && r.SubjectName == "Lina Test" && r.Stars == 5);
        Assert.True((await w.Call<WorkspaceService, Result>(s => s.UpdateProfileAsync(w.Creator,
            new UpdateProfileRequest("Lina Test", "Tunis", "Beauty", "Morning routines.", Listed: true)))).Succeeded);
        var profile = (await w.Call<DirectoryService, Result<DirectoryProfileDetails>>(s => s.GetAsync(w.Creator.Workspace))).Value!;
        Assert.Contains(profile.Reviews, r => r.AuthorName == "Maison Test" && r.Comment == "Clear, on time, lovely light.");
        Assert.True(profile.Partnerships >= 1);
    }

    [Fact]
    public async Task Self_reviews_and_edits_are_impossible_in_the_database()
    {
        var id = await CompletedAsync();
        Assert.True((await End(s => s.ReviewAsync(w.Brand, id, 5, "Great"))).Succeeded);
        foreach (var (sql, expected) in new[]
        {
            ($"""INSERT INTO "Reviews" ("ProposalId","AuthorId","SubjectId","Stars","Comment","CreatedUtc") VALUES ('{id}','{w.Creator.Workspace}','{w.Creator.Workspace}',5,'Me','2026-11-27')""", "CK_Reviews_NoSelfReview"),
            ($"""UPDATE "Reviews" SET "Stars" = 1 WHERE "ProposalId" = '{id}'""", "append-only"),
            ($"""DELETE FROM "CompletionDecisions" WHERE "CollaborationId" = '{id}'""", "append-only"),
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains(expected, ex.MessageText + ex.ConstraintName);
        }
    }
}
