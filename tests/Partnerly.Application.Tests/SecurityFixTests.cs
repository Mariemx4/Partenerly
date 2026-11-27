using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

public sealed class SecurityFixTests(World w) : IClassFixture<World>
{
    [Fact]
    public async Task Publishing_invite_returns_the_same_message_whether_or_not_the_email_exists()
    {
        var existing = await w.Call<AccessService, Result>(s => s.InviteAsync(w.Brand, w.AgencyEmail, GrantKind.Agency));
        var unknown = await w.Call<AccessService, Result>(s => s.InviteAsync(w.Brand, "nobody@example.test", GrantKind.Agency));
        var wrongKind = await w.Call<AccessService, Result>(s => s.InviteAsync(w.Outsider, w.Creator.UserId + "@example.test", GrantKind.Agency));
        Assert.Equal((ResultStatus.Ok, AccessService.InviteMessage), (existing.Status, existing.Message));
        Assert.Equal((ResultStatus.Ok, AccessService.InviteMessage), (unknown.Status, unknown.Message));
        Assert.Equal((ResultStatus.Ok, AccessService.InviteMessage), (wrongKind.Status, wrongKind.Message));
        var repeat = await w.Call<AccessService, Result>(s => s.InviteAsync(w.Brand, w.AgencyEmail, GrantKind.Agency));
        Assert.Equal((ResultStatus.Ok, AccessService.InviteMessage), (repeat.Status, repeat.Message));
    }

    [Fact]
    public async Task Team_invite_returns_the_same_message_whether_or_not_the_email_exists()
    {
        var viewer = RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Agency && r.Code == "viewer").Id;
        var existing = await w.Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(w.Agency, new InviteMemberRequest(w.AgencyEmail, viewer)));
        var unknown = await w.Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(w.Agency, new InviteMemberRequest("nobody@example.test", viewer)));
        Assert.Equal(existing.Message, unknown.Message);
        Assert.Equal(TeamService.InviteSentMessage, unknown.Message);
    }

    [Fact]
    public async Task Closed_campaign_is_visible_only_to_its_workspace_and_applicants()
    {
        var id = await w.NewCampaignAsync();
        var applied = await w.Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(w.Creator, id, new ProposalTerms("Pitch", 10m)));
        Assert.True(applied.Succeeded);
        Assert.True((await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Agency, id))).Succeeded); // open: visible
        Assert.True((await w.Call<CampaignService, Result>(s => s.CloseAsync(w.Brand, id))).Succeeded);

        Assert.True((await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Brand, id))).Succeeded);
        Assert.True((await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.BrandViewer, id))).Succeeded);
        var applicant = await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Creator, id));
        Assert.True(applicant.Succeeded);
        Assert.Equal(applied.Value, applicant.Value!.OwnProposalId);
        Assert.False(applicant.Value.CanApply);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Agency, id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Outsider, id))).Status);
        // Applying to a closed brief cannot be used to probe it either.
        Assert.Equal(ResultStatus.NotFound, (await w.Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(w.Agency, id, new ProposalTerms("Pitch", 10m)))).Status);
        Assert.DoesNotContain((await w.Call<CampaignService, Result<CampaignList>>(s => s.ListAsync(w.Outsider))).Value!.Campaigns, c => c.Id == id);
    }

    [Fact]
    public async Task Past_deadline_counts_as_closed()
    {
        var id = await w.NewCampaignAsync(daysOpen: 1);
        w.Db.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(ResultStatus.NotFound, (await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Outsider, id))).Status);
        Assert.True((await w.Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(w.Brand, id))).Succeeded);
    }

    [Fact]
    public async Task Switching_to_a_workspace_without_active_membership_is_denied_and_audited()
    {
        var denied = await w.Call<ActorResolver, Result<Guid>>(r => r.SwitchAsync(w.Creator.UserId, w.Brand.Workspace, "203.0.113.9"));
        Assert.Equal(ResultStatus.NotFound, denied.Status);
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.WorkspaceSwitchDenied
            && a.UserId == w.Creator.UserId && a.WorkspaceId == w.Brand.WorkspaceId && a.IpAddress == "203.0.113.9")));
        var allowed = await w.Call<ActorResolver, Result<Guid>>(r => r.SwitchAsync(w.BrandViewer.UserId, w.Brand.Workspace, null));
        Assert.True(allowed.Succeeded);
        // A claim pointing at a foreign workspace resolves to "no workspace", never to that workspace.
        Assert.False((await w.Db.ActorAsync(w.Creator.UserId, w.Brand.Workspace)).HasWorkspace);
    }

    [Fact]
    public async Task Full_proposal_flow_writes_audit_entries()
    {
        var campaign = await w.NewCampaignAsync();
        var id = (await w.Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(w.Creator, campaign, new ProposalTerms("Six stills", 900m)))).Value;
        Assert.True((await w.Call<PartnershipService, Result>(s => s.CounterAsync(w.Brand, id, w.Revision(id).Result, new ProposalTerms("Four stills", 750m)))).Succeeded);
        await w.Move(id, w.Creator, DealStage.Accepted);
        await w.Move(id, w.Creator, DealStage.Submitted, "https://example.test/final");
        await w.Move(id, w.Brand, DealStage.Completed);
        Assert.True((await w.Call<RecordsService, Result>(s => s.RecordPaymentAsync(w.Brand, id, w.Revision(id).Result))).Succeeded);
        Assert.True((await w.Call<RecordsService, Result>(s => s.RecordPaymentAsync(w.Creator, id, w.Revision(id).Result))).Succeeded);
        Assert.True((await w.Call<RecordsService, Result>(s => s.ReviewAsync(w.Creator, id, new ReviewRequest(5, "Clear brief")))).Succeeded);

        var deal = (await w.Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(w.Creator, id))).Value!;
        Assert.Equal((DealStage.Completed, TransferState.Confirmed, 750m), (deal.Stage, deal.Transfer, deal.Fee));
        Assert.Equal(2, deal.Versions.Count);
        var actions = await w.Db.Data(d => d.AuditEntries.Where(a => a.EntityId == id.ToString()).Select(a => a.Action).ToListAsync());
        Assert.Contains(AuditActions.ProposalCountered, actions);
        Assert.Equal(4, actions.Count(a => a == AuditActions.ProposalStageChanged));
        Assert.Equal(2, actions.Count(a => a == AuditActions.PaymentRecorded));
    }

    [Fact]
    public async Task Concurrent_edit_of_the_same_proposal_is_a_conflict()
    {
        var id = await w.NewDealAsync();
        var stale = await w.Revision(id);
        await w.Move(id, w.Brand, DealStage.Accepted);
        var late = await w.Call<PartnershipService, Result>(s => s.ChangeStageAsync(w.Brand, id, DealStage.Declined, null, stale));
        Assert.Equal(ResultStatus.Conflict, late.Status);
    }
}
