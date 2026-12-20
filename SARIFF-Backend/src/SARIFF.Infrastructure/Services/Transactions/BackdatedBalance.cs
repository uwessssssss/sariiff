using Microsoft.EntityFrameworkCore;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// L9 (audit 16 Dec 2026): a back-dated posting that takes money out of a till, bank account or
/// wallet is checked against the balance at every point from its day on, not only today's.
/// A withdrawal dated 10 Dec when the money only arrived on 15 Dec passed today's check (the
/// cash is there now) and left the statement negative from 10 to 15 Dec.
///
/// Dates come in as days, so the posting is taken to happen at the end of its bureau-local day:
/// what came in later that same day counts for it. A posting dated today is today's check only.
/// </summary>
public static class BackdatedBalance
{
    /// <param name="effect">The posting's change to this account (negative = money out).</param>
    /// <returns>Why it is refused, or null.</returns>
    public static async Task<string?> ShortfallAsync(AppDbContext db, Guid companyId, AccountType type, Guid accountId,
        Currency currency, decimal currentBalance, decimal effect, DateTime when)
    {
        if (!StatementHelper.IsAssetAccount(type) || effect >= 0) return null;
        var day = BureauClock.ToLocal(when).Date;
        if (day >= BureauClock.TodayLocal) return null;
        var after = BureauClock.DayStartUtc(day.AddDays(1));

        var later = db.Transactions.AsNoTracking()
            .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.TransactionDate >= after);
        // Same leg rule as the statements: the source leg is Amount in Currency, money in when the
        // type is Debit; the destination leg is CounterAmount ?? Amount in CounterCurrency ??
        // Currency, money in when it is Credit; a posting within one account counts once.
        var asSource = await later
            .Where(t => t.SourceAccountType == type && t.SourceAccountId == accountId && t.Currency == currency)
            .Select(t => new Move(t.TransactionDate, t.CreatedAt, t.TransactionType == TransactionType.Debit ? t.Amount : -t.Amount))
            .ToListAsync();
        var asDest = await later
            .Where(t => t.DestAccountType == type && t.DestAccountId == accountId && (t.CounterCurrency ?? t.Currency) == currency
                        && !(t.SourceAccountType == type && t.SourceAccountId == accountId))
            .Select(t => new Move(t.TransactionDate, t.CreatedAt, t.TransactionType == TransactionType.Debit ? -(t.CounterAmount ?? t.Amount) : (t.CounterAmount ?? t.Amount)))
            .ToListAsync();
        var moves = asSource.Concat(asDest).OrderBy(m => m.At).ThenBy(m => m.Created).ToList();
        if (moves.Count == 0) return null;   // nothing after its day: today's check is the whole check

        var (low, lowAt) = Lowest(currentBalance, moves);
        if (low + effect >= 0) return null;

        var what = type switch { AccountType.Cash => "the till", AccountType.Bank => "the bank account", _ => "the wallet" };
        return $"Dated {day:d MMM yyyy}, this takes {what} below zero: on {BureauClock.ToLocal(lowAt ?? when):d MMM yyyy} it held only "
             + $"{currency} {low:N2}, and this takes out {currency} {-effect:N2}. Check the date, or post it with a later one.";
    }

    public sealed record Move(DateTime At, DateTime Created, decimal Delta);

    /// <summary>
    /// The lowest balance from the end of the posting's day on, given today's balance and every
    /// move since (oldest first). lowAt is null when the lowest point is that day's end itself.
    /// </summary>
    public static (decimal Low, DateTime? LowAt) Lowest(decimal currentBalance, IReadOnlyList<Move> movesSince)
    {
        var balance = currentBalance - movesSince.Sum(m => m.Delta);
        var low = balance;
        DateTime? lowAt = null;
        foreach (var m in movesSince)
        {
            balance += m.Delta;
            if (balance < low) { low = balance; lowAt = m.At; }
        }
        return (low, lowAt);
    }
}
