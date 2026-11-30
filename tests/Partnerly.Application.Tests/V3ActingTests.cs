using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step C2: an agency acting for a client — scope, effective permissions, client ownership, approval, IDOR, dual representation, audit.</summary>
public sealed class V3ActingTests(World w) : IClassFixture<World>
{
    private Task<T> M<T>(Func<MandateService, Task<T>> f) => w.Call(f);
    private Task<T> Deals<T>(Func<PartnershipService, Task<T>> f) => w.Call(f);
    private Task<T> Campaigns<T>(Func<CampaignService, Task<T>> f) => w.Call(f);

    private sealed record Client(ActorContext Owner, ActorContext Agency, Guid MandateId);

    /// <summary>Accepts the latest version as <paramref name="actor"/>, reading the details as that actor.</summary>
    private async Task<Result> Accept(Guid id, ActorContext actor)
    {
        var d = (await Deals(s => s.GetAsync(actor, id))).Value!;
        return await Deals(s => s.AcceptAsync(actor, id, d.VersionNo, d.Revision));
    }

    private async Task<Result> Counter(Guid id, ActorContext actor, OfferTerms terms)
    {
        var d = (await Deals(s => s.GetAsync(actor, id))).Value!;
        return await Deals(s => s.CounterAsync(actor, id, d.VersionNo, d.Revision, terms));
    }

    /// <summary>A fresh client of <paramref name="type"/> that authorized <see cref="World.Agency"/> with the given capabilities.</summary>
    private async Task<Client> ClientAsync(WorkspaceType type = WorkspaceType.Brand, bool requiresApproval = true, params string[] caps)
    {
        // Proposals go to public creators only; the world's creator starts unlisted.
        Assert.True((await w.Call<ProfileService, Result>(s => s.UpdateAsync(w.Creator, new UpdateProfileRequest("Lina Test", "Tunis", "Beauty", "Bio", true)))).Succeeded);
        var email = $"cl{Guid.NewGuid():N}@example.test";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, type, $"{type} {Guid.NewGuid().ToString("N")[..4]}");
        var owner = await w.Db.ActorAsync(user, ws);
        if (type == WorkspaceType.Creator)
            Assert.True((await w.Call<ProfileService, Result>(s => s.UpdateAsync(owner, new UpdateProfileRequest("Creator client", "Tunis", "Beauty", "Bio", true)))).Succeeded);
        var terms = new MandateTerms(caps.Length == 0 ? ["campaigns", "proposals", "messages", "deliverables", "calendar", "finance", "reports"] : caps,
            requiresApproval, 10m, null, w.Today, null, null);
        Assert.True((await M(s => s.InviteAsync(w.Agency, email, terms))).Succeeded);
        var m = (await M(s => s.ClientPageAsync(owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.AnswerAsync(owner, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Succeeded);
        var agency = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, ws);
        Assert.True(agency.IsDelegated);
        return new Client(owner, agency, m.Id);
    }

    private async Task<Guid> CampaignAsync(ActorContext actor, string title = "Agency brief")
    {
        var r = await Campaigns(s => s.CreateAsync(actor, new CreateCampaignRequest(null, title, "Brief", 1000m, w.Today.AddDays(20))));
        Assert.True(r.Succeeded, r.Message);
        return r.Value;
    }

    [Fact]
    public async Task Scope_resolution_reads_mandate_role_and_assignment_from_the_database()
    {
        var c = await ClientAsync(caps: ["campaigns", "messages"]);
        Assert.Equal((c.Owner.Workspace, WorkspaceType.Brand, w.Agency.Workspace), (c.Agency.Workspace, c.Agency.WorkspaceType!.Value, c.Agency.Home));
        Assert.Contains(Permissions.CampaignCreate, c.Agency.Permissions);
        Assert.DoesNotContain(Permissions.ProposalSend, c.Agency.Permissions);   // not in the mandate
        Assert.DoesNotContain(Permissions.TeamInvite, c.Agency.Permissions);     // never delegable
        Assert.Contains(Permissions.TeamInvite, c.Agency.HomePermissions);       // still the member's own role at home

        // A non-owner needs an active assignment; its role still caps what it may do.
        var viewerUser = await w.Db.CreateUserAsync($"av{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(viewerUser, w.Agency.Workspace, WorkspaceType.Agency, "viewer");
        Assert.False((await w.Db.ActorAsync(viewerUser, w.Agency.Workspace, c.Owner.Workspace)).IsDelegated);
        var membership = await w.Db.Data(d => d.Memberships.Where(m => m.UserId == viewerUser).Select(m => m.Id).SingleAsync());
        await w.Db.Run(async sp =>
        {
            var data = sp.GetRequiredService<IPartnerlyData>();
            data.ClientAssignments.Add(new ClientAssignment { MembershipId = membership, MandateId = c.MandateId, AgencyId = w.Agency.Workspace, AssignedUtc = w.Db.Clock.GetUtcNow().UtcDateTime });
            await data.SaveChangesAsync();
        });
        var viewer = await w.Db.ActorAsync(viewerUser, w.Agency.Workspace, c.Owner.Workspace);
        Assert.True(viewer.IsDelegated);
        Assert.Contains(Permissions.CampaignRead, viewer.Permissions);
        Assert.DoesNotContain(Permissions.CampaignCreate, viewer.Permissions);
        // Someone else's client id is ignored: the actor stays in its own agency.
        Assert.False((await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, w.Outsider.Workspace)).IsDelegated);
        Assert.False((await w.Db.ActorAsync(w.Outsider.UserId, w.Outsider.Workspace, c.Owner.Workspace)).IsDelegated);
    }

    [Fact]
    public async Task Records_created_for_a_client_belong_to_the_client()
    {
        var c = await ClientAsync();
        var id = await CampaignAsync(c.Agency);
        Assert.Equal(c.Owner.Workspace, await w.Db.Data(d => d.Campaigns.Where(x => x.Id == id).Select(x => x.OwnerId).SingleAsync()));
        Assert.True((await Campaigns(s => s.GetAsync(c.Owner, id))).Value!.IsOwner);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetForEditAsync(w.Agency, id))).Status); // the agency itself owns nothing
    }

    [Fact]
    public async Task Prior_approval_holds_the_offer_until_the_client_releases_it()
    {
        var c = await ClientAsync(requiresApproval: true);
        var campaign = await CampaignAsync(c.Agency);
        var sent = await Deals(s => s.ProposeAsync(c.Agency, new ProposeRequest(campaign, w.Creator.Workspace, w.Terms())));
        Assert.True(sent.Succeeded, sent.Message);
        var id = sent.Value;
        // The creator does not see it at all yet.
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.GetAsync(w.Creator, id))).Status);
        Assert.DoesNotContain((await Deals(s => s.ListAsync(w.Creator))).Value!, p => p.Id == id);
        var asClient = (await Deals(s => s.GetAsync(c.Owner, id))).Value!;
        Assert.Equal((DealStage.ClientApproval, true), (asClient.Stage, asClient.CanApproveRelease));
        var asAgency = (await Deals(s => s.GetAsync(c.Agency, id))).Value!;
        Assert.False(asAgency.CanApproveRelease);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ApproveAsync(c.Agency, id, 1, asClient.Revision, true))).Status);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.ApproveAsync(c.Owner, id, 2, asClient.Revision, true))).Status);
        Assert.True((await Deals(s => s.ApproveAsync(c.Owner, id, 1, asClient.Revision, true))).Succeeded);
        var creatorView = (await Deals(s => s.GetAsync(w.Creator, id))).Value!;
        Assert.Equal((DealStage.Proposed, true), (creatorView.Stage, creatorView.CanAccept));
        Assert.Contains(await w.Db.Data(d => d.Notifications.Where(n => n.ProposalId == id).Select(n => n.Kind).ToListAsync()),
            k => k == NotificationKinds.ProposalApprovalNeeded);

        // A counteroffer the agency prepares is hidden from the creator too; the creator keeps seeing version 2 only after release.
        Assert.True((await Counter(id, w.Creator, w.Terms(800m))).Succeeded);
        var d2 = (await Deals(s => s.GetAsync(c.Agency, id))).Value!;
        Assert.True((await Deals(s => s.CounterAsync(c.Agency, id, 2, d2.Revision, w.Terms(850m)))).Succeeded);
        var hidden = (await Deals(s => s.GetAsync(w.Creator, id))).Value!;
        Assert.Equal((2, 800m, DealStage.Proposed, false), (hidden.VersionNo, hidden.Latest.Fee, hidden.Stage, hidden.CanAccept));
        Assert.Equal(800m, (await Deals(s => s.ListAsync(w.Creator))).Value!.Single(p => p.Id == id).Fee);
        var d3 = (await Deals(s => s.GetAsync(c.Owner, id))).Value!;
        Assert.True((await Deals(s => s.ApproveAsync(c.Owner, id, 3, d3.Revision, false))).Succeeded);
        Assert.Equal(DealStage.Declined, (await Deals(s => s.GetAsync(w.Creator, id))).Value!.Stage);
    }

    [Fact]
    public async Task Without_prior_approval_the_agency_sends_directly_and_accepting_needs_the_accept_grant()
    {
        var c = await ClientAsync(requiresApproval: false, caps: ["campaigns", "proposals"]);
        var campaign = await CampaignAsync(c.Agency);
        var applied = await Deals(s => s.ApplyAsync(w.Creator, campaign, w.Terms()));
        Assert.True(applied.Succeeded, applied.Message);
        var d = (await Deals(s => s.GetAsync(c.Agency, applied.Value))).Value!;
        Assert.False(d.CanAccept);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.AcceptAsync(c.Agency, applied.Value, d.VersionNo, d.Revision))).Status);
        // Countering without approval goes straight to the creator.
        Assert.True((await Deals(s => s.CounterAsync(c.Agency, applied.Value, d.VersionNo, d.Revision, w.Terms(700m)))).Succeeded);
        Assert.Equal(700m, (await Deals(s => s.GetAsync(w.Creator, applied.Value))).Value!.Latest.Fee);

        var withAccept = await ClientAsync(requiresApproval: false, caps: ["campaigns", "proposals", "accept"]);
        var other = await CampaignAsync(withAccept.Agency);
        var application = await Deals(s => s.ApplyAsync(w.Creator, other, w.Terms()));
        var d2 = (await Deals(s => s.GetAsync(withAccept.Agency, application.Value))).Value!;
        Assert.True(d2.CanAccept);
        Assert.True((await Deals(s => s.AcceptAsync(withAccept.Agency, application.Value, d2.VersionNo, d2.Revision))).Succeeded);
        var collaboration = await w.Db.Data(d => d.Collaborations.SingleAsync(x => x.Id == application.Value));
        Assert.Equal(withAccept.Owner.Workspace, collaboration.OwnerId);
    }

    [Fact]
    public async Task Another_clients_ids_are_not_found_from_a_client_scope()
    {
        var a = await ClientAsync();
        var b = await ClientAsync(requiresApproval: false);
        var bCampaign = await CampaignAsync(b.Agency, "B's brief");
        var bDraft = (await Campaigns(s => s.CreateAsync(b.Agency, new CreateCampaignRequest(null, "B draft", "Brief", 10m, w.Today.AddDays(5), Publish: false)))).Value;
        var bDeal = (await Deals(s => s.ProposeAsync(b.Agency, new ProposeRequest(bCampaign, w.Creator.Workspace, w.Terms())))).Value;
        Assert.True((await Accept(bDeal, w.Creator)).Succeeded);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetAsync(a.Agency, bDraft))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetForEditAsync(a.Agency, bCampaign))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.CloseAsync(a.Agency, bCampaign))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.GetAsync(a.Agency, bDeal))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.SendMessageAsync(a.Agency, bDeal, "hi"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<CollaborationService, Result<CollaborationDetails>>(s => s.GetAsync(a.Agency, bDeal))).Status);
        var deposit = (await w.Collaboration(bDeal, w.Creator)).Obligations.First();
        Assert.Equal(ResultStatus.NotFound, (await w.Call<PaymentService, Result>(s => s.ReportAsync(a.Agency, deposit.Id, deposit.Revision,
            new ReportTransferRequest(PaymentMethod.Cash, "X", w.Today, null)))).Status);
        Assert.DoesNotContain((await w.Call<PaymentService, Result<FinanceDto>>(s => s.FinanceAsync(a.Agency))).Value!.Rows, r => r.CollaborationId == bDeal);
    }

    [Fact]
    public async Task Actions_outside_the_mandate_are_forbidden_and_never_delegable_ones_too()
    {
        var c = await ClientAsync(requiresApproval: false, caps: ["campaigns"]);
        var campaign = await CampaignAsync(c.Agency);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ProposeAsync(c.Agency, new ProposeRequest(campaign, w.Creator.Workspace, w.Terms())))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ThreadsAsync(c.Agency))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<PaymentService, Result<FinanceDto>>(s => s.FinanceAsync(c.Agency))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<ProfileService, Result<MyProfileDto>>(s => s.GetMineAsync(c.Agency))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.ClientPageAsync(c.Agency))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.RevokeAsync(c.Agency, c.MandateId, 0, true))).Status);

        var full = await ClientAsync(requiresApproval: false);
        var brief = await CampaignAsync(full.Agency);
        var deal = (await Deals(s => s.ProposeAsync(full.Agency, new ProposeRequest(brief, w.Creator.Workspace, w.Terms(0m))))).Value;
        Assert.True((await Accept(deal, w.Creator)).Succeeded);
        var collab = await w.Collaboration(deal, full.Owner);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CompletionService, Result>(s => s.ConfirmAsync(full.Agency, deal, collab.Revision))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CompletionService, Result>(s => s.RequestCancellationAsync(full.Agency, deal, collab.Revision, "x"))).Status);
    }

    [Fact]
    public async Task Revoking_drops_the_scope_on_the_next_resolution_and_keeps_the_history()
    {
        var c = await ClientAsync(requiresApproval: false);
        var campaign = await CampaignAsync(c.Agency);
        var deal = (await Deals(s => s.ProposeAsync(c.Agency, new ProposeRequest(campaign, w.Creator.Workspace, w.Terms())))).Value;
        var m = (await M(s => s.ClientPageAsync(c.Owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.RevokeAsync(c.Owner, m.Id, m.Revision, true))).Succeeded);
        var next = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, c.Owner.Workspace);
        Assert.False(next.IsDelegated);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.GetAsync(next, deal))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetForEditAsync(next, campaign))).Status);
        // History stays with the client: the proposal and its audit trail.
        Assert.True((await Deals(s => s.GetAsync(c.Owner, deal))).Succeeded);
        Assert.True((await Campaigns(s => s.GetAsync(c.Owner, campaign))).Succeeded);
        Assert.Equal(c.Owner.Workspace, await w.Db.Data(d => d.Campaigns.Where(x => x.Id == campaign).Select(x => x.OwnerId).SingleAsync()));
    }

    [Fact]
    public async Task No_dual_representation_by_an_agency_or_a_person()
    {
        var brand = await ClientAsync(requiresApproval: false);
        var creator = await ClientAsync(WorkspaceType.Creator, requiresApproval: false);
        var campaign = await CampaignAsync(brand.Agency);
        var blocked = await Deals(s => s.ProposeAsync(brand.Agency, new ProposeRequest(campaign, creator.Owner.Workspace, w.Terms())));
        Assert.Equal((ResultStatus.Forbidden, PartnershipQueries.DualMessage), (blocked.Status, blocked.Message));
        // The creator applies directly; the agency still may not decide for the brand side.
        var applied = (await Deals(s => s.ApplyAsync(creator.Owner, campaign, w.Terms()))).Value;
        var d = (await Deals(s => s.GetAsync(brand.Agency, applied))).Value!;
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.CounterAsync(brand.Agency, applied, d.VersionNo, d.Revision, w.Terms(700m)))).Status);

        // One person on both sides: a member of the creator who is also a brand member cannot accept for the brand.
        var directBrand = brand.Owner;
        await w.Db.AddMemberAsync(directBrand.UserId, w.Creator.Workspace, WorkspaceType.Creator, "owner");
        var directCampaign = await CampaignAsync(directBrand, "Direct brief");
        var application = (await Deals(s => s.ApplyAsync(w.Creator, directCampaign, w.Terms()))).Value;
        Assert.Equal(ResultStatus.Forbidden, (await Accept(application, directBrand)).Status);
    }

    [Fact]
    public async Task Delegated_actions_are_audited_with_acting_workspace_membership_and_mandate_version()
    {
        var c = await ClientAsync(requiresApproval: false);
        var campaign = await CampaignAsync(c.Agency);
        var deal = (await Deals(s => s.ProposeAsync(c.Agency, new ProposeRequest(campaign, w.Creator.Workspace, w.Terms())))).Value;
        var entry = await w.Db.Data(d => d.AuditEntries.SingleAsync(a => a.EntityId == deal.ToString() && a.Action == AuditActions.ProposalStageChanged));
        Assert.Equal((c.Owner.Workspace, w.Agency.Workspace, c.Agency.MembershipId, c.Agency.Delegation!.MandateVersionId),
            (entry.WorkspaceId!.Value, entry.ActingWorkspaceId!.Value, entry.MembershipId, entry.MandateVersionId!.Value));
        var direct = await w.Db.Data(d => d.AuditEntries.Where(a => a.Action == AuditActions.MandateAuthorized && a.WorkspaceId == c.Owner.Workspace).SingleAsync());
        Assert.Null(direct.MandateVersionId);
        Assert.Equal(direct.WorkspaceId, direct.ActingWorkspaceId);
    }
}
