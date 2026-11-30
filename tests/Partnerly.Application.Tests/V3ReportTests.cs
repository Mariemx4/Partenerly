using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Partnerly.Domain;

namespace Partnerly.Application.Tests;

/// <summary>Step C6: Reports from self-reported results — visibility per workspace, mandate and assignment; CSV export.</summary>
public sealed class V3ReportTests(World w) : IClassFixture<World>
{
    private Task<T> R<T>(Func<ReportService, Task<T>> f) => w.Call(f);
    private Task<T> M<T>(Func<MandateService, Task<T>> f) => w.Call(f);

    private sealed record Client(ActorContext Owner, Guid MandateId, Guid ClientId, string Name, Guid Collaboration);

    /// <summary>A brand with one accepted collaboration (with w.Creator) whose deliverables carry results, authorized for the agency.</summary>
    private async Task<Client> ClientAsync(long views, string title, params string[] caps)
    {
        var email = $"cl{Guid.NewGuid():N}@example.test";
        var name = $"Client {Guid.NewGuid().ToString("N")[..5]}";
        var (user, ws) = await w.Db.CreateOwnerAsync(email, WorkspaceType.Brand, name);
        var owner = await w.Db.ActorAsync(user, ws);
        var collaboration = await DealAsync(owner, views, title);
        Assert.True((await M(s => s.InviteAsync(w.Agency, email, new MandateTerms(caps, false, null, null, w.Today, null, null)))).Succeeded);
        var m = (await M(s => s.ClientPageAsync(owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.AnswerAsync(owner, m.Id, 1, m.Revision, MandateAnswer.Accepted, true))).Succeeded);
        return new Client(owner, m.Id, ws, name, collaboration);
    }

    private async Task<Guid> DealAsync(ActorContext brand, long views, string title)
    {
        var campaign = await w.NewCampaignAsync(brand);
        await Exec($"""UPDATE "Campaigns" SET "Title" = '{title.Replace("'", "''")}' WHERE "Id" = '{campaign}'""");
        var applied = await w.Call<PartnershipService, Result<Guid>>(s => s.ApplyAsync(w.Creator, campaign, w.Terms()));
        Assert.True(applied.Succeeded, applied.Message);
        var d = (await w.Call<PartnershipService, Result<PartnershipDetails>>(s => s.GetAsync(brand, applied.Value))).Value!;
        Assert.True((await w.Call<PartnershipService, Result>(s => s.AcceptAsync(brand, applied.Value, d.VersionNo, d.Revision))).Succeeded);
        // Results as the creator recorded them in V2 (two versions on the first deliverable: only the latest counts).
        var deliverables = await w.Db.Data(x => x.Deliverables.Where(v => v.CollaborationId == applied.Value).OrderBy(v => v.DueOn).Select(v => v.Id).ToListAsync());
        await w.Db.Run(async sp =>
        {
            var data = sp.GetRequiredService<IPartnerlyData>();
            data.PerformanceReports.Add(Result(deliverables[0], 1, 999_999, 1));
            data.PerformanceReports.Add(Result(deliverables[0], 2, views, 10));
            data.PerformanceReports.Add(Result(deliverables[1], 1, views, 5));
            await data.SaveChangesAsync();
        });
        return applied.Value;
    }

    private PerformanceReport Result(Guid deliverable, int version, long views, long clicks) => new()
    {
        Id = Guid.NewGuid(), DeliverableId = deliverable, VersionNo = version, Views = views, Reach = views / 2, Likes = 10, Comments = 2, Saves = 3,
        Clicks = clicks, MeasuredOn = w.Today, CreatedUtc = w.Db.Clock.GetUtcNow().UtcDateTime
    };

    private async Task Exec(string sql)
    {
        await using var conn = new NpgsqlConnection(w.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<ActorContext> MemberAsync(string role, params Guid[] assigned)
    {
        var user = await w.Db.CreateUserAsync($"{role}{Guid.NewGuid():N}@example.test");
        await w.Db.AddMemberAsync(user, w.Agency.Workspace, WorkspaceType.Agency, role);
        var membership = await w.Db.Data(d => d.Memberships.Where(m => m.UserId == user).Select(m => m.Id).SingleAsync());
        if (assigned.Length > 0) Assert.True((await w.Call<TeamService, Result>(s => s.SetAssignmentsAsync(w.Agency, membership, assigned))).Succeeded);
        return await w.Db.ActorAsync(user, w.Agency.Workspace);
    }

    [Fact]
    public async Task Brand_and_creator_see_their_collaborations_with_the_latest_results()
    {
        var c = await ClientAsync(1000, "Spring launch", "campaigns");
        var page = (await R(s => s.GetAsync(c.Owner))).Value!;
        var row = Assert.Single(page.Rows);
        Assert.False(page.AgencyView);
        Assert.Equal(2000, row.Views); // 1000 + 1000: the older 999,999 version of the first deliverable is ignored
        Assert.Equal(15, row.Clicks);
        Assert.Equal(2, row.Reported);
        Assert.Equal(2000, page.Totals.Views);
        Assert.Contains((await R(s => s.GetAsync(w.Creator))).Value!.Rows, r => r.CollaborationId == c.Collaboration);
        Assert.DoesNotContain((await R(s => s.GetAsync(w.Outsider))).Value!.Rows, r => r.CollaborationId == c.Collaboration);
        Assert.Equal(ResultStatus.Forbidden, (await R(s => s.GetAsync(w.BrandFinance))).Status); // finance role: no report.read
    }

    [Fact]
    public async Task Agency_totals_need_the_reports_grant_and_an_assignment()
    {
        var a = await ClientAsync(100, "Alpha", "campaigns", "reports");
        var b = await ClientAsync(10_000, "Bravo", "campaigns", "reports");
        var c = await ClientAsync(1_000_000, "Charlie", "campaigns");
        var owner = (await R(s => s.GetAsync(w.Agency))).Value!;
        Assert.True(owner.AgencyView);
        Assert.Contains(owner.Rows, r => r.CollaborationId == a.Collaboration);
        Assert.Contains(owner.Rows, r => r.CollaborationId == b.Collaboration);
        Assert.DoesNotContain(owner.Rows, r => r.CollaborationId == c.Collaboration); // no reports in the mandate
        Assert.True(owner.HiddenClients >= 1);
        Assert.Equal(owner.Rows.Sum(r => r.Views), owner.Totals.Views);

        var manager = await MemberAsync("account_manager", a.MandateId, c.MandateId);
        var mine = (await R(s => s.GetAsync(manager))).Value!;
        Assert.Equal([a.Collaboration], mine.Rows.Select(r => r.CollaborationId));
        Assert.Equal(200, mine.Totals.Views); // never B (not assigned) nor C (no grant)
        var finance = await MemberAsync("finance", a.MandateId);
        Assert.Equal(ResultStatus.Forbidden, (await R(s => s.GetAsync(finance))).Status);

        // In client scope the agency reads that client's reports only, and only with the grant.
        var scopedA = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, a.ClientId);
        Assert.Equal([a.Collaboration], (await R(s => s.GetAsync(scopedA))).Value!.Rows.Select(r => r.CollaborationId));
        var scopedC = await w.Db.ActorAsync(w.Agency.UserId, w.Agency.Workspace, c.ClientId);
        Assert.Equal(ResultStatus.Forbidden, (await R(s => s.GetAsync(scopedC))).Status);

        // Revocation: the next request no longer includes the client.
        var m = (await M(s => s.ClientPageAsync(a.Owner))).Value!.Mandates.Single();
        Assert.True((await M(s => s.RevokeAsync(a.Owner, m.Id, m.Revision, true))).Succeeded);
        Assert.DoesNotContain((await R(s => s.GetAsync(w.Agency))).Value!.Rows, r => r.CollaborationId == a.Collaboration);
        Assert.Empty((await R(s => s.GetAsync(manager))).Value!.Rows);
    }

    [Fact]
    public async Task Csv_export_neutralises_formulas_contains_only_visible_rows_and_is_audited()
    {
        var evil = await ClientAsync(50, "=HYPERLINK(\"http://evil.test\",\"x\")", "campaigns", "reports");
        var other = await ClientAsync(60, "Hidden from manager", "campaigns", "reports");
        var manager = await MemberAsync("account_manager", evil.MandateId);
        var file = (await R(s => s.ExportAsync(manager))).Value!;
        var text = Encoding.UTF8.GetString(file.Content);
        Assert.Contains("\"'=HYPERLINK(\"\"http://evil.test\"\",\"\"x\"\")\"", text);
        Assert.DoesNotContain("\"=HYPERLINK", text);
        Assert.DoesNotContain("Hidden from manager", text);
        Assert.Contains("Self-reported", text);
        Assert.Equal(1, file.Rows);
        var entry = await w.Db.Data(d => d.AuditEntries.OrderByDescending(a => a.Id).FirstAsync(a => a.Action == AuditActions.ReportsExported));
        Assert.Equal(manager.UserId, entry.UserId);
        Assert.Contains($"collaborations={evil.Collaboration}", entry.Details);
        Assert.DoesNotContain(other.Collaboration.ToString(), entry.Details);
        Assert.Equal(ResultStatus.Forbidden, (await R(s => s.ExportAsync(w.BrandFinance))).Status);
    }

    [Theory]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+33 1 23", "\"'+33 1 23\"")]
    [InlineData("-2+3", "\"'-2+3\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("\tcmd", "\"'\tcmd\"")]
    [InlineData("Say \"hi\"", "\"Say \"\"hi\"\"\"")]
    [InlineData("Maison, Bloom", "\"Maison, Bloom\"")]
    [InlineData("", "\"\"")]
    public void Csv_cells_are_quoted_and_formula_prefixes_escaped(string value, string expected) => Assert.Equal(expected, Csv.Cell(value));
}
