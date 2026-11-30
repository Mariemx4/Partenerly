using Microsoft.EntityFrameworkCore;
using Partnerly.Domain;

namespace Partnerly.Application;

/// <summary>A public directory card. Followers are self-reported; FromRate only when the creator shows its rates.</summary>
public sealed record DirectoryProfile(Guid Id, string Name, WorkspaceType Type, string City, string Specialty, string? Photo, string Bio = "",
    long? Followers = null, decimal? FromRate = null, bool HasAvatar = false, bool HasCover = false, bool Verified = false);
public sealed record PublicReview(int Stars, string Comment, string AuthorName);
public sealed record DirectoryProfileDetails(DirectoryProfile Profile, string Bio, IReadOnlyList<PublicReview> Reviews, int Partnerships = 0,
    IReadOnlyList<string>? Categories = null, IReadOnlyList<string>? Languages = null, IReadOnlyList<SocialDto>? Socials = null,
    IReadOnlyList<PortfolioDto>? Portfolio = null, IReadOnlyList<RateDto>? Rates = null)
{
    public double? Rating => Reviews.Count == 0 ? null : Math.Round(Reviews.Average(r => r.Stars), 1);
}
public sealed record DirectorySearch(string? Query, WorkspaceType? Type, IReadOnlyList<DirectoryProfile> Results, string? Category = null,
    IReadOnlyList<string>? Categories = null, DirectoryFilter? Filter = null, IReadOnlySet<Guid>? Saved = null);
public sealed record PlatformStats(int Creators, int Brands, int Agencies, int OpenBriefs);

/// <summary>
/// Public directory. Only listed, unmoderated, active workspaces: a private profile never appears in Discover, its
/// details and images answer 404. Never emails, contact data, private files or hidden rates.
/// </summary>
public sealed class DirectoryService
{
    public const int QueryMax = 100;
    private readonly IPartnerlyData data;

    internal DirectoryService(IPartnerlyData data) => this.data = data;

    private IQueryable<Workspace> Public => data.Workspaces.AsNoTracking()
        .Where(w => w.Listed && !w.HiddenByModerator && w.Status == WorkspaceStatus.Active);

    public Task<DirectoryProfile?> FeaturedCreatorAsync() => Public
        .Where(w => w.Photo != null && w.Type == WorkspaceType.Creator).OrderBy(w => w.Name)
        .Select(w => new DirectoryProfile(w.Id, w.Name, w.Type, w.City, w.Specialty, w.Photo, "", null, null, false, false)).FirstOrDefaultAsync();

    /// <summary>Public counts for the landing page showcase (no private data).</summary>
    public async Task<PlatformStats> StatsAsync(DateOnly today)
    {
        var counts = await Public.GroupBy(w => w.Type).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var briefs = await data.Campaigns.CountAsync(c => c.IsOpen && !c.IsDraft && c.Deadline >= today
            && c.Owner.Listed && !c.Owner.HiddenByModerator && c.Owner.Status == WorkspaceStatus.Active);
        int Of(WorkspaceType t) => counts.SingleOrDefault(c => c.Key == t)?.Count ?? 0;
        return new PlatformStats(Of(WorkspaceType.Creator), Of(WorkspaceType.Brand), Of(WorkspaceType.Agency), briefs);
    }

    /// <summary>A public workspace with its computed directory figures (still translatable, so filters run in SQL).</summary>
    private sealed class Row
    {
        public Workspace W { get; init; } = null!;
        public long? Followers { get; init; }
        public decimal? FromRate { get; init; }
    }

    // Member-init (not a constructor) so EF can keep composing filters and ordering on the computed columns.
    private IQueryable<Row> Rows(IQueryable<Workspace> rows) => rows.Select(w => new Row
    {
        W = w,
        Followers = data.SocialAccounts.Where(s => s.WorkspaceId == w.Id && s.Followers != null).Sum(s => s.Followers),
        FromRate = w.ShowRates && w.Type == WorkspaceType.Creator ? data.RateCard.Where(r => r.WorkspaceId == w.Id).Min(r => (decimal?)r.Amount) : null
    });

    private static IQueryable<DirectoryProfile> Cards(IQueryable<Row> rows) => rows.Select(r => new DirectoryProfile(r.W.Id, r.W.Name, r.W.Type, r.W.City,
        r.W.Specialty, r.W.Photo, r.W.Bio, r.Followers, r.FromRate, r.W.AvatarFileId != null, r.W.CoverFileId != null, r.W.Verification == VerificationStatus.Verified));

    private IQueryable<DirectoryProfile> Cards(IQueryable<Workspace> rows) => Cards(Rows(rows));

    /// <summary>
    /// Search by text, kind and specialty chip, plus the Filters dialog (category, city, language, follower and rate range).
    /// Every filter value is validated first; unknown values are ignored, never passed on as typed.
    /// </summary>
    public async Task<DirectorySearch> SearchAsync(string? query, WorkspaceType? type, string? category = null, DirectoryFilter? filter = null,
        ActorContext? viewer = null)
    {
        var term = query?.Trim();
        if (term is { Length: > QueryMax }) term = term[..QueryMax];
        if (type.HasValue && !Enum.IsDefined(type.Value)) type = null;
        var f = (filter ?? new DirectoryFilter()).Normalized();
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
        if (f.Category is { } fc) profiles = profiles.Where(w => data.WorkspaceCategories.Any(c => c.WorkspaceId == w.Id && c.Category == fc));
        if (f.City is { } city)
        {
            var c = city.ToLowerInvariant();
            profiles = profiles.Where(w => w.City.ToLower().Contains(c));
        }
        if (f.Language is { } lang) profiles = profiles.Where(w => data.WorkspaceLanguages.Any(l => l.WorkspaceId == w.Id && l.Code == lang));
        var rows = Rows(profiles);
        if (f.MinFollowers is { } minF) rows = rows.Where(r => r.Followers >= minF);
        if (f.MaxFollowers is { } maxF) rows = rows.Where(r => r.Followers <= maxF);
        // A rate filter only matches creators that show their rates publicly.
        if (f.MinRate is { } minR) rows = rows.Where(r => r.FromRate >= minR);
        if (f.MaxRate is { } maxR) rows = rows.Where(r => r.FromRate <= maxR);
        var results = await Cards(rows.OrderBy(r => r.W.Name)).ToListAsync();
        IReadOnlySet<Guid>? saved = null;
        if (viewer is { HasWorkspace: true } && viewer.Has(Permissions.DirectoryRead))
            saved = (await data.SavedProfiles.Where(s => s.WorkspaceId == viewer.Workspace).Select(s => s.SavedWorkspaceId).ToListAsync()).ToHashSet();
        return new DirectorySearch(term, type, results, cat, categories, f, saved);
    }

    /// <summary>Whether the viewer's workspace has this profile on its shortlist.</summary>
    public Task<bool> IsSavedAsync(ActorContext viewer, Guid id) =>
        data.SavedProfiles.AnyAsync(s => s.WorkspaceId == viewer.Workspace && s.SavedWorkspaceId == id);

    public async Task<Result<DirectoryProfileDetails>> GetAsync(Guid id)
    {
        var card = await Cards(Public.Where(w => w.Id == id)).SingleOrDefaultAsync();
        if (card == null) return Result.NotFound();
        var reviews = await data.Reviews.AsNoTracking().Where(r => r.SubjectId == id).OrderByDescending(r => r.Id)
            .Select(r => new PublicReview(r.Stars, r.Comment, r.Author.Name)).ToListAsync();
        var completed = await data.Collaborations.CountAsync(c => c.Status == CollaborationStatus.Completed && (c.CreatorId == id || c.OwnerId == id));
        var categories = await data.WorkspaceCategories.AsNoTracking().Where(c => c.WorkspaceId == id).Select(c => c.Category).ToListAsync();
        var languages = await data.WorkspaceLanguages.AsNoTracking().Where(l => l.WorkspaceId == id).Select(l => l.Code).ToListAsync();
        var socials = await data.SocialAccounts.AsNoTracking().Where(s => s.WorkspaceId == id).OrderBy(s => s.CreatedUtc)
            .Select(s => new SocialDto(s.Id, s.Platform, s.Handle, s.Url, s.Followers, s.MeasuredOn)).ToListAsync();
        var portfolio = await data.PortfolioItems.AsNoTracking().Where(p => p.WorkspaceId == id).OrderBy(p => p.SortOrder)
            .Select(p => new PortfolioDto(p.Id, p.Title, p.Description, p.FileId != null, p.ExternalUrl)).ToListAsync();
        var showRates = card.Type == WorkspaceType.Creator && await data.Workspaces.Where(w => w.Id == id).Select(w => w.ShowRates).SingleAsync();
        var rates = showRates
            ? await data.RateCard.AsNoTracking().Where(r => r.WorkspaceId == id).OrderBy(r => r.Amount).Select(r => new RateDto(r.Id, r.Service, r.Amount, r.Currency)).ToListAsync()
            : [];
        return new DirectoryProfileDetails(card, card.Bio, reviews, completed, ProfileRules.Categories.Where(categories.Contains).ToList(),
            ProfileRules.Languages.Where(l => languages.Contains(l.Code)).Select(l => l.Name).ToList(), socials, portfolio, rates);
    }
}
