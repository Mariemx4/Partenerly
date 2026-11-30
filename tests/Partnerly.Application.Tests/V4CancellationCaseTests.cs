using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

public sealed class V4CancellationCaseTests(World w) : IClassFixture<World>
{
    [Fact]
    public async Task Cancellation_conflicts_enter_queue_without_staff_cancelling_commercial_terms()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        async Task<Result<Guid>> Report(ActorContext actor) => await w.Call<CaseService, Result<Guid>>(s => s.ReportAsync(actor,
            new ReportRequest(CaseKind.CancellationConflict, id.ToString(), ReportCategory.Other, "We disagree about this cancellation."), []));
        Assert.Equal(ResultStatus.NotFound, (await Report(w.Brand)).Status);
        var c = await w.Collaboration(id);
        Assert.True((await w.Call<CompletionService, Result>(s => s.RequestCancellationAsync(w.Brand, id, c.Revision, "Unable to agree on cancellation."))).Succeeded);
        Assert.Equal(ResultStatus.NotFound, (await Report(w.Outsider)).Status);
        var reported = await Report(w.Creator);
        Assert.True(reported.Succeeded);
        var user = await w.Db.CreateUserAsync($"mod{Guid.NewGuid():N}@test.example");
        await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(user, PlatformRole.Moderator, null));
        var staff = ActorContext.WithoutWorkspace(user, PlatformRole.Moderator, null);
        Assert.True((await w.Call<CaseService, Result>(s => s.DecideReportAsync(staff, reported.Value, CaseOutcome.Resolved, "Policy guidance provided to the parties.", 0))).Succeeded);
        Assert.Equal(CollaborationStatus.InProgress, (await w.Collaboration(id)).Status);
        Assert.False(await w.Db.Data(d => d.CancellationDecisions.AnyAsync()));
    }
}
