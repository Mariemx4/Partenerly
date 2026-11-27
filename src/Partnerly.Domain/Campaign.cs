namespace Partnerly.Domain;

public enum CampaignStatus { Draft, Open, Closed }

public sealed class Campaign
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Workspace Owner { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Brief { get; set; } = "";
    public decimal Budget { get; set; }
    public string Currency { get; set; } = Money.DefaultCurrency;
    public DateOnly Deadline { get; set; }
    public bool IsOpen { get; set; } = true;
    /// <summary>A draft is visible to its owner only and accepts no offers until it is published.</summary>
    public bool IsDraft { get; set; }
    /// <summary>Concurrency token: every edit, publish or close increments it, and stale forms are rejected.</summary>
    public int Revision { get; private set; }

    public bool AcceptsOffers(DateOnly today) => IsOpen && !IsDraft && Deadline >= today;

    public CampaignStatus StatusOn(DateOnly today) => IsDraft ? CampaignStatus.Draft : AcceptsOffers(today) ? CampaignStatus.Open : CampaignStatus.Closed;

    public void Edit(string title, string brief, decimal budget, DateOnly deadline)
    {
        if (!IsOpen) throw new WorkflowException("A closed campaign can no longer be edited.");
        (Title, Brief, Budget, Deadline) = (title, brief, budget, deadline);
        Revision++;
    }

    public void Publish(DateOnly today)
    {
        if (!IsDraft) throw new WorkflowException("This campaign is already published.");
        if (Deadline < today) throw new WorkflowException("Move the deadline to today or later before publishing.");
        IsDraft = false;
        Revision++;
    }

    public void Close()
    {
        if (!IsOpen) throw new WorkflowException("Applications are already closed.");
        IsOpen = false;
        Revision++;
    }
}
