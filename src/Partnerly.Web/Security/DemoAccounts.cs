namespace Partnerly.Web.Security;

/// <summary>The four demo buttons on the sign-in page. The client only ever sends one of these names.</summary>
public enum DemoAccount { Brand = 1, Creator = 2, Agency = 3, Admin = 4 }

/// <summary>Server-side mapping from a demo button to a Development seed account (database/seed/catalog.json).</summary>
public static class DemoAccounts
{
    public static string Email(DemoAccount account) => account switch
    {
        DemoAccount.Brand => "maison@partnerly.example",
        DemoAccount.Creator => "lina@partnerly.example",
        DemoAccount.Agency => "grain@partnerly.example",
        DemoAccount.Admin => "admin@partnerly.example",
        _ => throw new ArgumentOutOfRangeException(nameof(account))
    };
}
