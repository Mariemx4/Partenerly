using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step A3 (and A0): submissions, content review, revision limit, publication links and results.</summary>
public sealed class V2aContentTests(World w) : IClassFixture<World>
{
    private static ActorContext With(ActorContext actor, string permission) => actor with { Permissions = actor.Permissions.Append(permission).ToHashSet() };
    private static ActorContext Without(ActorContext actor, string permission) => actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };
    private Task<Result> Content(Func<ContentService, Task<Result>> f) => w.Call(f);

    private async Task<(Guid Collaboration, DeliverableDto Reel)> AcceptedAsync(int revisions = 2)
    {
        var id = await w.NewDealAsync(DealStage.Accepted, w.Terms(revisions: revisions));
        return (id, (await w.Collaboration(id)).Deliverables.Single(d => d.Type == "Reel"));
    }

    private async Task<DeliverableDto> Reel(Guid id, ActorContext? actor = null) =>
        (await w.Collaboration(id, actor ?? w.Brand)).Deliverables.Single(d => d.Type == "Reel");

    private async Task<Result> Submit(Guid id, ActorContext actor, string? link = "https://example.test/cut", string note = "First cut") =>
        await Content(s => s.SubmitAsync(actor, id, Reel(id).Result.Id, Reel(id).Result.Revision, new SubmitContentRequest(link, note)));

    private async Task<Result> Decide(Guid id, ActorContext actor, ReviewDecision decision, string? feedback = "Warmer light", Guid? submission = null)
    {
        var reel = await Reel(id);
        return await Content(s => s.ReviewAsync(actor, id, reel.Id, reel.Revision, new ReviewContentRequest(submission ?? reel.Latest!.Id, decision, feedback)));
    }

    [Fact]
    public async Task Submit_request_changes_resubmit_approve_publish_and_report()
    {
        var (id, _) = await AcceptedAsync();
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        Assert.Equal(DeliverableStatus.Submitted, (await Reel(id)).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Decide(id, w.Brand, ReviewDecision.ChangesRequested, feedback: " ")).Status);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.ChangesRequested)).Succeeded);
        Assert.True((await Submit(id, w.Creator, note: "Warmer grade")).Succeeded);
        Assert.True((await Decide(id, w.BrandContent, ReviewDecision.Approved, feedback: null)).Succeeded); // A0: content manager approves
        var reel = await Reel(id, w.Creator);
        Assert.Equal(DeliverableStatus.Approved, reel.Status);
        // Old submissions stay visible with their decisions.
        Assert.Equal([1, 2], reel.Submissions.Select(s => s.VersionNo));
        Assert.Equal((ReviewDecision.ChangesRequested, "Warmer light"), (reel.Submissions[0].Decision!.Value, reel.Submissions[0].Feedback));
        Assert.Equal(ReviewDecision.Approved, reel.Submissions[1].Decision);

        Assert.True((await Content(s => s.PublishAsync(w.Creator, id, reel.Id, reel.Revision, new PublishRequest("https://instagram.example/p/1", w.Today)))).Succeeded);
        reel = await Reel(id, w.Creator);
        Assert.Equal((DeliverableStatus.Published, "https://instagram.example/p/1"), (reel.Status, reel.Publication!.Url));
        var results = new ResultsRequest(12000, 9000, 800, null, 40, null, w.Today);
        Assert.True((await Content(s => s.ReportResultsAsync(w.Creator, id, reel.Id, results))).Succeeded);
        Assert.True((await Content(s => s.ReportResultsAsync(w.Creator, id, reel.Id, results with { Views = 15000 }))).Succeeded);
        var seen = (await Reel(id, w.BrandViewer)).Results;
        Assert.Equal([12000L, 15000L], seen.Select(r => r.Views!.Value));
        Assert.Null(seen[^1].Comments); // not recorded, not invented

        var activity = (await w.Collaboration(id)).Activity.Select(a => a.Text).ToList();
        Assert.Contains("Maison Test requested changes on 1 × Reel · Instagram v1", activity);
        Assert.Contains("Maison Test approved 1 × Reel · Instagram v2", activity);
    }

    [Fact]
    public async Task Only_the_creator_side_submits()
    {
        var (id, _) = await AcceptedAsync();
        Assert.Equal(ResultStatus.Forbidden, (await Submit(id, w.Brand)).Status);                                   // no content.submit
        Assert.Equal(ResultStatus.Forbidden, (await Submit(id, With(w.Brand, Permissions.ContentSubmit))).Status);  // wrong side
        Assert.Equal(ResultStatus.Forbidden, (await Submit(id, Without(w.Creator, Permissions.ContentSubmit))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Submit(id, w.Agency)).Status);                                   // holds content.submit, not a party
        Assert.Equal(ResultStatus.NotFound, (await Submit(id, With(w.Outsider, Permissions.ContentSubmit))).Status);
        Assert.True((await Submit(id, w.Creator)).Succeeded);
    }

    [Fact]
    public async Task Only_the_brand_side_approves()
    {
        var (id, _) = await AcceptedAsync();
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Decide(id, w.Creator, ReviewDecision.Approved)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Decide(id, With(w.Creator, Permissions.ContentApprove), ReviewDecision.Approved)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Decide(id, w.BrandViewer, ReviewDecision.Approved)).Status);
        Assert.Equal(ResultStatus.NotFound, (await Decide(id, With(w.Outsider, Permissions.ContentApprove), ReviewDecision.Approved)).Status);
        Assert.True((await Decide(id, w.BrandMarketing, ReviewDecision.Approved)).Succeeded);
    }

    [Fact]
    public async Task A_superseded_or_already_reviewed_submission_cannot_be_decided()
    {
        var (id, _) = await AcceptedAsync();
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        var first = (await Reel(id)).Latest!.Id;
        Assert.True((await Decide(id, w.Brand, ReviewDecision.ChangesRequested)).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Decide(id, w.Brand, ReviewDecision.Approved, submission: first)).Status); // already reviewed
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Decide(id, w.Brand, ReviewDecision.Approved, submission: first)).Status); // superseded
        Assert.Equal(DeliverableStatus.Submitted, (await Reel(id)).Status);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.Approved)).Succeeded);
    }

    [Fact]
    public async Task Stale_revision_and_simultaneous_reviews_are_conflicts()
    {
        var (id, reel) = await AcceptedAsync();
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        // The form was loaded before the submission: stale.
        Assert.Equal(ResultStatus.Conflict, (await Content(s => s.SubmitAsync(w.Creator, id, reel.Id, reel.Revision, new SubmitContentRequest("https://example.test/x", "")))).Status);
        var current = await Reel(id);
        var request = new ReviewContentRequest(current.Latest!.Id, ReviewDecision.Approved, null);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Content(s => s.ReviewAsync(w.Brand, id, current.Id, current.Revision, request)))));
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Status == ResultStatus.Conflict);
        Assert.Equal(1, await w.Db.Data(d => d.ContentReviews.CountAsync(r => r.SubmissionId == current.Latest.Id)));
    }

    [Fact]
    public async Task Revision_limit_blocks_resubmission_with_a_clear_message()
    {
        var (id, _) = await AcceptedAsync(revisions: 1);
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.ChangesRequested)).Succeeded);
        Assert.True((await Submit(id, w.Creator)).Succeeded);                 // the one included revision
        Assert.True((await Reel(id)).LastRound);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.ChangesRequested)).Succeeded);
        var blocked = await Submit(id, w.Creator);
        Assert.Equal(ResultStatus.ValidationFailed, blocked.Status);
        Assert.Contains("1 included revision round(s) are used up", blocked.Message);
        var view = await Reel(id, w.Creator);
        Assert.False(view.CanSubmit);
        Assert.True(view.RoundsUsedUp);
    }

    [Theory]
    [InlineData("http://example.test/cut")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:secret@example.test/cut")]
    [InlineData("ftp://example.test/cut")]
    [InlineData("/relative/path")]
    public async Task Links_must_be_https(string link)
    {
        var (id, _) = await AcceptedAsync();
        Assert.Equal(ResultStatus.ValidationFailed, (await Submit(id, w.Creator, link)).Status);
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.Approved)).Succeeded);
        var reel = await Reel(id);
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.PublishAsync(w.Creator, id, reel.Id, reel.Revision, new PublishRequest(link, w.Today)))).Status);
    }

    [Fact]
    public async Task A_submission_needs_a_link_or_a_file()
    {
        var (id, _) = await AcceptedAsync();
        var result = await Submit(id, w.Creator, link: null);
        Assert.Equal(ResultStatus.ValidationFailed, result.Status);
        Assert.Contains("HTTPS link or a file", result.Message);
    }

    [Fact]
    public async Task Publication_needs_approval_and_results_need_a_publication()
    {
        var (id, _) = await AcceptedAsync();
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        var reel = await Reel(id);
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.PublishAsync(w.Creator, id, reel.Id, reel.Revision, new PublishRequest("https://example.test/live", w.Today)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.ReportResultsAsync(w.Creator, id, reel.Id, new ResultsRequest(1, null, null, null, null, null, w.Today)))).Status);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.Approved)).Succeeded);
        reel = await Reel(id);
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.PublishAsync(w.Creator, id, reel.Id, reel.Revision, new PublishRequest("https://example.test/live", w.Today.AddDays(1))))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Content(s => s.PublishAsync(With(w.Brand, Permissions.ContentSubmit), id, reel.Id, reel.Revision, new PublishRequest("https://example.test/live", w.Today)))).Status);
        Assert.True((await Content(s => s.PublishAsync(w.Creator, id, reel.Id, reel.Revision, new PublishRequest("https://example.test/live", w.Today)))).Succeeded);
        // Blank, negative or future-dated results are refused; the brand never reports them.
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.ReportResultsAsync(w.Creator, id, reel.Id, new ResultsRequest(null, null, null, null, null, null, w.Today)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.ReportResultsAsync(w.Creator, id, reel.Id, new ResultsRequest(-1, null, null, null, null, null, w.Today)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Content(s => s.ReportResultsAsync(w.Creator, id, reel.Id, new ResultsRequest(5, null, null, null, null, null, w.Today.AddDays(1))))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Content(s => s.ReportResultsAsync(With(w.Brand, Permissions.ReportSubmit), id, reel.Id, new ResultsRequest(5, null, null, null, null, null, w.Today)))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Content(s => s.ReportResultsAsync(w.Agency, id, reel.Id, new ResultsRequest(5, null, null, null, null, null, w.Today)))).Status);
    }

    [Fact]
    public async Task Submissions_and_reviews_are_append_only_in_the_database()
    {
        var (id, _) = await AcceptedAsync();
        Assert.True((await Submit(id, w.Creator)).Succeeded);
        Assert.True((await Decide(id, w.Brand, ReviewDecision.ChangesRequested)).Succeeded);
        var submission = (await Reel(id)).Latest!.Id;
        foreach (var sql in new[]
        {
            $"""UPDATE "Submissions" SET "Link" = 'https://evil.test' WHERE "Id" = '{submission}'""",
            $"""DELETE FROM "Submissions" WHERE "Id" = '{submission}'""",
            $"""UPDATE "ContentReviews" SET "Decision" = 'approved' WHERE "SubmissionId" = '{submission}'""",
            $"""DELETE FROM "ContentReviews" WHERE "SubmissionId" = '{submission}'""",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.MessageText);
        }
    }
}
