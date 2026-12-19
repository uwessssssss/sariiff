using Microsoft.EntityFrameworkCore;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Money guards on postings (audit of 16 Dec 2026, owner's decisions of 17 Dec):
///  - a two-currency posting must be near the bureau's own rates;
///  - expense and income accounts aren't posted to from the general screen;
///  - a client may go below zero only when the manager allows them credit.
/// </summary>
public partial class TransactionService
{
    private static bool IsLedgerAccount(AccountType t) => t == AccountType.Expense || t == AccountType.Income;

    /// <summary>
    /// How far (in %) a conversion of <paramref name="amountA"/> <paramref name="a"/> against
    /// <paramref name="amountB"/> <paramref name="b"/> is from the bureau's mid rates now: both sides
    /// valued in the home currency at mid ((buy + sell) / 2). Null when a side has no rate set, so a
    /// bureau that never set one isn't blocked.
    /// </summary>
    public static async Task<decimal?> RateGapPercentAsync(AppDbContext db, Guid companyId, decimal amountA, Currency a, decimal amountB, Currency b)
    {
        var home = await db.BaseCurrencyAsync(companyId);
        async Task<decimal?> Mid(Currency c)
        {
            if (c == home) return 1m;
            var r = await db.ExchangeRates.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.IsActive && !x.IsDeleted && x.ForeignCurrency == c)
                .OrderByDescending(x => x.EffectiveFrom).Select(x => new { x.BuyRate, x.SellRate }).FirstOrDefaultAsync();
            return r == null || r.BuyRate <= 0 || r.SellRate <= 0 ? null : (r.BuyRate + r.SellRate) / 2m;
        }
        if (await Mid(a) is not { } ma || await Mid(b) is not { } mb) return null;
        var va = amountA * ma;
        var vb = amountB * mb;
        var larger = Math.Max(va, vb);
        return larger <= 0 ? null : Math.Round(Math.Abs(va - vb) / larger * 100m, 2);
    }

    /// <summary>The currency (of two) that has no rate set, for the refusal's wording.</summary>
    private async Task<string> MissingRateAsync(Guid companyId, Currency a, Currency b)
    {
        var home = await _context.BaseCurrencyAsync(companyId);
        foreach (var c in new[] { a, b })
            if (c != home && !await _context.ExchangeRates.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.IsActive && !x.IsDeleted
                                                                                    && x.ForeignCurrency == c && x.BuyRate > 0 && x.SellRate > 0))
                return CurrencyInfo.Code(c);
        return $"{CurrencyInfo.Code(a)} and {CurrencyInfo.Code(b)}";
    }

    /// <summary>True for a cashier (not the bureau's own login) while the manager has locked the rate.</summary>
    private async Task<bool> CashierUnderRateLockAsync(Guid companyId, Guid userId)
    {
        if (userId == companyId) return false;
        if (!await _context.Companies.AsNoTracking().AnyAsync(c => c.Id == companyId && c.IsRateLocked)) return false;
        return await _context.StaffMembers.IgnoreQueryFilters().AsNoTracking().AnyAsync(s => s.Id == userId && s.CompanyId == companyId);
    }

    /// <summary>
    /// The refusal when a posting would take a client below zero (or further below) without the
    /// manager allowing that client credit; null when it may go ahead.
    /// </summary>
    private async Task<string?> ClientCreditRefusalAsync(Guid companyId, AccountType type, Guid accountId, Currency currency, decimal before, decimal after)
    {
        if (type != AccountType.Client || after >= 0 || after >= before) return null;
        var client = await _context.Users.AsNoTracking()
            .Where(u => u.Id == accountId && u.CompanyId == companyId)
            .Select(u => new { u.FullName, u.AllowCredit }).FirstOrDefaultAsync();
        if (client == null || client.AllowCredit) return null;
        return $"{client.FullName} holds {currency} {before:N2}: this would leave them owing the bureau {currency} {-after:N2}. Only a client the manager allows credit can go below zero.";
    }
}
