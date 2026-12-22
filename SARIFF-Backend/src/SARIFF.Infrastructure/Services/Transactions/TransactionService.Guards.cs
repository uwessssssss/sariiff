using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Money guards on postings (audit of 16 Dec 2026, owner's decisions of 17 Dec):
///  - a two-currency posting must be near the bureau's own rates;
///  - expense and income accounts aren't posted to from the general screen;
///  - a client may owe the bureau up to their credit limit; past it only the manager may post (18 Dec).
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
        if (await MidRateAsync(db, companyId, home, a) is not { } ma || await MidRateAsync(db, companyId, home, b) is not { } mb) return null;
        var va = amountA * ma;
        var vb = amountB * mb;
        var larger = Math.Max(va, vb);
        return larger <= 0 ? null : Math.Round(Math.Abs(va - vb) / larger * 100m, 2);
    }

    /// <summary>How long an identical posting with no request key counts as a repeat (S9).</summary>
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(10);

    /// <summary>
    /// S9 (stress test, 19 Dec 2026): a caller that sends no Idempotency-Key and repeats a deposit
    /// a second later made two postings. An identical posting by the same person within 10 seconds
    /// is refused with the first one's code. The apps always send a key, so they never meet this.
    /// </summary>
    public static async Task<string?> RepeatRefusalAsync(AppDbContext db, Guid companyId, Guid userId, CreateTransactionDto dto)
    {
        var since = DateTime.UtcNow - RepeatWindow;
        var first = await db.Transactions.AsNoTracking()
            .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.CreatedByUserId == userId && t.CreatedAt >= since
                        && t.TransactionType == dto.TransactionType && t.Amount == dto.Amount && t.Currency == dto.Currency
                        && t.SourceAccountType == dto.SourceAccountType && t.SourceAccountId == dto.SourceAccountId
                        && t.DestAccountType == dto.DestAccountType && t.DestAccountId == dto.DestAccountId
                        && t.CounterAmount == dto.CounterAmount && t.CounterCurrency == dto.CounterCurrency)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new { t.Code, t.CreatedAt })
            .FirstOrDefaultAsync();
        if (first == null) return null;
        var ago = Math.Max(1, (int)(DateTime.UtcNow - first.CreatedAt).TotalSeconds);
        return $"The same posting ({first.Code}) was made {ago} second{(ago == 1 ? "" : "s")} ago. If this is a second one, send it again in a few seconds, or with an Idempotency-Key.";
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
    /// One unit of <paramref name="c"/> in the home currency at the bureau's mid rate now
    /// ((buy + sell) / 2); 1 for the home currency; null when no rate is set for it.
    /// </summary>
    public static async Task<decimal?> MidRateAsync(AppDbContext db, Guid companyId, Currency home, Currency c)
    {
        if (c == home) return 1m;
        var r = await db.ExchangeRates.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && !x.IsDeleted && x.ForeignCurrency == c)
            .OrderByDescending(x => x.EffectiveFrom).Select(x => new { x.BuyRate, x.SellRate }).FirstOrDefaultAsync();
        return r == null || r.BuyRate <= 0 || r.SellRate <= 0 ? null : (r.BuyRate + r.SellRate) / 2m;
    }

    /// <summary>
    /// What a client would owe the bureau after their <paramref name="currency"/> balance moves to
    /// <paramref name="after"/>: every balance below zero, valued in the home currency at today's mid
    /// rates (a balance in hand in another currency doesn't offset it). A currency owed with no rate
    /// set can't be valued and is listed in <see cref="ClientCreditCheck.Unvalued"/>.
    /// </summary>
    public static async Task<ClientCreditCheck?> ClientCreditAfterAsync(AppDbContext db, Guid companyId, Guid clientId, Currency currency, decimal after)
    {
        var c = await db.Users.AsNoTracking()
            .Where(u => u.Id == clientId && u.CompanyId == companyId)
            .Select(u => new { u.FullName, u.CreditLimit, u.BalanceKES, u.BalanceUSD }).FirstOrDefaultAsync();
        if (c == null) return null;
        var balances = new Dictionary<Currency, decimal> { [Currency.KES] = c.BalanceKES, [Currency.USD] = c.BalanceUSD };
        foreach (var b in await db.ClientCurrencyBalances.AsNoTracking()
                     .Where(b => b.ClientId == clientId && b.CompanyId == companyId && !b.IsDeleted)
                     .Select(b => new { b.Currency, b.Balance }).ToListAsync())
            balances[b.Currency] = b.Balance;
        balances[currency] = after;

        var home = await db.BaseCurrencyAsync(companyId);
        var owed = 0m;
        var unvalued = new List<Currency>();
        foreach (var (cur, bal) in balances)
        {
            if (bal >= 0) continue;
            if (await MidRateAsync(db, companyId, home, cur) is { } mid) owed += -bal * mid;
            else unvalued.Add(cur);
        }
        return new ClientCreditCheck(clientId, c.FullName, home, Math.Round(owed, 2), CreditLimits.Effective(c.CreditLimit, home), unvalued);
    }

    /// <summary>The last posting or reversal (this request) that left a client owing the bureau more than before.</summary>
    public ClientCreditCheck? LastCreditGiven { get; private set; }

    /// <summary>The last posting or reversal (this request) that took a client past their credit limit.</summary>
    public ClientCreditCheck? LastCreditBreach { get; private set; }

    /// <summary>
    /// The refusal when a posting would take a client past their credit limit (owner, 18 Dec 2026);
    /// null when it may go ahead. Under the limit anyone may post. Past it only the manager may
    /// (<paramref name="mayExceedCreditLimit"/>): the breach is kept in <see cref="LastCreditBreach"/>
    /// so the caller can record the manager's approval, or tell the manager a cashier was refused.
    /// </summary>
    private async Task<string?> ClientCreditRefusalAsync(Guid companyId, AccountType type, Guid accountId, Currency currency, decimal before, decimal after, bool mayExceedCreditLimit)
    {
        if (type != AccountType.Client || after >= 0 || after >= before) return null;
        if (await ClientCreditAfterAsync(_context, companyId, accountId, currency, after) is not { } check) return null;
        LastCreditGiven = check;   // owner, 22 Dec 2026: the manager hears of any credit, under the limit too
        if (!check.Over) return null;
        LastCreditBreach = check;
        if (mayExceedCreditLimit) return null;
        return check.Unvalued.Count > 0
            ? $"{check.ClientName} would owe the bureau {string.Join(" and ", check.Unvalued)}, which has no rate set, so it can't be checked against their credit limit. Only the manager can approve this."
            : $"{check.ClientName} would owe the bureau {check.Home} {check.Owed:N2}, past their credit limit of {check.Home} {check.Limit:N2}. Only the manager can approve this.";
    }
}
