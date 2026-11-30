using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V4a D3: escalated payment and agency-fee disputes resolved by a moderator — new records only, never an edit.</summary>
public sealed class V4DisputeTests(World w) : IClassFixture<World>
{
    private ActorContext? staff;

    private async Task<ActorContext> StaffAsync()
    {
        if (staff != null) return staff;
        var user = await w.Db.CreateUserAsync($"mod{Guid.NewGuid():N}@example.test");
        Assert.True((await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(user, PlatformRole.Moderator, null))).Succeeded);
        return staff = ActorContext.WithoutWorkspace(user, PlatformRole.Moderator, "127.0.0.1");
    }

    private static UploadInput Png(string name = "transfer.png")
    {
        var bytes = V2aFileTests.Png();
        return new UploadInput(name, bytes.Length, () => new MemoryStream(bytes));
    }

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>An accepted deal whose deposit the brand reported (optionally with proof) and the creator disputed.</summary>
    private async Task<(Guid Collab, ObligationDto Deposit)> DisputedDepositAsync(bool proof)
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        var deposit = (await w.Collaboration(id)).Obligations.Single(o => o.Kind == ObligationKind.Deposit);
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision, "VIR-1", proof ? Png() : null)).Succeeded);
        deposit = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.True((await w.Call<PaymentService, Result>(s => s.DisputeAsync(w.Creator, deposit.Id, deposit.Revision, "Nothing arrived on our account."))).Succeeded);
        return (id, await w.Obligation(id, deposit.Id, w.Brand));
    }

    private async Task<Guid> EscalateAsync(ActorContext actor, Guid collab, Guid obligation)
    {
        var o = await w.Obligation(collab, obligation, actor);
        Assert.True(o.CanEscalate);
        var r = await w.Call<PaymentService, Result<Guid>>(s => s.EscalateAsync(actor, obligation, o.OpenDispute!.Id, "Please look at the bank statement we sent."));
        Assert.True(r.Succeeded, r.Message);
        return r.Value;
    }

    private async Task<int> Revision(Guid caseId) => (await w.Call<CaseService, Result<CaseDetails>>(async s => await s.CaseAsync(await StaffAsync(), caseId))).Value!.Revision;

    private async Task<Result> ResolveAsync(Guid caseId, CaseOutcome outcome, Guid? report, string reason = "Bank statement and transfer proof checked.") =>
        await w.Call<DisputeCaseService, Result>(async s => await s.ResolveAsync(await StaffAsync(), caseId, outcome, reason, report, await Revision(caseId)));

    [Fact]
    public async Task Moderator_resolves_an_escalated_payment_dispute_as_paid_only_with_an_accepted_proof()
    {
        var (collab, deposit) = await DisputedDepositAsync(proof: true);
        // Completion stays blocked while the dispute is open.
        var c = await w.Collaboration(collab);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Call<CompletionService, Result>(s => s.ConfirmAsync(w.Brand, collab, c.Revision))).Status);
        var caseId = await EscalateAsync(w.Brand, collab, deposit.Id);
        // Escalating twice is refused; the other party is told it was escalated.
        var again = await w.Call<PaymentService, Result<Guid>>(s => s.EscalateAsync(w.Creator, deposit.Id, deposit.OpenDispute!.Id, "We also want Partnerly to look."));
        Assert.Equal(ResultStatus.Conflict, again.Status);
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Creator))).Value!, n => n.Kind == NotificationKinds.PaymentEscalated);

        var summary = (await w.Call<DisputeCaseService, Result<DisputeSummaryDto>>(async s => await s.SummaryAsync(await StaffAsync(), caseId))).Value!;
        var report = Assert.Single(summary.Reports);
        Assert.True(report.HasProof);
        // Members never reach the staff summary; paid needs a report; a reason is required.
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<DisputeCaseService, Result<DisputeSummaryDto>>(s => s.SummaryAsync(w.Brand, caseId))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await ResolveAsync(caseId, CaseOutcome.ResolvedAsPaid, null)).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await ResolveAsync(caseId, CaseOutcome.ResolvedAsPaid, report.Id, "short")).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await ResolveAsync(caseId, CaseOutcome.Verified, report.Id)).Status);

        Assert.True((await ResolveAsync(caseId, CaseOutcome.ResolvedAsPaid, report.Id)).Succeeded);
        var after = await w.Obligation(collab, deposit.Id, w.Brand);
        Assert.Equal(ObligationStatus.Paid, after.Status);
        Assert.Equal(deposit.Amount, after.Amount);
        Assert.Equal(DisputeOutcome.ModeratedPaid, after.Disputes.Single().Outcome);
        Assert.Equal("Partnerly moderation", after.Disputes.Single().ResolvedBy);
        // No payee decision was fabricated: the report stays unanswered by the payee.
        Assert.Null(after.Reports.Single().Decision);
        Assert.False(await w.Db.Data(d => d.PaymentDecisions.AnyAsync(x => x.ReportId == report.Id)));
        var row = await w.Db.Data(d => d.DisputeResolutions.SingleAsync(r => r.DisputeId == deposit.OpenDispute!.Id));
        Assert.Equal((null, caseId, report.Id), (row.ResolvedByWorkspaceId, row.CaseId!.Value, row.AcceptedReportId!.Value));
        Assert.Equal(CaseStatus.Resolved, (await w.Db.Data(d => d.ModerationCases.SingleAsync(x => x.Id == caseId))).Status);
        Assert.Equal(CaseOutcome.ResolvedAsPaid, (await w.Db.Data(d => d.ModerationDecisions.SingleAsync(x => x.CaseId == caseId))).Outcome);
        // Both parties are told (finance roles), and the escalating member gets the case outcome.
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.BrandFinance))).Value!, n => n.Kind == NotificationKinds.PaymentDisputeResolved);
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Creator))).Value!, n => n.Kind == NotificationKinds.PaymentDisputeResolved);
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Brand))).Value!, n => n.Kind == NotificationKinds.CaseOutcome && n.ResourceId == caseId);
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.PaymentDisputeResolved && a.Details!.Contains($"case={caseId}"))));
        // The decision cannot be taken twice.
        Assert.NotEqual(ResultStatus.Ok, (await ResolveAsync(caseId, CaseOutcome.BackToPending, null)).Status);
    }

    [Fact]
    public async Task Paid_without_any_proof_is_refused_and_back_to_pending_sets_the_open_report_aside()
    {
        var (collab, deposit) = await DisputedDepositAsync(proof: false);
        var caseId = await EscalateAsync(w.Creator, collab, deposit.Id);
        var report = deposit.Reports.Single();
        Assert.Equal(ResultStatus.ValidationFailed, (await ResolveAsync(caseId, CaseOutcome.ResolvedAsPaid, report.Id)).Status);
        Assert.True((await ResolveAsync(caseId, CaseOutcome.BackToPending, null, "No proof of the transfer was provided.")).Succeeded);
        var after = await w.Obligation(collab, deposit.Id, w.Creator);
        Assert.Equal(ObligationStatus.Pending, after.Status);
        Assert.True(after.Reports.Single().SetAside);
        Assert.Null(after.OpenReport);
        // The set-aside report can no longer be confirmed; the payer reports again and the normal flow continues.
        Assert.Equal(ResultStatus.Conflict, (await w.Call<PaymentService, Result>(s => s.ConfirmAsync(w.Creator, deposit.Id, report.Id, after.Revision))).Status);
        Assert.True((await w.Report(w.Brand, deposit.Id, after.Revision, "VIR-2")).Succeeded);
        Assert.True((await w.ConfirmReceipt(collab, deposit.Id)).Succeeded);
        Assert.Equal(ObligationStatus.Paid, (await w.Obligation(collab, deposit.Id)).Status);
    }

    [Fact]
    public async Task Moderators_cannot_act_as_payer_or_payee_or_decide_their_own_workspace()
    {
        var (collab, deposit) = await DisputedDepositAsync(proof: true);
        var caseId = await EscalateAsync(w.Brand, collab, deposit.Id);
        var mod = await StaffAsync();
        // Staff powers never include workspace permissions: no payment actions, no collaboration access.
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<PaymentService, Result>(s => s.ResolveDisputeAsync(mod, deposit.Id, deposit.OpenDispute!.Id, deposit.Revision, DisputeOutcome.Received, null))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<PaymentService, Result>(s => s.ConfirmAsync(mod, deposit.Id, deposit.Reports[0].Id, deposit.Revision))).Status);
        // A moderator who is a member of one party cannot resolve.
        Assert.True((await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(w.BrandViewer.UserId, PlatformRole.Moderator, null))).Succeeded);
        var conflicted = w.BrandViewer with { PlatformRole = PlatformRole.Moderator };
        var rev = await Revision(caseId);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<DisputeCaseService, Result>(s => s.ResolveAsync(conflicted, caseId, CaseOutcome.ResolvedAsPaid, "Looks fine to me, honestly.", deposit.Reports[0].Id, rev))).Status);
        // Parties resolve it themselves meanwhile: the moderator then gets a conflict and can only dismiss.
        var o = await w.Obligation(collab, deposit.Id, w.Creator);
        Assert.True((await w.Call<PaymentService, Result>(s => s.ResolveDisputeAsync(w.Creator, deposit.Id, o.OpenDispute!.Id, o.Revision, DisputeOutcome.Received, null))).Succeeded);
        Assert.Equal(ResultStatus.Conflict, (await ResolveAsync(caseId, CaseOutcome.BackToPending, null)).Status);
        Assert.True((await ResolveAsync(caseId, CaseOutcome.Dismissed, null, "The parties settled it themselves.")).Succeeded);
    }

    [Fact]
    public async Task Agency_fee_disputes_follow_the_payment_rules_and_need_evidence_to_be_resolved_as_paid()
    {
        var (owner, mandate) = await ClientWithMandateAsync();
        var fee = (await w.Call<AgencyFeeService, Result<Guid>>(s => s.CreateAsync(w.Agency, mandate, new AgencyFeeInput(AgencyFeeKind.ServiceFee, "Management", 400m, w.Today.AddDays(10))))).Value;
        var seen = (await w.Call<PaymentService, Result<FinanceDto>>(s => s.FinanceAsync(owner))).Value!.AgencyFees.Single(f => f.Id == fee);
        Assert.True((await w.Call<AgencyFeeService, Result>(s => s.ReportAsync(owner, fee, seen.Revision, new ReportTransferRequest(PaymentMethod.BankTransfer, "AF-9", w.Today, null)))).Succeeded);
        var agencySide = (await w.Call<AgencyFeeService, Result<IReadOnlyList<AgencyFeeDto>>>(s => s.AgencyListAsync(w.Agency))).Value!.Single(f => f.Id == fee);
        Assert.True(agencySide.CanDispute);
        Assert.True((await w.Call<AgencyFeeService, Result>(s => s.DisputeAsync(w.Agency, fee, agencySide.Revision, "No transfer with this reference."))).Succeeded);
        // The client sees the dispute and the notification; it cannot report or be confirmed while disputed.
        var clientView = (await w.Call<PaymentService, Result<FinanceDto>>(s => s.FinanceAsync(owner))).Value!.AgencyFees.Single(f => f.Id == fee);
        Assert.Equal(AgencyFeeStatus.Disputed, clientView.Status);
        Assert.False(clientView.CanReport);
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(owner))).Value!, n => n.Kind == NotificationKinds.AgencyFeeDisputed);
        // Only the opener withdraws; the client escalates with evidence.
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<AgencyFeeService, Result>(s => s.ResolveDisputeAsync(owner, fee, clientView.OpenDispute!.Id, clientView.Revision, DisputeOutcome.Withdrawn, null))).Status);
        var escalated = await w.Call<AgencyFeeService, Result<Guid>>(s => s.EscalateAsync(owner, fee, clientView.OpenDispute!.Id, "Here is our bank statement for AF-9.", [Png("statement.png")]));
        Assert.True(escalated.Succeeded, escalated.Message);
        var report = (await w.Call<DisputeCaseService, Result<DisputeSummaryDto>>(async s => await s.SummaryAsync(await StaffAsync(), escalated.Value))).Value!.Reports.Single();
        Assert.True((await ResolveAsync(escalated.Value, CaseOutcome.ResolvedAsPaid, report.Id, "Bank statement shows the transfer AF-9.")).Succeeded);
        var done = (await w.Call<AgencyFeeService, Result<IReadOnlyList<AgencyFeeDto>>>(s => s.AgencyListAsync(w.Agency))).Value!.Single(f => f.Id == fee);
        Assert.Equal((AgencyFeeStatus.Paid, 400m, DisputeOutcome.ModeratedPaid), (done.Status, done.Amount, done.Disputes!.Single().Outcome!.Value));
        Assert.False(await w.Db.Data(d => d.AgencyFeeDecisions.AnyAsync(x => x.ReportId == report.Id)));
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(owner))).Value!, n => n.Kind == NotificationKinds.AgencyFeeDisputeResolved);
        Assert.Contains((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Agency))).Value!, n => n.Kind == NotificationKinds.AgencyFeeDisputeResolved);
    }

    [Fact]
    public async Task Dispute_records_are_append_only_and_moderated_rows_need_a_case()
    {
        var (collab, deposit) = await DisputedDepositAsync(proof: true);
        var caseId = await EscalateAsync(w.Brand, collab, deposit.Id);
        Assert.True((await ResolveAsync(caseId, CaseOutcome.ResolvedAsPaid, deposit.Reports[0].Id)).Succeeded);
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "PaymentDisputeResolutions" SET "Note" = 'x' WHERE "CaseId" = '{caseId}'"""));
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""DELETE FROM "PaymentDisputeResolutions" WHERE "CaseId" = '{caseId}'"""));
        var (client, mandate) = await ClientWithMandateAsync();
        var fee = (await w.Call<AgencyFeeService, Result<Guid>>(s => s.CreateAsync(w.Agency, mandate, new AgencyFeeInput(AgencyFeeKind.ServiceFee, "Evidence test", 100m, w.Today.AddDays(10))))).Value;
        var f = (await w.Call<AgencyFeeService, Result<IReadOnlyList<AgencyFeeDto>>>(s => s.AgencyListAsync(w.Agency))).Value!.Single(x => x.Id == fee);
        Assert.True((await w.Call<AgencyFeeService, Result>(s => s.DisputeAsync(w.Agency, fee, f.Revision, "The fee requires investigation."))).Succeeded);
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""UPDATE "AgencyFeeDisputes" SET "Reason" = 'x' WHERE "FeeId" = '{fee}'"""));
        // A moderated outcome without a case (or a party outcome without a workspace) violates the check constraint.
        var other = await DisputedDepositAsync(proof: false);
        await Assert.ThrowsAsync<PostgresException>(() => Exec($"""
            INSERT INTO "PaymentDisputeResolutions" ("DisputeId","Outcome","Note","ResolvedUtc") VALUES ('{other.Deposit.OpenDispute!.Id}','moderated_pending','A reason long enough', now())
            """));
    }

    [Fact]
    public async Task Migration_preserves_legacy_data_and_refuses_to_erase_staff_resolutions()
    {
        var (collab, deposit) = await DisputedDepositAsync(proof: true);
        var caseId = await EscalateAsync(w.Brand, collab, deposit.Id);
        Assert.True((await ResolveAsync(caseId, CaseOutcome.ResolvedAsPaid, deposit.Reports[0].Id)).Succeeded);
        await using (var scope = w.Db.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
            var previous = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_DisputeResolution")).Last();
            await Assert.ThrowsAsync<PostgresException>(() => db.GetService<IMigrator>().MigrateAsync(previous));
            // EF commits each successful migration separately. Restore any later, empty schema migrations.
            await db.GetService<IMigrator>().MigrateAsync();
        }
        Assert.Equal(ObligationStatus.Paid, (await w.Obligation(collab, deposit.Id)).Status);
        Assert.True(await w.Db.Data(d => d.DisputeResolutions.AnyAsync(r => r.CaseId == caseId)));
        var legacy = new World();
        await legacy.InitializeAsync();
        try
        {
            var id = await legacy.NewDealAsync(DealStage.Accepted);
            await legacy.PayAllAsync(id);
            await using var scope = legacy.Db.Scope();
            var db = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
            var migrator = db.GetService<IMigrator>();
            var previous = db.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_DisputeResolution")).Last();
            await migrator.MigrateAsync(previous);
            await migrator.MigrateAsync();
            Assert.All((await legacy.Collaboration(id)).Obligations, o => Assert.Equal(ObligationStatus.Paid, o.Status));
        }
        finally { await legacy.DisposeAsync(); }
    }
    private async Task<(ActorContext Owner, Guid Mandate)> ClientWithMandateAsync()
    {
        var email = $"cl{Guid.NewGuid():N}@example.test";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, WorkspaceType.Brand, $"Client {Guid.NewGuid().ToString("N")[..5]}");
        var owner = await w.Db.ActorAsync(user, ws);
        Assert.True((await w.Call<MandateService, Result>(s => s.InviteAsync(w.Agency, email, new MandateTerms(["campaigns", "finance"], false, 15m, null, w.Today, null, null)))).Succeeded);
        var m = (await w.Call<MandateService, Result<ClientAccessPage>>(s => s.ClientPageAsync(owner))).Value!.Mandates.Single(x => x.Status == MandateStatus.Pending);
        Assert.True((await w.Call<MandateService, Result>(s => s.AnswerAsync(owner, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Succeeded);
        return (owner, m.Id);
    }
}
