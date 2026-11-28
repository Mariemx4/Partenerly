using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step B3: kinds, display-time permission checks, per-user read state, links and the events that notify.</summary>
public sealed class V2bNotificationTests(World w) : IClassFixture<World>
{
    private static ActorContext Without(ActorContext actor, string permission) =>
        actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };

    private Task<T> Notes<T>(Func<NotificationService, Task<T>> f) => w.Call(f);

    private async Task<IReadOnlyList<NotificationDto>> List(ActorContext actor) => (await Notes(s => s.ListAsync(actor))).Value!;

    private async Task<int> Unread(ActorContext actor) => (await w.Call<WorkspaceService, FrameDto>(s => s.FrameAsync(actor))).Unread;

    [Fact]
    public async Task Every_listed_event_notifies_with_its_kind_and_no_amounts()
    {
        var id = await w.NewDealAsync();                                     // proposal.received → brand
        Assert.True((await w.Counter(id, w.Brand, w.Terms(850m))).Succeeded); // proposal.countered → creator
        Assert.True((await w.Accept(id, w.Creator)).Succeeded);               // proposal.accepted → brand
        Assert.True((await w.Call<PartnershipService, Result>(s => s.SendMessageAsync(w.Creator, id, "Hello"))).Succeeded); // message.received
        var c = await w.Collaboration(id);
        var reel = c.Deliverables[0];
        Assert.True((await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, reel.Id, reel.Revision, new SubmitContentRequest("https://example.test/v1", "v1")))).Succeeded);
        var d = (await w.Collaboration(id)).Deliverables[0];
        Assert.True((await w.Call<ContentService, Result>(s => s.ReviewAsync(w.Brand, id, d.Id, d.Revision, new ReviewContentRequest(d.Latest!.Id, ReviewDecision.ChangesRequested, "Warmer light")))).Succeeded);
        d = (await w.Collaboration(id)).Deliverables[0];
        Assert.True((await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, d.Id, d.Revision, new SubmitContentRequest("https://example.test/v2", "v2")))).Succeeded);
        d = (await w.Collaboration(id)).Deliverables[0];
        Assert.True((await w.Call<ContentService, Result>(s => s.ReviewAsync(w.Brand, id, d.Id, d.Revision, new ReviewContentRequest(d.Latest!.Id, ReviewDecision.Approved, null)))).Succeeded);
        var deposit = c.Obligations[0];
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);                     // payment.reported → creator
        var o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.True((await w.Call<PaymentService, Result>(s => s.RejectAsync(w.Creator, deposit.Id, o.OpenReport!.Id, o.Revision, "No"))).Succeeded); // rejected
        o = await w.Obligation(id, deposit.Id);
        Assert.True((await w.Call<PaymentService, Result>(s => s.DisputeAsync(w.Brand, deposit.Id, o.Revision, "It was sent"))).Succeeded); // disputed
        var meeting = await w.ScheduleAsync(w.Brand, id);                                                     // meeting.invited
        Assert.True((await w.Call<CalendarService, Result<Guid>>(s => s.RespondAsync(w.Creator, meeting, 1, RsvpResponse.Accepted))).Succeeded);
        var m = (await w.Collaboration(id)).Meetings.Single();
        Assert.True((await w.Call<CalendarService, Result<Guid>>(s => s.RescheduleAsync(w.Creator, meeting, m.Revision, w.Meeting(daysAhead: 3)))).Succeeded);
        m = (await w.Collaboration(id)).Meetings.Single();
        Assert.True((await w.Call<CalendarService, Result<Guid>>(s => s.CancelAsync(w.Brand, meeting, m.Revision, null))).Succeeded);
        Assert.True((await w.Call<CompletionService, Result>(async s => await s.RequestCancellationAsync(w.Creator, id, (await w.Collaboration(id)).Revision, "Stop"))).Succeeded);

        var brand = await List(w.Brand);
        var creator = await List(w.Creator);
        foreach (var kind in new[] { NotificationKinds.ProposalReceived, NotificationKinds.ProposalAccepted, NotificationKinds.MessageReceived,
                     NotificationKinds.ContentSubmitted, NotificationKinds.PaymentRejected, NotificationKinds.MeetingAnswered,
                     NotificationKinds.MeetingRescheduled, NotificationKinds.CancellationRequested })
            Assert.Contains(brand, n => n.Kind == kind && n.ResourceId == id);
        foreach (var kind in new[] { NotificationKinds.ProposalCountered, NotificationKinds.ContentChangesRequested, NotificationKinds.ContentApproved,
                     NotificationKinds.PaymentReported, NotificationKinds.PaymentDisputed, NotificationKinds.MeetingInvited, NotificationKinds.MeetingCancelled })
            Assert.Contains(creator, n => n.Kind == kind && n.ResourceId == id);
        Assert.All(brand.Concat(creator), n => Assert.DoesNotContain("TND", n.Text));
        Assert.Equal(brand.OrderByDescending(n => n.CreatedUtc).ThenByDescending(n => n.Id).Select(n => n.Id), brand.Select(n => n.Id));
    }

    [Fact]
    public async Task Roles_see_only_the_kinds_they_may_read_checked_at_display_time()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var c = await w.Collaboration(id);
        Assert.True((await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, c.Deliverables[0].Id, c.Deliverables[0].Revision,
            new SubmitContentRequest("https://example.test/a", "a")))).Succeeded);
        // The brand reports the deposit and the creator confirms it: the brand gets payment.confirmed.
        Assert.True((await w.Report(w.Brand, c.Obligations[0].Id, c.Obligations[0].Revision)).Succeeded);
        Assert.True((await w.ConfirmReceipt(id, c.Obligations[0].Id)).Succeeded);

        bool Has(IReadOnlyList<NotificationDto> list, string kind) => list.Any(n => n.ResourceId == id && n.Kind == kind);
        var content = await List(w.BrandContent);
        Assert.True(Has(content, NotificationKinds.ContentSubmitted));
        Assert.False(Has(content, NotificationKinds.PaymentConfirmed));
        Assert.False(Has(content, NotificationKinds.ProposalReceived));
        var finance = await List(w.BrandFinance);
        Assert.True(Has(finance, NotificationKinds.PaymentConfirmed));
        Assert.False(Has(finance, NotificationKinds.ContentSubmitted));
        // Losing finance.read hides payment notifications on the next read; the row itself is untouched.
        Assert.False(Has(await List(Without(w.BrandFinance, Permissions.FinanceRead)), NotificationKinds.PaymentConfirmed));
        var hidden = finance.First(n => n.Kind == NotificationKinds.PaymentConfirmed && n.ResourceId == id);
        Assert.Equal(ResultStatus.NotFound, (await Notes(s => s.OpenAsync(Without(w.BrandFinance, Permissions.FinanceRead), hidden.Id))).Status);
        // Another workspace can never open it.
        Assert.Equal(ResultStatus.NotFound, (await Notes(s => s.OpenAsync(w.Outsider, hidden.Id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Notes(s => s.OpenAsync(w.Creator, hidden.Id))).Status);
        // Finance cannot open collaborations, so its payment notification leads to Finances.
        Assert.Equal(NotificationLink.Finance, hidden.Link);
        Assert.Equal((NotificationLink.Collaboration, "payments"), (await List(w.Brand)).Where(n => n.Id == hidden.Id).Select(n => (n.Link, n.Tab)).Single());
    }

    [Fact]
    public async Task Read_state_is_per_user_and_mark_all_read_works()
    {
        var id = await w.NewDealAsync();
        var note = (await List(w.Brand)).First(n => n.ResourceId == id);
        var ownerBefore = await Unread(w.Brand);
        var marketingBefore = await Unread(w.BrandMarketing);
        Assert.True(ownerBefore >= 1 && marketingBefore >= 1);
        var opened = (await Notes(s => s.OpenAsync(w.Brand, note.Id))).Value!;
        Assert.Equal((NotificationLink.Proposal, id), (opened.Link, opened.ResourceId));
        Assert.True((await Notes(s => s.OpenAsync(w.Brand, note.Id))).Succeeded); // twice is harmless
        Assert.Equal(ownerBefore - 1, await Unread(w.Brand));
        Assert.Equal(marketingBefore, await Unread(w.BrandMarketing));
        Assert.False((await List(w.BrandMarketing)).Single(n => n.Id == note.Id).IsRead);
        Assert.True((await Notes(s => s.MarkAllReadAsync(w.BrandMarketing))).Succeeded);
        Assert.Equal(0, await Unread(w.BrandMarketing));
        Assert.All(await List(w.BrandMarketing), n => Assert.True(n.IsRead));
        Assert.Equal(1, await w.Db.Data(d => d.NotificationReads.CountAsync(r => r.NotificationId == note.Id && r.UserId == w.Brand.UserId)));
    }
}
