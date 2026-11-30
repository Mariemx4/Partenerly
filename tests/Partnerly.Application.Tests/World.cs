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
    public string BrandEmail { get; } = $"b{Guid.NewGuid():N}@example.test";
    public string CreatorEmail { get; } = $"c{Guid.NewGuid():N}@example.test";

    public async Task InitializeAsync()
    {
        await Db.InitializeAsync();
        var (brandUser, brand) = await Db.CreateOwnerAsync(BrandEmail, WorkspaceType.Brand, "Maison Test");
        Brand = await Db.ActorAsync(brandUser, brand);
        BrandViewer = await Staff(brand, "viewer");
        BrandFinance = await Staff(brand, "finance");
        BrandMarketing = await Staff(brand, "marketing_manager");
        BrandContent = await Staff(brand, "content_manager");
        var (creatorUser, creator) = await Db.CreateOwnerAsync(CreatorEmail, WorkspaceType.Creator, "Lina Test");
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

    public DateOnly Today => DateOnly.FromDateTime(Db.Clock.GetUtcNow().UtcDateTime);

    /// <summary>Full terms: two deliverables, a deposit and an optional expiry, relative to the test clock.</summary>
    public OfferTerms Terms(decimal fee = 900m, decimal deposit = 50m, int revisions = 2, DateOnly? expires = null, string message = "Six stills and a reel.") =>
        new(fee, Today.AddDays(2), Today.AddDays(20), "Organic social", 90, deposit, revisions, message, expires,
            [new DeliverableSpec("Reel", "Instagram", 1, Today.AddDays(10)), new DeliverableSpec("Photo set", "Instagram", 6, Today.AddDays(12))]);

    /// <summary>An application from the creator (version 1); with <see cref="DealStage.Accepted"/> the brand accepts it.</summary>
    public async Task<Guid> NewDealAsync(DealStage stage = DealStage.Proposed, OfferTerms? terms = null)
    {
        var campaign = await NewCampaignAsync();
        var applied = await Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(Creator, campaign, terms ?? Terms()));
        Assert.True(applied.Succeeded, applied.Message);
        var id = applied.Value;
        if (stage == DealStage.Accepted) Assert.True((await Accept(id, Brand)).Succeeded);
        return id;
    }

    public Task<PartnershipDetails> Details(Guid id) =>
        Call<PartnershipService, PartnershipDetails>(async s => (await s.GetAsync(Brand, id)).Value!);

    /// <summary>Accepts the latest version as <paramref name="actor"/>.</summary>
    public async Task<Result> Accept(Guid id, ActorContext actor)
    {
        var d = await Details(id);
        return await Call<PartnershipService, Result>(s => s.AcceptAsync(actor, id, d.VersionNo, d.Revision));
    }

    /// <summary>Accepted → <see cref="Accept"/>; Declined/Withdrawn → ChangeStageAsync.</summary>
    public async Task<Result> Change(Guid id, ActorContext actor, DealStage next)
    {
        if (next == DealStage.Accepted) return await Accept(id, actor);
        var d = await Details(id);
        return await Call<PartnershipService, Result>(s => s.ChangeStageAsync(actor, id, next, d.Revision));
    }

    public async Task<Result> Counter(Guid id, ActorContext actor, OfferTerms? terms = null)
    {
        var d = await Details(id);
        return await Call<PartnershipService, Result>(s => s.CounterAsync(actor, id, d.VersionNo, d.Revision, terms ?? Terms(800m)));
    }

    public async Task<int> Revision(Guid id) => (await Details(id)).Revision;

    public Task<CollaborationDetails> Collaboration(Guid id, ActorContext? actor = null) =>
        Call<CollaborationService, CollaborationDetails>(async s =>
        {
            var r = await s.GetAsync(actor ?? Brand, id);
            Assert.True(r.Succeeded, r.Status.ToString());
            return r.Value!;
        });

    /// <summary>The obligation as <paramref name="actor"/> sees it now (current revision and open report).</summary>
    public async Task<ObligationDto> Obligation(Guid collaboration, Guid obligation, ActorContext? actor = null) =>
        (await Collaboration(collaboration, actor ?? Brand)).Obligations.Single(o => o.Id == obligation);

    public Task<Result> Report(ActorContext payer, Guid obligation, int revision, string reference = "TRF-001", UploadInput? proof = null) =>
        Call<PaymentService, Result>(s => s.ReportAsync(payer, obligation, revision,
            new ReportTransferRequest(PaymentMethod.BankTransfer, reference, Today, null), proof));

    /// <summary>The payee confirms the open report of the obligation (read fresh).</summary>
    public async Task<Result> ConfirmReceipt(Guid collaboration, Guid obligation, ActorContext? payee = null)
    {
        var o = await Obligation(collaboration, obligation, Creator);
        return await Call<PaymentService, Result>(s => s.ConfirmAsync(payee ?? Creator, obligation, o.OpenReport!.Id, o.Revision));
    }

    /// <summary>Brand reports and creator confirms every obligation of the collaboration.</summary>
    public async Task PayAllAsync(Guid collaboration)
    {
        foreach (var o in (await Collaboration(collaboration)).Obligations.Where(o => o.Status == ObligationStatus.Pending))
        {
            var reported = await Report(Brand, o.Id, o.Revision);
            Assert.True(reported.Succeeded, reported.Message);
            var confirmed = await ConfirmReceipt(collaboration, o.Id);
            Assert.True(confirmed.Succeeded, confirmed.Message);
        }
    }

    public MeetingInput Meeting(string title = "Kick-off", int daysAhead = 1, int hour = 10, string zone = MeetingRules.DefaultTimeZone, string? link = null) =>
        new(title, Today.AddDays(daysAhead), new TimeOnly(hour, 0), 30, zone, link, "Shot list and dates");

    /// <summary>Schedules a meeting as <paramref name="actor"/> and returns its id.</summary>
    public async Task<Guid> ScheduleAsync(ActorContext actor, Guid collaboration, MeetingInput? input = null)
    {
        var before = (await Collaboration(collaboration, actor)).Meetings.Select(m => m.Id).ToHashSet();
        var r = await Call<CalendarService, Result<Guid>>(s => s.ScheduleAsync(actor, collaboration, input ?? Meeting()));
        Assert.True(r.Succeeded, r.Message);
        return (await Collaboration(collaboration, actor)).Meetings.Single(m => !before.Contains(m.Id)).Id;
    }
}
