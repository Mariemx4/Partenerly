namespace Partnerly.Domain;

/// <summary>Terms are append-only. The proposal always exposes the latest fee and scope.</summary>
public sealed class OfferVersion
{
    public long Id { get; set; }
    public Guid ProposalId { get; set; }
    public Guid AuthorId { get; set; }
    public string Scope { get; set; } = "";
    public decimal Fee { get; set; }
    public string Currency { get; set; } = Money.DefaultCurrency;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public enum TransferState { Pending, Reported, Confirmed }

public sealed class PartnershipMeeting
{
    public long Id { get; set; }
    public Guid ProposalId { get; set; }
    public Proposal Proposal { get; set; } = null!;
    public string Subject { get; set; } = "";
    public DateTime StartsUtc { get; set; }
}

public sealed class PartnershipReview
{
    public long Id { get; set; }
    public Guid ProposalId { get; set; }
    public Guid AuthorId { get; set; }
    public Guid SubjectId { get; set; }
    public Workspace Author { get; set; } = null!;
    public int Stars { get; set; }
    public string Comment { get; set; } = "";
}
