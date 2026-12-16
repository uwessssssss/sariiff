using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Profit and loss for any period, in the home currency (owner, 16 Dec 2026: "Go").
///
///   Realised exchange profit  sales − average cost of the units sold (booked per trade);
///                             a void takes its profit back on the day of the void
/// + Currency spread           postings with a different currency on each side (a USD deposit
///                             credited in KES at the counter's rate): what the bureau received
///                             less what it gave, both at the mid rate when posted
/// + Other income              postings that credit an income account (debits take it back)
/// = Revenue
/// − Expenses                  postings that debit an expense category (reversals credit it)
/// = Operating profit          what may be settled out of the float
/// + Revaluation               change in unrealised gain on foreign stock over the period,
///                             at the official rate when the manager entered one, else the
///                             bureau's own closing mid (buy + sell) / 2
/// = Profit including revaluation (shown, never settled)
///
/// Every amount is converted at the mid rate in force when it was posted, so a closed month
/// never changes when today's rate moves. Client deposits and withdrawals are never income
/// or expenses: that money belongs to the client.
/// </summary>
public class ProfitLossService
{
    private readonly AppDbContext _db;
    public ProfitLossService(AppDbContext db) => _db = db;

    public async Task<ApiResponse<ProfitLossReportDto>> GetAsync(Guid companyId, DateTime fromLocal, DateTime toLocal)
    {
        fromLocal = fromLocal.Date;
        toLocal = toLocal.Date;
        if (toLocal < fromLocal)
            return new ApiResponse<ProfitLossReportDto>(false, "The end date is before the start date", null);
        if ((toLocal - fromLocal).TotalDays > 3700)
            return new ApiResponse<ProfitLossReportDto>(false, "Pick a period of ten years or less", null);

        var home = await _db.BaseCurrencyAsync(companyId);
        var fromUtc = BureauClock.DayStartUtc(fromLocal);
        var toUtc = BureauClock.DayStartUtc(toLocal.AddDays(1));
        var notes = new List<string>();
        var rates = new RateBook(await _db.ExchangeRates.AsNoTracking()
            .Where(r => r.CompanyId == companyId && !r.IsDeleted)
            .OrderBy(r => r.EffectiveFrom).ToListAsync(), home);

        // ---------------- Realised exchange profit ----------------
        var trades = await _db.ExchangeTransactions.AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted
                        && (e.Status == "Completed" || e.Status == "Voided")
                        && e.TransactionDate >= fromUtc && e.TransactionDate < toUtc)
            .Select(e => new Trade(e.Code, e.TransactionDate, e.Profit, e.ProfitCurrency, e.CurrencyGiven, e.CurrencyReceived))
            .ToListAsync();

        var voidMoves = await _db.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.Reference != null && m.Reference.StartsWith("VOID-")
                        && m.MovementDate >= fromUtc && m.MovementDate < toUtc)
            .Select(m => new { m.Reference, m.MovementDate })
            .ToListAsync();
        var voidDates = voidMoves.GroupBy(v => v.Reference!.Substring(5))
            .ToDictionary(g => g.Key, g => g.Min(x => x.MovementDate));
        var voidCodes = voidDates.Keys.ToList();
        var voided = voidCodes.Count == 0
            ? new List<Trade>()
            : await _db.ExchangeTransactions.AsNoTracking()
                .Where(e => e.CompanyId == companyId && e.Status == "Voided" && voidCodes.Contains(e.Code))
                .Select(e => new Trade(e.Code, e.TransactionDate, e.Profit, e.ProfitCurrency, e.CurrencyGiven, e.CurrencyReceived))
                .ToListAsync();

        // Operating profit per day (per month when the period is longer than 62 days).
        var byMonth = (toLocal - fromLocal).TotalDays > 62;
        var trend = new SortedDictionary<DateTime, decimal>();
        void Trend(DateTime utc, decimal amount)
        {
            var d = BureauClock.ToLocal(utc).Date;
            if (byMonth) d = new DateTime(d.Year, d.Month, 1);
            trend[d] = trend.GetValueOrDefault(d) + amount;
        }

        var byForeign = new SortedDictionary<string, (decimal Amount, int Count)>();
        void AddTrade(Trade t, DateTime when, int sign)
        {
            var foreign = t.Given == home ? t.Received : t.Given;
            var profit = t.ProfitCurrency == home ? t.Profit : rates.ToHome(t.Profit, t.ProfitCurrency, when);
            if (profit is null) return;
            var key = foreign.ToString();
            byForeign.TryGetValue(key, out var v);
            byForeign[key] = (v.Amount + sign * profit.Value, v.Count + (sign > 0 ? 1 : 0));
            Trend(when, sign * profit.Value);
        }
        foreach (var t in trades) AddTrade(t, t.Date, +1);
        foreach (var t in voided) AddTrade(t, voidDates[t.Code], -1);
        if (voided.Count > 0)
            notes.Add($"{voided.Count} exchange{(voided.Count == 1 ? " was" : "s were")} voided in this period; their profit is taken back on the day of the void.");

        var exchangeLines = byForeign
            .Select(kv => new ProfitLossLineDto($"{kv.Key} trades", Round(kv.Value.Amount), kv.Value.Count))
            .ToList();

        // ---------------- Other income and expenses ----------------
        var postings = await _db.Transactions.AsNoTracking()
            .Where(t => t.CompanyId == companyId && !t.IsDeleted
                        && t.TransactionDate >= fromUtc && t.TransactionDate < toUtc
                        && (t.SourceAccountType == AccountType.Expense || t.DestAccountType == AccountType.Expense
                            || t.SourceAccountType == AccountType.Income || t.DestAccountType == AccountType.Income))
            .Select(t => new
            {
                t.TransactionDate, t.TransactionType, t.Amount, t.Currency, t.CounterAmount, t.CounterCurrency,
                t.SourceAccountType, t.SourceAccountId, t.DestAccountType, t.DestAccountId
            })
            .ToListAsync();

        var income = new Dictionary<Guid, (decimal Amount, int Count)>();
        var expense = new Dictionary<Guid, (decimal Amount, int Count)>();
        foreach (var t in postings)
        {
            // The named source takes the posting's own type; the destination takes the other.
            var destSide = t.TransactionType == TransactionType.Debit ? TransactionType.Credit : TransactionType.Debit;
            Leg(t.SourceAccountType, t.SourceAccountId, t.TransactionType, t.Amount, t.Currency);
            Leg(t.DestAccountType, t.DestAccountId, destSide, t.CounterAmount ?? t.Amount, t.CounterCurrency ?? t.Currency);

            void Leg(AccountType type, Guid id, TransactionType side, decimal amount, Currency cur)
            {
                if (type != AccountType.Expense && type != AccountType.Income) return;
                var value = cur == home ? amount : rates.ToHome(amount, cur, t.TransactionDate);
                if (value is null) return;
                if (type == AccountType.Expense)
                {
                    var cost = side == TransactionType.Debit ? value.Value : -value.Value;
                    expense.TryGetValue(id, out var e);
                    expense[id] = (e.Amount + cost, e.Count + 1);
                    Trend(t.TransactionDate, -cost);
                }
                else
                {
                    var earned = side == TransactionType.Credit ? value.Value : -value.Value;
                    income.TryGetValue(id, out var i);
                    income[id] = (i.Amount + earned, i.Count + 1);
                    Trend(t.TransactionDate, earned);
                }
            }
        }

        // ---------------- Spread on cross-currency postings ----------------
        // Each side moves the bureau's worth: a debit adds (cash in, or a client owed less), a
        // credit takes away. Valued at mid when posted, the two sides of a same-currency posting
        // cancel; a cross-currency one leaves the spread the counter rate earned (or gave away).
        // Exchange legs and float transfers are single-account postings, so they never count here.
        var crossCurrency = await _db.Transactions.AsNoTracking()
            .Where(t => t.CompanyId == companyId && !t.IsDeleted
                        && t.TransactionDate >= fromUtc && t.TransactionDate < toUtc
                        && t.CounterCurrency != null && t.CounterAmount != null && t.CounterCurrency != t.Currency
                        && t.SourceAccountType != AccountType.Expense && t.DestAccountType != AccountType.Expense
                        && t.SourceAccountType != AccountType.Income && t.DestAccountType != AccountType.Income)
            .Select(t => new { t.TransactionDate, t.TransactionType, t.Amount, t.Currency, t.CounterAmount, t.CounterCurrency })
            .ToListAsync();
        var spread = new SortedDictionary<string, (decimal Amount, int Count)>();
        foreach (var t in crossCurrency)
        {
            var sourceValue = rates.ToHome(t.Amount, t.Currency, t.TransactionDate);
            var destValue = rates.ToHome(t.CounterAmount!.Value, t.CounterCurrency!.Value, t.TransactionDate);
            if (sourceValue is null || destValue is null) continue;
            var sign = t.TransactionType == TransactionType.Debit ? 1m : -1m;   // source side; the destination takes the other
            var gain = sign * sourceValue.Value - sign * destValue.Value;
            var a = t.Currency.ToString(); var b2 = t.CounterCurrency.Value.ToString();
            var key = string.CompareOrdinal(a, b2) < 0 ? $"{a}/{b2} postings" : $"{b2}/{a} postings";
            spread.TryGetValue(key, out var v);
            spread[key] = (v.Amount + gain, v.Count + 1);
            Trend(t.TransactionDate, gain);
        }
        var spreadLines = spread.Select(kv => new ProfitLossLineDto(kv.Key, Round(kv.Value.Amount), kv.Value.Count)).ToList();

        var expenseIds = expense.Keys.ToList();
        var incomeIds = income.Keys.ToList();
        var expenseNames = await _db.ExpenseCategories.IgnoreQueryFilters().AsNoTracking()
            .Where(c => expenseIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);
        var incomeNames = await _db.IncomeAccounts.IgnoreQueryFilters().AsNoTracking()
            .Where(c => incomeIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name);

        var incomeLines = income
            .Select(kv => new ProfitLossLineDto(incomeNames.GetValueOrDefault(kv.Key) ?? "Income", Round(kv.Value.Amount), kv.Value.Count))
            .Where(l => l.Amount != 0 || l.Count > 0)
            .OrderByDescending(l => l.Amount).ToList();
        var expenseLines = expense
            .Select(kv => new ProfitLossLineDto(expenseNames.GetValueOrDefault(kv.Key) ?? "Expense", Round(kv.Value.Amount), kv.Value.Count))
            .Where(l => l.Amount != 0 || l.Count > 0)
            .OrderByDescending(l => l.Amount).ToList();

        var totalExchange = exchangeLines.Sum(l => l.Amount);
        var totalIncome = incomeLines.Sum(l => l.Amount);
        var totalExpenses = expenseLines.Sum(l => l.Amount);
        var totalSpread = spreadLines.Sum(l => l.Amount);
        var revenue = totalExchange + totalSpread + totalIncome;
        var operating = revenue - totalExpenses;

        // ---------------- Revaluation ----------------
        var revaluation = await RevalueAsync(companyId, home, fromLocal, toLocal, rates, notes);
        decimal? including = revaluation.PeriodChange is { } change ? operating + change : null;

        // ---------------- Check ----------------
        var check = await CheckAsync(companyId, home);

        foreach (var c in rates.Approximated)
            notes.Add($"{c} amounts dated before the first {c} rate was set were converted at that first rate.");
        foreach (var c in rates.Missing)
            notes.Add($"{c} amounts are left out: no {c} rate has ever been set. Set one under Exchange.");

        var dto = new ProfitLossReportDto(
            fromLocal, toLocal, home,
            exchangeLines, totalExchange,
            spreadLines, totalSpread,
            incomeLines, totalIncome, revenue,
            expenseLines, totalExpenses, operating,
            revaluation, including is null ? null : Round(including.Value),
            check, notes, TrendPoints(), byMonth);
        return new ApiResponse<ProfitLossReportDto>(true, "Success", dto);

        // Every day (or month) of the period, zero where nothing happened.
        List<ProfitTrendPointDto> TrendPoints()
        {
            var points = new List<ProfitTrendPointDto>();
            var d = byMonth ? new DateTime(fromLocal.Year, fromLocal.Month, 1) : fromLocal;
            while (d <= toLocal)
            {
                points.Add(new ProfitTrendPointDto(d, Round(trend.GetValueOrDefault(d))));
                d = byMonth ? d.AddMonths(1) : d.AddDays(1);
            }
            return points;
        }
    }

    private async Task<RevaluationDto> RevalueAsync(Guid companyId, Currency home, DateTime fromLocal, DateTime toLocal, RateBook rates, List<string> notes)
    {
        var today = BureauClock.TodayLocal;
        var openDay = fromLocal.AddDays(-1);
        var snaps = await _db.PositionSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && !s.IsDeleted && s.Date <= toLocal)
            .OrderBy(s => s.Date).ThenBy(s => s.UpdatedAt)
            .ToListAsync();
        var firstDay = await _db.PositionSnapshots.AsNoTracking()
            .Where(s => s.CompanyId == companyId && !s.IsDeleted)
            .OrderBy(s => s.Date).Select(s => (DateTime?)s.Date).FirstOrDefaultAsync();

        // The live float is the closing position when the period runs to today.
        var live = new Dictionary<Currency, (decimal Qty, decimal Cost)>();
        if (toLocal >= today)
        {
            var f = await _db.ExchangeFloats.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId);
            if (f != null && home != Currency.USD) live[Currency.USD] = (f.UsdBalance, f.UsdTotalCost);
            foreach (var b in await _db.ExchangeFloatBalances.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync())
                if (b.Currency != home) live[b.Currency] = (b.Balance, b.TotalCost);
        }

        (decimal Qty, decimal Cost) At(Currency cur, DateTime day)
        {
            var s = snaps.LastOrDefault(x => x.Currency == cur && x.Date <= day);
            return s == null ? (0m, 0m) : (s.Quantity, s.TotalCost);
        }

        var officials = await _db.OfficialRates.AsNoTracking()
            .Where(o => o.CompanyId == companyId && !o.IsDeleted && (o.Date == toLocal || o.Date == openDay))
            .OrderBy(o => o.UpdatedAt).ToListAsync();
        (decimal? Rate, string Source) RateOn(Currency cur, DateTime day)
        {
            var o = officials.LastOrDefault(x => x.Currency == cur && x.Date == day);
            if (o != null) return (o.Rate, "Official rate");
            return (rates.MidAt(cur, BureauClock.DayStartUtc(day.AddDays(1)).AddTicks(-1)), "Bureau mid");
        }

        var currencies = snaps.Select(s => s.Currency).Concat(live.Keys).Where(c => c != home).Distinct().OrderBy(c => c).ToList();
        var openingKnown = firstDay.HasValue && firstDay.Value <= openDay;
        var lines = new List<RevaluationLineDto>();
        foreach (var cur in currencies)
        {
            var (qty, cost) = live.TryGetValue(cur, out var l) ? l : At(cur, toLocal);
            var (rate, source) = RateOn(cur, toLocal);
            if (rate is null)
            {
                if (qty != 0) notes.Add($"{cur} stock is not revalued: no {cur} rate has ever been set.");
                continue;
            }
            var market = qty * rate.Value;
            var unrealised = market - cost;
            decimal? opening = null, change = null;
            if (openingKnown)
            {
                var (oq, oc) = At(cur, openDay);
                var (orate, _) = RateOn(cur, openDay);
                if (orate is { } or1)
                {
                    opening = Round(oq * or1 - oc);
                    change = Round(unrealised) - opening;
                }
            }
            if (qty == 0 && (opening ?? 0) == 0 && (change ?? 0) == 0) continue;
            lines.Add(new RevaluationLineDto(cur, qty, qty == 0 ? 0 : Math.Round(cost / qty, 4), rate.Value, source,
                Round(market), Round(unrealised), opening, change));
        }

        var closing = lines.Sum(x => x.Unrealised);
        if (!openingKnown)
        {
            var since = firstDay.HasValue ? firstDay.Value.ToString("d MMM yyyy") : "the first exchange";
            return new RevaluationDto(false,
                $"The foreign stock held at the start of this period is not on record (daily positions are kept from {since}). The unrealised gain below is the position at the end of the period, not this period's share of it.",
                closing, null, lines);
        }
        return new RevaluationDto(true, null, closing, lines.Sum(x => x.Change ?? 0), lines);
    }

    /// <summary>
    /// The float's stored unsettled profit must equal all realised profit ever booked on
    /// completed trades less what was settled out. A gap means profit was booked that the
    /// trades don't support (the old buy-side double count did exactly that).
    /// </summary>
    private async Task<ProfitCheckDto> CheckAsync(Guid companyId, Currency home)
    {
        var f = await _db.ExchangeFloats.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId);
        if (f == null) return new ProfitCheckDto(true, 0, 0, 0, "No exchange float yet.");
        var booked = await _db.ExchangeTransactions.AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted && e.Status == "Completed" && e.ProfitCurrency == home)
            .SumAsync(e => e.Profit);
        var settled = await _db.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.MovementType == FloatMovementType.ProfitSettlement && m.Currency == home)
            .SumAsync(m => -m.Amount);
        var expected = booked - settled;
        var diff = Round(f.KesProfit - expected);
        if (diff == 0)
            return new ProfitCheckDto(true, f.KesProfit, expected, 0,
                "Unsettled profit agrees with the trades and settlements.");
        return new ProfitCheckDto(false, f.KesProfit, expected, diff,
            $"Unsettled profit is {home} {f.KesProfit:N2}, but the trades less settlements add up to {home} {expected:N2} (difference {home} {diff:N2}). Don't settle profit until this is fixed: an old version booked profit on buys too, and the super admin's exchange-profit correction removes it.");
    }

    /// <summary>The official rates entered for a day.</summary>
    public async Task<ApiResponse<List<OfficialRateDto>>> GetOfficialRatesAsync(Guid companyId, DateTime dayLocal)
    {
        var day = dayLocal.Date;
        var rows = await _db.OfficialRates.AsNoTracking()
            .Where(o => o.CompanyId == companyId && !o.IsDeleted && o.Date == day)
            .OrderBy(o => o.UpdatedAt).ToListAsync();
        var list = rows.GroupBy(o => o.Currency).Select(g => g.Last())
            .OrderBy(o => o.Currency).Select(o => new OfficialRateDto(o.Date, o.Currency, o.Rate)).ToList();
        return new ApiResponse<List<OfficialRateDto>>(true, "Success", list);
    }

    /// <summary>Set (or with rate 0, remove) a day's official rate for one currency.</summary>
    public async Task<ApiResponse<OfficialRateDto>> SetOfficialRateAsync(Guid companyId, Guid userId, SetOfficialRateDto dto)
    {
        var home = await _db.BaseCurrencyAsync(companyId);
        var day = dto.Date.Date;
        if (!Enum.IsDefined(dto.Currency))
            return new ApiResponse<OfficialRateDto>(false, "Unknown currency", null);
        if (dto.Currency == home)
            return new ApiResponse<OfficialRateDto>(false, $"{home} is the home currency: it has no rate", null);
        if (day > BureauClock.TodayLocal)
            return new ApiResponse<OfficialRateDto>(false, "An official rate can't be set for a future day", null);
        if (day < BureauClock.TodayLocal.AddYears(-10))
            return new ApiResponse<OfficialRateDto>(false, "That day is more than ten years ago", null);
        if (dto.Rate < 0 || dto.Rate > 1_000_000m)
            return new ApiResponse<OfficialRateDto>(false, "Enter a rate between 0 and 1,000,000", null);

        var existing = await _db.OfficialRates
            .Where(o => o.CompanyId == companyId && !o.IsDeleted && o.Currency == dto.Currency && o.Date == day)
            .ToListAsync();
        foreach (var o in existing) o.IsDeleted = true;
        if (dto.Rate > 0)
            _db.OfficialRates.Add(new OfficialRate
            {
                CompanyId = companyId, Date = day, Currency = dto.Currency,
                Rate = Math.Round(dto.Rate, 6, MidpointRounding.AwayFromZero), SetByUserId = userId,
            });
        await _db.SaveChangesAsync();
        return new ApiResponse<OfficialRateDto>(true, dto.Rate > 0 ? "Official rate saved" : "Official rate removed",
            new OfficialRateDto(day, dto.Currency, dto.Rate));
    }

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private sealed record Trade(string Code, DateTime Date, decimal Profit, Currency ProfitCurrency, Currency Given, Currency Received);

    /// <summary>The bureau's own rates over time: mid (buy + sell) / 2 in force at a moment.</summary>
    private sealed class RateBook
    {
        private readonly List<ExchangeRate> _rates;
        private readonly Currency _home;
        public SortedSet<string> Approximated { get; } = new();
        public SortedSet<string> Missing { get; } = new();

        public RateBook(List<ExchangeRate> rates, Currency home) { _rates = rates; _home = home; }

        public decimal? MidAt(Currency cur, DateTime utc)
        {
            if (cur == _home) return 1m;
            var mine = _rates.Where(r => r.ForeignCurrency == cur).ToList();
            if (mine.Count == 0) { Missing.Add(cur.ToString()); return null; }
            var r = mine.LastOrDefault(x => x.EffectiveFrom <= utc);
            if (r == null) { Approximated.Add(cur.ToString()); r = mine[0]; }
            return (r.BuyRate + r.SellRate) / 2m;
        }

        public decimal? ToHome(decimal amount, Currency cur, DateTime utc) =>
            MidAt(cur, utc) is { } mid ? amount * mid : null;
    }
}
