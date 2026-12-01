namespace Partnerly.Domain;

/// <summary>A professional category of a workspace (fixed catalogue, <see cref="ProfileRules.Categories"/>).</summary>
public sealed class WorkspaceCategory
{
    public Guid WorkspaceId { get; init; }
    public string Category { get; init; } = "";
}

/// <summary>A professional language (code from <see cref="ProfileRules.Languages"/>).</summary>
public sealed class WorkspaceLanguage
{
    public Guid WorkspaceId { get; init; }
    public string Code { get; init; } = "";
}

/// <summary>A social account entered by the workspace. Follower counts are self-reported; nothing is fetched from the platform.</summary>
public sealed class SocialAccount
{
    public const int HandleMax = 60;

    public Guid Id { get; init; }
    public Guid WorkspaceId { get; init; }
    public string Platform { get; init; } = "";
    public string Handle { get; init; } = "";
    public string Url { get; init; } = "";
    public long? Followers { get; init; }
    public DateOnly? MeasuredOn { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>Selected work: an image (V2a upload rules) and/or an HTTPS link.</summary>
public sealed class PortfolioItem
{
    public const int TitleMax = 100, DescriptionMax = 500;

    public Guid Id { get; init; }
    public Guid WorkspaceId { get; init; }
    public string Title { get; init; } = "";
    public string? Description { get; init; }
    public Guid? FileId { get; init; }
    public string? ExternalUrl { get; init; }
    public int SortOrder { get; init; }
    public DateTime CreatedUtc { get; init; }
}

/// <summary>An indicative creator price (not an offer). Public only when the workspace shows its rates.</summary>
public sealed class RateCardItem
{
    public const int ServiceMax = 80;

    public Guid Id { get; init; }
    public Guid WorkspaceId { get; init; }
    public string Service { get; init; } = "";
    public decimal Amount { get; init; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public DateTime CreatedUtc { get; init; }
}

/// <summary>A workspace's shortlist entry, attributed to the member who saved it.</summary>
public sealed class SavedProfile
{
    public Guid WorkspaceId { get; init; }
    public Guid SavedWorkspaceId { get; init; }
    public Guid SavedByUserId { get; init; }
    public DateTime SavedUtc { get; init; }
}

/// <summary>
/// Personal preferences (not the workspace's). In-app notifications are always shown; the email choices are stored for
/// when email delivery of notifications exists and are not used to send anything yet.
/// </summary>
public sealed class UserPreference
{
    public Guid UserId { get; init; }
    public bool EmailProposals { get; set; } = true;
    public bool EmailContent { get; set; } = true;
    public bool EmailPayments { get; set; } = true;
    public bool EmailMeetings { get; set; } = true;
    public bool EmailMessages { get; set; } = true;
    /// <summary>V4b E3: representation, team, verification and moderation notices.</summary>
    public bool EmailAccount { get; set; } = true;

    public bool Wants(string category) => category switch
    {
        EmailCategories.Proposals => EmailProposals,
        EmailCategories.Content => EmailContent,
        EmailCategories.Payments => EmailPayments,
        EmailCategories.Meetings => EmailMeetings,
        EmailCategories.Messages => EmailMessages,
        _ => EmailAccount
    };
    public DateTime UpdatedUtc { get; set; }
}

public static class ProfileRules
{
    public const int MaxCategories = 5, MaxLanguages = 6, MaxSocials = 6, MaxPortfolio = 12, MaxRates = 10;
    public const long MaxFollowers = 2_000_000_000;

    public static readonly string[] Categories =
        ["Beauty", "Fashion", "Lifestyle", "Food", "Travel", "Technology", "Fitness", "Home", "Photography", "Video", "Gaming", "Education", "Culture"];

    public static readonly (string Code, string Name)[] Languages =
        [("ar", "Arabic"), ("fr", "French"), ("en", "English"), ("it", "Italian"), ("de", "German"), ("es", "Spanish")];

    public static readonly string[] Platforms = ["Instagram", "TikTok", "YouTube", "Facebook", "LinkedIn", "Snapchat", "Website"];

    public static string LanguageName(string code) => Languages.FirstOrDefault(l => l.Code == code).Name ?? code;

    /// <summary>Distinct values from the allowed list, in catalogue order; anything else is a validation error.</summary>
    public static IReadOnlyList<string> Pick(IEnumerable<string>? values, IReadOnlyList<string> allowed, int max, string what)
    {
        var chosen = (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct().ToList();
        if (chosen.Any(v => !allowed.Contains(v))) throw new WorkflowException($"Choose {what} from the list.");
        if (chosen.Count > max) throw new WorkflowException($"Choose up to {max} {what}.");
        return allowed.Where(chosen.Contains).ToList();
    }

    public static SocialAccount Social(Guid workspace, string? platform, string? handle, string? url, long? followers, DateOnly? measuredOn, DateOnly today, DateTime nowUtc)
    {
        var p = platform?.Trim() ?? "";
        if (!Platforms.Contains(p)) throw new WorkflowException("Choose a platform from the list.");
        var h = handle?.Trim().TrimStart('@') ?? "";
        if (h.Length is 0 or > SocialAccount.HandleMax || h.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            throw new WorkflowException("Enter the handle without spaces (up to 60 characters).");
        var (link, error) = ContentRules.Https(url, "profile");
        if (link == null) throw new WorkflowException(error!);
        if (followers is < 0 or > MaxFollowers) throw new WorkflowException("Enter a follower count between 0 and 2,000,000,000.");
        if (measuredOn is { } m && (m > today || m < today.AddYears(-5))) throw new WorkflowException("The count date must be within the last five years.");
        return new SocialAccount
        {
            Id = Guid.NewGuid(), WorkspaceId = workspace, Platform = p, Handle = h, Url = link, Followers = followers,
            MeasuredOn = followers == null ? null : measuredOn ?? today, CreatedUtc = nowUtc
        };
    }

    public static RateCardItem Rate(Guid workspace, string? service, decimal amount, DateTime nowUtc)
    {
        var s = service?.Trim() ?? "";
        if (s.Length is 0 or > RateCardItem.ServiceMax || s.Any(char.IsControl)) throw new WorkflowException("Name the service (up to 80 characters).");
        if (!Money.IsValidAmount(amount)) throw new WorkflowException("Enter an amount between 0.001 and 999,999,999 TND with at most 3 decimals.");
        return new RateCardItem { Id = Guid.NewGuid(), WorkspaceId = workspace, Service = s, Amount = amount, CreatedUtc = nowUtc };
    }
}

/// <summary>The Discover "Filters" dialog. Values are clamped/validated by <see cref="Normalized"/> before use.</summary>
public sealed record DirectoryFilter(string? Category = null, string? City = null, string? Language = null, long? MinFollowers = null,
    long? MaxFollowers = null, decimal? MinRate = null, decimal? MaxRate = null)
{
    public const int CityMax = 80;

    public bool IsEmpty => this == new DirectoryFilter();

    /// <summary>Unknown categories/languages and out-of-range numbers are dropped (never passed on to a query as typed).</summary>
    public DirectoryFilter Normalized()
    {
        var city = City?.Trim();
        static long? Count(long? v) => v is >= 0 and <= ProfileRules.MaxFollowers ? v : null;
        static decimal? Rate(decimal? v) => v is >= 0 and <= Money.Max ? decimal.Round(v.Value, 3) : null;
        var f = new DirectoryFilter(
            ProfileRules.Categories.Contains(Category?.Trim()) ? Category!.Trim() : null,
            string.IsNullOrEmpty(city) ? null : city.Length > CityMax ? city[..CityMax] : city,
            ProfileRules.Languages.Any(l => l.Code == Language) ? Language : null,
            Count(MinFollowers), Count(MaxFollowers), Rate(MinRate), Rate(MaxRate));
        if (f.MinFollowers > f.MaxFollowers) f = f with { MinFollowers = f.MaxFollowers, MaxFollowers = f.MinFollowers };
        if (f.MinRate > f.MaxRate) f = f with { MinRate = f.MaxRate, MaxRate = f.MinRate };
        return f;
    }
}
