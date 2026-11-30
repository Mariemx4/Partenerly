using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

public sealed class V4WorkspaceNotificationTests(World w) : IClassFixture<World>
{
    [Fact]
    public async Task Mandates_fees_and_expiry_notify_only_currently_authorized_readers()
    {
        var email = $"client{Guid.NewGuid():N}@test.example";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, WorkspaceType.Brand);
        var client = await w.Db.ActorAsync(user, ws);
        var terms = new MandateTerms(["campaigns", "finance"], false, null, null, w.Today, w.Today.AddDays(1), null);
        Assert.True((await w.Call<MandateService, Result>(s => s.InviteAsync(w.Agency, email, terms))).Succeeded);
        var mandate = (await w.Call<MandateService, Result<ClientAccessPage>>(s => s.ClientPageAsync(client))).Value!.Mandates.Single();
        Assert.Contains((await Notices(client)), n => n.Kind == NotificationKinds.MandateProposed);
        Assert.True((await w.Call<MandateService, Result>(s => s.AnswerAsync(client, mandate.Id, 1, mandate.Revision, MandateAnswer.Accepted, true))).Succeeded);
        Assert.Contains((await Notices(w.Agency)), n => n.Kind == NotificationKinds.MandateAuthorized);
        var staffUser = await w.Db.CreateUserAsync($"finance{Guid.NewGuid():N}@test.example");
        await w.Db.AddMemberAsync(staffUser, w.Agency.Workspace, WorkspaceType.Agency, "finance");
        var finance = await w.Db.ActorAsync(staffUser, w.Agency.Workspace);
        var fee = (await w.Call<AgencyFeeService, Result<Guid>>(s => s.CreateAsync(w.Agency, mandate.Id, new AgencyFeeInput(AgencyFeeKind.ServiceFee, "Management", 123m, w.Today)))).Value;
        Assert.Contains(await Notices(client), n => n.Kind == NotificationKinds.AgencyFeeRecorded && n.ResourceId == fee);
        var seen = (await w.Call<PaymentService, Result<FinanceDto>>(s => s.FinanceAsync(client))).Value!.AgencyFees.Single(f => f.Id == fee);
        Assert.True((await w.Call<AgencyFeeService, Result>(s => s.ReportAsync(client, fee, seen.Revision, new ReportTransferRequest(PaymentMethod.BankTransfer, "REF", w.Today, null)))).Succeeded);
        Assert.DoesNotContain(await Notices(finance), n => n.ResourceId == fee);
        Assert.True((await w.Call<TeamService, Result>(s => s.SetAssignmentsAsync(w.Agency, finance.MembershipId!.Value, [mandate.Id]))).Succeeded);
        Assert.Contains(await Notices(finance), n => n.ResourceId == fee && n.Kind == NotificationKinds.AgencyFeeReported);
        Assert.Contains(await Notices(finance), n => n.Kind == NotificationKinds.AssignmentAdded);
        Assert.DoesNotContain(await Notices(w.Agency), n => n.Kind == NotificationKinds.AssignmentAdded);
        Assert.True((await w.Call<TeamService, Result>(s => s.SetAssignmentsAsync(w.Agency, finance.MembershipId!.Value, []))).Succeeded);
        Assert.DoesNotContain(await Notices(finance), n => n.ResourceId == fee);
        Assert.Contains(await Notices(finance), n => n.Kind == NotificationKinds.AssignmentRemoved);
        w.Db.Clock.Advance(TimeSpan.FromDays(3));
        await w.Call<MandateExpiryService, bool>(async s => { await s.RunAsync(); return true; });
        await w.Call<MandateExpiryService, bool>(async s => { await s.RunAsync(); return true; });
        Assert.Single(await Notices(client), n => n.Kind == NotificationKinds.MandateExpired);
        Assert.Single(await Notices(w.Agency), n => n.Kind == NotificationKinds.MandateExpired);
        Assert.All(await Notices(w.Agency), n => Assert.DoesNotContain("123", n.Text));
        Assert.DoesNotContain(await Notices(w.Outsider), n => n.ResourceId == fee);
    }
    private async Task<IReadOnlyList<NotificationDto>> Notices(ActorContext actor) =>
        (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(actor))).Value!;
}
