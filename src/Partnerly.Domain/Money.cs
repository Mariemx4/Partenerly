namespace Partnerly.Domain;

/// <summary>Amounts are stored as numeric(12,3) next to an ISO 4217 currency code.</summary>
public static class Money
{
    public const string DefaultCurrency = "TND";
    public const decimal Min = 0.001m, Max = 999_999_999m;

    public static bool IsValidAmount(decimal amount) => amount >= Min && amount <= Max && decimal.Round(amount, 3) == amount;
}
