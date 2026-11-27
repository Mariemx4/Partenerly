using Microsoft.Extensions.DependencyInjection;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>
/// A brand with staff (owner, viewer, finance, marketing manager), a creator, an agency and an unrelated brand.
/// Each test creates its own campaign/proposal so tests stay independent.
/// </summary>
public sealed class World : IAsyncLifetime
{
    public TestDb Db { get; } = new();
    public ActorContext Brand { get; private set; } = null!;
    public ActorContext BrandViewer { get; private set; } = null!;
    public ActorContext BrandFinance { get; private set; } = null!;
    public ActorContext BrandMarketing { get; private set; } = null!;
    public ActorContext BrandContent { get; private set; } = null!;
    public ActorContext Creator { get; private set; } = null!;
    public ActorContext Agency { get; private set; } = null!;
    public ActorContext Outsider { get; private set; } = null!;
    public string AgencyEmail { get; } = $"agency{Guid.NewGuid():N}@example.test";

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        var (brandUser, brand) = await Db.CreateOwnerAsync($"b{Guid.NewGuid():N}@example.test", WorkspaceType.Brand, "Maison Test");
        Brand = await Db.ActorAsync(brandUser, brand);
        BrandViewer = await Staff(brand, "viewer");
        BrandFinance = await Staff(brand, "finance");
        BrandMarketing = await Staff(brand, "marketing_manager");
        BrandContent = await Staff(brand, "content_manager");
        var (creatorUser, creator) = await Db.CreateOwnerAsync($"c{Guid.NewGuid():N}@example.test", WorkspaceType.Creator, "Lina Test");
        Creator = await Db.ActorAsync(creatorUser, creator);
        var (agencyUser, agency) = await Db.CreateOwnerAsync(AgencyEmail, WorkspaceType.Agency, "Grain Test");
        Agency = await Db.ActorAsync(agencyUser, agency);
        var (outsiderUser, outsider) = await Db.CreateOwnerAsync($"x{Guid.NewGuid():N}@example.test", WorkspaceType.Brand, "Outsider");
        Outsider = await Db.ActorAsync(outsiderUser, outsider);
    }

    private async Task<ActorContext> Staff(Guid workspace, string role)
    {
        var user = await Db.CreateUserAsync($"{role}{Guid.NewGuid():N}@example.test");
        await Db.AddMemberAsync(user, workspace, WorkspaceType.Brand, role);
        return await Db.ActorAsync(user, workspace);
    }

    public Task DisposeAsync() => Db.DisposeAsync();

    public T Service<T>(IServiceScope scope) where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    public Task<TResult> Call<TService, TResult>(Func<TService, Task<TResult>> call) where TService : notnull =>
        Db.Run(sp => call(sp.GetRequiredService<TService>()));

    public async Task<Guid> NewCampaignAsync(ActorContext? owner = null, int daysOpen = 14)
    {
        var result = await Call<CampaignService, Result<Guid>>(s => s.CreateAsync(owner ?? Brand,
            new CreateCampaignRequest(null, "Brief " + Guid.NewGuid().ToString("N")[..6], "Photograph the studio.", 1000m,
                DateOnly.FromDateTime(Db.Clock.GetUtcNow().UtcDateTime).AddDays(daysOpen))));
        Assert.True(result.Succeeded, result.Message);
        return result.Value;
    }

    /// <summary>A proposal from the creator, moved forward to <paramref name="stage"/> by the right parties.</summary>
    public async Task<Guid> NewDealAsync(DealStage stage = DealStage.Proposed)
    {
        var campaign = await NewCampaignAsync();
        var applied = await Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(Creator, campaign, new ProposalTerms("Six stills and a reel.", 900m)));
        Assert.True(applied.Succeeded, applied.Message);
        var id = applied.Value;
        if (stage == DealStage.Proposed) return id;
        await Move(id, Brand, DealStage.Accepted);
        if (stage == DealStage.Accepted) return id;
        await Move(id, Creator, DealStage.Submitted, "https://example.test/work");
        if (stage == DealStage.Submitted) return id;
        await Move(id, Brand, DealStage.Completed);
        return id;
    }

    public async Task Move(Guid id, ActorContext actor, DealStage next, string? url = null)
    {
        var result = await Change(id, actor, next, url);
        Assert.True(result.Succeeded, result.Message);
    }

    public async Task<Result> Change(Guid id, ActorContext actor, DealStage next, string? url = null)
    {
        var details = await Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(Brand, id));
        return await Call<PartnershipService, Result>(s => s.ChangeStageAsync(actor, id, next, url, details.Value!.Revision));
    }

    public async Task<int> Revision(Guid id) =>
        (await Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(Brand, id))).Value!.Revision;
}
