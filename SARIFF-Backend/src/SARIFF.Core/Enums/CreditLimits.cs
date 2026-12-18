namespace SARIFF.Core.Enums;

/// <summary>
/// How far a client may owe the bureau (owner, 18 Dec 2026). Every client has a credit
/// limit in the bureau's home currency: by default the equivalent of KES 100,000, and the
/// manager may set one per client up to the equivalent of KES 1,000,000. What the client
/// owes is every balance below zero, valued in the home currency at today's mid rates.
/// Under the limit anyone may post; past it only the manager can (with the PIN when the
/// bureau has one), and a cashier who tries is refused and the manager is told.
/// </summary>
public static class CreditLimits
{
    /// <summary>The default limit, in KES. Scaled for a Ugandan bureau (UGX 2,800,000).</summary>
    public const decimal DefaultKes = 100_000m;

    /// <summary>The most a manager may set, in KES (UGX 28,000,000 in Uganda).</summary>
    public const decimal MaxKes = 1_000_000m;

    public static decimal Default(Currency home) => CurrencyInfo.FromKes(DefaultKes, home);

    public static decimal Max(Currency home) => CurrencyInfo.FromKes(MaxKes, home);

    /// <summary>The limit that applies: the one the manager set, or the default.</summary>
    public static decimal Effective(decimal? set, Currency home) => set ?? Default(home);
}
