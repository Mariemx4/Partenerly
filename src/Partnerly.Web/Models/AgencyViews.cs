using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Models;

/// <summary>One mandate version shown as key/value lines.</summary>
public sealed record MandateTermsView(MandateVersionDto Version, bool Creator);

/// <summary>The mandate terms fields, prefilled from the current version when requesting changes.</summary>
public sealed record MandateFieldsView(MandateVersionDto? Current, bool Creator);

/// <summary>The invite-client / request-permissions form. MandateRules validates every value again.</summary>
public sealed class MandateForm
{
    public List<string> Capabilities { get; set; } = [];
    public bool RequiresApproval { get; set; } = true;
    public decimal? CommissionPct { get; set; }
    public decimal? ServiceFee { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public string? Note { get; set; }

    public MandateTerms ToTerms() => new(Capabilities, RequiresApproval, CommissionPct, ServiceFee, StartsOn, EndsOn, Note);
}
