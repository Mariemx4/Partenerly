using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record DirectoryProfile(Guid Id, string Name, WorkspaceType Type, string City, string Specialty, string? Photo, string Bio = "");
public sealed record PublicReview(int Stars, string Comment, string AuthorName);
public sealed record DirectoryProfileDetails(DirectoryProfile Profile, string Bio, IReadOnlyList<PublicReview> Reviews, int Partnerships = 0)
{
    public double? Rating => Reviews.Count == 0 ? null : Math.Round(Reviews.Average(r => r.Stars), 1);
}
public sealed record DirectorySearch(string? Query, WorkspaceType? Type, IReadOnlyList<DirectoryProfile> Results, string? Category = null,
    IReadOnlyList<string>? Categories = null);
public sealed record PlatformStats(int Creators, int Brands, int Agencies, int OpenBriefs);

/// <summary>Public directory. Only listed, unmoderated, active workspaces; never emails, prices or private records.</summary>
public sealed class DirectoryService
{
    public const int QueryMax = 100;
    private readonly IPartnerlyData data;

    internal DirectoryService(IPartnerlyData data) => this.data = data;

    private IQueryable<Workspace> Public => data.Workspaces.AsNoTracking()
        .Where(w => w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active);

    public Task<DirectoryProfile?> FeaturedCreatorAsync() => Public
        .Where(w => w.Photo != null && w.Type == WorkspaceType.Creator).OrderBy(w => w.Name)
        .Select(w => new DirectoryProfile(w.Id, w.Name, w.Type, w.City, w.Specialty, w.Photo)).FirstOrDefaultAsync();

    /// <summary>Public counts for the landing page showcase (no private data).</summary>
    public async Task<PlatformStats> StatsAsync(DateOnly today)
    {
        var counts = await Public.GroupBy(w => w.Type).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var briefs = await data.Campaigns.CountAsync(c => c.IsOpen && !c.IsDraft && c.Deadline >= today
            && c.Owner.Listed && !c.Owner.HiddenByModerator && c.Owner.Status == WorkspaceStatus.Active);
        int Of(WorkspaceType t) => counts.SingleOrDefault(c => c.Key == t)?.Count ?? 0;
        return new PlatformStats(Of(WorkspaceType.Creator), Of(WorkspaceType.Brand), Of(WorkspaceType.Agency), briefs);
    }

    /// <summary>Search by text, kind (workspace type) and category (specialty). Categories come from the public profiles of that kind.</summary>
    public async Task<DirectorySearch> SearchAsync(string? query, WorkspaceType? type, string? category = null)
    {
        var term = query?.Trim();
        if (term is { Length: > QueryMax }) term = term[..QueryMax];
        if (type.HasValue && !Enum.IsDefined(type.Value)) type = null;
        var profiles = Public;
        if (!string.IsNullOrEmpty(term))
        {
            var lower = term.ToLowerInvariant();
            // EF translates Contains to a parameterized, wildcard-escaped search.
            profiles = profiles.Where(w => w.Name.ToLower().Contains(lower) || w.City.ToLower().Contains(lower)
                || w.Specialty.ToLower().Contains(lower));
        }
        if (type.HasValue) profiles = profiles.Where(w => w.Type == type);
        var ofKind = type.HasValue ? Public.Where(w => w.Type == type) : Public;
        var categories = await ofKind.Select(w => w.Specialty).Distinct().OrderBy(s => s).Take(30).ToListAsync();
        var cat = category?.Trim();
        if (string.IsNullOrEmpty(cat) || !categories.Contains(cat)) cat = null;
        if (cat != null) profiles = profiles.Where(w => w.Specialty == cat);
        var results = await profiles.OrderBy(w => w.Name)
            .Select(w => new DirectoryProfile(w.Id, w.Name, w.Type, w.City, w.Specialty, w.Photo, w.Bio)).ToListAsync();
        return new DirectorySearch(term, type, results, cat, categories);
    }

    public async Task<Result<DirectoryProfileDetails>> GetAsync(Guid id)
    {
        var profile = await Public.Where(w => w.Id == id)
            .Select(w => new { Card = new DirectoryProfile(w.Id, w.Name, w.Type, w.City, w.Specialty, w.Photo, w.Bio), w.Bio }).SingleOrDefaultAsync();
        if (profile == null) return Result.NotFound();
        var reviews = await data.Reviews.AsNoTracking().Where(r => r.SubjectId == id).OrderByDescending(r => r.Id)
            .Select(r => new PublicReview(r.Stars, r.Comment, r.Author.Name)).ToListAsync();
        var completed = await data.Collaborations.CountAsync(c => c.Status == CollaborationStatus.Completed && (c.CreatorId == id || c.OwnerId == id));
        return new DirectoryProfileDetails(profile.Card, profile.Bio, reviews, completed);
    }
}
