namespace Partnerly.Domain;

/// <summary>One deliverable specification of an offer, as entered in the proposal dialog.</summary>
public sealed record DeliverableSpec(string Type, string Platform, int Quantity, DateOnly DueOn, string? Description = null);

/// <summary>The full commercial terms of one offer version (the prototype's proposal dialog).</summary>
public sealed record OfferTerms(
    decimal Fee, DateOnly StartsOn, DateOnly EndsOn, string UsageRights, int UsageDays, decimal DepositPct, int RevisionLimit,
    string? Message, DateOnly? ExpiresOn, IReadOnlyList<DeliverableSpec> Deliverables)
{
    public const int MaxDeliverables = 10, MaxQuantity = 50, MaxRevisions = 10, MaxUsageDays = 3650, MessageMax = 3000,
        UsageMax = 200, DescriptionMax = 200;

    public static readonly string[] Types = ["Reel", "Video", "UGC video", "Story", "Post", "Photo set", "Live", "Article", "Other"];
    public static readonly string[] Platforms = ["Instagram", "TikTok", "YouTube", "Facebook", "LinkedIn", "Snapchat", "Website", "Other"];

    /// <summary>End of the expiry day, in UTC.</summary>
    public DateTime? ExpiresUtc => ExpiresOn?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(1);

    /// <summary>Trimmed copy; rows without a type are dropped (blank rows of the form).</summary>
    public OfferTerms Normalized() => this with
    {
        UsageRights = UsageRights?.Trim() ?? "",
        Message = string.IsNullOrWhiteSpace(Message) ? null : Message.Trim(),
        Deliverables = (Deliverables ?? []).Where(d => !string.IsNullOrWhiteSpace(d.Type))
            .Select(d => d with { Type = d.Type.Trim(), Platform = d.Platform?.Trim() ?? "", Description = string.IsNullOrWhiteSpace(d.Description) ? null : d.Description.Trim() })
            .ToList()
    };

    /// <summary>Null when valid; otherwise one message naming the first problem. Call on <see cref="Normalized"/> terms.</summary>
    public string? Validate(DateOnly today)
    {
        if (Fee != 0 && !Money.IsValidAmount(Fee)) return "Enter a fee between 0 and 999,999,999 TND with at most 3 decimals.";
        if (DepositPct is < 0 or > 100 || decimal.Round(DepositPct, 2) != DepositPct) return "The deposit must be between 0 and 100 % (2 decimals).";
        if (EndsOn < StartsOn) return "The end date must be on or after the start date.";
        if (EndsOn < today) return "The end date cannot be in the past.";
        if (EndsOn > today.AddYears(2)) return "Plan the collaboration within the next two years.";
        if (UsageRights.Length is 0 or > UsageMax) return "Describe the usage rights (up to 200 characters).";
        if (UsageDays is < 1 or > MaxUsageDays) return "Usage rights need a duration between 1 and 3,650 days.";
        if (RevisionLimit is < 0 or > MaxRevisions) return "Included revision rounds must be between 0 and 10.";
        if (Message is { Length: > MessageMax }) return "The message can be up to 3,000 characters.";
        if (ExpiresOn is { } expires && (expires < today || expires > EndsOn)) return "The offer must expire between today and the end date.";
        if (Deliverables.Count is 0 or > MaxDeliverables) return "List between 1 and 10 deliverables.";
        foreach (var d in Deliverables)
        {
            if (!Types.Contains(d.Type) || !Platforms.Contains(d.Platform)) return "Choose a deliverable type and platform from the list.";
            if (d.Quantity is < 1 or > MaxQuantity) return "Each deliverable needs a quantity between 1 and 50.";
            if (d.DueOn < StartsOn || d.DueOn > EndsOn) return "Each deliverable is due between the start and end dates.";
            if (d.Description is { Length: > DescriptionMax }) return "Deliverable notes can be up to 200 characters.";
        }
        return null;
    }
}

/// <summary>Immutable offer terms. Each counteroffer adds a version; none is ever edited or deleted (database trigger).</summary>
public sealed class OfferVersion
{
    public long Id { get; init; }
    public Guid ProposalId { get; init; }
    public int VersionNo { get; init; }
    /// <summary>The authoring party (workspace). It can never accept this version.</summary>
    public Guid AuthorId { get; init; }
    public Guid? AuthorUserId { get; init; }
    public string Message { get; init; } = "";
    public decimal Fee { get; init; }
    public string Currency { get; init; } = Money.DefaultCurrency;
    public DateOnly StartsOn { get; init; }
    public DateOnly EndsOn { get; init; }
    public string UsageRights { get; init; } = "";
    public int UsageDays { get; init; }
    public decimal DepositPct { get; init; }
    public int RevisionLimit { get; init; }
    public DateTime? ExpiresUtc { get; init; }
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public List<OfferDeliverable> Deliverables { get; init; } = [];
    /// <summary>The agency that prepared this version for its client under a mandate (null for direct offers).</summary>
    public Guid? PreparedByAgencyId { get; init; }
    /// <summary>The mandate required prior approval: the client must release this version (<see cref="OfferApproval"/>).</summary>
    public bool NeedsClientApproval { get; init; }

    internal OfferVersion PreparedBy(Guid? agency, bool needsApproval) => new()
    {
        ProposalId = ProposalId, VersionNo = VersionNo, AuthorId = AuthorId, AuthorUserId = AuthorUserId, Message = Message, Fee = Fee, Currency = Currency,
        StartsOn = StartsOn, EndsOn = EndsOn, UsageRights = UsageRights, UsageDays = UsageDays, DepositPct = DepositPct, RevisionLimit = RevisionLimit,
        ExpiresUtc = ExpiresUtc, CreatedUtc = CreatedUtc, Deliverables = Deliverables, PreparedByAgencyId = agency, NeedsClientApproval = needsApproval
    };

    public static OfferVersion From(Guid proposalId, int versionNo, Guid author, Guid? userId, OfferTerms terms, string currency, DateTime nowUtc) => new()
    {
        ProposalId = proposalId, VersionNo = versionNo, AuthorId = author, AuthorUserId = userId, Message = terms.Message ?? "", Fee = terms.Fee,
        Currency = currency, StartsOn = terms.StartsOn, EndsOn = terms.EndsOn, UsageRights = terms.UsageRights, UsageDays = terms.UsageDays,
        DepositPct = terms.DepositPct, RevisionLimit = terms.RevisionLimit, ExpiresUtc = terms.ExpiresUtc, CreatedUtc = nowUtc,
        Deliverables = terms.Deliverables.Select((d, i) => new OfferDeliverable
        {
            Position = i + 1, Type = d.Type, Platform = d.Platform, Quantity = d.Quantity, DueOn = d.DueOn, Description = d.Description
        }).ToList()
    };
}

/// <summary>The client's immutable answer to a version its agency prepared (key = version id).</summary>
public sealed class OfferApproval
{
    public long VersionId { get; init; }
    public bool Approved { get; init; }
    public Guid DecidedByWorkspaceId { get; init; }
    public Guid? DecidedByUserId { get; init; }
    public DateTime DecidedUtc { get; init; }
}

/// <summary>Immutable deliverable specification of one offer version.</summary>
public sealed class OfferDeliverable
{
    public long Id { get; init; }
    public long OfferVersionId { get; init; }
    public int Position { get; init; }
    public string Type { get; init; } = "";
    public string Platform { get; init; } = "";
    public int Quantity { get; init; } = 1;
    public DateOnly DueOn { get; init; }
    public string? Description { get; init; }

    public string Title => $"{Quantity} × {Type} · {Platform}";
}

/// <summary>One review per side of a completed collaboration (1–5 stars + comment), shown on the reviewee's public profile.</summary>
public sealed class PartnershipReview
{
    public long Id { get; set; }
    public Guid ProposalId { get; set; }
    public Guid AuthorId { get; set; }
    public Guid SubjectId { get; set; }
    public Workspace Author { get; set; } = null!;
    public int Stars { get; set; }
    public string Comment { get; set; } = "";
    public Guid? ByUserId { get; set; }
    public DateTime CreatedUtc { get; set; }
}
