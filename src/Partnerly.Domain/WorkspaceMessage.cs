namespace Partnerly.Domain;

public sealed class WorkspaceMessage
{
    public long Id { get; set; }
    public Guid ProposalId { get; set; }
    public Guid SenderId { get; set; }
    /// <summary>V4b E1: the member who wrote it (null for messages sent before V4b), so a data export contains only one's own messages.</summary>
    public Guid? SentByUserId { get; set; }
    public Workspace Sender { get; set; } = null!;
    public string Body { get; set; } = "";
    public DateTime SentUtc { get; set; } = DateTime.UtcNow;
}
