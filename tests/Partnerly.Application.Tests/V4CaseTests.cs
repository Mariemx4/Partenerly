using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;
using Partnerly.Infrastructure;

namespace Partnerly.Application.Tests;

/// <summary>V4a D2: reports and the moderation queue — who can report what, privacy of reports and evidence, decisions.</summary>
public sealed class V4CaseTests(World w) : IClassFixture<World>
{
    private ActorContext? staff;

    /// <summary>A platform moderator (a resolved MFA session) with no membership in the World's workspaces.</summary>
    private async Task<ActorContext> StaffAsync()
    {
        if (staff != null) return staff;
        var user = await w.Db.CreateUserAsync($"mod{Guid.NewGuid():N}@example.test");
        Assert.True((await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(user, PlatformRole.Moderator, null))).Succeeded);
        return staff = ActorContext.WithoutWorkspace(user, PlatformRole.Moderator, "127.0.0.1");
    }

    private Task<Result<Guid>> Report(ActorContext actor, CaseKind kind, string id, string detail = "They asked me to pay outside the platform.", IReadOnlyList<UploadInput>? files = null) =>
        w.Call<CaseService, Result<Guid>>(s => s.ReportAsync(actor, new ReportRequest(kind, id, ReportCategory.Fraud, detail), files ?? []));

    private static UploadInput Png(string name = "screenshot.png")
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

    [Fact]
    public async Task Members_report_only_what_they_can_see_and_only_with_case_report()
    {
        var collab = await w.NewDealAsync(DealStage.Accepted);
        // Party of the collaboration: allowed; the other party becomes the subject.
        var reported = await Report(w.Creator, CaseKind.CollaborationReport, collab.ToString(), files: [Png()]);
        Assert.True(reported.Succeeded, reported.Message);
        var c = await w.Db.Data(d => d.ModerationCases.SingleAsync(x => x.Id == reported.Value));
        Assert.Equal((w.Brand.Workspace, w.Creator.UserId, CaseStatus.Open), (c.SubjectWorkspaceId!.Value, c.ReporterUserId, c.Status));
        Assert.Equal(1, await w.Db.Data(d => d.ModerationEvidence.CountAsync(e => e.CaseId == c.Id)));
        // Not a party: 404. Own workspace: 404. No case.report (viewer): 403.
        Assert.Equal(ResultStatus.NotFound, (await Report(w.Outsider, CaseKind.CollaborationReport, collab.ToString())).Status);
        Assert.Equal(ResultStatus.NotFound, (await Report(w.Brand, CaseKind.ProfileReport, w.Brand.Workspace.ToString())).Status);
        Assert.Equal(ResultStatus.Forbidden, (await Report(w.BrandViewer, CaseKind.ProfileReport, w.Creator.Workspace.ToString())).Status);
        // A public profile can be reported by anyone with case.report; a private (unlisted) one only by a partner.
        Assert.Equal(ResultStatus.NotFound, (await Report(w.Outsider, CaseKind.ProfileReport, w.Creator.Workspace.ToString())).Status);
        await Exec($"""UPDATE "Workspaces" SET "Listed" = true WHERE "Id" = '{w.Creator.Workspace}'""");
        Assert.True((await Report(w.Outsider, CaseKind.ProfileReport, w.Creator.Workspace.ToString())).Succeeded);
        Assert.Equal(ResultStatus.NotFound, (await Report(w.Outsider, CaseKind.AgencyReport, w.Agency.Workspace.ToString())).Status);
        // The same open report twice is refused; validation applies.
        Assert.Equal(ResultStatus.Conflict, (await Report(w.Creator, CaseKind.CollaborationReport, collab.ToString())).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await Report(w.Brand, CaseKind.CollaborationReport, collab.ToString(), "short")).Status);
    }

    [Fact]
    public async Task Reporters_see_only_their_own_reports_and_never_staff_notes()
    {
        var collab = await w.NewDealAsync(DealStage.Accepted);
        var id = (await Report(w.Brand, CaseKind.CollaborationReport, collab.ToString(), "The creator shared private client data.")).Value;
        var mod = await StaffAsync();
        Assert.True((await w.Call<CaseService, Result>(s => s.NoteAsync(mod, id, "Internal: check the files tab"))).Succeeded);
        var mine = (await w.Call<CaseService, Result<MyCaseDetails>>(s => s.MyCaseAsync(w.Brand, id))).Value!;
        Assert.Empty(mine.Decisions);
        Assert.DoesNotContain("Internal", System.Text.Json.JsonSerializer.Serialize(mine));
        // A colleague in the same workspace, the subject and an outsider cannot open it.
        Assert.Equal(ResultStatus.NotFound, (await w.Call<CaseService, Result<MyCaseDetails>>(s => s.MyCaseAsync(w.BrandMarketing, id))).Status);
        Assert.Equal(ResultStatus.NotFound, (await w.Call<CaseService, Result<MyCaseDetails>>(s => s.MyCaseAsync(w.Creator, id))).Status);
        Assert.DoesNotContain((await w.Call<CaseService, Result<IReadOnlyList<MyCaseRow>>>(s => s.MineAsync(w.BrandMarketing))).Value!, r => r.Id == id);
        // Members never reach the staff queue, case page or evidence, even with every workspace permission.
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result<QueuePage>>(s => s.QueueAsync(w.Brand, null, null))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result<CaseDetails>>(s => s.CaseAsync(w.Brand, id))).Status);
    }

    [Fact]
    public async Task A_decision_notifies_the_reporter_and_tells_the_subject_only_the_policy_text()
    {
        var collab = await w.NewDealAsync(DealStage.Accepted);
        var id = (await Report(w.Creator, CaseKind.CollaborationReport, collab.ToString(), "Abusive messages from the brand team.", [Png("proof.png")])).Value;
        var mod = await StaffAsync();
        var details = (await w.Call<CaseService, Result<CaseDetails>>(s => s.CaseAsync(mod, id))).Value!;
        Assert.False(details.Conflicted);
        Assert.True((await w.Call<CaseService, Result>(s => s.AssignAsync(mod, id, mod.UserId, details.Revision))).Succeeded);
        var revision = (await w.Call<CaseService, Result<CaseDetails>>(s => s.CaseAsync(mod, id))).Value!.Revision;
        // Stale revision → conflict; an outcome that does not fit the kind → invalid.
        Assert.Equal(ResultStatus.Conflict, (await w.Call<CaseService, Result>(s => s.DecideReportAsync(mod, id, CaseOutcome.Resolved, "Warning issued to the brand.", details.Revision))).Status);
        Assert.Equal(ResultStatus.ValidationFailed, (await w.Call<CaseService, Result>(s => s.DecideReportAsync(mod, id, CaseOutcome.Verified, "Warning issued to the brand.", revision))).Status);
        Assert.True((await w.Call<CaseService, Result>(s => s.DecideReportAsync(mod, id, CaseOutcome.Resolved, "Warning issued under the conduct policy.", revision))).Succeeded);
        // Deciding again is refused (decisions are final; a later one would be a new record on an open case).
        Assert.NotEqual(ResultStatus.Ok, (await w.Call<CaseService, Result>(s => s.DecideReportAsync(mod, id, CaseOutcome.Dismissed, "Changed my mind about it.", revision + 1))).Status);

        var creatorNotes = (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Creator))).Value!;
        var outcome = Assert.Single(creatorNotes, n => n.Kind == NotificationKinds.CaseOutcome && n.ResourceId == id);
        Assert.Equal(NotificationLink.Case, outcome.Link);
        Assert.DoesNotContain("check", outcome.Text);
        var brandNotes = (await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.Brand))).Value!;
        var decision = Assert.Single(brandNotes, n => n.Kind == NotificationKinds.CaseDecision);
        Assert.Contains("conduct policy", decision.Text);
        Assert.DoesNotContain("Lina", decision.Text);
        Assert.DoesNotContain(w.CreatorEmail, decision.Text);
        // Narrow brand roles do not see moderation decisions about the workspace (workspace.manage).
        Assert.DoesNotContain((await w.Call<NotificationService, Result<IReadOnlyList<NotificationDto>>>(s => s.ListAsync(w.BrandFinance))).Value!, n => n.Kind == NotificationKinds.CaseDecision);

        // Evidence: staff download (audited); nobody else.
        var file = (await w.Call<CaseService, Result<CaseDetails>>(s => s.CaseAsync(mod, id))).Value!.Evidence.Single();
        var download = await w.Call<CaseService, Result<FileDownload>>(s => s.EvidenceAsync(mod, id, file.FileId));
        Assert.True(download.Succeeded);
        await download.Value!.Content.DisposeAsync();
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.FileDownloaded && a.UserId == mod.UserId && a.Details!.Contains($"case={id}"))));
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result<FileDownload>>(s => s.EvidenceAsync(w.Creator, id, file.FileId))).Status);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result<FileDownload>>(s => s.EvidenceAsync(w.Brand, id, file.FileId))).Status);
        // The evidence is not reachable through the collaboration download either.
        Assert.Equal(ResultStatus.NotFound, (await w.Call<FileService, Result<FileDownload>>(s => s.DownloadAsync(w.Creator, collab, file.FileId))).Status);
        Assert.True(await w.Db.Data(d => d.AuditEntries.AnyAsync(a => a.Action == AuditActions.CaseDecided && a.EntityId == id.ToString())));
    }

    [Fact]
    public async Task Staff_from_an_involved_workspace_may_read_but_not_take_or_decide_a_case()
    {
        var collab = await w.NewDealAsync(DealStage.Accepted);
        var id = (await Report(w.Creator, CaseKind.CollaborationReport, collab.ToString(), "Missing deliverables and no answer.")).Value;
        // A brand finance member who is also a platform moderator.
        var conflicted = w.BrandFinance with { PlatformRole = PlatformRole.Moderator };
        Assert.True((await w.Call<PlatformAdminService, Result>(s => s.GrantAsync(w.BrandFinance.UserId, PlatformRole.Moderator, null))).Succeeded);
        var details = (await w.Call<CaseService, Result<CaseDetails>>(s => s.CaseAsync(conflicted, id))).Value!;
        Assert.True(details.Conflicted);
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result>(s => s.DecideReportAsync(conflicted, id, CaseOutcome.Dismissed, "Nothing to see here at all.", details.Revision))).Status);
        var mod = await StaffAsync();
        Assert.Equal(ResultStatus.Forbidden, (await w.Call<CaseService, Result>(s => s.AssignAsync(mod, id, w.BrandFinance.UserId, details.Revision))).Status);
    }

    [Fact]
    public async Task Cases_notes_decisions_and_evidence_are_append_only()
    {
        var collab = await w.NewDealAsync(DealStage.Accepted);
        var id = (await Report(w.Creator, CaseKind.CollaborationReport, collab.ToString(), "Abusive language in the files tab.", [Png()])).Value;
        var mod = await StaffAsync();
        Assert.True((await w.Call<CaseService, Result>(s => s.NoteAsync(mod, id, "First look"))).Succeeded);
        var rev = (await w.Call<CaseService, Result<CaseDetails>>(s => s.CaseAsync(mod, id))).Value!.Revision;
        Assert.True((await w.Call<CaseService, Result>(s => s.DecideReportAsync(mod, id, CaseOutcome.Dismissed, "No breach of the policy found.", rev))).Succeeded);
        foreach (var sql in new[]
        {
            $"""UPDATE "ModerationCases" SET "Detail" = 'edited' WHERE "Id" = '{id}'""",
            $"""UPDATE "ModerationCases" SET "ReporterUserId" = '{w.Brand.UserId}' WHERE "Id" = '{id}'""",
            $"""DELETE FROM "ModerationCases" WHERE "Id" = '{id}'""",
            $"""UPDATE "ModerationNotes" SET "Text" = 'x' WHERE "CaseId" = '{id}'""",
            $"""DELETE FROM "ModerationNotes" WHERE "CaseId" = '{id}'""",
            $"""UPDATE "ModerationDecisions" SET "Reason" = 'x' WHERE "CaseId" = '{id}'""",
            $"""DELETE FROM "ModerationDecisions" WHERE "CaseId" = '{id}'""",
            $"""DELETE FROM "ModerationEvidence" WHERE "CaseId" = '{id}'""",
        })
            await Assert.ThrowsAsync<PostgresException>(() => Exec(sql));
        // The status columns stay writable (that is how a case moves).
        await Exec($"""UPDATE "ModerationCases" SET "UpdatedUtc" = now() WHERE "Id" = '{id}'""");
    }

    [Fact]
    public async Task Reports_per_member_are_capped_per_day()
    {
        var reporter = await w.Db.CreateOwnerAsync($"cap{Guid.NewGuid():N}@example.test", WorkspaceType.Creator, "Cap Creator");
        var actor = await w.Db.ActorAsync(reporter.User, reporter.Workspace);
        await w.Db.Data(async d =>
        {
            for (var i = 0; i < CaseRules.ReportsPerDay; i++)
                d.ModerationCases.Add(CaseRules.Report(CaseKind.ProfileReport, ReportCategory.Spam, "Earlier report number " + i, w.Outsider.Workspace,
                    nameof(Workspace), Guid.NewGuid().ToString(), "Earlier", actor.UserId, actor.Workspace, w.Db.Clock.GetUtcNow().UtcDateTime));
            return await d.SaveChangesAsync();
        });
        await Exec($"""UPDATE "Workspaces" SET "Listed" = true WHERE "Id" = '{w.Brand.Workspace}'""");
        var refused = await Report(actor, CaseKind.ProfileReport, w.Brand.Workspace.ToString());
        Assert.Equal(ResultStatus.Conflict, refused.Status);
        w.Db.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1));
        Assert.True((await Report(actor, CaseKind.ProfileReport, w.Brand.Workspace.ToString())).Succeeded);
    }

    [Fact]
    public async Task Migration_keeps_partnership_notifications_across_up_down_up()
    {
        var deal = await w.NewDealAsync();
        var before = await w.Db.Data(d => d.Notifications.CountAsync(n => n.ProposalId != null));
        await w.Db.Data(async d =>
        {
            NotificationService.Workspace(d, w.Brand.Workspace, NotificationKinds.CaseDecision, "Workspace-level", null, DateTime.UtcNow);
            return await d.SaveChangesAsync();
        });
        await using var scope = w.Db.Scope();
        var context = scope.ServiceProvider.GetRequiredService<PartnerlyDbContext>();
        var migrator = context.GetService<IMigrator>();
        var previous = context.Database.GetMigrations().TakeWhile(m => !m.EndsWith("_ModerationCases")).Last();
        await migrator.MigrateAsync(previous);
        await migrator.MigrateAsync();
        Assert.Equal(before, await w.Db.Data(d => d.Notifications.CountAsync(n => n.ProposalId != null)));
        Assert.Equal(0, await w.Db.Data(d => d.Notifications.CountAsync(n => n.ProposalId == null)));
        Assert.True(await w.Db.Data(d => d.Notifications.AnyAsync(n => n.ProposalId == deal)));
    }
}
