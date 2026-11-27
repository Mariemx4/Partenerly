using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Allowed and denied case for every permission the application uses today, exercised on the services (no MVC).</summary>
public sealed class PermissionTests(World w) : IClassFixture<World>
{
    private static ActorContext Without(ActorContext actor, string permission) =>
        actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };

    private Task<T> Campaigns<T>(Func<CampaignService, Task<T>> f) => w.Call(f);
    private Task<T> Deals<T>(Func<PartnershipService, Task<T>> f) => w.Call(f);
    private Task<T> Records<T>(Func<RecordsService, Task<T>> f) => w.Call(f);

    [Fact]
    public async Task Campaign_read()
    {
        Assert.True((await Campaigns(s => s.ListAsync(w.BrandViewer))).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.ListAsync(w.BrandFinance))).Status);
        var id = await w.NewCampaignAsync();
        Assert.True((await Campaigns(s => s.GetAsync(w.Creator, id))).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.GetAsync(w.BrandFinance, id))).Status);
    }

    [Fact]
    public async Task Campaign_create()
    {
        var request = new CreateCampaignRequest(null, "Spring", "Brief", 10m, DateOnly.FromDateTime(w.Db.Clock.GetUtcNow().UtcDateTime).AddDays(3));
        Assert.True((await Campaigns(s => s.CreateAsync(w.Brand, request))).Succeeded);
        Assert.True((await Campaigns(s => s.CreateAsync(w.BrandMarketing, request))).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.CreateAsync(w.BrandViewer, request))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.CreateAsync(w.Creator, request))).Status);
    }

    [Fact]
    public async Task Campaign_update()
    {
        var id = await w.NewCampaignAsync();
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.CloseAsync(w.BrandViewer, id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.CloseAsync(w.Outsider, id))).Status);
        Assert.True((await Campaigns(s => s.CloseAsync(w.BrandMarketing, id))).Succeeded);
    }

    [Fact]
    public async Task Application_send()
    {
        var id = await w.NewCampaignAsync();
        var terms = new ProposalTerms("Pitch", 100m);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ApplyAsync(w.Outsider, id, terms))).Status);
        Assert.True((await Deals(s => s.ApplyAsync(w.Agency, id, terms))).Succeeded);
        Assert.True((await Deals(s => s.ApplyAsync(w.Creator, id, terms))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.ApplyAsync(w.Creator, id, terms))).Status);
    }

    [Fact]
    public async Task Proposal_read_and_visibility()
    {
        var id = await w.NewDealAsync();
        Assert.True((await Deals(s => s.GetAsync(w.BrandViewer, id))).Succeeded);
        Assert.True((await Deals(s => s.GetAsync(w.Creator, id))).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.GetAsync(w.BrandFinance, id))).Status);
        // A record that exists but belongs to other workspaces is reported as missing.
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.GetAsync(w.Outsider, id))).Status);
        Assert.DoesNotContain((await Deals(s => s.ListAsync(w.Outsider))).Value!, p => p.Id == id);
    }

    [Fact]
    public async Task Proposal_send_counteroffer()
    {
        var id = await w.NewDealAsync();
        var rev = await w.Revision(id);
        var terms = new ProposalTerms("Fewer stills", 800m);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.CounterAsync(w.BrandViewer, id, rev, terms))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.CounterAsync(w.Outsider, id, rev, terms))).Status);
        Assert.True((await Deals(s => s.CounterAsync(w.Brand, id, rev, terms))).Succeeded);
        // The author of the latest terms cannot counter again, and a stale revision is a conflict.
        Assert.Equal(ResultStatus.ValidationFailed, (await Deals(s => s.CounterAsync(w.Brand, id, rev + 1, terms))).Status);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.CounterAsync(w.Creator, id, rev, terms))).Status);
    }

    [Fact]
    public async Task Proposal_accept()
    {
        var id = await w.NewDealAsync();
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, w.BrandMarketing, DealStage.Accepted)).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Change(id, w.Outsider, DealStage.Accepted)).Status);
        // The creator made the latest offer and cannot accept it.
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Change(id, w.Creator, DealStage.Accepted)).Status);
        Assert.True((await w.Change(id, w.Brand, DealStage.Accepted)).Succeeded);
    }

    [Fact]
    public async Task Content_submit()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, w.Brand, DealStage.Submitted, "https://example.test/x")).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, Without(w.Creator, Permissions.ContentSubmit), DealStage.Submitted, "https://example.test/x")).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Change(id, w.Creator, DealStage.Submitted, "http://insecure.test/x")).Status);
        Assert.True((await w.Change(id, w.Creator, DealStage.Submitted, "https://example.test/x")).Succeeded);
    }

    [Fact]
    public async Task Collaboration_complete_and_content_approve()
    {
        var id = await w.NewDealAsync(DealStage.Submitted);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, w.BrandMarketing, DealStage.Completed)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, w.BrandViewer, DealStage.Accepted)).Status);
        Assert.True((await w.Change(id, w.BrandMarketing, DealStage.Accepted)).Succeeded); // request changes
        await w.Move(id, w.Creator, DealStage.Submitted, "https://example.test/v2");
        Assert.True((await w.Change(id, w.Brand, DealStage.Completed)).Succeeded);
    }

    [Fact]
    public async Task Message_send_and_read()
    {
        var id = await w.NewDealAsync();
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.SendMessageAsync(w.BrandViewer, id, "Hello"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.SendMessageAsync(w.Outsider, id, "Hello"))).Status);
        Assert.True((await Deals(s => s.SendMessageAsync(w.Brand, id, "Hello"))).Succeeded);
        Assert.Single((await Deals(s => s.GetAsync(w.Creator, id))).Value!.Messages);
        Assert.Empty((await Deals(s => s.GetAsync(w.BrandViewer, id))).Value!.Messages);
    }

    [Fact]
    public async Task Calendar_read_and_manage()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var meeting = new ScheduleMeetingRequest("Kick-off", w.Db.Clock.GetUtcNow().UtcDateTime.AddDays(2));
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.ScheduleMeetingAsync(w.BrandViewer, id, meeting))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Records(s => s.ScheduleMeetingAsync(w.Outsider, id, meeting))).Status);
        Assert.True((await Records(s => s.ScheduleMeetingAsync(w.Creator, id, meeting))).Succeeded);
        Assert.Contains((await Records(s => s.CalendarAsync(w.BrandViewer))).Value!, m => m.ProposalId == id);
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.CalendarAsync(w.BrandFinance))).Status);
        Assert.DoesNotContain((await Records(s => s.CalendarAsync(w.Outsider))).Value!, m => m.ProposalId == id);
    }

    [Fact]
    public async Task Finance_read()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.Contains((await Records(s => s.FinanceAsync(w.BrandFinance))).Value!, p => p.Id == id);
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.FinanceAsync(w.BrandViewer))).Status);
    }

    [Fact]
    public async Task Payment_report_and_confirm()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.RecordPaymentAsync(w.BrandMarketing, id, 0))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.RecordPaymentAsync(Without(w.BrandFinance, Permissions.PaymentReport), id, 0))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Records(s => s.RecordPaymentAsync(w.Outsider, id, 0))).Status);
        // The payee cannot confirm before the payer reports.
        Assert.Equal(ResultStatus.ValidationFailed, (await Records(s => s.RecordPaymentAsync(w.Creator, id, w.Revision(id).Result))).Status);
        Assert.True((await Records(s => s.RecordPaymentAsync(w.BrandFinance, id, w.Revision(id).Result))).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.RecordPaymentAsync(Without(w.Creator, Permissions.PaymentConfirm), id, w.Revision(id).Result))).Status);
        Assert.True((await Records(s => s.RecordPaymentAsync(w.Creator, id, w.Revision(id).Result))).Succeeded);
        var row = (await Records(s => s.FinanceAsync(w.Creator))).Value!.Single(p => p.Id == id);
        Assert.Equal(TransferState.Confirmed, row.Transfer);
        Assert.Equal("TND", row.Currency);
    }

    [Fact]
    public async Task Review_write()
    {
        var id = await w.NewDealAsync(DealStage.Completed);
        var review = new ReviewRequest(5, "Lovely work");
        Assert.Equal(ResultStatus.Forbidden, (await Records(s => s.ReviewAsync(w.BrandViewer, id, review))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Records(s => s.ReviewAsync(w.Outsider, id, review))).Status);
        Assert.True((await Records(s => s.ReviewAsync(w.Brand, id, review))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Records(s => s.ReviewAsync(w.BrandMarketing with { Permissions = w.Brand.Permissions }, id, review))).Status);
    }

    [Fact]
    public async Task Workspace_manage()
    {
        var update = new UpdateProfileRequest("Maison Test", "Tunis", "Skincare", "Bio", true);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<WorkspaceService, Result>(s => s.UpdateProfileAsync(w.BrandMarketing, update))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<WorkspaceService, Result<WorkspaceProfileDto>>(s => s.GetProfileAsync(w.BrandViewer))).Status);
        Assert.True((await w.Call<WorkspaceService, Result>(s => s.UpdateProfileAsync(w.Brand, update))).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Call<WorkspaceService, Result>(s => s.UpdateProfileAsync(w.Brand, update with { Bio = new string('x', 1501) }))).Status);
    }

    [Fact]
    public async Task Mandate_manage_for_publishing_grants()
    {
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<AccessService, Result>(s => s.InviteAsync(w.BrandMarketing, w.AgencyEmail, GrantKind.Agency))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<AccessService, Result>(s => s.InviteAsync(w.Creator, w.AgencyEmail, GrantKind.Agency))).Status);
        Assert.True((await w.Call<AccessService, Result>(s => s.InviteAsync(w.Brand, w.AgencyEmail, GrantKind.Agency))).Succeeded);
        var grant = (await w.Call<AccessService, Result<AccessPage>>(s => s.GetAsync(w.Agency))).Value!.Grants.Single(g => g.OwnerId == w.Brand.WorkspaceId);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<AccessService, Result>(s => s.AcceptAsync(Without(w.Agency, Permissions.MandateManage), grant.Id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<AccessService, Result>(s => s.AcceptAsync(w.Outsider, grant.Id))).Status);
        Assert.True((await w.Call<AccessService, Result>(s => s.AcceptAsync(w.Agency, grant.Id))).Succeeded);

        // The agency can now publish for the brand, until the brand revokes the grant.
        var brief = new CreateCampaignRequest(w.Brand.WorkspaceId, "Client brief", "Brief", 50m, DateOnly.FromDateTime(w.Db.Clock.GetUtcNow().UtcDateTime).AddDays(5));
        var created = await Campaigns(s => s.CreateAsync(w.Agency, brief));
        Assert.True(created.Succeeded, created.Message);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.CreateAsync(w.Outsider, brief))).Status);
        Assert.True((await w.Call<AccessService, Result>(s => s.RemoveAsync(w.Brand, grant.Id))).Succeeded);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.CreateAsync(w.Agency, brief))).Status);
    }

    [Fact]
    public async Task Platform_moderation()
    {
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<ModerationService, Result<IReadOnlyList<ModerationRow>>>(s => s.ListAsync(w.Brand))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<ModerationService, Result>(s => s.SetVisibilityAsync(w.Brand, w.Creator.Workspace, true))).Status);
        var moderator = w.Outsider with { PlatformRole = PlatformRole.Moderator };
        Assert.True((await w.Call<ModerationService, Result>(s => s.SetVisibilityAsync(moderator, w.Creator.Workspace, true))).Succeeded);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<DirectoryService, Result<DirectoryProfileDetails>>(s => s.GetAsync(w.Creator.Workspace))).Status);
        Assert.True((await w.Call<ModerationService, Result>(s => s.SetVisibilityAsync(moderator, w.Creator.Workspace, false))).Succeeded);
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.ModerationVisibility && a.WorkspaceId == w.Creator.WorkspaceId)));
    }

    [Fact]
    public async Task Signed_in_user_without_a_workspace_has_no_permissions()
    {
        var none = ActorContext.WithoutWorkspace(w.Brand.UserId, null, null);
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.ListAsync(none))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<WorkspaceService, Result<OverviewDto>>(s => s.OverviewAsync(none))).Status);
    }
}
