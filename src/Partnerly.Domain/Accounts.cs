namespace Partnerly.Domain;

/// <summary>Legal documents a person accepts (terms of use and privacy policy), each by version.</summary>
public static class LegalDocuments
{
    public const string Terms = "terms", Privacy = "privacy";
    public const int VersionMax = 32;
}

/// <summary>One person accepted one version of a legal document (key: user, document, version). Append-only.</summary>
public sealed class TermsAcceptance
{
    public Guid UserId { get; init; }
    public string DocumentType { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTime AcceptedUtc { get; init; }
    public string? IpAddress { get; init; }
}

/// <summary>
/// A ZIP of one person's own data, built on request. The blob lives in the private file store under a random key; the link
/// carries a random token of which only a SHA-256 hash is stored. It works once (<see cref="DownloadedUtc"/>) and only
/// until <see cref="ExpiresUtc"/>, and only for the same signed-in user.
/// </summary>
public sealed class DataExport
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    public const long MaxBytes = 25L * 1024 * 1024;

    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string StorageKey { get; init; } = "";
    public string TokenHash { get; init; } = "";
    public long SizeBytes { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime ExpiresUtc { get; init; }
    public DateTime? DownloadedUtc { get; set; }
}

/// <summary>What deleting an account must not break, decided before anything changes.</summary>
public static class AccountDeletionRules
{
    public const string Confirmation = "DELETE";

    /// <summary>The typed confirmation must be exactly the word, so a stray click or a forged form without it does nothing.</summary>
    public static bool Confirmed(string? typed) => string.Equals(typed?.Trim(), Confirmation, StringComparison.Ordinal);

    public static string DeletedEmail(Guid userId) => $"deleted-{userId:N}@deleted.invalid";
    public const string DeletedName = "Deleted user";
}
