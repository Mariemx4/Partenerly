using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>A database with plan limits enforced and the draft catalog loaded (as in Development).</summary>
public sealed class PlanDb : IAsyncLifetime
{
    public TestDb Db { get; } = new() { Plans = new PlanSettings(Enforce: true, AllowUnpublished: true) };

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        await using var scope = Db.Scope();
        await ProposedPlans.EnsureAsync(scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>());
    }

    public Task DisposeAsync() => Db.DisposeAsync();
}

/// <summary>V4b E2: plans and entitlements — atomic limits, downgrades that never block existing work, the Plan tab.</summary>
public sealed class V4PlanTests(PlanDb p) : IClassFixture<PlanDb>
{
    private TestDb Db => p.Db;
    private DateOnly Today => DateOnly.FromDateTime(Db.Clock.GetUtcNow().UtcDateTime);

    private Task<T> Call<TService, T>(Func<TService, Task<T>> f) where TService : notnull => Db.Run(sp => f(sp.GetRequiredService<TService>()));

    private async Task<ActorContext> AdminAsync()
    {
        var user = await Db.CreateUserAsync($"admin{Guid.NewGuid():N}@example.test");
        return ActorContext.WithoutWorkspace(user, PlatformRole.Admin, "127.0.0.1");
    }

    private async Task<ActorContext> OwnerAsync(WorkspaceType type, string? email = null)
    {
        var (user, ws) = await Db.CreateOwnerAsync(email ?? $"o{Guid.NewGuid():N}@example.test", type, $"{type} {Guid.NewGuid().ToString("N")[..5]}");
        return await Db.ActorAsync(user, ws);
    }

    private async Task AssignAsync(ActorContext owner, string code)
    {
        var r = await Call<PlanService, Result>(async s => await s.AssignAsync(await AdminAsync(), owner.Workspace, ProposedPlans.Id(code)));
        Assert.True(r.Succeeded, r.Message);
    }

    private Task<Result<InvitationIssued>> Invite(ActorContext owner, string role = "viewer") =>
        Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(owner, new InviteMemberRequest($"m{Guid.NewGuid():N}@example.test",
            RoleCatalog.Roles.Single(r => r.WorkspaceType == owner.WorkspaceType && r.Code == role).Id)));

    private Task<Result<Guid>> Campaign(ActorContext owner, bool publish = true) =>
        Call<CampaignService, Result<Guid>>(s => s.CreateAsync(owner, new CreateCampaignRequest(null, "Brief " + Guid.NewGuid().ToString("N")[..5], "Studio shots.", 500m, Today.AddDays(14), publish)));

    private OfferTerms Terms => new(400m, Today.AddDays(2), Today.AddDays(20), "Organic social", 90, 50m, 1, "Hello", null,
        [new DeliverableSpec("Reel", "Instagram", 1, Today.AddDays(10))]);

    private async Task<ActorContext> PublicCreatorAsync()
    {
        var c = await OwnerAsync(WorkspaceType.Creator);
        await using var conn = new NpgsqlConnection(Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"""UPDATE "Workspaces" SET "Listed" = true WHERE "Id" = '{c.Workspace}'""", conn);
        await cmd.ExecuteNonQueryAsync();
        return c;
    }

    [Fact]
    public async Task Without_a_subscription_a_workspace_stays_on_the_unlimited_launch_plan()
    {
        var owner = await OwnerAsync(WorkspaceType.Brand);
        for (var i = 0; i < 6; i++) Assert.True((await Invite(owner)).Succeeded);
        var page = (await Call<PlanService, Result<PlanPage>>(s => s.PageAsync(owner))).Value!;
        Assert.Equal(("Launch", true), (page.PlanName, page.Internal));
        Assert.All(page.Usage, u => Assert.Null(u.Limit));
        Assert.Equal(7, page.Usage.Single(u => u.Feature == PlanFeatures.TeamSeats).Used);
        Assert.Contains(page.Catalog, c => c.Code == "brand-studio" && !c.Published);
    }

    [Fact]
    public async Task Two_simultaneous_invites_for_the_last_free_seat_have_one_winner()
    {
        var owner = await OwnerAsync(WorkspaceType.Brand);
        await AssignAsync(owner, "brand-business"); // 5 seats
        for (var i = 0; i < 3; i++) Assert.True((await Invite(owner)).Succeeded); // owner + 3 pending = 4
        var results = await Task.WhenAll(Invite(owner), Invite(owner));
        Assert.Single(results, r => r.Succeeded);
        var refused = Assert.Single(results, r => !r.Succeeded);
        Assert.Equal(ResultStatus.Conflict, refused.Status);
        Assert.Equal(PlanFeatures.Full(PlanFeatures.TeamSeats), refused.Message);
        Assert.Equal(5, await Db.Data(d => d.Invitations.CountAsync(i => i.WorkspaceId == owner.Workspace && i.Status == InvitationStatus.Pending)) + 1);
        // Re-inviting the same address replaces its own pending invitation, so it still fits.
        var email = (await Db.Data(d => d.Invitations.Where(i => i.WorkspaceId == owner.Workspace && i.Status == InvitationStatus.Pending).Select(i => i.Email).FirstAsync()));
        Assert.True((await Call<TeamService, Result<InvitationIssued>>(s => s.InviteAsync(owner, new InviteMemberRequest(email,
            RoleCatalog.Roles.Single(r => r.WorkspaceType == WorkspaceType.Brand && r.Code == "viewer").Id)))).Succeeded);
    }

    [Fact]
    public async Task Campaign_limits_apply_to_new_publications_and_a_downgrade_never_blocks_existing_work()
    {
        var owner = await OwnerAsync(WorkspaceType.Brand);
        await AssignAsync(owner, "brand-studio"); // 3 active campaigns
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++) ids.Add((await Campaign(owner)).Value);
        Assert.Equal(ResultStatus.Conflict, (await Campaign(owner)).Status);
        var draft = await Campaign(owner, publish: false); // drafts consume nothing
        Assert.True(draft.Succeeded);
        var edit = (await Call<CampaignService, Result<CampaignEdit>>(s => s.GetForEditAsync(owner, draft.Value))).Value!;
        Assert.Equal(ResultStatus.Conflict, (await Call<CampaignService, Result>(s => s.PublishAsync(owner, draft.Value, edit.Revision))).Status);

        // Downgrade to Discover (0 campaigns): existing campaigns stay readable and can be closed; nothing new is published.
        await AssignAsync(owner, "brand-discover");
        Assert.True((await Call<CampaignService, Result<CampaignDetails>>(s => s.GetAsync(owner, ids[0]))).Succeeded);
        Assert.True((await Call<CampaignService, Result>(s => s.CloseAsync(owner, ids[0]))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await Campaign(owner)).Status);
    }

    [Fact]
    public async Task Proposals_per_month_and_active_collaborations_are_limited_for_new_ones_only()
    {
        var brand = await OwnerAsync(WorkspaceType.Brand);
        await AssignAsync(brand, "brand-studio");
        var campaign = (await Campaign(brand)).Value;
        await AssignAsync(brand, "brand-discover"); // 3 proposals a month, 1 active collaboration
        var creators = new List<ActorContext>();
        for (var i = 0; i < 4; i++) creators.Add(await PublicCreatorAsync());
        var proposals = new List<Result<Guid>>();
        foreach (var c in creators) proposals.Add(await Call<PartnershipService, Result<Guid>>(s => s.ProposeAsync(brand, new ProposeRequest(campaign, c.Workspace, Terms))));
        Assert.Equal([true, true, true, false], proposals.Select(r => r.Succeeded));
        Assert.Equal(PlanFeatures.Full(PlanFeatures.ProposalsPerMonth), proposals[3].Message);

        async Task<Result> Accept(ActorContext creator, Guid id)
        {
            var d = (await Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(creator, id))).Value!;
            return await Call<PartnershipService, Result>(s => s.AcceptAsync(creator, id, d.VersionNo, d.Revision));
        }
        Assert.True((await Accept(creators[0], proposals[0].Value)).Succeeded);
        var second = await Accept(creators[1], proposals[1].Value);
        Assert.Equal(ResultStatus.Conflict, second.Status);
        Assert.Contains("other party's plan", second.Message);
        // The existing collaboration is untouched and still open for work.
        Assert.True((await Call<CollaborationService, Result<CollaborationDetails>>(s => s.GetAsync(brand, proposals[0].Value))).Succeeded);
        // The creator side can still answer: declining the proposal it cannot accept is not capacity-consuming.
        var d2 = (await Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(creators[1], proposals[1].Value))).Value!;
        Assert.True((await Call<PartnershipService, Result>(s => s.ChangeStageAsync(creators[1], proposals[1].Value, DealStage.Declined, d2.Revision))).Succeeded);
    }

    [Fact]
    public async Task Agency_client_workspaces_are_limited_to_the_plan()
    {
        var agency = await OwnerAsync(WorkspaceType.Agency);
        await AssignAsync(agency, "agency"); // 5 client workspaces
        var terms = new MandateTerms(["campaigns"], false, null, null, Today, null, null);
        for (var i = 0; i < 5; i++)
        {
            var email = $"client{Guid.NewGuid():N}@example.test";
            await OwnerAsync(WorkspaceType.Brand, email);
            Assert.True((await Call<MandateService, Result>(s => s.InviteAsync(agency, email, terms))).Succeeded);
        }
        var sixth = $"client{Guid.NewGuid():N}@example.test";
        await OwnerAsync(WorkspaceType.Brand, sixth);
        var refused = await Call<MandateService, Result>(s => s.InviteAsync(agency, sixth, terms));
        Assert.Equal(ResultStatus.Conflict, refused.Status);
        Assert.Equal(5, await Db.Data(d => d.Mandates.CountAsync(m => m.AgencyId == agency.Workspace)));
    }

    [Fact]
    public async Task Only_owners_see_the_plan_and_only_admins_assign_published_plans()
    {
        var owner = await OwnerAsync(WorkspaceType.Brand);
        var viewerUser = await Db.CreateUserAsync($"v{Guid.NewGuid():N}@example.test");
        await Db.AddMemberAsync(viewerUser, owner.Workspace, WorkspaceType.Brand, "viewer");
        var viewer = await Db.ActorAsync(viewerUser, owner.Workspace);
        Assert.Equal(ResultStatus.Forbidden, (await Call<PlanService, Result<PlanPage>>(s => s.PageAsync(viewer))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Call<PlanService, Result>(s => s.AssignAsync(owner, owner.Workspace, ProposedPlans.Id("brand-business")))).Status);
        var moderator = owner with { PlatformRole = PlatformRole.Moderator };
        Assert.Equal(ResultStatus.Forbidden, (await Call<PlanService, Result>(s => s.AssignAsync(moderator, owner.Workspace, ProposedPlans.Id("brand-business")))).Status);
        // With production settings the draft (unpublished) catalog cannot be assigned, and a plan of another type never.
        var admin = await AdminAsync();
        var production = await Db.Run(async sp =>
        {
            var service = new PlanService(sp.GetRequiredService<IPartnerlyData>(), Db.Clock, sp.GetRequiredService<IAuditLog>(),
                sp.GetRequiredService<Entitlements>(), new PlanSettings(Enforce: true, AllowUnpublished: false));
            return await service.AssignAsync(admin, owner.Workspace, ProposedPlans.Id("brand-business"));
        });
        Assert.Equal(ResultStatus.ValidationFailed, production.Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Call<PlanService, Result>(s => s.AssignAsync(admin, owner.Workspace, ProposedPlans.Id("agency")))).Status);
    }

    [Fact]
    public async Task Migration_adds_the_plan_tables_up_down_up_and_keeps_workspaces()
    {
        var workspaces = await Db.Data(d => d.Workspaces.CountAsync());
        await using var scope = Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_PlansAndSubscriptions")).Last());
        await migrator.MigrateAsync();
        await ProposedPlans.EnsureAsync(context);
        Assert.Equal(workspaces, await Db.Data(d => d.Workspaces.CountAsync()));
        Assert.Equal(3, await Db.Data(d => d.Plans.CountAsync(p => p.IsInternal)));
    }
}
