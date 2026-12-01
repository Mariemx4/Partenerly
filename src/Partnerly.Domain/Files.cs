using System.Text;

namespace Partnerly.Domain;

public enum FileKind { Jpeg, Png, Webp, Pdf, Mp4, Mov }

/// <summary>
/// File metadata. The bytes live outside wwwroot under <see cref="StorageKey"/> (random); the original name is display
/// metadata only and is never used as a path. Immutable: a correction is a new upload.
/// </summary>
public sealed class StoredFile
{
    public Guid Id { get; init; }
    public Guid OwnerWorkspaceId { get; init; }
    public Guid? UploadedByUserId { get; init; }
    public string StorageKey { get; init; } = "";
    /// <summary>Display name. The only later change allowed (by trigger) is erasing it when the uploader deletes their account.</summary>
    public string FileName { get; set; } = "";
    public FileKind Kind { get; init; }
    public string ContentType { get; init; } = "";
    public long SizeBytes { get; init; }
    public string Sha256 { get; init; } = "";
    /// <summary>
    /// V4b E4: "pending" until the virus scan answers, then "clean" (served) or "infected" (quarantined, never served).
    /// "not_scanned" marks files uploaded before scanning existed; they are scanned like pending ones.
    /// </summary>
    public string ScanStatus { get; set; } = FileRules.Pending;
    public DateTime CreatedUtc { get; init; }
    /// <summary>V4b E1: the blob was deleted with the uploader's account (nobody else relied on it); the row stays for the audit trail.</summary>
    public DateTime? ErasedUtc { get; set; }

    public const string ErasedName = "deleted-file";
}

/// <summary>A file explicitly shared in a collaboration (Files tab).</summary>
public sealed class CollaborationFile
{
    public Guid CollaborationId { get; init; }
    public Guid FileId { get; init; }
    public StoredFile File { get; init; } = null!;
    public Guid SharedByWorkspaceId { get; init; }
    public DateTime SharedUtc { get; init; }
}

/// <summary>A file attached to one submission.</summary>
public sealed class SubmissionFile
{
    public Guid SubmissionId { get; init; }
    public Guid FileId { get; init; }
    public StoredFile File { get; init; } = null!;
}

/// <summary>Allow-list, signature (magic bytes) and name rules for uploads. Pure functions.</summary>
public static class FileRules
{
    public const string NotScanned = "not_scanned", Pending = "pending", Clean = "clean", Infected = "infected";
    public const int NameMax = 200, HeaderBytes = 16;

    private static readonly Dictionary<string, FileKind> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = FileKind.Jpeg, [".jpeg"] = FileKind.Jpeg, [".png"] = FileKind.Png, [".webp"] = FileKind.Webp,
        [".pdf"] = FileKind.Pdf, [".mp4"] = FileKind.Mp4, [".mov"] = FileKind.Mov,
    };

    public const string Accept = ".jpg,.jpeg,.png,.webp,.pdf,.mp4,.mov";
    public const string AllowedText = "JPG, PNG, WEBP, PDF, MP4 or MOV";

    public static string ContentType(FileKind kind) => kind switch
    {
        FileKind.Jpeg => "image/jpeg",
        FileKind.Png => "image/png",
        FileKind.Webp => "image/webp",
        FileKind.Pdf => "application/pdf",
        FileKind.Mp4 => "video/mp4",
        FileKind.Mov => "video/quicktime",
        _ => "application/octet-stream"
    };

    public static bool IsImage(FileKind kind) => kind is FileKind.Jpeg or FileKind.Png or FileKind.Webp;
    public static bool IsVideo(FileKind kind) => kind is FileKind.Mp4 or FileKind.Mov;

    /// <summary>
    /// The name as sent by the browser: a bare file name. Path separators, ".." and control characters mean the name was
    /// tampered with and the upload is refused (it would never be used as a path anyway).
    /// </summary>
    public static string? NameError(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > NameMax) return "The file name is missing or too long.";
        if (name.Contains('/') || name.Contains('\\') || name.Contains("..") || name.Any(char.IsControl) || name.Trim() != name || name.StartsWith('.'))
            return "The file name is not valid.";
        return null;
    }

    public static FileKind? KindFromName(string name) => Extensions.TryGetValue(Path.GetExtension(name), out var kind) ? kind : null;

    /// <summary>The type proven by the first bytes of the content, or null when it is none of the allowed types.</summary>
    public static FileKind? Detect(ReadOnlySpan<byte> h)
    {
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return FileKind.Jpeg;
        if (h.Length >= 8 && h[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return FileKind.Png;
        if (h.Length >= 12 && Ascii(h, 0, 4) == "RIFF" && Ascii(h, 8, 4) == "WEBP") return FileKind.Webp;
        if (h.Length >= 5 && Ascii(h, 0, 5) == "%PDF-") return FileKind.Pdf;
        if (h.Length >= 12 && Ascii(h, 4, 4) == "ftyp")
            return Ascii(h, 8, 4) == "qt  " ? FileKind.Mov : FileKind.Mp4;
        // Older QuickTime files start with a movie atom instead of "ftyp".
        if (h.Length >= 8 && Ascii(h, 4, 4) is "moov" or "mdat" or "wide" or "free" or "skip") return FileKind.Mov;
        return null;
    }

    /// <summary>Null when the extension is allowed and the content really is of that type.</summary>
    public static string? ContentError(string name, ReadOnlySpan<byte> header)
    {
        var claimed = KindFromName(name);
        if (claimed == null) return $"Only {AllowedText} files are accepted.";
        var actual = Detect(header);
        // .mp4 and .mov share the ISO container; either extension is accepted for either brand.
        if (actual == null || (actual != claimed && !(IsVideo(actual.Value) && IsVideo(claimed.Value))))
            return "The file content does not match its type. Upload the original file.";
        return null;
    }

    private static string Ascii(ReadOnlySpan<byte> bytes, int start, int length) => Encoding.ASCII.GetString(bytes.Slice(start, length));
}
