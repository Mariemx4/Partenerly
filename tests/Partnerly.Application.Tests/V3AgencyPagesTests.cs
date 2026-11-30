using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step C3: Clients, Client detail, Creators and the agency Overview — assigned-only visibility and finance gating.</summary>
public sealed class V3AgencyPagesTests(World w) : IClassFixture<World>
{
    private Task<T> A<T>(Func<AgencyService, Task<T>> f) => w.Call(f);
    private Task<T> M<T>(Func<MandateService, Task<T>> f) => w.Call(f);

    private sealed record Client(ActorContext Owner, Guid MandateId, string Name);

    private async Task<Client> ClientAsync(WorkspaceType type = WorkspaceType.Brand, params string[] caps)
    {
        var email = $"cl{Guid.NewGuid():N}@example.test";
        var name = $"Client {Guid.NewGuid().ToString("N")[..5]}";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, type, name);
        var owner = await w.Db.ActorAsync(user, ws);
        Assert.True((await M(s => s.InviteAsync(w.Agency, email, new MandateTerms(caps.Length == 0 ? ["campaigns", "proposals"] : caps, true, null, null, w.Today, null, null)))).Succeeded);
        var m = (await M(s => s.ClientPageAsync(owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.AnswerAsync(owner, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Succeeded);
        return new Client(owner, m.Id, name);
    }

    private async Task<ActorContext> MemberAsync(string role, params Guid[] assigned)
    {
        var user = await w.Db.CreateUserAsync($"{role}{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(user, w.Agency.Workspace, WorkspaceType.Agency, role);
        var membership = await w.Db.Data(d => d.Memberships.Where(m => m.UserId == user).Select(m => m.Id).SingleAsync());
        await w.Db.Run(async sp =>
        {
            var data = sp.GetRequiredService<IPartnerlyData>();
            foreach (var mandate in assigned)
                data.ClientAssignments.Add(new ClientAssignment { MembershipId = membership, MandateId = mandate, AgencyId = w.Agency.Workspace, AssignedUtc = DateTime.UtcNow });
            await data.SaveChangesAsync();
        });
        return await w.Db.ActorAsync(user, w.Agency.Workspace);
    }

    private async Task SetBudgetAsync(Guid mandate, decimal budget)
    {
        var detail = (await A(s => s.ClientAsync(w.Agency, mandate))).Value!;
        Assert.True((await A(s => s.EditClientAsync(w.Agency, mandate, detail.DetailsRevision, new EditClientRequest("contact@client.test", null, budget, 300m)))).Succeeded);
    }

    [Fact]
    public async Task Non_owners_see_only_assigned_clients_in_lists_counts_and_details()
    {
        var mine = await ClientAsync(WorkspaceType.Brand, "campaigns", "proposals", "finance");
        var notMine = await ClientAsync(WorkspaceType.Brand, "campaigns", "proposals", "finance");
        var manager = await MemberAsync("account_manager", mine.MandateId);
        var cards = (await A(s => s.ClientsAsync(manager))).Value!;
        Assert.Contains(cards, c => c.MandateId == mine.MandateId);
        Assert.DoesNotContain(cards, c => c.MandateId == notMine.MandateId);
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.ClientAsync(manager, notMine.MandateId))).Status);
        Assert.DoesNotContain((await M(s => s.AgencyPageAsync(manager))).Value!.Mandates, m => m.Id == notMine.MandateId);
        var ownerView = (await A(s => s.OverviewAsync(w.Agency))).Value!;
        var managerView = (await A(s => s.OverviewAsync(manager))).Value!;
        Assert.Contains(ownerView.Clients, c => c.MandateId == notMine.MandateId);
        Assert.DoesNotContain(managerView.Clients, c => c.MandateId == notMine.MandateId);
        Assert.True(managerView.AuthorizedClients < ownerView.AuthorizedClients);
        // An unassigned member sees no client at all, and cannot reach any by id.
        var stranger = await MemberAsync("content_manager");
        Assert.Empty((await A(s => s.ClientsAsync(stranger))).Value!);
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.ClientAsync(stranger, mine.MandateId))).Status);
        // Brands and creators have no agency pages.
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.ClientsAsync(w.Brand))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.OverviewAsync(w.Creator))).Status);
    }

    [Fact]
    public async Task Budgets_need_finance_in_the_mandate_and_finance_read_in_the_role()
    {
        var withFinance = await ClientAsync(WorkspaceType.Brand, "campaigns", "finance");
        var withoutFinance = await ClientAsync(WorkspaceType.Brand, "campaigns");
        await SetBudgetAsync(withFinance.MandateId, 5000m);
        await SetBudgetAsync(withoutFinance.MandateId, 7000m);
        var owner = (await A(s => s.ClientsAsync(w.Agency))).Value!;
        Assert.Equal((true, 5000m), (owner.Single(c => c.MandateId == withFinance.MandateId).BudgetVisible, owner.Single(c => c.MandateId == withFinance.MandateId).Budget!.Value));
        var hidden = owner.Single(c => c.MandateId == withoutFinance.MandateId);
        Assert.Equal((false, (decimal?)null), (hidden.BudgetVisible, hidden.Budget));
        Assert.Null((await A(s => s.ClientAsync(w.Agency, withoutFinance.MandateId))).Value!.Budget);
        // The 7000 was never stored: money fields are left unchanged when the member cannot see them.
        Assert.Null(await w.Db.Data(d => d.ClientDetails.Where(x => x.ClientId == withoutFinance.Owner.Workspace).Select(x => x.Budget).SingleAsync()));
        var detail = (await A(s => s.ClientAsync(w.Agency, withFinance.MandateId))).Value!;
        Assert.Equal((5000m, 300m), (detail.Budget!.Budget!.Value, detail.Budget.AgencyFee!.Value));
        // The account manager role has no finance.read: restricted even with finance in the mandate.
        var manager = await MemberAsync("account_manager", withFinance.MandateId);
        var card = (await A(s => s.ClientsAsync(manager))).Value!.Single();
        Assert.Equal((false, (decimal?)null), (card.BudgetVisible, card.Budget));
        Assert.Null((await A(s => s.ClientAsync(manager, withFinance.MandateId))).Value!.Budget);
        Assert.DoesNotContain((await A(s => s.OverviewAsync(manager))).Value!.VisibleBudgets, t => t.Amount > 0);
    }

    [Fact]
    public async Task Only_agency_owners_edit_client_details_and_details_never_change_the_mandate()
    {
        var c = await ClientAsync(WorkspaceType.Brand, "campaigns", "finance");
        var manager = await MemberAsync("account_manager", c.MandateId);
        var detail = (await A(s => s.ClientAsync(w.Agency, c.MandateId))).Value!;
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.EditClientAsync(manager, c.MandateId, 0, new EditClientRequest(null, null, null, null)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await A(s => s.EditClientAsync(w.Agency, c.MandateId, 0, new EditClientRequest("not-an-email", null, null, null)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await A(s => s.EditClientAsync(w.Agency, c.MandateId, 0, new EditClientRequest(null, w.Outsider.MembershipId, null, null)))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await A(s => s.EditClientAsync(w.Agency, c.MandateId, 0, new EditClientRequest(null, null, -1m, null)))).Status);
        Assert.True((await A(s => s.EditClientAsync(w.Agency, c.MandateId, detail.DetailsRevision, new EditClientRequest("a@b.test", manager.MembershipId, 100m, 10m)))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await A(s => s.EditClientAsync(w.Agency, c.MandateId, detail.DetailsRevision, new EditClientRequest("a@b.test", null, 100m, 10m)))).Status);
        var card = (await A(s => s.ClientsAsync(w.Agency))).Value!.Single(x => x.MandateId == c.MandateId);
        Assert.Contains((await A(s => s.ClientAsync(w.Agency, c.MandateId))).Value!.Managers, m => m.MembershipId == manager.MembershipId);
        Assert.NotNull(card.AccountManager);
        var mandate = (await M(s => s.ClientPageAsync(c.Owner))).Value!.Mandates.Single();
        Assert.Single(mandate.Versions);
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.EditClientAsync(w.Agency, Guid.NewGuid(), 0, new EditClientRequest(null, null, null, null)))).Status);
    }

    [Fact]
    public async Task The_creator_network_grants_nothing_and_representation_is_requested_explicitly()
    {
        var (creatorUser, creatorWs) = await w.Db.CreateOwnerAsync($"cr{Guid.NewGuid():N}@example.test", WorkspaceType.Creator, "Network Creator");
        var creator = await w.Db.ActorAsync(creatorUser, creatorWs);
        Assert.Equal(ResultStatus.NotFound, (await A(s => s.AddToNetworkAsync(w.Agency, creatorWs))).Status); // not public yet
        Assert.True((await w.Call<ProfileService, Result>(s => s.UpdateAsync(creator, new UpdateProfileRequest("Network Creator", "Sfax", "Food", "Bio", true)))).Succeeded);
        var viewer = await MemberAsync("viewer");
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.AddToNetworkAsync(viewer, creatorWs))).Status);
        Assert.True((await A(s => s.AddToNetworkAsync(w.Agency, creatorWs))).Succeeded);
        Assert.True((await A(s => s.AddToNetworkAsync(w.Agency, creatorWs))).Succeeded);
        var page = (await A(s => s.CreatorsAsync(w.Agency))).Value!;
        Assert.Equal((string?)null, page.Network.Single(n => n.CreatorId == creatorWs).Representation);
        // In the network but not represented: no scope, nothing of the creator's is reachable.
        Assert.False((await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, creatorWs)).IsDelegated);
        Assert.True((await M(s => s.InviteCreatorAsync(w.Agency, creatorWs, new MandateTerms(["proposals", "messages"], true, 15m, null, w.Today, null, null)))).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await M(s => s.InviteCreatorAsync(w.Agency, creatorWs, new MandateTerms(["proposals"], true, 15m, null, w.Today, null, null)))).Status);
        Assert.Equal("Invitation pending", (await A(s => s.CreatorsAsync(w.Agency))).Value!.Network.Single(n => n.CreatorId == creatorWs).Representation);
        Assert.Equal(15m, (await M(s => s.ClientPageAsync(creator))).Value!.Mandates.Single().Pending!.CommissionPct);
        Assert.Equal(ResultStatus.Forbidden, (await M(s => s.InviteCreatorAsync(viewer, creatorWs, new MandateTerms(["proposals"], true, 15m, null, w.Today, null, null)))).Status);
        Assert.Equal(ResultStatus.NotFound, (await M(s => s.InviteCreatorAsync(w.Agency, w.Brand.Workspace, new MandateTerms(["proposals"], true, 15m, null, w.Today, null, null)))).Status);
        Assert.True((await A(s => s.RemoveFromNetworkAsync(w.Agency, creatorWs))).Succeeded);
    }

    [Fact]
    public async Task Overview_counts_delegated_proposals_awaiting_client_approval()
    {
        Assert.True((await w.Call<ProfileService, Result>(s => s.UpdateAsync(w.Creator, new UpdateProfileRequest("Lina Test", "Tunis", "Beauty", "Bio", true)))).Succeeded);
        var c = await ClientAsync(WorkspaceType.Brand, "campaigns", "proposals");
        var before = (await A(s => s.OverviewAsync(w.Agency))).Value!.AwaitingApproval;
        var scoped = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, c.Owner.Workspace);
        var campaign = (await w.Call<CampaignService, Result<Guid>>(s => s.CreateAsync(scoped, new CreateCampaignRequest(null, "Brief", "Brief", 100m, w.Today.AddDays(9))))).Value;
        Assert.True((await w.Call<PartnershipService, Result<Guid>>(s => s.ProposeAsync(scoped, new ProposeRequest(campaign, w.Creator.Workspace, w.Terms())))).Succeeded);
        Assert.Equal(before + 1, (await A(s => s.OverviewAsync(w.Agency))).Value!.AwaitingApproval);
        var stranger = await MemberAsync("account_manager");
        Assert.Equal(0, (await A(s => s.OverviewAsync(stranger))).Value!.AwaitingApproval);
    }
}
