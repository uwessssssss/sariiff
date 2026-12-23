using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Revaluation of every foreign balance and the net-worth check (owner, 16 Dec 2026: "choose the
/// appropriate one" → every foreign balance at mid).
///
/// Net worth at a day's end, in the home currency at that day's valuation rate (official rate,
/// else the bureau's closing mid):
///   float home money + float foreign stock + cash, bank and mobile-money balances
///   − what clients are owed.
///
/// Its change over the period must be explained by
///   operating profit                 (the P&L above)
/// + revaluation of the float         (change in unrealised gain on stock held at cost,
///                                     including the gain carried with stock moved out of it)
/// + revaluation of other balances    (tills, banks, mobile money and client accounts held in a
///                                     foreign currency: rate drift since each amount was posted)
/// + opening balances                 (accounts, clients and the float opened in the period)
/// Anything left over is money that moved without a trade or a posting that explains it.
/// </summary>
public partial class ProfitLossService
{
    private static readonly AccountType[] Held = { AccountType.Cash, AccountType.Bank, AccountType.Mpesa, AccountType.Client };

    /// <summary>One side of a posting on a balance-sheet account: Delta is the change in the
    /// bureau's net position in Cur (a debit adds: cash in, or a client owed less).</summary>
    private sealed record Leg(DateTime When, DateTime Created, AccountType Type, Guid Id, Currency Cur, decimal Delta, decimal Before);

    private sealed record Holding(AccountType Type, Guid Id, Currency Cur, decimal Live, DateTime Created);

    private async Task<(RevaluationDto Revaluation, NetWorthCheckDto NetWorth)> BooksAsync(
        Guid companyId, Currency home, DateTime fromLocal, DateTime toLocal, DateTime fromUtc, DateTime toUtc,
        RateBook rates, List<string> notes, decimal operating, List<Trade> trades, List<Trade> voided)
    {
        var today = BureauClock.TodayLocal;
        var openDay = fromLocal.AddDays(-1);
        var endIsLive = toLocal >= today;

        // ---------------- valuation at a day's end ----------------
        var officials = await _db.OfficialRates.AsNoTracking()
            .Where(o => o.CompanyId == companyId && !o.IsDeleted && (o.Date == toLocal || o.Date == openDay))
            .OrderBy(o => o.UpdatedAt).ToListAsync();
        (decimal? Rate, string Source) ValueOn(Currency cur, DateTime day)
        {
            if (cur == home) return (1m, "");
            var o = officials.LastOrDefault(x => x.Currency == cur && x.Date == day);
            if (o != null) return (o.Rate, "Official rate");
            return (rates.MidAt(cur, BureauClock.DayStartUtc(day.AddDays(1)).AddTicks(-1)), "Bureau mid");
        }
        decimal Mid(Currency cur, DateTime utc) => cur == home ? 1m : rates.MidAt(cur, utc) ?? 0m;

        // ---------------- the float ----------------
        var f = await _db.ExchangeFloats.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId);
        var snaps = await _db.PositionSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && !s.IsDeleted && s.Date <= toLocal)
            .OrderBy(s => s.Date).ThenBy(s => s.UpdatedAt).ToListAsync();
        var firstSnap = await _db.PositionSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && !s.IsDeleted)
            .OrderBy(s => s.Date).Select(s => (DateTime?)s.Date).FirstOrDefaultAsync();
        var liveStock = new Dictionary<Currency, (decimal Qty, decimal Cost)>();
        if (f != null && home != Currency.USD) liveStock[Currency.USD] = (f.UsdBalance, f.UsdTotalCost);
        foreach (var b in await _db.ExchangeFloatBalances.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
            if (b.Currency != home) liveStock[b.Currency] = (b.Balance, b.TotalCost);
        (decimal Qty, decimal Cost) Stock(Currency cur, DateTime day)
        {
            if (day >= today && endIsLive) return liveStock.TryGetValue(cur, out var l) ? l : (0m, 0m);
            var s = snaps.LastOrDefault(x => x.Currency == cur && x.Date <= day);
            return s == null ? (0m, 0m) : (s.Quantity, s.TotalCost);
        }
        var hasStock = liveStock.Values.Any(v => v.Qty != 0 || v.Cost != 0) || snaps.Count > 0;
        // A float opened inside the period, whose first movement starts from 0, held nothing at the
        // period's start (audit N10: the check said "Not available" all through a bureau's first month).
        var startedEmpty = f != null && f.CreatedAt >= fromUtc
            && await _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId).OrderBy(m => m.CreatedAt)
                   .Select(m => (decimal?)m.BalanceBefore).FirstOrDefaultAsync() == 0m;
        var openingKnown = !hasStock || (firstSnap.HasValue && firstSnap.Value <= openDay) || startedEmpty;

        // Only movements from the period's start on are loaded (everything ever was, audit M17):
        // balances at a day's end are today's less what came after; what came before is summed by
        // the database where it's needed. Trades' own legs are left out (S8, 23 Dec 2026): a four-year
        // report loaded 136,000 of them, and nothing below reads them one by one.
        var floatMoves = await _db.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.MovementDate >= fromUtc
                        && m.MovementType != FloatMovementType.ExchangeIn && m.MovementType != FloatMovementType.ExchangeOut)
            .Select(m => new { m.Id, m.MovementDate, m.CreatedAt, m.MovementType, m.Currency, m.Reference, m.Rate, m.RelatedAccountId, m.TransactionId, Delta = m.BalanceAfter - m.BalanceBefore })
            .ToListAsync();
        // Fundings bought with another currency and no rate on record: their posting's amount.
        var boughtWith = new Dictionary<Guid, decimal>();
        // Where home money has no cents (UGX) a purchase is paid in whole shillings from 23 Dec 2026 and
        // was in cents before: what the till actually paid is read from its posting, not worked out again.
        if (CurrencyInfo.Decimals(home) == 0)
        {
            var paidIds = floatMoves.Where(m => m.MovementType == FloatMovementType.Fund && m.Rate != null && m.TransactionId != null).ToDictionary(m => m.TransactionId!.Value, m => m.Id);
            if (paidIds.Count > 0)
            {
                var ids = paidIds.Keys.ToList();
                foreach (var t in await _db.Transactions.AsNoTracking().Where(t => ids.Contains(t.Id)).Select(t => new { t.Id, t.Amount }).ToListAsync())
                    boughtWith[paidIds[t.Id]] = t.Amount;
            }
        }
        var oldBuys = floatMoves.Where(m => m.MovementType == FloatMovementType.Fund && m.Rate == null && m.Currency != home && m.RelatedAccountId != null).ToList();
        if (oldBuys.Count > 0)
        {
            var since = oldBuys.Min(m => m.CreatedAt).AddSeconds(-10);
            var buyPosts = await _db.Transactions.AsNoTracking()
                .Where(t => t.CompanyId == companyId && !t.IsDeleted && t.Reference == "FLOAT-TXN" && t.TransactionType == TransactionType.Credit && t.CreatedAt >= since)
                .Select(t => new { t.SourceAccountId, t.Currency, t.Amount, t.CreatedAt }).ToListAsync();
            foreach (var m in oldBuys)
            {
                var p = buyPosts.Where(t => t.SourceAccountId == m.RelatedAccountId && t.Currency != m.Currency
                                            && Math.Abs((t.CreatedAt - m.CreatedAt).TotalSeconds) <= 10)
                    .OrderBy(t => Math.Abs((t.CreatedAt - m.CreatedAt).Ticks)).FirstOrDefault();
                if (p != null) boughtWith[m.Id] = p.Amount;
            }
        }
        // Trades that moved the float: cash exchanges, and client-account ones made before the 16 Dec
        // 2026 fix (corrections are FIX- movements that took old ones back out). The database names only
        // the exceptions: a cash trade with no leg in the float, a client-account one with a leg.
        var tradeLegs = _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId
            && (m.MovementType == FloatMovementType.ExchangeIn || m.MovementType == FloatMovementType.ExchangeOut));
        var concerned = _db.ExchangeTransactions.AsNoTracking().Where(e => e.CompanyId == companyId
            && (e.Status == "Voided" || (e.TransactionDate >= fromUtc && e.TransactionDate < toUtc)));
        var cashWithout = (await concerned.Where(e => e.ExchangeType == ExchangeType.Cash && !tradeLegs.Any(m => m.Reference == e.Code))
            .Select(e => e.Code).ToListAsync()).ToHashSet();
        var accountWith = (await concerned.Where(e => e.ExchangeType != ExchangeType.Cash && tradeLegs.Any(m => m.Reference == e.Code))
            .Select(e => e.Code).ToListAsync()).ToHashSet();
        bool MovedFloat(Trade t) => t.Type == ExchangeType.Cash ? !cashWithout.Contains(t.Code) : accountWith.Contains(t.Code);
        var movedTrades = trades.Where(MovedFloat).ToList();
        var movedVoids = voided.Where(MovedFloat).ToList();
        // What moved in the float's home money from the period's start on, and after its end.
        var homeMoves = _db.FloatMovements.AsNoTracking().Where(m => m.CompanyId == companyId && m.Currency == home);
        var homeSince = new Dictionary<DateTime, decimal>();
        foreach (var at in new[] { fromUtc, toUtc })
            homeSince[at] = await homeMoves.Where(m => m.MovementDate >= at).SumAsync(m => m.BalanceAfter - m.BalanceBefore);
        // Float home money at a day's end: today's balance less every later movement.
        decimal FloatHome(DateTime utcEnd)
        {
            if (f == null || f.CreatedAt >= utcEnd) return 0m;
            return f.KesBalance - homeSince[utcEnd];
        }

        // ---------------- accounts and clients ----------------
        var holdings = new List<Holding>();
        foreach (var a in await _db.CashAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
            holdings.Add(new(AccountType.Cash, a.Id, a.Currency, a.Balance, a.CreatedAt));
        foreach (var a in await _db.BankAccounts.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
            holdings.Add(new(AccountType.Bank, a.Id, a.Currency, a.Balance, a.CreatedAt));
        foreach (var a in await _db.MpesaAgents.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
            holdings.Add(new(AccountType.Mpesa, a.Id, MobileMoney.CurrencyOf(a, home), a.Balance, a.CreatedAt));
        var clients = await _db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.CompanyId == companyId && u.Role == UserRole.Client)
            .Select(u => new { u.Id, u.BalanceKES, u.BalanceUSD, u.CreatedAt }).ToListAsync();
        var clientCreated = clients.ToDictionary(c => c.Id, c => c.CreatedAt);
        foreach (var c in clients)
        {
            holdings.Add(new(AccountType.Client, c.Id, Currency.KES, c.BalanceKES, c.CreatedAt));   // storage slots, not the base
            holdings.Add(new(AccountType.Client, c.Id, Currency.USD, c.BalanceUSD, c.CreatedAt));
        }
        foreach (var r in await _db.ClientCurrencyBalances.IgnoreQueryFilters().AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
            holdings.Add(new(AccountType.Client, r.ClientId, r.Currency, r.Balance,
                clientCreated.TryGetValue(r.ClientId, out var cc) ? cc : r.CreatedAt));

        // Postings from the period's start on, one by one (they are valued at their own day's
        // rate); everything before is only summed, by the database, per account and currency.
        var live = _db.Transactions.AsNoTracking().Where(t => t.CompanyId == companyId && !t.IsDeleted);
        var posts = await live
            .Where(t => t.TransactionDate >= fromUtc)
            .OrderBy(t => t.CreatedAt)
            .Select(t => new
            {
                t.TransactionDate, t.CreatedAt, t.TransactionType, t.Amount, t.Currency, t.CounterAmount, t.CounterCurrency,
                t.SourceAccountType, t.SourceAccountId, t.SourceBalanceBefore, t.SourceBalanceAfter,
                t.DestAccountType, t.DestAccountId, t.DestBalanceBefore, t.DestBalanceAfter
            })
            .ToListAsync();
        var legs = new List<Leg>();
        foreach (var p in posts)
        {
            // A posting from an account to itself (float transfers, client-account exchange legs)
            // moves that one balance once.
            var single = p.SourceAccountType == p.DestAccountType && p.SourceAccountId == p.DestAccountId;
            if (Held.Contains(p.SourceAccountType))
                legs.Add(new Leg(p.TransactionDate, p.CreatedAt, p.SourceAccountType, p.SourceAccountId, p.Currency,
                    p.TransactionType == TransactionType.Debit ? p.Amount : -p.Amount, p.SourceBalanceBefore));
            if (!single && Held.Contains(p.DestAccountType))
            {
                var amt = p.CounterAmount ?? p.Amount;
                var cur = p.CounterCurrency ?? p.Currency;
                legs.Add(new Leg(p.TransactionDate, p.CreatedAt, p.DestAccountType, p.DestAccountId, cur,
                    p.TransactionType == TransactionType.Debit ? -amt : amt, p.DestBalanceBefore));
            }
        }
        var legsBy = legs.GroupBy(l => (l.Type, l.Id, l.Cur)).ToDictionary(g => g.Key, g => g.ToList());

        // Every posting ever, summed per account and currency by the database: the change it made
        // and the earliest day (same leg rule as above).
        var srcAll = await live.Where(t => Held.Contains(t.SourceAccountType))
            .GroupBy(t => new { t.SourceAccountType, t.SourceAccountId, t.Currency })
            .Select(g => new { Type = g.Key.SourceAccountType, Id = g.Key.SourceAccountId, Cur = g.Key.Currency,
                Delta = g.Sum(t => t.TransactionType == TransactionType.Debit ? t.Amount : -t.Amount), First = g.Min(t => t.TransactionDate) })
            .ToListAsync();
        var dstAll = await live.Where(t => Held.Contains(t.DestAccountType)
                                           && !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId))
            .GroupBy(t => new { t.DestAccountType, t.DestAccountId, Cur = t.CounterCurrency ?? t.Currency })
            .Select(g => new { Type = g.Key.DestAccountType, Id = g.Key.DestAccountId, g.Key.Cur,
                Delta = g.Sum(t => t.TransactionType == TransactionType.Debit ? -(t.CounterAmount ?? t.Amount) : (t.CounterAmount ?? t.Amount)), First = g.Min(t => t.TransactionDate) })
            .ToListAsync();
        var allBy = new Dictionary<(AccountType, Guid, Currency), (decimal Delta, DateTime First)>();
        foreach (var r in srcAll.Concat(dstAll))
            allBy[(r.Type, r.Id, r.Cur)] = allBy.TryGetValue((r.Type, r.Id, r.Cur), out var had)
                ? (had.Delta + r.Delta, r.First < had.First ? r.First : had.First)
                : (r.Delta, r.First);

        // An account exists from its creation or its earliest entry, whichever is first: an entry
        // back-dated before the account was set up in Sarif is still part of its history.
        holdings = holdings.Select(h => allBy.TryGetValue((h.Type, h.Id, h.Cur), out var a) && a.First < h.Created
            ? h with { Created = a.First } : h).ToList();

        // A till, bank or wallet whose balance isn't what its last posting left: the latest leg of
        // each (a handful of accounts, one indexed lookup each).
        foreach (var h in holdings.Where(h => h.Type != AccountType.Client && allBy.ContainsKey((h.Type, h.Id, h.Cur))))
        {
            var src = await live.Where(t => t.SourceAccountType == h.Type && t.SourceAccountId == h.Id && t.Currency == h.Cur)
                .OrderByDescending(t => t.CreatedAt).Select(t => new { t.CreatedAt, After = t.SourceBalanceAfter }).FirstOrDefaultAsync();
            var dst = await live.Where(t => t.DestAccountType == h.Type && t.DestAccountId == h.Id && (t.CounterCurrency ?? t.Currency) == h.Cur
                                            && !(t.SourceAccountType == t.DestAccountType && t.SourceAccountId == t.DestAccountId))
                .OrderByDescending(t => t.CreatedAt).Select(t => new { t.CreatedAt, After = t.DestBalanceAfter }).FirstOrDefaultAsync();
            var last = src == null ? dst : dst == null ? src : (dst.CreatedAt > src.CreatedAt ? dst : src);
            if (last != null && last.After != h.Live)
                notes.Add($"A {h.Type} account's {h.Cur} balance ({h.Live:N2}) differs from its last posting ({last.After:N2}): it was changed without a posting.");
        }

        // Net position of one holding at a day's end: today's balance less every later posting,
        // with a client's balance counted against the bureau.
        decimal Position(Holding h, DateTime utcEnd)
        {
            if (h.Created >= utcEnd) return 0m;
            var later = legsBy.TryGetValue((h.Type, h.Id, h.Cur), out var ls) ? ls.Where(l => l.When >= utcEnd).Sum(l => l.Delta) : 0m;
            var sign = h.Type == AccountType.Client ? -1m : 1m;
            return sign * h.Live - later;
        }
        // Opening of a holding = its position before any posting.
        decimal Opening(Holding h)
        {
            var all = allBy.TryGetValue((h.Type, h.Id, h.Cur), out var a) ? a.Delta : 0m;
            var sign = h.Type == AccountType.Client ? -1m : 1m;
            return sign * h.Live - all;
        }

        var startUtc = fromUtc;              // end of the day before the period
        var endUtc = toUtc;
        var currencies = holdings.Select(h => h.Cur).Concat(liveStock.Keys).Concat(snaps.Select(s => s.Currency))
            .Where(c => c != home).Distinct().OrderBy(c => c).ToList();

        // ---------------- revaluation of the float ----------------
        var floatLines = new List<RevaluationLineDto>();
        decimal floatChange = 0m;
        var missingRate = new List<Currency>();
        foreach (var cur in currencies)
        {
            var (qty, cost) = Stock(cur, toLocal);
            var (rate, source) = ValueOn(cur, toLocal);
            if (rate is null)
            {
                if (qty != 0) missingRate.Add(cur);
                continue;
            }
            var unrealised = qty * rate.Value - cost;
            decimal? opening = null, change = null;
            if (openingKnown)
            {
                var (oq, oc) = Stock(cur, openDay);
                var (orate, _) = ValueOn(cur, openDay);
                if (orate is { } or1)
                {
                    opening = Round(oq * or1 - oc);
                    // Cost that came or went other than by trading (funding, withdrawals), against
                    // the value that moved with it: the gain carried in or out of the float.
                    var costByTrades = TradeCost(cur, movedTrades, home) - TradeCost(cur, movedVoids, home);
                    var nonTrade = floatMoves.Where(m => m.Currency == cur && m.MovementDate >= startUtc && m.MovementDate < endUtc
                                                       && m.MovementType != FloatMovementType.ExchangeIn && m.MovementType != FloatMovementType.ExchangeOut
                                                       && !(m.Reference ?? "").StartsWith("VOID-")).ToList();
                    // Foreign money bought for the float with home money at a purchase rate carries no
                    // gain from anywhere: like a trade, its gain against mid arises here (the fix list's
                    // TB4 check found KES 500 unexplained on USD 1,000 bought at 129.5, mid 130).
                    // Its rate is kept from 19 Dec 2026.
                    // Before 19 Dec the rate wasn't kept: such a funding is the one whose bank or till
                    // posting (same account, same moment) is in another currency; that posting is its cost.
                    decimal? BoughtFor(Guid id, decimal delta, decimal? rate)
                        => boughtWith.TryGetValue(id, out var paid) ? paid
                         : rate is > 0 ? Math.Round(delta * rate.Value, 2, MidpointRounding.AwayFromZero) : null;
                    var bought = nonTrade.Where(m => m.MovementType == FloatMovementType.Fund && BoughtFor(m.Id, m.Delta, m.Rate) != null).ToList();
                    var boughtCost = bought.Sum(m => BoughtFor(m.Id, m.Delta, m.Rate)!.Value);
                    var boughtIds = bought.Select(m => m.Id).ToHashSet();
                    var otherMoves = nonTrade.Where(m => !boughtIds.Contains(m.Id)).Sum(m => m.Delta * Mid(cur, m.MovementDate));
                    var carry = (cost - oc - costByTrades - boughtCost) - otherMoves;
                    change = Round(Round(unrealised) - opening.Value + carry);
                    floatChange += change.Value;
                }
            }
            if (qty == 0 && (opening ?? 0) == 0 && (change ?? 0) == 0) continue;
            floatLines.Add(new RevaluationLineDto(cur, qty, qty == 0 ? 0 : Math.Round(cost / qty, 4), rate.Value, source,
                Round(qty * rate.Value), Round(unrealised), opening, change));
        }

        // ---------------- revaluation of other foreign balances ----------------
        var otherLines = new List<OtherRevaluationLineDto>();
        decimal otherChange = 0m, openings = 0m;
        foreach (var cur in currencies.Prepend(home))
        {
            var mine = holdings.Where(h => h.Cur == cur).ToList();
            var keys = mine.Select(h => (h.Type, h.Id, h.Cur)).ToHashSet();
            var endPos = mine.Sum(h => Position(h, endUtc));
            var startPos = mine.Sum(h => Position(h, startUtc));
            var opened = mine.Where(h => h.Created >= startUtc && h.Created < endUtc).ToList();
            var openingValue = opened.Sum(h => Opening(h) * Mid(cur, h.Created));
            openings += openingValue;
            if (cur == home) continue;
            var (endRate, source) = ValueOn(cur, toLocal);
            var (startRate, _) = ValueOn(cur, openDay);
            if (endRate is null)
            {
                if (endPos != 0) missingRate.Add(cur);
                continue;
            }
            var flows = legs.Where(l => l.Cur == cur && keys.Contains((l.Type, l.Id, l.Cur)) && l.When >= startUtc && l.When < endUtc)
                .Sum(l => l.Delta * Mid(cur, l.When));
            decimal? change = null;
            if (startRate is { } sr)
            {
                change = Round(endPos * endRate.Value - startPos * sr - flows - openingValue);
                otherChange += change.Value;
            }
            if (endPos == 0 && (change ?? 0) == 0) continue;
            otherLines.Add(new OtherRevaluationLineDto(cur, endPos, endRate.Value, source, change));
        }

        // Float opened in the period: its first money is an opening balance too.
        if (f != null && f.CreatedAt >= startUtc && f.CreatedAt < endUtc)
            openings += f.KesBalance - await _db.FloatMovements.AsNoTracking()
                .Where(m => m.CompanyId == companyId && m.Currency == home).SumAsync(m => m.BalanceAfter - m.BalanceBefore);

        // Corrections to earlier records: money taken out of (or put back in) the float with no
        // trade or posting behind it, valued at mid when made.
        var corrections = Round(floatMoves
            .Where(m => (m.Reference ?? "").StartsWith("FIX-") && m.MovementDate >= startUtc && m.MovementDate < endUtc)
            .Sum(m => m.Delta * Mid(m.Currency, m.MovementDate)));

        foreach (var c in missingRate.Distinct())
            notes.Add($"{c} holdings are not valued: no {c} rate has ever been set.");

        // ---------------- net worth ----------------
        decimal? NetWorth(DateTime day, DateTime utcEnd)
        {
            decimal total = FloatHome(utcEnd) + holdings.Where(h => h.Cur == home).Sum(h => Position(h, utcEnd));
            foreach (var cur in currencies)
            {
                var (rate, _) = ValueOn(cur, day);
                var held = Stock(cur, day).Qty + holdings.Where(h => h.Cur == cur).Sum(h => Position(h, utcEnd));
                if (held == 0) continue;
                if (rate is null) return null;
                total += held * rate.Value;
            }
            return Round(total);
        }

        var revalAvailable = openingKnown;
        var revaluation = new RevaluationDto(
            revalAvailable,
            revalAvailable ? null : $"The foreign stock held at the start of this period is not on record (daily positions are kept from {(firstSnap.HasValue ? firstSnap.Value.ToString("d MMM yyyy") : "the first exchange")}). The unrealised gain below is the position at the end of the period, not this period's share of it.",
            floatLines.Sum(l => l.Unrealised),
            revalAvailable ? Round(floatChange + otherChange) : null,
            floatLines,
            otherLines);

        if (!openingKnown)
            return (revaluation, new NetWorthCheckDto(false,
                "Needs the float's position at the start of the period, which is on record from the day after daily positions began.",
                0, 0, 0, operating, 0, 0, 0, 0, false, "Not available for this period yet."));

        var nwStart = NetWorth(openDay, startUtc);
        var nwEnd = NetWorth(toLocal, endUtc);
        if (nwStart is null || nwEnd is null)
            return (revaluation, new NetWorthCheckDto(false, "A foreign balance has no rate to value it.",
                0, 0, 0, operating, 0, 0, 0, 0, false, "Not available: set a rate for every currency held."));

        var moved = nwEnd.Value - nwStart.Value;
        var revalued = Round(floatChange + otherChange);
        var explained = Round(operating + revalued + openings + corrections);
        var diff = Round(moved - explained);
        var ok = Math.Abs(diff) <= 1m;
        string message;
        if (ok) message = "Every change in net worth is explained by the profit and loss, revaluation, opening balances and corrections.";
        else
        {
            var fixedCodes = (await _db.FloatMovements.AsNoTracking()
                    .Where(m => m.CompanyId == companyId && m.Reference != null && m.Reference.StartsWith("FIX-"))
                    .Select(m => m.Reference!).ToListAsync())
                .Select(r => r.Substring(4)).ToHashSet();
            var accountCodes = await _db.ExchangeTransactions.AsNoTracking()
                .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.Status == "Completed" && e.ExchangeType == ExchangeType.FromAccount
                            && e.TransactionDate >= startUtc && e.TransactionDate < endUtc)
                .Select(e => e.Code).ToListAsync();
            var stillMoving = accountCodes.Count(c => accountWith.Contains(c) && !fixedCodes.Contains(c));
            message = $"Net worth moved by {home} {moved:N2}, but the profit and loss, revaluation, opening balances and corrections explain {home} {explained:N2} (difference {home} {diff:N2}): money moved without a trade or posting that accounts for it.";
            if (stillMoving > 0)
                message += $" {stillMoving} exchange{(stillMoving == 1 ? "" : "s")} against a client's account in this period still move{(stillMoving == 1 ? "s" : "")} the float (made before the 16 Dec fix): the super admin's correction takes {(stillMoving == 1 ? "it" : "them")} out.";
        }
        return (revaluation, new NetWorthCheckDto(true, null, nwStart.Value, nwEnd.Value, Round(moved), operating, revalued, Round(openings), corrections, diff, ok, message));
    }

    /// <summary>Cost added to (+) or taken from (−) the float's stock of a currency by trades:
    /// a buy adds what was paid; a sale takes the price less the profit.</summary>
    private static decimal TradeCost(Currency cur, List<Trade> list, Currency home)
    {
        decimal total = 0;
        foreach (var t in list)
        {
            if (t.Received == home && t.Given == cur) total += t.AmountReceived;                 // bureau bought cur
            else if (t.Given == home && t.Received == cur) total -= t.AmountGiven - t.Profit;    // bureau sold cur
        }
        return total;
    }
}
