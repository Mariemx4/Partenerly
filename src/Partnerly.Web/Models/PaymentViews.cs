using Partnerly.Application;

namespace Partnerly.Web.Models;

/// <summary>One obligation's details dialog; <see cref="Back"/> is the collaboration to return to (Payments tab), if any.</summary>
public sealed record PaymentView(ObligationDto Obligation, Guid? Back);

/// <summary>The prototype's paymentTable(): rows, where forms return to, and whether to show the collaboration column.</summary>
public sealed record PaymentTableView(IReadOnlyList<ObligationDto> Rows, Guid? Back, bool ShowCampaign);
