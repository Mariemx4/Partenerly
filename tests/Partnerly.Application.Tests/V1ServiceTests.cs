using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>V1 use cases: allowed and denied cases, cross-workspace 404s and revision conflicts, on the services (no MVC).</summary>
public sealed class V1ServiceTests(World w) : IClassFixture<World>
{
    private static ActorContext Without(ActorContext actor, string permission) =>
        actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };

    private Task<T> Campaigns<T>(Func<CampaignService, Task<T>> f) => w.Call(f);
    private Task<T> Deals<T>(Func<PartnershipService, Task<T>> f) => w.Call(f);
    private DateOnly Today => DateOnly.FromDateTime(w.Db.Clock.GetUtcNow().UtcDateTime);

    private async Task<Guid> Draft(ActorContext? owner = null)
    {
        var result = await Campaigns(s => s.CreateAsync(owner ?? w.Brand, new CreateCampaignRequest(null, "Draft " + Guid.NewGuid().ToString("N")[..6],
            "Secret brief.", 500m, Today.AddDays(10), Publish: false)));
        Assert.True(result.Succeeded, result.Message);
        return result.Value;
    }

    [Fact]
    public async Task Drafts_are_visible_to_their_owner_only()
    {
        var draft = await Draft();
        Assert.True((await Campaigns(s => s.GetAsync(w.Brand, draft))).Succeeded);
        Assert.True((await Campaigns(s => s.GetAsync(w.BrandViewer, draft))).Succeeded);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetAsync(w.Outsider, draft))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetAsync(w.Creator, draft))).Status);
        Assert.DoesNotContain((await Campaigns(s => s.ListAsync(w.Creator, CampaignScope.Open))).Value!.Campaigns, c => c.Id == draft);
        Assert.Contains((await Campaigns(s => s.ListAsync(w.Brand, CampaignScope.Mine, CampaignStatus.Draft))).Value!.Campaigns, c => c.Id == draft);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.ApplyAsync(w.Creator, draft, new ProposalTerms("Hello", 10m)))).Status);
    }

    [Fact]
    public async Task Publish_requires_campaign_update_and_the_current_revision()
    {
        var draft = await Draft();
        var revision = (await Campaigns(s => s.GetAsync(w.Brand, draft))).Value!.Revision;
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.PublishAsync(w.BrandViewer, draft, revision))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.PublishAsync(w.Outsider, draft, revision))).Status);
        Assert.Equal(ResultStatus.Conflict, (await Campaigns(s => s.PublishAsync(w.Brand, draft, revision + 1))).Status);
        Assert.True((await Campaigns(s => s.PublishAsync(w.BrandMarketing, draft, revision))).Succeeded);
        Assert.True((await Campaigns(s => s.GetAsync(w.Creator, draft))).Succeeded);
    }

    [Fact]
    public async Task Campaign_edit_is_owner_only_validated_and_rejects_stale_revisions()
    {
        var id = await w.NewCampaignAsync();
        var edit = (await Campaigns(s => s.GetForEditAsync(w.Brand, id))).Value!;
        var request = new UpdateCampaignRequest("Renamed brief", "New brief text.", 1500m, Today.AddDays(20));
        Assert.Equal(ResultStatus.Forbidden, (await Campaigns(s => s.UpdateAsync(w.BrandViewer, id, edit.Revision, request))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.UpdateAsync(w.Outsider, id, edit.Revision, request))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Campaigns(s => s.GetForEditAsync(w.Outsider, id))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Campaigns(s => s.UpdateAsync(w.Brand, id, edit.Revision, request with { Budget = -1 }))).Status);
        Assert.True((await Campaigns(s => s.UpdateAsync(w.Brand, id, edit.Revision, request))).Succeeded);
        // The same (now stale) form posted again loses.
        Assert.Equal(ResultStatus.Conflict, (await Campaigns(s => s.UpdateAsync(w.BrandMarketing, id, edit.Revision, request with { Title = "Other" }))).Status);
        Assert.Equal("Renamed brief", (await Campaigns(s => s.GetAsync(w.Brand, id))).Value!.Campaign.Title);
    }

    [Fact]
    public async Task Owner_can_propose_to_a_creator_and_only_the_creator_decides()
    {
        var campaign = await w.NewCampaignAsync();
        var request = new ProposeRequest(campaign, w.Creator.Workspace, "Two reels and stills.", 1200m);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ProposeAsync(w.BrandViewer, request))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.ProposeAsync(w.Outsider, request))).Status);
        // Not a creator: an id that is not a public creator workspace is not found.
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.ProposeAsync(w.Brand, request with { CreatorId = w.Agency.Workspace }))).Status);
        // New workspaces start unlisted: a creator outside the directory cannot be targeted.
        var listing = new UpdateProfileRequest("Lina Test", "Tunis", "Beauty", "Morning routines.", Listed: false);
        Assert.True((await w.Call<WorkspaceService, Result>(s => s.UpdateProfileAsync(w.Creator, listing))).Succeeded);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.ProposeAsync(w.Brand, request))).Status);
        Assert.True((await w.Call<WorkspaceService, Result>(s => s.UpdateProfileAsync(w.Creator, listing with { Listed = true }))).Succeeded);
        var sent = await Deals(s => s.ProposeAsync(w.BrandMarketing, request));
        Assert.True(sent.Succeeded, sent.Message);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.ProposeAsync(w.Brand, request))).Status);

        var id = sent.Value;
        Assert.Contains((await Deals(s => s.ListAsync(w.Creator, ProposalFilter.Received))).Value!, p => p.Id == id && p.AwaitingYou);
        Assert.Contains((await Deals(s => s.ListAsync(w.Brand, ProposalFilter.Sent))).Value!, p => p.Id == id && !p.AwaitingYou);
        // The sender cannot accept its own latest terms.
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Change(id, w.Brand, DealStage.Accepted)).Status);
        var creatorView = (await Deals(s => s.GetAsync(w.Creator, id))).Value!;
        Assert.True(creatorView.CanDecide);
        Assert.False(creatorView.CanWithdraw);
        await w.Move(id, w.Creator, DealStage.Accepted);
        Assert.Contains((await Deals(s => s.CollaborationsAsync(w.Brand))).Value!, c => c.Id == id);
        Assert.Contains((await Deals(s => s.CollaborationsAsync(w.Creator))).Value!, c => c.Id == id);
    }

    [Fact]
    public async Task Only_the_author_of_the_latest_offer_can_withdraw_it()
    {
        var id = await w.NewDealAsync();
        // The creator applied, so the brand decides and cannot withdraw.
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Change(id, w.Brand, DealStage.Withdrawn)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Change(id, Without(w.Creator, Permissions.ProposalSend), DealStage.Withdrawn)).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Change(id, w.Outsider, DealStage.Withdrawn)).Status);
        await w.Move(id, w.Creator, DealStage.Withdrawn);
        Assert.Contains((await Deals(s => s.ListAsync(w.Brand, ProposalFilter.Declined))).Value!, p => p.Id == id && p.Stage == DealStage.Withdrawn);
        // A withdrawn offer can no longer be accepted.
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Change(id, w.Brand, DealStage.Accepted)).Status);
    }

    [Fact]
    public async Task Accept_and_counter_with_a_stale_revision_conflict()
    {
        var id = await w.NewDealAsync();
        var stale = await w.Revision(id);
        Assert.True((await Deals(s => s.CounterAsync(w.Brand, id, stale, new ProposalTerms("Five stills.", 700m)))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.ChangeStageAsync(w.Creator, id, DealStage.Accepted, null, stale))).Status);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.CounterAsync(w.Creator, id, stale, new ProposalTerms("Six.", 800m)))).Status);
        var versions = (await Deals(s => s.GetAsync(w.Creator, id))).Value!.Versions;
        Assert.Equal(2, versions.Count);
        Assert.Equal(700m, versions[^1].Fee);
    }

    [Fact]
    public async Task Threads_and_conversations_are_scoped_to_the_two_parties()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.True((await Deals(s => s.SendMessageAsync(w.Creator, id, "Draft is ready."))).Succeeded);
        Assert.Contains((await Deals(s => s.ThreadsAsync(w.Brand))).Value!, t => t.ProposalId == id && t.LastBody == "Draft is ready.");
        Assert.DoesNotContain((await Deals(s => s.ThreadsAsync(w.Outsider))).Value!, t => t.ProposalId == id);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.ConversationAsync(w.Outsider, id))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ThreadsAsync(w.BrandFinance))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.ConversationAsync(w.BrandFinance, id))).Status);
        var conversation = (await Deals(s => s.ConversationAsync(w.Brand, id))).Value!;
        Assert.Contains(conversation.Messages, m => m.Body == "Draft is ready." && !m.Mine);
        Assert.Contains((await Deals(s => s.ConversationAsync(w.Creator, id))).Value!.Messages, m => m.Mine);
    }

    [Fact]
    public async Task Collaborations_need_collaboration_read_hide_open_offers_and_mask_fees_without_money_access()
    {
        var open = await w.NewDealAsync();
        var running = await w.NewDealAsync(DealStage.Accepted);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.CollaborationAsync(w.Brand, open))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Deals(s => s.CollaborationAsync(w.Outsider, running))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Deals(s => s.CollaborationsAsync(w.BrandFinance))).Status);
        Assert.Equal(900m, (await Deals(s => s.CollaborationAsync(w.BrandViewer, running))).Value!.Fee);
        // A role with collaboration.read but neither finance.read nor proposal.read never receives the fee.
        var contentOnly = Without(Without(w.BrandViewer, Permissions.ProposalRead), Permissions.FinanceRead);
        var masked = (await Deals(s => s.CollaborationAsync(contentOnly, running))).Value!;
        Assert.Equal(0m, masked.Fee);
        Assert.False(masked.CanSeeFee);
        Assert.Empty(masked.Versions);
        Assert.All((await Deals(s => s.CollaborationsAsync(contentOnly))).Value!, c => Assert.Equal(0m, c.Fee));
    }

    [Fact]
    public async Task Overview_counts_only_the_current_workspace()
    {
        var id = await w.NewDealAsync();
        var brand = (await w.Call<WorkspaceService, Result<OverviewDto>>(s => s.OverviewAsync(w.Brand))).Value!;
        Assert.True(brand.AwaitingResponse >= 1);
        Assert.Equal(NextStepKind.AnswerOffer, brand.Next.Kind);
        var outsider = (await w.Call<WorkspaceService, Result<OverviewDto>>(s => s.OverviewAsync(w.Outsider))).Value!;
        Assert.Equal(0, outsider.Deals);
        Assert.Equal(0, outsider.AwaitingResponse);
        Assert.NotEqual(id, outsider.Next.ProposalId);
        var finance = (await w.Call<WorkspaceService, Result<OverviewDto>>(s => s.OverviewAsync(w.BrandFinance))).Value!;
        Assert.Empty(finance.Active);
        Assert.Equal(0, finance.AwaitingResponse);
    }

    [Fact]
    public async Task Directory_filters_by_kind_and_known_categories_only()
    {
        var all = await w.Call<DirectoryService, DirectorySearch>(s => s.SearchAsync(null, WorkspaceType.Creator));
        Assert.All(all.Results, r => Assert.Equal(WorkspaceType.Creator, r.Type));
        Assert.NotNull(all.Categories);
        // An unknown category is ignored rather than passed to the query.
        var unknown = await w.Call<DirectoryService, DirectorySearch>(s => s.SearchAsync(null, WorkspaceType.Creator, "%' OR 1=1 --"));
        Assert.Null(unknown.Category);
        Assert.Equal(all.Results.Count, unknown.Results.Count);
    }
}
