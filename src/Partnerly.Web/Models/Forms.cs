using System.ComponentModel.DataAnnotations;
using Partnerly.Domain;

namespace Partnerly.Web.Models;

public class EmailForm
{
    [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
}

public class LoginForm : EmailForm
{
    [Required, DataType(DataType.Password), StringLength(256)] public string Password { get; set; } = "";
}

public sealed class SignInForm : LoginForm
{
    [StringLength(500)] public string? ReturnUrl { get; set; }
}

public sealed class RegisterForm : LoginForm
{
    [Required, StringLength(Workspace.NameMax), Display(Name = "Workspace name")] public string Name { get; set; } = "";
    [EnumDataType(typeof(WorkspaceType)), Display(Name = "Workspace type")] public WorkspaceType Kind { get; set; }
}

public sealed class ResetForm : LoginForm
{
    [Required, StringLength(2000)] public string Code { get; set; } = "";
}

public sealed class ProfileForm
{
    [Required, StringLength(Workspace.NameMax)] public string Name { get; set; } = "";
    [Required, StringLength(Workspace.CityMax)] public string City { get; set; } = "";
    [Required, StringLength(Workspace.SpecialtyMax)] public string Specialty { get; set; } = "";
    [Required, StringLength(Workspace.BioMax)] public string Bio { get; set; } = "";
    [Display(Name = "Show in discovery")] public bool Listed { get; set; }
}

public sealed class CampaignForm
{
    public Guid? Client { get; set; }
    public string? ClientName { get; set; }
    [Required, StringLength(120)] public string Title { get; set; } = "";
    [Required, StringLength(4000)] public string Brief { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999"), Display(Name = "Budget (TND)")] public decimal Budget { get; set; }
    [DataType(DataType.Date), Display(Name = "Deadline")] public DateOnly Deadline { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
    /// <summary>"Publish campaign" (true) or "Save as draft" (false).</summary>
    public bool Publish { get; set; } = true;
}

public sealed class CampaignEditForm
{
    [Required, StringLength(120)] public string Title { get; set; } = "";
    [Required, StringLength(4000)] public string Brief { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999"), Display(Name = "Budget (TND)")] public decimal Budget { get; set; }
    [DataType(DataType.Date)] public DateOnly Deadline { get; set; }
}

public sealed class ProposeForm
{
    [Required] public Guid CampaignId { get; set; }
    [Required] public Guid CreatorId { get; set; }
    [Required, StringLength(3000), Display(Name = "Scope and deliverables")] public string? Pitch { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999"), Display(Name = "Proposed fee (TND)")] public decimal Fee { get; set; }
}

public sealed class OfferForm
{
    [Required, StringLength(3000)] public string? Pitch { get; set; } = "";
    [Range(typeof(decimal), "0.001", "999999999"), Display(Name = "Your fee (TND)")] public decimal Fee { get; set; }
}

public sealed class InviteMemberForm
{
    [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
    [Required] public Guid RoleId { get; set; }
}
