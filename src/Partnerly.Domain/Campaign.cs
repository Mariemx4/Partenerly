namespace Partnerly.Domain;

public sealed class Campaign
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public Profile Owner { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Brief { get; set; } = "";
    public decimal Budget { get; set; }
    public DateOnly Deadline { get; set; }
    public bool IsOpen { get; set; } = true;
    public bool AcceptsOffers(DateOnly today) => IsOpen && Deadline >= today;
}
