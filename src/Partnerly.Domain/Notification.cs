namespace Partnerly.Domain;

public sealed class Notification
{
    public long Id { get; set; }
    public Guid RecipientId { get; set; }
    public Guid ProposalId { get; set; }
    public string Text { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
