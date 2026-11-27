namespace Partnerly.Domain;

public enum WorkspaceKind { Creator, Brand, Agency }

public sealed class Profile
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public WorkspaceKind Kind { get; set; }
    public string City { get; set; } = "";
    public string Specialty { get; set; } = "";
    public string Bio { get; set; } = "";
    public string? Photo { get; set; }
    public bool HiddenByModerator { get; set; }
    public bool Listed { get; set; } = true;
}
