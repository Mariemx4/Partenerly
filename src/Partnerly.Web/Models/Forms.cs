using System.ComponentModel.DataAnnotations;
using Partnerly.Domain;

namespace Partnerly.Web.Models;

public class EmailForm
{
    [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
}

public class LoginForm : EmailForm
{
    [Required, DataType(DataType.Password)] public string Password { get; set; } = "";
}

public sealed class RegisterForm : LoginForm
{
    [Required, StringLength(80), Display(Name = "Workspace name")] public string Name { get; set; } = "";
    [EnumDataType(typeof(WorkspaceKind)), Display(Name = "Workspace type")] public WorkspaceKind Kind { get; set; }
}

public sealed class ResetForm : LoginForm
{
    [Required] public string Code { get; set; } = "";
}

public sealed class ProfileForm
{
    [Required, StringLength(80)] public string Name { get; set; } = "";
    [Required, StringLength(80)] public string City { get; set; } = "";
    [Required, StringLength(100)] public string Specialty { get; set; } = "";
    [Required, StringLength(1500)] public string Bio { get; set; } = "";
    [Display(Name = "Show in discovery")] public bool Listed { get; set; }
}

public sealed class CampaignForm
{
    public Guid? Client { get; set; }
    [Required, StringLength(120)] public string Title { get; set; } = "";
    [Required, StringLength(4000)] public string Brief { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999"), Display(Name = "Budget (TND)")] public decimal Budget { get; set; }
    [DataType(DataType.Date)] public DateOnly Deadline { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
}

public sealed class OfferForm
{
    [Required, StringLength(3000)] public string Pitch { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999"), Display(Name = "Your fee (TND)")] public decimal Fee { get; set; }
}
