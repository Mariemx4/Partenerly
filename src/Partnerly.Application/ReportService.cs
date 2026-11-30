using System.Text;
using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>One collaboration's results: the latest self-reported figures of each deliverable, added up.</summary>
public sealed record ReportRow(Guid CollaborationId, Guid ClientId, string ClientName, string Title, string Partner, CollaborationStatus Status,
    int Deliverables, int Reported, long Views, long Reach, long Likes, long Comments, long Saves, long Clicks, DateOnly? LastMeasured)
{
    public long Interactions => Likes + Comments + Saves;
    /// <summary>Interactions per view, in % (null without views).</summary>
    public decimal? EngagementPct => Views > 0 ? Math.Round(Interactions * 100m / Views, 2) : null;
}

public sealed record ReportTotals(int Collaborations, int Completed, long Views, long Reach, long Interactions, long Clicks)
{
    public decimal? EngagementPct => Views > 0 ? Math.Round(Interactions * 100m / Views, 2) : null;
}

/// <summary><see cref="HiddenClients"/>: agency clients left out because the mandate or the member's role does not include reports.</summary>
public sealed record ReportsPage(bool AgencyView, IReadOnlyList<ReportRow> Rows, ReportTotals Totals, int HiddenClients);

public sealed record CsvFile(string FileName, byte[] Content, int Rows);

/// <summary>
/// The Reports page: results that creators report manually on deliverables (V2), per collaboration and in total. Brands and
/// creators read their own collaborations (report.read). An agency member reads, for each client it may see (owners: all;
/// others: assigned), that client's collaborations as the client through <see cref="ActorResolver"/>, so the mandate's
/// "reports" grant, its dates and the assignment all apply on every request; a client without it is never in the totals.
/// Exports contain exactly the rows on the page, are audited and neutralise spreadsheet formulas.
/// </summary>
public sealed class ReportService
{
    private readonly IPartnerlyData data;
    private readonly TimeProvider clock;
    private readonly IAuditLog audit;
    private readonly ActorResolver resolver;

    internal ReportService(IPartnerlyData data, TimeProvider clock, IAuditLog audit, ActorResolver resolver)
    {
        this.data = data;
        this.clock = clock;
        this.audit = audit;
        this.resolver = resolver;
    }

    private static bool AgencyView(ActorContext actor) => actor.HomeWorkspaceType == WorkspaceType.Agency && !actor.IsDelegated;

    public async Task<Result<ReportsPage>> GetAsync(ActorContext actor)
    {
        if (AgencyView(actor))
        {
            if (!actor.HasHome(Permissions.ReportRead)) return Result.Forbidden();
            var rows = new List<ReportRow>();
            var hidden = 0;
            var clients = await (from m in MandateService.VisibleToMember(data, actor).AsNoTracking()
                                 where m.Status == MandateStatus.Active
                                 orderby m.Client.Name
                                 select new { m.ClientId }).ToListAsync();
            foreach (var c in clients)
            {
                var scoped = await resolver.ResolveAsync(actor.UserId, actor.Home, c.ClientId, actor.IpAddress);
                if (!scoped.IsDelegated || scoped.WorkspaceId != c.ClientId || !scoped.Has(Permissions.ReportRead)) { hidden++; continue; }
                // A collaboration is counted once, even if it could be reached through two clients.
                rows.AddRange((await RowsAsync(c.ClientId)).Where(r => rows.All(x => x.CollaborationId != r.CollaborationId)));
            }
            return new ReportsPage(true, rows, Totals(rows), hidden);
        }
        if (!actor.HasWorkspace || !actor.Has(Permissions.ReportRead)) return Result.Forbidden();
        var own = await RowsAsync(actor.Workspace);
        return new ReportsPage(false, own, Totals(own), 0);
    }

    /// <summary>The page's rows as CSV (same visibility). The export is audited, with the delegation when there is one.</summary>
    public async Task<Result<CsvFile>> ExportAsync(ActorContext actor)
    {
        var page = await GetAsync(actor);
        if (!page.Succeeded) return Result.Forbidden();
        var rows = page.Value!.Rows;
        var csv = new StringBuilder();
        Csv.Line(csv, ["Client", "Collaboration", "Partner", "Status", "Deliverables", "With results", "Views", "Reach", "Likes", "Comments", "Saves",
            "Clicks", "Engagement %", "Last measured", "Source"]);
        foreach (var r in rows)
            Csv.Line(csv, [r.ClientName, r.Title, r.Partner, r.Status.ToString(), r.Deliverables.ToString(), r.Reported.ToString(), r.Views.ToString(),
                r.Reach.ToString(), r.Likes.ToString(), r.Comments.ToString(), r.Saves.ToString(), r.Clicks.ToString(),
                r.EngagementPct?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "", r.LastMeasured?.ToString("yyyy-MM-dd") ?? "",
                "Self-reported"]);
        audit.Record(actor, AuditActions.ReportsExported, "Report", null,
            $"rows={rows.Count};scope={(page.Value.AgencyView ? "agency" : "workspace")};collaborations={string.Join(',', rows.Select(r => r.CollaborationId))}");
        await data.SaveChangesAsync();
        var stamp = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).ToString("yyyy-MM-dd");
        // UTF-8 with a byte-order mark so spreadsheet tools read accented names correctly.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return new CsvFile($"partnerly-reports-{stamp}.csv", bytes, rows.Count);
    }

    private static ReportTotals Totals(IReadOnlyList<ReportRow> rows) => new(rows.Count, rows.Count(r => r.Status == CollaborationStatus.Completed),
        rows.Sum(r => r.Views), rows.Sum(r => r.Reach), rows.Sum(r => r.Interactions), rows.Sum(r => r.Clicks));

    /// <summary>Collaborations of one workspace (owner or creator side) with the latest results of each deliverable.</summary>
    private async Task<IReadOnlyList<ReportRow>> RowsAsync(Guid ws)
    {
        var collabs = await data.Collaborations.AsNoTracking().Where(c => c.OwnerId == ws || c.CreatorId == ws)
            .OrderBy(c => c.CreatedUtc)
            .Select(c => new { c.Id, c.OwnerId, c.Status, Title = c.Proposal.Campaign.Title, Owner = c.Owner.Name, Creator = c.Creator.Name }).ToListAsync();
        var ids = collabs.Select(c => c.Id).ToList();
        var deliverables = await data.Deliverables.AsNoTracking().Where(d => ids.Contains(d.CollaborationId))
            .Select(d => new { d.Id, d.CollaborationId }).ToListAsync();
        var deliverableIds = deliverables.Select(d => d.Id).ToList();
        // Results are versioned: only the latest version of each deliverable counts.
        var latest = (await data.PerformanceReports.AsNoTracking().Where(r => deliverableIds.Contains(r.DeliverableId)).ToListAsync())
            .GroupBy(r => r.DeliverableId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.VersionNo).First());
        return collabs.Select(c =>
        {
            var mine = deliverables.Where(d => d.CollaborationId == c.Id).Select(d => latest.GetValueOrDefault(d.Id)).ToList();
            var results = mine.Where(r => r != null).Select(r => r!).ToList();
            var client = c.OwnerId == ws ? c.Owner : c.Creator;
            return new ReportRow(c.Id, ws, client, c.Title, c.OwnerId == ws ? c.Creator : c.Owner, c.Status, mine.Count, results.Count,
                results.Sum(r => r.Views ?? 0), results.Sum(r => r.Reach ?? 0), results.Sum(r => r.Likes ?? 0), results.Sum(r => r.Comments ?? 0),
                results.Sum(r => r.Saves ?? 0), results.Sum(r => r.Clicks ?? 0), results.Count == 0 ? null : results.Max(r => r.MeasuredOn));
        }).ToList();
    }
}

/// <summary>
/// RFC 4180 CSV with formula-injection protection: every cell is quoted, quotes are doubled, and a cell that a spreadsheet
/// would evaluate (starting with = + - @, a tab or a carriage return) is prefixed with an apostrophe.
/// </summary>
public static class Csv
{
    public static string Cell(string? value)
    {
        var v = value ?? "";
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }

    public static void Line(StringBuilder csv, IEnumerable<string?> cells) => csv.Append(string.Join(',', cells.Select(Cell))).Append("\r\n");
}
