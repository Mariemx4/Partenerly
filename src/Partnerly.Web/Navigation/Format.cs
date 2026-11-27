using System.Globalization;
using Partnerly.Application;
using Partnerly.Domain;

namespace Partnerly.Web.Views;

/// <summary>Display formatting shared by the views (money, dates, stage labels). Output is always Razor-encoded.</summary>
public static class Fmt
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>Amounts keep the stored precision: 780.000 TND.</summary>
    public static string Money(decimal amount, string currency) => amount.ToString("N3", CultureInfo.InvariantCulture) + " " + currency;

    public static string Money(IReadOnlyList<MoneyTotal> totals) =>
        totals.Count == 0 ? Money(0, Partnerly.Domain.Money.DefaultCurrency) : string.Join(" · ", totals.Select(t => Money(t.Amount, t.Currency)));

    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", En);
    public static string Date(DateTime utc) => utc.ToString("d MMM yyyy", En);
    public static string DateTime(DateTime utc) => utc.ToString("d MMM · HH:mm", En) + " UTC";
    public static string Count(int value) => value.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>The prototype's status vocabulary for a partnership, as seen by one party.</summary>
    public static string Stage(DealStage stage) => stage switch
    {
        DealStage.Proposed => "Proposed",
        DealStage.Accepted => "In progress",
        DealStage.Submitted => "Submitted",
        DealStage.Completed => "Completed",
        DealStage.Declined => "Declined",
        DealStage.Withdrawn => "Withdrawn",
        _ => stage.ToString()
    };

    public static string Status(CampaignStatus status) => status.ToString();

    /// <summary>Greeting in the workspace's local time (Tunisia, UTC+1, no daylight saving).</summary>
    public static string Greeting(DateTime utcNow)
    {
        var hour = utcNow.AddHours(1).Hour;
        return hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
    }

    public static string Today(DateTime utcNow) => utcNow.AddHours(1).ToString("dddd, d MMMM", En).ToUpperInvariant();

    public static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;

    /// <summary>Stable cover tone (0–4) for an id, replacing the prototype's inline background colours.</summary>
    public static int Tone(Guid id) => Math.Abs(id.GetHashCode() % 5);
}
