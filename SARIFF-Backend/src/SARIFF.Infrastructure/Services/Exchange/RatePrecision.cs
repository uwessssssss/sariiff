namespace SARIFF.Infrastructure.Services;

/// <summary>
/// L10 (audit 16 Dec 2026): rates are stored to 6 decimal places (numeric(18,6)). A rate typed
/// with more was used in full to work out the amount but saved rounded, so rate × amount on the
/// receipt didn't give the amount paid. Every rate is rounded to what is stored BEFORE it is used.
/// </summary>
public static class RatePrecision
{
    public const int Decimals = 6;

    public static decimal Round(decimal rate) => Math.Round(rate, Decimals, MidpointRounding.AwayFromZero);
}
