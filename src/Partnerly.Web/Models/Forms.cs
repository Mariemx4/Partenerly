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

public sealed class TwoFactorForm
{
    [Required, StringLength(32), Display(Name = "Code")] public string Code { get; set; } = "";
    public bool Recovery { get; set; }
    [StringLength(500)] public string? ReturnUrl { get; set; }
}

public sealed class PasswordConfirmForm
{
    [Required, DataType(DataType.Password), StringLength(256), Display(Name = "Password")] public string Password { get; set; } = "";
    [StringLength(500)] public string? ReturnUrl { get; set; }
}

public sealed class RegisterForm : LoginForm
{
    /// <summary>Terms of use and privacy policy, current versions (recorded with the time at registration).</summary>
    [Range(typeof(bool), "true", "true", ErrorMessage = "Accept the terms of use and the privacy policy to create an account.")]
    [Display(Name = "I accept the terms of use and the privacy policy")]
    public bool AcceptTerms { get; set; }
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
    public List<string> Categories { get; set; } = [];
    public List<string> Languages { get; set; } = [];

    public static ProfileForm From(Partnerly.Application.MyProfileDto p) => new()
    {
        Name = p.Name, City = p.City, Specialty = p.Specialty, Bio = p.Bio, Listed = p.Listed, Categories = p.Categories.ToList(), Languages = p.Languages.ToList()
    };
}

public sealed record MyProfilePage(Partnerly.Application.MyProfileDto Profile, ProfileForm Form, string Tab);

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

/// <summary>One row of the deliverables grid. Rows left without a type are ignored.</summary>
public sealed class DeliverableRowForm
{
    [StringLength(32)] public string? Type { get; set; }
    [StringLength(32)] public string? Platform { get; set; }
    [Range(1, OfferTerms.MaxQuantity)] public int Quantity { get; set; } = 1;
    [DataType(DataType.Date)] public DateOnly? DueOn { get; set; }
    [StringLength(OfferTerms.DescriptionMax)] public string? Description { get; set; }
}

/// <summary>The prototype's proposal dialog: the full commercial terms of one version.</summary>
public class OfferTermsForm
{
    public const int Rows = 4;

    [Range(typeof(decimal), "0", "999999999"), Display(Name = "Total fee (TND)")] public decimal Fee { get; set; }
    [DataType(DataType.Date), Display(Name = "Start date")] public DateOnly StartsOn { get; set; }
    [DataType(DataType.Date), Display(Name = "End date")] public DateOnly EndsOn { get; set; }
    [Required, StringLength(OfferTerms.UsageMax), Display(Name = "Content usage rights")] public string UsageRights { get; set; } = "";
    [Range(1, OfferTerms.MaxUsageDays), Display(Name = "Usage duration (days)")] public int UsageDays { get; set; } = 90;
    [Range(typeof(decimal), "0", "100"), Display(Name = "Deposit (%)")] public decimal DepositPct { get; set; } = 50;
    [Range(0, OfferTerms.MaxRevisions), Display(Name = "Included revision rounds")] public int RevisionLimit { get; set; } = 2;
    [StringLength(OfferTerms.MessageMax), Display(Name = "Message to partner")] public string? Message { get; set; }
    [DataType(DataType.Date), Display(Name = "Offer expires on (optional)")] public DateOnly? ExpiresOn { get; set; }
    public List<DeliverableRowForm> Deliverables { get; set; } = [];

    public OfferTerms ToTerms() => new(Fee, StartsOn, EndsOn, UsageRights ?? "", UsageDays, DepositPct, RevisionLimit, Message, ExpiresOn,
        Deliverables.Select(d => new DeliverableSpec(d.Type ?? "", d.Platform ?? "", d.Quantity, d.DueOn ?? default, d.Description)).ToList());

    /// <summary>A blank offer with sensible dates; the rows grid always shows at least <see cref="Rows"/> lines.</summary>
    public static T Blank<T>(DateOnly today) where T : OfferTermsForm, new()
    {
        var form = new T { StartsOn = today.AddDays(7), EndsOn = today.AddDays(21), UsageRights = "Organic social on the brand's own accounts" };
        form.Padded();
        return form;
    }

    /// <summary>Prefills a counteroffer from the version it answers.</summary>
    public static OfferTermsForm From(Partnerly.Application.OfferVersionDto v) => new OfferTermsForm
    {
        Fee = v.Fee, StartsOn = v.StartsOn, EndsOn = v.EndsOn, UsageRights = v.UsageRights, UsageDays = Math.Max(1, v.UsageDays),
        DepositPct = v.DepositPct, RevisionLimit = v.RevisionLimit,
        Deliverables = v.Deliverables.Select(d => new DeliverableRowForm { Type = d.Type, Platform = d.Platform, Quantity = d.Quantity, DueOn = d.DueOn, Description = d.Description }).ToList()
    }.Padded();

    public OfferTermsForm Padded()
    {
        // At least Rows lines, plus one empty line after existing specifications, never more than the maximum.
        var target = Math.Min(OfferTerms.MaxDeliverables, Math.Max(Rows, Deliverables.Count + 1));
        while (Deliverables.Count < target) Deliverables.Add(new DeliverableRowForm());
        return this;
    }
}

/// <summary>Self-reported results: blank fields mean "not recorded", never zero.</summary>
public sealed class ResultsForm
{
    [Range(0, Metrics.Max)] public long? Views { get; set; }
    [Range(0, Metrics.Max)] public long? Reach { get; set; }
    [Range(0, Metrics.Max)] public long? Likes { get; set; }
    [Range(0, Metrics.Max)] public long? Comments { get; set; }
    [Range(0, Metrics.Max)] public long? Saves { get; set; }
    [Range(0, Metrics.Max)] public long? Clicks { get; set; }
    [DataType(DataType.Date)] public DateOnly MeasuredOn { get; set; }
}

/// <summary>A campaign owner's first offer to a creator (from the creator's directory profile).</summary>
public sealed class ProposeForm : OfferTermsForm
{
    [Required] public Guid CampaignId { get; set; }
    [Required] public Guid CreatorId { get; set; }
}

public sealed class InviteMemberForm
{
    [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = "";
    [Required] public Guid RoleId { get; set; }
    /// <summary>Agencies: client mandates to assign on acceptance. Re-validated by TeamService.</summary>
    public List<Guid> Clients { get; set; } = [];
}
