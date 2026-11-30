using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>Step C5: agency fees (payer = client, payee = agency), the agency Finances page and the client's view.</summary>
public sealed class V3AgencyFeeTests(World w) : IClassFixture<World>
{
    private Task<T> F<T>(Func<AgencyFeeService, Task<T>> f) => w.Call(f);
    private Task<T> A<T>(Func<AgencyService, Task<T>> f) => w.Call(f);
    private Task<T> M<T>(Func<MandateService, Task<T>> f) => w.Call(f);
    private Task<T> P<T>(Func<PaymentService, Task<T>> f) => w.Call(f);

    private sealed record Client(ActorContext Owner, Guid MandateId, Guid ClientId, string Name);

    private async Task<Client> ClientAsync(ActorContext? agency = null, params string[] caps)
    {
        agency ??= w.Agency;
        var email = $"cl{Guid.NewGuid():N}@example.test";
        var name = $"Client {Guid.NewGuid().ToString("N")[..5]}";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, WorkspaceType.Brand, name);
        var owner = await w.Db.ActorAsync(user, ws);
        return await AuthorizeAsync(agency, owner, email, name, caps);
    }

    private async Task<Client> AuthorizeAsync(ActorContext agency, ActorContext owner, string email, string name, string[] caps)
    {
        Assert.True((await M(s => s.InviteAsync(agency, email, new MandateTerms(caps.Length == 0 ? ["campaigns", "finance"] : caps, false, 15m, null, w.Today, null, null)))).Succeeded);
        var m = (await M(s => s.ClientPageAsync(owner))).Value!.Mandates.Single(x => x.Status == MandateStatus.Pending);
        Assert.True((await M(s => s.AnswerAsync(owner, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Succeeded);
        return new Client(owner, m.Id, owner.Workspace, name);
    }

    private async Task RevokeAsync(Client c)
    {
        var m = (await M(s => s.ClientPageAsync(c.Owner))).Value!.Mandates.Single(x => x.Id == c.MandateId);
        Assert.True((await M(s => s.RevokeAsync(c.Owner, m.Id, m.Revision, true))).Succeeded);
    }

    private async Task<ActorContext> MemberAsync(string role, params Guid[] assigned)
    {
        var user = await w.Db.CreateUserAsync($"{role}{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(user, w.Agency.Workspace, WorkspaceType.Agency, role);
        var membership = await w.Db.Data(d => d.Memberships.Where(m => m.UserId == user && m.WorkspaceId == w.Agency.Workspace).Select(m => m.Id).SingleAsync());
        if (assigned.Length > 0) Assert.True((await w.Call<TeamService, Result>(s => s.SetAssignmentsAsync(w.Agency, membership, assigned))).Succeeded);
        return await w.Db.ActorAsync(user, w.Agency.Workspace);
    }

    private async Task<Guid> RecordAsync(Client c, decimal amount = 300m, ActorContext? actor = null)
    {
        var r = await F(s => s.CreateAsync(actor ?? w.Agency, c.MandateId, new AgencyFeeInput(AgencyFeeKind.ServiceFee, "Campaign management", amount, w.Today.AddDays(30))));
        Assert.True(r.Succeeded, r.Message);
        return r.Value;
    }

    private async Task<AgencyFeeDto> ClientSees(Client c, Guid fee) => (await P(s => s.FinanceAsync(c.Owner))).Value!.AgencyFees.Single(f => f.Id == fee);
    private async Task<AgencyFeeDto> AgencySees(Guid fee, ActorContext? actor = null) => (await F(s => s.AgencyListAsync(actor ?? w.Agency))).Value!.Single(f => f.Id == fee);

    private Task<Result> ReportAsync(ActorContext actor, Guid fee, int revision) =>
        F(s => s.ReportAsync(actor, fee, revision, new ReportTransferRequest(PaymentMethod.BankTransfer, "TRF-AF-1", w.Today, null)));

    [Fact]
    public async Task Agency_records_client_reports_agency_confirms()
    {
        var c = await ClientAsync();
        var fee = await RecordAsync(c);
        var seen = await ClientSees(c, fee);
        Assert.True(seen.CanReport);
        Assert.Equal(AgencyFeeStatus.Pending, seen.Status);
        var clientFinance = (await P(s => s.FinanceAsync(c.Owner))).Value!;
        Assert.Empty(clientFinance.Committed); // the client's creator-payment totals never include agency fees
        Assert.Equal(300m, clientFinance.AgencyFeeTotals.Recorded.Single().Amount);

        Assert.True((await ReportAsync(c.Owner, fee, seen.Revision)).Succeeded);
        var reported = await AgencySees(fee);
        Assert.Equal(AgencyFeeStatus.Reported, reported.Status);
        Assert.True(reported.CanDecide);
        Assert.False(reported.CanCancel);
        Assert.True((await F(s => s.ConfirmAsync(w.Agency, fee, reported.OpenReport!.Id, reported.Revision))).Succeeded);
        Assert.Equal(AgencyFeeStatus.Paid, (await ClientSees(c, fee)).Status);
        var actions = await w.Db.Data(d => d.AuditEntries.Where(a => a.EntityId == fee.ToString()).Select(a => a.Action).ToListAsync());
        Assert.Equal(new[] { AuditActions.AgencyFeeRecorded, AuditActions.AgencyFeeReported, AuditActions.AgencyFeeConfirmed }.Order(), actions.Order());
        var recorded = await w.Db.Data(d => d.AuditEntries.SingleAsync(a => a.EntityId == fee.ToString() && a.Action == AuditActions.AgencyFeeRecorded));
        Assert.Contains($"mandate={c.MandateId}", recorded.Details);
    }

    [Fact]
    public async Task Only_agency_fee_manage_creates_and_only_for_a_visible_active_mandate()
    {
        var c = await ClientAsync();
        var input = new AgencyFeeInput(AgencyFeeKind.Commission, "15 % commission", 135m, w.Today.AddDays(10));
        var manager = await MemberAsync("account_manager", c.MandateId);
        Assert.Equal(ResultStatus.Forbidden, (await F(s => s.CreateAsync(manager, c.MandateId, input))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await F(s => s.CreateAsync(c.Owner, c.MandateId, input))).Status);
        var unassigned = await MemberAsync("finance");
        Assert.Equal(ResultStatus.NotFound, (await F(s => s.CreateAsync(unassigned, c.MandateId, input))).Status);
        var finance = await MemberAsync("finance", c.MandateId);
        Assert.True((await F(s => s.CreateAsync(finance, c.MandateId, input))).Succeeded);

        var (otherUser, otherAgency) = await w.Db.CreateOwnerAsync($"oa{Guid.NewGuid():N}@example.test", WorkspaceType.Agency, "Other Agency");
        var foreign = await ClientAsync(await w.Db.ActorAsync(otherUser, otherAgency));
        Assert.Equal(ResultStatus.NotFound, (await F(s => s.CreateAsync(w.Agency, foreign.MandateId, input))).Status);

        Assert.Equal(ResultStatus.ValidationFailed, (await F(s => s.CreateAsync(w.Agency, c.MandateId, input with { Amount = 0m }))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await F(s => s.CreateAsync(w.Agency, c.MandateId, input with { Amount = 1.0005m }))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await F(s => s.CreateAsync(w.Agency, c.MandateId, input with { Title = " " }))).Status);
        await RevokeAsync(c);
        Assert.Equal(ResultStatus.ValidationFailed, (await F(s => s.CreateAsync(w.Agency, c.MandateId, input))).Status);
    }

    [Fact]
    public async Task Only_the_payer_reports_and_only_the_payee_confirms()
    {
        var c = await ClientAsync(null, "campaigns", "finance");
        var fee = await RecordAsync(c);
        var rev = (await ClientSees(c, fee)).Revision;
        // The agency, directly or acting for the client under a finance mandate, never reports its own fee.
        Assert.Equal(ResultStatus.NotFound, (await ReportAsync(w.Agency, fee, rev)).Status);
        var scoped = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, c.ClientId);
        Assert.True(scoped.IsDelegated && scoped.Has(Permissions.PaymentReport));
        Assert.Equal(ResultStatus.NotFound, (await ReportAsync(scoped, fee, rev)).Status);
        Assert.Empty((await P(s => s.FinanceAsync(scoped))).Value!.AgencyFees);
        // A client member without finance sees nothing and cannot report.
        var viewerUser = await w.Db.CreateUserAsync($"v{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(viewerUser, c.ClientId, WorkspaceType.Brand, "viewer");
        var viewer = await w.Db.ActorAsync(viewerUser, c.ClientId);
        Assert.Equal(ResultStatus.NotFound, (await ReportAsync(viewer, fee, rev)).Status);
        // Another client cannot see or report it.
        Assert.Equal(ResultStatus.NotFound, (await ReportAsync(w.Outsider, fee, rev)).Status);

        Assert.True((await ReportAsync(c.Owner, fee, rev)).Succeeded);
        var reported = await AgencySees(fee);
        Assert.Equal(ResultStatus.NotFound, (await F(s => s.ConfirmAsync(c.Owner, fee, reported.OpenReport!.Id, reported.Revision))).Status);
        var manager = await MemberAsync("account_manager", c.MandateId); // no finance.read in its role
        Assert.Equal(ResultStatus.NotFound, (await F(s => s.ConfirmAsync(manager, fee, reported.OpenReport!.Id, reported.Revision))).Status);
        Assert.Equal(AgencyFeeStatus.Reported, (await AgencySees(fee)).Status);
    }

    [Fact]
    public async Task Rejecting_needs_a_reason_and_keeps_the_report()
    {
        var c = await ClientAsync();
        var fee = await RecordAsync(c);
        Assert.True((await ReportAsync(c.Owner, fee, (await ClientSees(c, fee)).Revision)).Succeeded);
        var r = await AgencySees(fee);
        Assert.Equal(ResultStatus.ValidationFailed, (await F(s => s.RejectAsync(w.Agency, fee, r.OpenReport!.Id, r.Revision, " "))).Status);
        Assert.True((await F(s => s.RejectAsync(w.Agency, fee, r.OpenReport!.Id, r.Revision, "Nothing arrived."))).Succeeded);
        var after = await ClientSees(c, fee);
        Assert.Equal(AgencyFeeStatus.Pending, after.Status);
        Assert.Equal(PaymentDecision.Rejected, after.Reports.Single().Decision);
        // A stale revision is refused.
        Assert.Equal(ResultStatus.Conflict, (await ReportAsync(c.Owner, fee, r.Revision)).Status);
        Assert.True((await ReportAsync(c.Owner, fee, after.Revision)).Succeeded);
        Assert.Equal(2, (await AgencySees(fee)).Reports.Count);
    }

    [Fact]
    public async Task Amounts_are_immutable_and_history_is_append_only()
    {
        var c = await ClientAsync();
        var fee = await RecordAsync(c);
        var pendingOnly = await RecordAsync(c, 50m);
        Assert.True((await ReportAsync(c.Owner, fee, (await ClientSees(c, fee)).Revision)).Succeeded);
        var r = await AgencySees(fee);
        Assert.Equal(ResultStatus.ValidationFailed, (await F(s => s.CancelAsync(w.Agency, fee, r.Revision))).Status);
        var pendingRevision = (await AgencySees(pendingOnly)).Revision;
        Assert.True((await F(s => s.CancelAsync(w.Agency, pendingOnly, pendingRevision))).Succeeded);
        Assert.Equal(AgencyFeeStatus.Cancelled, (await AgencySees(pendingOnly)).Status);

        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        async Task Refused(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        }
        await Refused($"""UPDATE "AgencyFees" SET "Amount" = 1 WHERE "Id" = '{fee}'""");
        await Refused($"""UPDATE "AgencyFees" SET "Amount" = 1 WHERE "Id" = '{pendingOnly}'""");
        await Refused($"""UPDATE "AgencyFees" SET "ClientId" = '{w.Outsider.Workspace}' WHERE "Id" = '{fee}'""");
        await Refused($"""DELETE FROM "AgencyFees" WHERE "Id" = '{pendingOnly}'""");
        await Refused($"""UPDATE "AgencyFeeReports" SET "Reference" = 'x' WHERE "FeeId" = '{fee}'""");
        await Refused($"""DELETE FROM "AgencyFeeReports" WHERE "FeeId" = '{fee}'""");
        Assert.Equal(300m, (await AgencySees(fee)).Amount);
    }

    [Fact]
    public async Task Finance_needs_both_grants_and_budgets_are_never_agency_revenue()
    {
        // w.Brand authorizes the agency with finance, and has an accepted collaboration with a creator.
        var mine = await AuthorizeAsync(w.Agency, w.Brand, w.BrandEmail, "Maison Test", ["campaigns", "proposals", "finance"]);
        await w.NewDealAsync(DealStage.Accepted, w.Terms(fee: 1000m));
        var detail = (await A(s => s.ClientAsync(w.Agency, mine.MandateId))).Value!;
        Assert.True((await A(s => s.EditClientAsync(w.Agency, mine.MandateId, detail.DetailsRevision, new EditClientRequest(null, null, 5000m, 600m)))).Succeeded);
        var noFinance = await ClientAsync(null, "campaigns");
        var fee = await RecordAsync(mine, 150m);
        Assert.True((await ReportAsync(w.Brand, fee, (await ClientSees(mine, fee)).Revision)).Succeeded);
        var reported = await AgencySees(fee);
        Assert.True((await F(s => s.ConfirmAsync(w.Agency, fee, reported.OpenReport!.Id, reported.Revision))).Succeeded);

        var page = (await A(s => s.FinancesAsync(w.Agency))).Value!;
        // Fee totals are the paid fee records, and nothing else (other tests in this class add fees too).
        Assert.Equal(page.Fees.Where(f => f.Status == AgencyFeeStatus.Paid).Sum(f => f.Amount), page.FeeTotals.Received.Single().Amount);
        Assert.Contains(page.Fees, f => f.Id == fee && f.Status == AgencyFeeStatus.Paid);
        Assert.Equal(5000m, page.BudgetTotal.Single().Amount);
        Assert.Equal(1000m, page.CreatorCommitted.Single().Amount);
        Assert.All(page.CreatorPayments, r => Assert.Equal(mine.ClientId, r.ClientId));
        Assert.DoesNotContain(page.Budgets, b => b.MandateId == noFinance.MandateId);
        Assert.True(page.HiddenClients >= 1);
        // The brand's own totals: the creator fee only, never the agency fee.
        var brand = (await P(s => s.FinanceAsync(w.Brand))).Value!;
        Assert.Equal(1000m, brand.Committed.Single().Amount);
        Assert.Equal(150m, brand.AgencyFeeTotals.Received.Single().Amount);

        // A role without finance.read never opens agency Finances; a finance member sees only assigned clients.
        var manager = await MemberAsync("account_manager", mine.MandateId);
        Assert.Equal(ResultStatus.Forbidden, (await A(s => s.FinancesAsync(manager))).Status);
        var finance = await MemberAsync("finance", noFinance.MandateId);
        var financePage = (await A(s => s.FinancesAsync(finance))).Value!;
        Assert.DoesNotContain(financePage.Fees, f => f.Id == fee);
        Assert.Empty(financePage.CreatorPayments);
        Assert.Empty(financePage.Budgets);

        // Revocation: creator payments and budgets disappear on the next request; the fee record stays for both sides.
        await RevokeAsync(mine);
        var afterRevoke = (await A(s => s.FinancesAsync(w.Agency))).Value!;
        Assert.DoesNotContain(afterRevoke.CreatorPayments, r => r.ClientId == mine.ClientId);
        Assert.DoesNotContain(afterRevoke.Budgets, b => b.MandateId == mine.MandateId);
        Assert.Contains(afterRevoke.Fees, f => f.Id == fee);
        Assert.Contains((await P(s => s.FinanceAsync(w.Brand))).Value!.AgencyFees, f => f.Id == fee);
    }

    [Fact]
    public async Task A_person_on_both_sides_can_neither_report_nor_confirm()
    {
        var c = await ClientAsync();
        var financeUser = await w.Db.CreateUserAsync($"bf{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(financeUser, c.ClientId, WorkspaceType.Brand, "finance");
        var clientFinance = await w.Db.ActorAsync(financeUser, c.ClientId);
        // The client's owner also joins the agency as finance, assigned to this client: one person on both sides.
        await w.Db.AddMemberAsync(c.Owner.UserId, w.Agency.Workspace, WorkspaceType.Agency, "finance");
        var membership = await w.Db.Data(d => d.Memberships.Where(m => m.UserId == c.Owner.UserId && m.WorkspaceId == w.Agency.Workspace).Select(m => m.Id).SingleAsync());
        Assert.True((await w.Call<TeamService, Result>(s => s.SetAssignmentsAsync(w.Agency, membership, [c.MandateId]))).Succeeded);
        var both = await w.Db.ActorAsync(c.Owner.UserId, w.Agency.Workspace);
        var fee = await RecordAsync(c);
        Assert.Equal(ResultStatus.Forbidden, (await ReportAsync(c.Owner, fee, (await ClientSees(c, fee)).Revision)).Status);
        Assert.True((await ReportAsync(clientFinance, fee, (await ClientSees(c, fee)).Revision)).Succeeded);
        var r = await AgencySees(fee, both);
        Assert.Equal(ResultStatus.Forbidden, (await F(s => s.ConfirmAsync(both, fee, r.OpenReport!.Id, r.Revision))).Status);
        Assert.Equal(AgencyFeeStatus.Reported, (await AgencySees(fee)).Status);
    }

    [Fact]
    public async Task Invoice_preview_is_visible_to_both_sides_only()
    {
        var c = await ClientAsync();
        var fee = await RecordAsync(c);
        Assert.StartsWith("PREVIEW-AF-", (await F(s => s.InvoiceAsync(w.Agency, fee))).Value!.Number);
        Assert.Equal(c.Name, (await F(s => s.InvoiceAsync(c.Owner, fee))).Value!.BillTo);
        Assert.Equal(ResultStatus.NotFound, (await F(s => s.InvoiceAsync(w.Outsider, fee))).Status);
        Assert.Equal(ResultStatus.NotFound, (await F(s => s.InvoiceAsync(w.Creator, fee))).Status);
    }
}

public sealed class V3AgencyFeeMigrationTests(World w) : IClassFixture<World>
{
    private async Task<long> Count(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Agency_fee_tables_are_added_up_down_up_keeping_mandates()
    {
        Assert.True((await w.Call<MandateService, Result>(s => s.InviteAsync(w.Agency, w.BrandEmail,
            new MandateTerms(["finance"], true, null, null, w.Today, null, null)))).Succeeded);
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_AgencyFees")).Last();
        await migrator.MigrateAsync(previous);
        Assert.Equal(0L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name LIKE 'AgencyFee%'"""));
        Assert.Equal(1L, await Count("""SELECT count(*) FROM "Mandates" """));
        await migrator.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        // The three V3 tables (V4a D3 adds AgencyFeeDisputes and AgencyFeeDisputeResolutions next to them).
        Assert.Equal(3L, await Count("""SELECT count(*) FROM information_schema.tables WHERE table_name IN ('AgencyFees','AgencyFeeReports','AgencyFeeDecisions')"""));
        Assert.Equal(1L, await Count("""SELECT count(DISTINCT trigger_name) FROM information_schema.triggers WHERE trigger_name = 'TR_AgencyFees_Fixed'"""));
        Assert.Equal(1L, await Count("""SELECT count(*) FROM "Mandates" """));
    }
}
