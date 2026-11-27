namespace Partnerly.Domain;

public sealed class WorkspaceMessage
{
    public long Id { get; set; }
    public Guid ProposalId { get; set; }
    public Guid SenderId { get; set; }
    public Workspace Sender { get; set; } = null!;
    public string Body { get; set; } = "";
    public DateTime SentUtc { get; set; } = DateTime.UtcNow;
}
