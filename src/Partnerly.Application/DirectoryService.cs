using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

public sealed record DirectoryProfile(Guid Id, string Name, WorkspaceType Type, string City, string Specialty, string? Photo);
public sealed record PublicReview(int Stars, string Comment, string AuthorName);
public sealed record DirectoryProfileDetails(DirectoryProfile Profile, string Bio, IReadOnlyList<PublicReview> Reviews);
public sealed record DirectorySearch(string? Query, WorkspaceType? Type, IReadOnlyList<DirectoryProfile> Results);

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

    public async Task<DirectorySearch> SearchAsync(string? query, WorkspaceType? type)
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
        var results = await profiles.OrderBy(w => w.Name)
            .Select(w => new DirectoryProfile(w.Id, w.Name, w.Type, w.City, w.Specialty, w.Photo)).ToListAsync();
        return new DirectorySearch(term, type, results);
    }

    public async Task<Result<DirectoryProfileDetails>> GetAsync(Guid id)
    {
        var profile = await Public.Where(w => w.Id == id)
            .Select(w => new { Card = new DirectoryProfile(w.Id, w.Name, w.Type, w.City, w.Specialty, w.Photo), w.Bio }).SingleOrDefaultAsync();
        if (profile == null) return Result.NotFound();
        var reviews = await data.Reviews.AsNoTracking().Where(r => r.SubjectId == id).OrderByDescending(r => r.Id)
            .Select(r => new PublicReview(r.Stars, r.Comment, r.Author.Name)).ToListAsync();
        return new DirectoryProfileDetails(profile.Card, profile.Bio, reviews);
    }
}
