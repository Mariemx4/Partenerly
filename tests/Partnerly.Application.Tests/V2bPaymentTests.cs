using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step B1: payment reports, decisions and disputes; Finances/Earnings totals; proof files; history is immutable.</summary>
public sealed class V2bPaymentTests(World w) : IClassFixture<World>
{
    private static ActorContext Without(ActorContext actor, string permission) =>
        actor with { Permissions = actor.Permissions.Where(p => p != permission).ToHashSet() };

    private Task<T> Pay<T>(Func<PaymentService, Task<T>> f) => w.Call(f);

    private static UploadInput File(string name, byte[] bytes) => new(name, bytes.Length, () => new MemoryStream(bytes));

    private async Task<(Guid Collaboration, ObligationDto Deposit)> DealAsync()
    {
        var id = await w.NewDealAsync(DealStage.Accepted);
        return (id, (await w.Collaboration(id)).Obligations.Single(o => o.Kind == ObligationKind.Deposit));
    }

    [Fact]
    public async Task Only_the_payer_reports_with_payment_report()
    {
        var (id, deposit) = await DealAsync();
        Assert.Equal(ResultStatus.Forbidden, (await w.Report(w.BrandMarketing, deposit.Id, deposit.Revision)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Report(Without(w.BrandFinance, Permissions.PaymentReport), deposit.Id, deposit.Revision)).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Report(w.Outsider, deposit.Id, deposit.Revision)).Status);
        // The payee cannot report its own income.
        Assert.Equal(ResultStatus.Forbidden, (await w.Report(w.Creator, deposit.Id, deposit.Revision)).Status);
        Assert.Equal(ResultStatus.Conflict, (await w.Report(w.BrandFinance, deposit.Id, deposit.Revision + 5)).Status);
        Assert.True((await w.Report(w.BrandFinance, deposit.Id, deposit.Revision)).Succeeded);
        // One open report per obligation.
        var now = await w.Obligation(id, deposit.Id);
        Assert.Equal(ObligationStatus.Reported, now.Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Report(w.BrandFinance, deposit.Id, now.Revision)).Status);
        Assert.Equal(ResultStatus.Conflict, (await w.Report(w.BrandFinance, deposit.Id, deposit.Revision)).Status);
        Assert.Equal(("TRF-001", PaymentMethod.BankTransfer), (now.OpenReport!.Reference, now.OpenReport.Method));
    }

    [Fact]
    public async Task Report_details_are_validated()
    {
        var (_, deposit) = await DealAsync();
        Task<Result> Report(ReportTransferRequest r) => Pay(s => s.ReportAsync(w.Brand, deposit.Id, deposit.Revision, r));
        Assert.Equal(ResultStatus.ValidationFailed, (await Report(new(PaymentMethod.BankTransfer, " ", w.Today, null))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Report(new(PaymentMethod.BankTransfer, "R1", w.Today.AddDays(1), null))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Report(new(PaymentMethod.BankTransfer, "R1", w.Today.AddDays(-30), null))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Report(new((PaymentMethod)42, "R1", w.Today, null))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Report(new(PaymentMethod.Cash, new string('x', 121), w.Today, null))).Status);
        Assert.True((await Report(new(PaymentMethod.Cash, "Receipt 7", w.Today, "Handed over at the studio"))).Succeeded);
    }

    [Fact]
    public async Task Only_the_payee_confirms_and_double_confirm_is_harmless()
    {
        var (id, deposit) = await DealAsync();
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);
        var o = await w.Obligation(id, deposit.Id, w.Creator);
        var report = o.OpenReport!.Id;
        Task<Result> Confirm(ActorContext a, int? revision = null) => Pay(s => s.ConfirmAsync(a, deposit.Id, report, revision ?? o.Revision));
        Assert.Equal(ResultStatus.Forbidden, (await Confirm(w.Brand)).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Confirm(Without(w.Creator, Permissions.PaymentConfirm))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Confirm(w.Outsider)).Status);
        Assert.Equal(ResultStatus.NotFound, (await Pay(s => s.ConfirmAsync(w.Creator, deposit.Id, Guid.NewGuid(), o.Revision))).Status);
        Assert.Equal(ResultStatus.Conflict, (await Confirm(w.Creator, o.Revision - 1)).Status);
        Assert.True((await Confirm(w.Creator)).Succeeded);
        Assert.True((await Confirm(w.Creator)).Succeeded);
        Assert.Equal(1, await w.Db.Data(d => d.PaymentDecisions.CountAsync(x => x.ReportId == report)));
        var row = (await Pay(s => s.FinanceAsync(w.Creator))).Value!.Rows.Single(r => r.Id == deposit.Id);
        Assert.Equal((ObligationStatus.Paid, 450m, "TND"), (row.Status, row.Amount, row.Currency));
        // A paid obligation cannot be reported, rejected or disputed again.
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Report(w.Brand, deposit.Id, row.Revision)).Status);
        Assert.Equal(ResultStatus.Conflict, (await Pay(s => s.RejectAsync(w.Creator, deposit.Id, report, row.Revision, "No"))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Pay(s => s.DisputeAsync(w.Creator, deposit.Id, row.Revision, "No"))).Status);
    }

    [Fact]
    public async Task Reject_needs_a_reason_keeps_the_report_and_reopens_the_obligation()
    {
        var (id, deposit) = await DealAsync();
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision, "First")).Succeeded);
        var o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.Equal(ResultStatus.ValidationFailed, (await Pay(s => s.RejectAsync(w.Creator, deposit.Id, o.OpenReport!.Id, o.Revision, "  "))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.RejectAsync(w.Brand, deposit.Id, o.OpenReport!.Id, o.Revision, "Mine"))).Status);
        Assert.True((await Pay(s => s.RejectAsync(w.Creator, deposit.Id, o.OpenReport!.Id, o.Revision, "Nothing arrived on the account."))).Succeeded);
        o = await w.Obligation(id, deposit.Id);
        Assert.Equal(ObligationStatus.Pending, o.Status);
        var rejected = Assert.Single(o.Reports);
        Assert.Equal((PaymentDecision.Rejected, "Nothing arrived on the account."), (rejected.Decision!.Value, rejected.Reason));
        Assert.True(o.CanReport);
        w.Db.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.True((await w.Report(w.Brand, deposit.Id, o.Revision, "Second")).Succeeded);
        Assert.True((await w.ConfirmReceipt(id, deposit.Id)).Succeeded);
        o = await w.Obligation(id, deposit.Id);
        Assert.Equal((ObligationStatus.Paid, 2), (o.Status, o.Reports.Count));
        Assert.Equal(["First", "Second"], o.Reports.Select(r => r.Reference));
    }

    [Fact]
    public async Task Confirm_racing_reject_has_exactly_one_winner()
    {
        var (id, deposit) = await DealAsync();
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);
        var o = await w.Obligation(id, deposit.Id, w.Creator);
        var report = o.OpenReport!.Id;
        var results = await Task.WhenAll(
            Task.Run(() => Pay(s => s.ConfirmAsync(w.Creator, deposit.Id, report, o.Revision))),
            Task.Run(() => Pay(s => s.RejectAsync(w.Creator, deposit.Id, report, o.Revision, "Not received"))));
        Assert.Single(results, r => r.Succeeded);
        Assert.Single(results, r => r.Status == ResultStatus.Conflict);
        Assert.Equal(1, await w.Db.Data(d => d.PaymentDecisions.CountAsync(x => x.ReportId == report)));
        var status = (await w.Obligation(id, deposit.Id)).Status;
        Assert.Contains(status, new[] { ObligationStatus.Paid, ObligationStatus.Pending });
    }

    [Fact]
    public async Task Disputes_block_completion_until_the_payee_confirms_or_the_opener_withdraws()
    {
        var (id, deposit) = await DealAsync();
        Assert.Equal(ResultStatus.ValidationFailed, (await Pay(s => s.DisputeAsync(w.Brand, deposit.Id, deposit.Revision, ""))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.DisputeAsync(Without(w.Brand, Permissions.PaymentReport), deposit.Id, deposit.Revision, "Wrong amount"))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Pay(s => s.DisputeAsync(w.Outsider, deposit.Id, deposit.Revision, "Wrong amount"))).Status);
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);
        var o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.True((await Pay(s => s.DisputeAsync(w.Creator, deposit.Id, o.Revision, "The reference does not match any transfer."))).Succeeded);
        o = await w.Obligation(id, deposit.Id, w.Brand);
        Assert.Equal(ObligationStatus.Disputed, o.Status);
        Assert.Contains(o.Disputes, d => d.Outcome == null && !d.ByYou);
        Assert.Contains((await w.Collaboration(id)).Completion.Blockers, b => b.Contains("payment"));
        var dispute = o.OpenDispute!.Id;
        // The brand did not open it and cannot attest receipt.
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.ResolveDisputeAsync(w.Brand, deposit.Id, dispute, o.Revision, DisputeOutcome.Withdrawn, null))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.ResolveDisputeAsync(w.Brand, deposit.Id, dispute, o.Revision, DisputeOutcome.Received, null))).Status);
        // The creator withdraws: the undecided report is waiting again.
        Assert.True((await Pay(s => s.ResolveDisputeAsync(w.Creator, deposit.Id, dispute, o.Revision, DisputeOutcome.Withdrawn, null))).Succeeded);
        o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.Equal(ObligationStatus.Reported, o.Status);
        Assert.Equal(ResultStatus.Conflict, (await Pay(s => s.ResolveDisputeAsync(w.Creator, deposit.Id, dispute, o.Revision, DisputeOutcome.Received, null))).Status);
        // The brand disputes; the creator resolves it by confirming receipt, which also answers the open report.
        o = await w.Obligation(id, deposit.Id, w.Brand);
        Assert.True((await Pay(s => s.DisputeAsync(w.Brand, deposit.Id, o.Revision, "Paid twice?"))).Succeeded);
        o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.True(o.CanMarkReceived);
        Assert.True((await Pay(s => s.ResolveDisputeAsync(w.Creator, deposit.Id, o.OpenDispute!.Id, o.Revision, DisputeOutcome.Received, "Found it"))).Succeeded);
        o = await w.Obligation(id, deposit.Id);
        Assert.Equal(ObligationStatus.Paid, o.Status);
        Assert.All(o.Reports, r => Assert.Equal(PaymentDecision.Confirmed, r.Decision));
        Assert.Equal(2, o.Disputes.Count);
    }

    [Fact]
    public async Task Finance_needs_finance_read_and_shows_only_own_obligations()
    {
        var (id, _) = await DealAsync();
        Assert.Contains((await Pay(s => s.FinanceAsync(w.BrandFinance))).Value!.Rows, r => r.CollaborationId == id);
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.FinanceAsync(w.BrandViewer))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.FinanceAsync(w.BrandContent))).Status);
        Assert.DoesNotContain((await Pay(s => s.FinanceAsync(w.Outsider))).Value!.Rows, r => r.CollaborationId == id);
        // The content manager's collaboration view has no payments either.
        var c = await w.Collaboration(id, w.BrandContent);
        Assert.Empty(c.Obligations);
        Assert.DoesNotContain(c.Activity, a => a.Kind == ActivityKind.Payment);
    }

    [Fact]
    public async Task Totals_add_up_per_campaign_and_overall_and_the_budget_stays_with_the_brand()
    {
        var (id, deposit) = await DealAsync();
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);
        Assert.True((await w.ConfirmReceipt(id, deposit.Id)).Succeeded);
        var brand = (await Pay(s => s.FinanceAsync(w.Brand))).Value!;
        var title = (await w.Collaboration(id)).CampaignTitle;
        var campaign = brand.Campaigns.Single(c => c.Title == title);
        Assert.Equal((900m, 450m, 450m, 1000m, 100m), (campaign.Committed, campaign.Paid, campaign.Outstanding, campaign.Budget!.Value, campaign.Remaining!.Value));
        Assert.Equal(brand.Committed.Single().Amount, brand.Paid.Single().Amount + brand.Outstanding.Single().Amount);
        var creator = (await Pay(s => s.FinanceAsync(w.Creator))).Value!;
        Assert.Null(creator.Campaigns.Single(c => c.CampaignId == campaign.CampaignId).Budget);
        // Filters narrow the list, never the totals.
        var paid = (await Pay(s => s.FinanceAsync(w.Brand, PaymentFilter.Paid, campaign.CampaignId))).Value!;
        Assert.Equal(deposit.Id, Assert.Single(paid.Rows).Id);
        Assert.Equal(brand.Committed, paid.Committed);
        // Another workspace's campaign id is ignored, not used to look at its data.
        var foreign = (await Pay(s => s.FinanceAsync(w.Outsider, PaymentFilter.All, campaign.CampaignId))).Value!;
        Assert.Null(foreign.CampaignFilter);
        Assert.DoesNotContain(foreign.Rows, r => r.CollaborationId == id);
    }

    [Fact]
    public async Task Proof_uses_the_upload_rules_and_only_finance_readers_of_the_parties_download_it()
    {
        var (id, deposit) = await DealAsync();
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Report(w.Brand, deposit.Id, deposit.Revision, proof: File("proof.mp4", V2aFileTests.Mp4()))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Report(w.Brand, deposit.Id, deposit.Revision, proof: File("proof.pdf", V2aFileTests.Png()))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Report(w.Brand, deposit.Id, deposit.Revision, proof: File("proof.svg", V2aFileTests.Png()))).Status);
        Assert.Equal(0, await w.Db.Data(d => d.PaymentReports.CountAsync(r => r.ObligationId == deposit.Id)));
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision, proof: File("receipt.pdf", V2aFileTests.Pdf()))).Succeeded);
        var report = (await w.Obligation(id, deposit.Id, w.Creator)).OpenReport!;
        Assert.Equal("receipt.pdf", report.Proof!.FileName);
        var download = await Pay(s => s.ProofAsync(w.Creator, deposit.Id, report.Id));
        Assert.True(download.Succeeded);
        Assert.Equal(("application/pdf", false), (download.Value!.ContentType, download.Value.Inline));
        await download.Value.Content.DisposeAsync();
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.ProofAsync(w.BrandContent, deposit.Id, report.Id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Pay(s => s.ProofAsync(w.Outsider, deposit.Id, report.Id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await Pay(s => s.ProofAsync(w.Creator, Guid.NewGuid(), report.Id))).Status);
        // The proof is not reachable through the collaboration file download either.
        Assert.Equal(ResultStatus.NotFound, (await w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(w.BrandContent, id, report.Proof.Id))).Status);
    }

    [Fact]
    public async Task Invoice_preview_is_for_the_two_parties_only()
    {
        var (_, deposit) = await DealAsync();
        var invoice = (await Pay(s => s.InvoiceAsync(w.Creator, deposit.Id))).Value!;
        Assert.Equal(("Lina Test", "Maison Test", 450m), (invoice.IssuedBy, invoice.BillTo, invoice.Amount));
        Assert.StartsWith("PREVIEW-", invoice.Number);
        Assert.Equal(ResultStatus.NotFound, (await Pay(s => s.InvoiceAsync(w.Outsider, deposit.Id))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Pay(s => s.InvoiceAsync(w.BrandViewer, deposit.Id))).Status);
    }

    [Fact]
    public async Task Payment_history_is_append_only_and_amounts_are_never_edited()
    {
        var (id, deposit) = await DealAsync();
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);
        var o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.True((await Pay(s => s.RejectAsync(w.Creator, deposit.Id, o.OpenReport!.Id, o.Revision, "No"))).Succeeded);
        o = await w.Obligation(id, deposit.Id, w.Creator);
        Assert.True((await Pay(s => s.DisputeAsync(w.Creator, deposit.Id, o.Revision, "Still nothing"))).Succeeded);
        foreach (var sql in new[]
        {
            $"""UPDATE "PaymentReports" SET "Reference" = 'X' WHERE "ObligationId" = '{deposit.Id}'""",
            $"""DELETE FROM "PaymentReportDecisions" WHERE "ReportId" IN (SELECT "Id" FROM "PaymentReports" WHERE "ObligationId" = '{deposit.Id}')""",
            $"""UPDATE "PaymentDisputes" SET "Reason" = 'X' WHERE "ObligationId" = '{deposit.Id}'""",
            $"""DELETE FROM "PaymentDisputes" WHERE "ObligationId" = '{deposit.Id}'""",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => w.Db.Run(sp =>
                sp.GetRequiredService<Infrastructure.PartnerlyDbContext>().Database.ExecuteSqlRawAsync(sql)));
            Assert.Contains("append-only", ex.MessageText);
        }
        Assert.Equal(450m, (await w.Obligation(id, deposit.Id)).Amount);
    }

    [Fact]
    public async Task Completion_needs_every_obligation_paid_through_the_new_flow()
    {
        var (id, deposit) = await DealAsync();
        Assert.True((await w.Report(w.Brand, deposit.Id, deposit.Revision)).Succeeded);
        Assert.Contains((await w.Collaboration(id)).Completion.Blockers, b => b.Contains("2 payment(s)"));
        Assert.True((await w.ConfirmReceipt(id, deposit.Id)).Succeeded);
        Assert.Contains((await w.Collaboration(id)).Completion.Blockers, b => b.Contains("1 payment(s)"));
        await w.PayAllAsync(id);
        Assert.DoesNotContain((await w.Collaboration(id)).Completion.Blockers, b => b.Contains("payment"));
        var activity = (await w.Collaboration(id)).Activity;
        Assert.Contains(activity, a => a.Text == "Lina Test confirmed receipt of the balance");
    }
}
