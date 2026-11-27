using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step A2: the collaboration workspace and its activity timeline, filtered to what the viewer may see.</summary>
public sealed class V2aWorkspaceTests(World w) : IClassFixture<World>
{
    private Task<T> Collabs<T>(Func<CollaborationService, Task<T>> f) => w.Call(f);

    private async Task<Guid> PaidDepositAsync()
    {
        var id = await w.NewDealAsync();
        Assert.True((await w.Counter(id, w.Brand, w.Terms(800m))).Succeeded);
        Assert.True((await w.Accept(id, w.Creator)).Succeeded);
        var deposit = (await w.Collaboration(id)).Obligations.Single(o => o.Kind == ObligationKind.Deposit);
        Assert.True((await Collabs(s => s.RecordPaymentAsync(w.Brand, deposit.Id, 0))).Succeeded);
        Assert.True((await w.Call<RecordsService, Result>(s => s.ScheduleMeetingAsync(w.Creator, id,
            new ScheduleMeetingRequest("Kick-off", w.Db.Clock.GetUtcNow().UtcDateTime.AddDays(1))))).Succeeded);
        return id;
    }

    [Fact]
    public async Task Owner_sees_the_full_timeline_newest_first()
    {
        var id = await PaidDepositAsync();
        var activity = (await w.Collaboration(id, w.Brand)).Activity;
        Assert.Contains(activity, a => a.Kind == ActivityKind.Terms && a.Text == "Lina Test sent the proposal · 900.000 TND");
        Assert.Contains(activity, a => a.Kind == ActivityKind.Terms && a.Text == "Maison Test sent counteroffer v2 · 800.000 TND");
        Assert.Contains(activity, a => a.Kind == ActivityKind.Agreement && a.Text.StartsWith("Lina Test accepted v2"));
        Assert.Contains(activity, a => a.Kind == ActivityKind.Payment && a.Text == "Maison Test reported the deposit transfer · 400.000 TND");
        Assert.Contains(activity, a => a.Kind == ActivityKind.Meeting && a.Text == "Meeting: Kick-off");
        Assert.Equal(activity.OrderByDescending(a => a.AtUtc).Select(a => a.Text), activity.Select(a => a.Text));
    }

    [Fact]
    public async Task Content_manager_timeline_has_no_amounts_and_no_payments()
    {
        var id = await PaidDepositAsync();
        var view = await w.Collaboration(id, w.BrandContent);
        Assert.False(view.CanSeePayments);
        Assert.Empty(view.Obligations);
        Assert.DoesNotContain(view.Activity, a => a.Kind == ActivityKind.Payment || a.Text.Contains("TND"));
        Assert.Contains(view.Activity, a => a.Text == "Maison Test sent counteroffer v2");
        Assert.True(view.CanSeeMeetings); // content managers hold calendar.read
        Assert.Single(view.Meetings);
    }

    [Fact]
    public async Task Viewer_sees_results_and_meetings_but_cannot_schedule_and_outsiders_get_404()
    {
        var id = await PaidDepositAsync();
        var viewer = await w.Collaboration(id, w.BrandViewer);
        Assert.True(viewer.CanSeeResults && viewer.CanSeeMeetings);
        Assert.False(viewer.CanSchedule);
        Assert.False(viewer.CanSeePayments);
        Assert.Equal(ResultStatus.NotFound, (await Collabs(s => s.GetAsync(w.Outsider, id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Collabs(s => s.GetAsync(w.Agency, id))).Status);
        // Finance staff read money but not the shared workspace.
        Assert.Equal(ResultStatus.Forbidden, (await Collabs(s => s.GetAsync(w.BrandFinance, id))).Status);
    }
}
