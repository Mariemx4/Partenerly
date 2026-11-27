using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step A1: full proposal terms, immutable versions and agreements, and the one-transaction accept.</summary>
public sealed class V2aProposalTests(World w) : IClassFixture<World>
{
    private Task<T> Deals<T>(Func<PartnershipService, Task<T>> f) => w.Call(f);

    [Fact]
    public async Task Accept_creates_agreement_collaboration_deliverables_and_obligations_for_the_exact_version()
    {
        var id = await w.NewDealAsync();
        Assert.True((await w.Counter(id, w.Brand, w.Terms(999.999m, deposit: 33.33m))).Succeeded);
        Assert.True((await w.Accept(id, w.Creator)).Succeeded);

        var c = await w.Collaboration(id);
        Assert.Equal(CollaborationStatus.InProgress, c.Status);
        Assert.Equal(2, c.Agreement.Terms.VersionNo);
        Assert.Equal("Lina Test", c.Agreement.AcceptedByName);
        Assert.Equal(["1 × Reel · Instagram", "6 × Photo set · Instagram"], c.Deliverables.Select(d => d.Title));
        Assert.All(c.Deliverables, d => Assert.Equal(DeliverableStatus.Pending, d.Status));
        var deposit = c.Obligations.Single(o => o.Kind == ObligationKind.Deposit);
        var balance = c.Obligations.Single(o => o.Kind == ObligationKind.Balance);
        Assert.Equal((333.300m, 666.699m), (deposit.Amount, balance.Amount));
        Assert.Equal(999.999m, deposit.Amount + balance.Amount);
        Assert.Equal(("Maison Test", "Lina Test"), (deposit.PayerName, deposit.PayeeName));

        var versionId = await w.Db.Data(d => d.OfferVersions.Where(v => v.ProposalId == id && v.VersionNo == 2).Select(v => v.Id).SingleAsync());
        var agreement = await w.Db.Data(d => d.Agreements.SingleAsync(a => a.CollaborationId == id));
        Assert.Equal((versionId, id, 1), (agreement.OfferVersionId, agreement.ProposalId, agreement.RevisionNo));
        Assert.Equal(w.Creator.UserId, agreement.AcceptedByUserId);
    }

    [Fact]
    public async Task Zero_fee_and_full_deposit_create_no_zero_amount_rows()
    {
        var free = await w.NewDealAsync(DealStage.Accepted, w.Terms(0m));
        Assert.Empty((await w.Collaboration(free)).Obligations);
        var upfront = await w.NewDealAsync(DealStage.Accepted, w.Terms(500m, deposit: 100m));
        var only = Assert.Single((await w.Collaboration(upfront)).Obligations);
        Assert.Equal((ObligationKind.Deposit, 500m), (only.Kind, only.Amount));
    }

    [Fact]
    public async Task Author_of_a_version_cannot_accept_it()
    {
        var id = await w.NewDealAsync();
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Accept(id, w.Creator)).Status);
        Assert.True((await w.Counter(id, w.Brand)).Succeeded);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Accept(id, w.Brand)).Status);
        Assert.False(await w.Db.Data(d => d.Collaborations.AnyAsync(c => c.Id == id)));
    }

    [Fact]
    public async Task Accepting_a_stale_version_is_a_conflict_even_with_the_current_revision()
    {
        var id = await w.NewDealAsync();
        Assert.True((await w.Counter(id, w.Brand)).Succeeded);
        var d = await w.Details(id);
        Assert.Equal(ResultStatus.Conflict, (await Deals(s => s.AcceptAsync(w.Creator, id, 1, d.Revision))).Status);
        Assert.True((await Deals(s => s.AcceptAsync(w.Creator, id, 2, d.Revision))).Succeeded);
    }

    [Fact]
    public async Task Two_simultaneous_accepts_produce_exactly_one_agreement()
    {
        var id = await w.NewDealAsync();
        var d = await w.Details(id);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => Deals(s => s.AcceptAsync(w.Brand, id, d.VersionNo, d.Revision)))));
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Status == ResultStatus.Conflict);
        Assert.Equal(1, await w.Db.Data(d => d.Agreements.CountAsync(a => a.ProposalId == id)));
        Assert.Equal(2, await w.Db.Data(d => d.Obligations.CountAsync(o => o.CollaborationId == id)));
        Assert.Equal(2, await w.Db.Data(d => d.Deliverables.CountAsync(x => x.CollaborationId == id)));
    }

    [Fact]
    public async Task Simultaneous_accept_and_counter_have_one_winner()
    {
        var id = await w.NewDealAsync();
        var d = await w.Details(id);
        var accept = Task.Run(() => Deals(s => s.AcceptAsync(w.Brand, id, d.VersionNo, d.Revision)));
        var counter = Task.Run(() => Deals(s => s.CounterAsync(w.Brand, id, d.VersionNo, d.Revision, w.Terms(777m))));
        var results = await Task.WhenAll(accept, counter);
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Status == ResultStatus.Conflict);
        var after = await w.Details(id);
        Assert.True(after.Stage == DealStage.Accepted ? after.VersionNo == 1 : after.VersionNo == 2 && after.Latest.Fee == 777m);
    }

    [Fact]
    public async Task Versions_agreements_and_specifications_are_append_only_in_the_database()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        foreach (var sql in new[]
        {
            $"""UPDATE "OfferVersions" SET "Fee" = 1 WHERE "ProposalId" = '{id}'""",
            $"""DELETE FROM "OfferVersions" WHERE "ProposalId" = '{id}'""",
            $"""UPDATE "OfferDeliverables" SET "Quantity" = 9 WHERE "OfferVersionId" IN (SELECT "Id" FROM "OfferVersions" WHERE "ProposalId" = '{id}')""",
            $"""UPDATE "Agreements" SET "RevisionNo" = 2 WHERE "ProposalId" = '{id}'""",
            $"""DELETE FROM "Agreements" WHERE "ProposalId" = '{id}'""",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.MessageText);
        }
        Assert.Equal(900m, (await w.Collaboration(id)).Agreement.Terms.Fee);
    }

    [Fact]
    public async Task Invalid_terms_are_rejected_before_anything_is_written()
    {
        var campaign = await w.NewCampaignAsync();
        foreach (var bad in new[]
        {
            w.Terms() with { DepositPct = 120 },
            w.Terms() with { Deliverables = [] },
            w.Terms() with { EndsOn = w.Today.AddDays(1) },
            w.Terms() with { Deliverables = [new DeliverableSpec("Reel", "Instagram", 1, w.Today.AddDays(90))] },
        })
            Assert.Equal(ResultStatus.ValidationFailed, (await Deals(s => s.ApplyAsync(w.Creator, campaign, bad))).Status);
        Assert.False(await w.Db.Data(d => d.Proposals.AnyAsync(p => p.CampaignId == campaign)));
    }

    [Fact]
    public async Task Counter_history_is_kept_and_the_proposal_shows_every_version()
    {
        var id = await w.NewDealAsync();
        Assert.True((await w.Counter(id, w.Brand, w.Terms(800m, message: "Fewer stills"))).Succeeded);
        Assert.True((await w.Counter(id, w.Creator, w.Terms(850m, revisions: 3))).Succeeded);
        var d = await w.Details(id);
        Assert.Equal([1, 2, 3], d.Versions.Select(v => v.VersionNo));
        Assert.Equal([900m, 800m, 850m], d.Versions.Select(v => v.Fee));
        Assert.Equal(["Lina Test", "Maison Test", "Lina Test"], d.Versions.Select(v => v.AuthorName));
        Assert.Equal("Fewer stills", d.Versions[1].Message);
        Assert.Equal(3, d.Latest.RevisionLimit);
        Assert.True(d.CanAccept);
    }
}

/// <summary>Expiry and lateness move the shared clock, so they run on their own database.</summary>
public sealed class V2aClockTests(World w) : IClassFixture<World>
{
    [Fact]
    public async Task Expired_offers_cannot_be_accepted_or_countered()
    {
        var id = await w.NewDealAsync(terms: w.Terms(expires: w.Today.AddDays(1)));
        Assert.False((await w.Details(id)).Expired);
        w.Db.Clock.Advance(TimeSpan.FromDays(2));
        var d = await w.Details(id);
        Assert.True(d.Expired);
        Assert.False(d.CanAccept || d.CanCounter);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Accept(id, w.Brand)).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Counter(id, w.Brand)).Status);
        Assert.Contains((await w.Call<PartnershipService, Result<IReadOnlyList<ProposalSummary>>>(s => s.ListAsync(w.Brand))).Value!, p => p.Id == id && p.Expired && !p.AwaitingYou);
        Assert.False(await w.Db.Data(x => x.Collaborations.AnyAsync(c => c.Id == id)));
    }

    [Fact]
    public async Task Deliverables_past_their_due_date_are_flagged_late_until_submitted()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        Assert.DoesNotContain((await w.Collaboration(id)).Deliverables, d => d.Late);
        w.Db.Clock.Advance(TimeSpan.FromDays(11)); // the reel is due on day 10, the photo set on day 12
        var reel = (await w.Collaboration(id)).Deliverables.Single(d => d.Type == "Reel");
        Assert.True(reel.Late);
        Assert.False((await w.Collaboration(id)).Deliverables.Single(d => d.Type == "Photo set").Late);
        Assert.True((await w.Call<ContentService, Result>(s => s.SubmitAsync(w.Creator, id, reel.Id, reel.Revision, new SubmitContentRequest("https://example.test/late", "")))).Succeeded);
        var after = (await w.Collaboration(id)).Deliverables.Single(d => d.Type == "Reel");
        Assert.False(after.Late);
        Assert.True(after.Latest!.Late); // submitted after the due date
    }
}
