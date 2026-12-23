using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

public partial class ExchangeService
{
    /// <summary>
    /// Get today's daily summary — builds it from live data if not closed.
    /// Morning: shows opening float + today's exchanges.
    /// Evening: shows full day summary before closing.
    /// </summary>
    public async Task<ApiResponse<DailySummaryDto>> GetTodaySummaryAsync(Guid companyId)
    {
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var today = BureauClock.TodayLocal;            // the summary's date: the bureau's calendar day
        var todayStartUtc = BureauClock.TodayStartUtc;  // ...which starts at this UTC instant

        // Check if there's an existing summary for today
        var existing = await _context.DailyExchangeSummaries
            .FirstOrDefaultAsync(d => d.CompanyId == companyId && d.Date == today && !d.IsDeleted);

        // A CLOSED day is a stored record. An open one is always built live: once the opening
        // count was recorded the stored row used to be returned as it was, so the summary
        // showed 0 exchanges and the morning's float until the day was closed.
        if (existing is { IsClosed: true })
            return new ApiResponse<DailySummaryDto>(true, "Success",
                await WithDayExtrasAsync(companyId, MapToDailySummaryDto(existing, await DayCurrencyRowsAsync(existing.Id), baseCur), existing.ClosedAt, recordedOpening: true));

        // Build live summary from today's exchanges
        var float_ = await GetOrCreateFloatAsync(companyId);
        var moved = await MovedSinceAsync(companyId, todayStartUtc);
        var openingRows = existing != null ? await DayCurrencyRowsAsync(existing.Id) : null;
        var todayExchanges = await _context.ExchangeTransactions.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.TransactionDate >= todayStartUtc
                        && e.Status == "Completed" && !e.IsDeleted
                        // The float sheet counts what crossed the counter: client-account exchanges
                        // don't move the float since 16 Dec 2026, so they'd break the sheet's sums.
                        && e.ExchangeType == ExchangeType.Cash)
            .ToListAsync();

        var totalTransactions = await _context.Transactions
            .CountAsync(t => t.CompanyId == companyId && t.TransactionDate >= todayStartUtc && !t.IsDeleted);

        var dto = new DailySummaryDto(
            Date: today,
            TotalTransactions: totalTransactions,
            ExchangeCount: todayExchanges.Count,
            KesVolumeIn: todayExchanges.Where(e => e.CurrencyGiven == baseCur).Sum(e => e.AmountGiven),
            KesVolumeOut: todayExchanges.Where(e => e.CurrencyReceived == baseCur).Sum(e => e.AmountReceived),
            UsdVolumeIn: todayExchanges.Where(e => e.CurrencyGiven == Currency.USD).Sum(e => e.AmountGiven),
            UsdVolumeOut: todayExchanges.Where(e => e.CurrencyReceived == Currency.USD).Sum(e => e.AmountReceived),
            KesProfit: todayExchanges.Where(e => e.ProfitCurrency == baseCur).Sum(e => e.Profit),
            UsdProfit: todayExchanges.Where(e => e.ProfitCurrency == Currency.USD).Sum(e => e.Profit),
            // The recorded count when there is one; otherwise the float as it stood when the
            // day began. (It used to show the last count ever recorded, even from days ago,
            // or else the balance right now, which made opening equal closing.)
            OpeningKes: existing?.OpeningKes ?? float_.KesBalance - moved.GetValueOrDefault(baseCur),
            OpeningUsd: existing?.OpeningUsd ?? float_.UsdBalance - moved.GetValueOrDefault(Currency.USD),
            ClosingKes: float_.KesBalance,
            ClosingUsd: float_.UsdBalance,
            KesVariance: null,
            UsdVariance: null,
            IsClosed: false,
            OtherCurrencies: await LiveOtherCurrencyDayAsync(companyId, todayExchanges, openingRows, moved),
            BaseCurrency: baseCur
        );

        return new ApiResponse<DailySummaryDto>(true, "Success", await WithDayExtrasAsync(companyId, dto, null, recordedOpening: existing != null));
    }

    /// <summary>
    /// Record opening float — cashier physically counts KES/USD at start of day.
    /// Stores the opening snapshot and checks for variance against system balance.
    /// </summary>
    /// <summary>What moved in the float, per currency, since an instant (in +, out −).</summary>
    private async Task<Dictionary<Currency, decimal>> MovedSinceAsync(Guid companyId, DateTime sinceUtc) =>
        (await _context.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && !m.IsDeleted && m.MovementDate >= sinceUtc)
            .GroupBy(m => m.Currency)
            .Select(g => new { Currency = g.Key, Sum = g.Sum(m => m.Amount) })
            .ToListAsync())
        .ToDictionary(x => x.Currency, x => x.Sum);

    /// <summary>A physical count is never negative, in any currency; notes have a limit.</summary>
    private static string? CountProblem(decimal home, decimal usd, List<CurrencyCountDto>? others, string? notes)
    {
        if (home < 0 || usd < 0 || (others?.Any(c => c.Count < 0) ?? false)) return "Counts cannot be negative";
        if (others?.Any(c => !Enum.IsDefined(typeof(Currency), c.Currency)) ?? false) return "Unsupported currency";
        return ValidationHelper.ValidateText(notes, "Notes", 2000).Error;
    }

    public async Task<ApiResponse<DailySummaryDto>> RecordOpeningFloatAsync(Guid companyId, Guid userId, OpeningFloatDto dto)
    {
        if (CountProblem(dto.KesCount, dto.UsdCount, dto.OtherCounts, dto.Notes) is { } problem)
            return new ApiResponse<DailySummaryDto>(false, problem, null);
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var today = BureauClock.TodayLocal;            // the summary's date: the bureau's calendar day
        // The float row first, then the day's sheet: the same order as the close (no deadlock).
        await using var openTx = _context.Database.CurrentTransaction == null ? await _context.Database.BeginTransactionAsync() : null;
        var float_ = await GetOrCreateFloatAsync(companyId);
        await LockFloatAsync(float_);

        // Check if already recorded today
        var existing = await _context.DailyExchangeSummaries
            .FirstOrDefaultAsync(d => d.CompanyId == companyId && d.Date == today && !d.IsDeleted);

        if (existing != null)
            return new ApiResponse<DailySummaryDto>(false, "Opening float already recorded for today",
                MapToDailySummaryDto(existing, await DayCurrencyRowsAsync(existing.Id), baseCur));

        // Record the opening physical count
        float_.LastOpeningDate = today;
        float_.LastOpeningKes = dto.KesCount;
        float_.LastOpeningUsd = dto.UsdCount;
        float_.UpdatedAt = DateTime.UtcNow;

        // Create daily summary with opening values
        var summary = new DailyExchangeSummary
        {
            CompanyId = companyId,
            Date = today,
            OpeningKes = dto.KesCount,
            OpeningUsd = dto.UsdCount,
            ClosingKes = float_.KesBalance,
            ClosingUsd = float_.UsdBalance,
            Notes = dto.Notes,
            IsClosed = false
        };

        _context.DailyExchangeSummaries.Add(summary);

        // UGX, EUR, ... opening counts (one row per currency)
        var openingRows = new List<DailyExchangeCurrencySummary>();
        foreach (var count in (dto.OtherCounts ?? new List<CurrencyCountDto>())
                     .Where(c => c.Currency != baseCur && c.Currency != Currency.USD)
                     .GroupBy(c => c.Currency).Select(g => g.Last()))
        {
            var holding = await _context.ExchangeFloatBalances
                .FirstOrDefaultAsync(b => b.CompanyId == companyId && b.Currency == count.Currency);
            var row = new DailyExchangeCurrencySummary
            {
                CompanyId = companyId,
                DailyExchangeSummaryId = summary.Id,
                Date = today,
                Currency = count.Currency,
                Opening = count.Count,
                Closing = holding?.Balance ?? 0
            };
            _context.DailyExchangeCurrencySummaries.Add(row);
            openingRows.Add(row);
        }

        await _context.SaveChangesAsync();
        if (openTx != null) await openTx.CommitAsync();

        var opened = await WithDayExtrasAsync(companyId, MapToDailySummaryDto(summary, openingRows, baseCur), null, recordedOpening: true);
        var off = new List<string>();
        if (opened.OpeningKesVariance is { } kv && kv != 0) off.Add($"{CurrencyInfo.Code(baseCur)} {kv:+#,0.00;-#,0.00}");
        if (opened.OpeningUsdVariance is { } uv && uv != 0) off.Add($"USD {uv:+#,0.00;-#,0.00}");
        return new ApiResponse<DailySummaryDto>(true,
            off.Count == 0 ? "Opening float recorded" : $"Opening float recorded. The count differs from the float as the day began: {string.Join(", ", off)}.",
            opened);
    }

    /// <summary>
    /// Record closing float — cashier physically counts KES/USD at end of day.
    /// Calculates variance (physical count - system balance).
    /// Locks the day from further edits.
    /// </summary>
    public async Task<ApiResponse<DailySummaryDto>> RecordClosingFloatAsync(Guid companyId, Guid userId, ClosingFloatDto dto)
    {
        if (CountProblem(dto.KesCount, dto.UsdCount, dto.OtherCounts, dto.Notes) is { } problem)
            return new ApiResponse<DailySummaryDto>(false, problem, null);
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var today = BureauClock.TodayLocal;            // the summary's date: the bureau's calendar day
        var todayStartUtc = BureauClock.TodayStartUtc;  // ...which starts at this UTC instant

        // F3: the close holds the float row while it counts, so no trade can land between the
        // count and "closed" (a trade waiting on the row then sees the day closed).
        await using var closeTx = _context.Database.CurrentTransaction == null ? await _context.Database.BeginTransactionAsync() : null;
        await LockFloatAsync(await GetOrCreateFloatAsync(companyId));
        var moved = await MovedSinceAsync(companyId, todayStartUtc);

        var summary = await _context.DailyExchangeSummaries
            .FirstOrDefaultAsync(d => d.CompanyId == companyId && d.Date == today && !d.IsDeleted);

        if (summary == null)
        {
            // No opening recorded: the day opened on the float as it stood when the day began
            // (the balance now minus today's movements), not on the balance at closing time.
            var floatForOpening = await GetOrCreateFloatAsync(companyId);
            summary = new DailyExchangeSummary
            {
                CompanyId = companyId,
                Date = today,
                OpeningKes = floatForOpening.KesBalance - moved.GetValueOrDefault(baseCur),
                OpeningUsd = floatForOpening.UsdBalance - moved.GetValueOrDefault(Currency.USD),
                IsClosed = false
            };
            _context.DailyExchangeSummaries.Add(summary);
        }

        if (summary.IsClosed)
            return new ApiResponse<DailySummaryDto>(false, "Today's summary is already closed",
                MapToDailySummaryDto(summary, await DayCurrencyRowsAsync(summary.Id), baseCur));

        var float_ = await GetOrCreateFloatAsync(companyId);

        // Compute today's exchange volumes
        var todayExchanges = await _context.ExchangeTransactions
            .Where(e => e.CompanyId == companyId && e.TransactionDate >= todayStartUtc
                        && e.Status == "Completed" && !e.IsDeleted
                        // The float sheet counts what crossed the counter: client-account exchanges
                        // don't move the float since 16 Dec 2026, so they'd break the sheet's sums.
                        && e.ExchangeType == ExchangeType.Cash)
            .ToListAsync();

        summary.ExchangeCount = todayExchanges.Count;
        summary.KesVolumeIn = todayExchanges.Where(e => e.CurrencyGiven == baseCur).Sum(e => e.AmountGiven);
        summary.KesVolumeOut = todayExchanges.Where(e => e.CurrencyReceived == baseCur).Sum(e => e.AmountReceived);
        summary.UsdVolumeIn = todayExchanges.Where(e => e.CurrencyGiven == Currency.USD).Sum(e => e.AmountGiven);
        summary.UsdVolumeOut = todayExchanges.Where(e => e.CurrencyReceived == Currency.USD).Sum(e => e.AmountReceived);
        summary.KesProfit = todayExchanges.Where(e => e.ProfitCurrency == baseCur).Sum(e => e.Profit);
        summary.UsdProfit = todayExchanges.Where(e => e.ProfitCurrency == Currency.USD).Sum(e => e.Profit);

        // Closing = system balance
        summary.ClosingKes = float_.KesBalance;
        summary.ClosingUsd = float_.UsdBalance;

        // Physical count vs system → variance (positive = surplus, negative = shortage)
        summary.ActualKesCount = dto.KesCount;
        summary.ActualUsdCount = dto.UsdCount;
        summary.KesVariance = dto.KesCount - float_.KesBalance;
        summary.UsdVariance = dto.UsdCount - float_.UsdBalance;

        summary.Notes = dto.Notes;
        summary.IsClosed = true;
        summary.ClosedByUserId = userId;
        summary.ClosedAt = DateTime.UtcNow;
        summary.UpdatedAt = DateTime.UtcNow;

        // UGX, EUR, ...: closing = system balance, variance = physical count - system
        var counts = (dto.OtherCounts ?? new List<CurrencyCountDto>())
            .GroupBy(c => c.Currency).ToDictionary(g => g.Key, g => g.Last().Count);
        var rows = await DayCurrencyRowsAsync(summary.Id);
        var live = await LiveOtherCurrencyDayAsync(companyId, todayExchanges, rows, moved);
        var currencies = live.Select(l => l.Currency)
            .Concat(counts.Keys.Where(c => c != baseCur && c != Currency.USD))
            .Distinct().ToList();
        foreach (var cur in currencies)
        {
            var row = rows.FirstOrDefault(r => r.Currency == cur);
            if (row == null)
            {
                var holding = await _context.ExchangeFloatBalances
                    .FirstOrDefaultAsync(b => b.CompanyId == companyId && b.Currency == cur);
                row = new DailyExchangeCurrencySummary
                {
                    CompanyId = companyId,
                    DailyExchangeSummaryId = summary.Id,
                    Date = today,
                    Currency = cur,
                    Opening = (holding?.Balance ?? 0) - moved.GetValueOrDefault(cur)   // no opening count → the float at the start of the day
                };
                _context.DailyExchangeCurrencySummaries.Add(row);
                rows.Add(row);
            }
            var l = live.FirstOrDefault(x => x.Currency == cur);
            row.Closing = l?.Closing ?? 0;
            row.VolumeIn = l?.VolumeIn ?? 0;
            row.VolumeOut = l?.VolumeOut ?? 0;
            if (counts.TryGetValue(cur, out var counted))
            {
                row.ActualCount = counted;
                row.Variance = counted - row.Closing;
            }
            row.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();
        if (closeTx != null) await closeTx.CommitAsync();

        return new ApiResponse<DailySummaryDto>(true, "Day closed successfully",
            await WithDayExtrasAsync(companyId, MapToDailySummaryDto(summary, rows, baseCur), summary.ClosedAt, recordedOpening: true));
    }

    /// <summary>
    /// Get daily summaries for a date range.
    /// </summary>
    public async Task<ApiResponse<List<DailySummaryDto>>> GetDailySummariesAsync(Guid companyId, DateTime from, DateTime to)
    {
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var summaries = await _context.DailyExchangeSummaries
            .Where(d => d.CompanyId == companyId && d.Date >= from.Date && d.Date <= to.Date && !d.IsDeleted)
            .OrderByDescending(d => d.Date)
            .ToListAsync();

        var ids = summaries.Select(s => s.Id).ToList();
        var allRows = await _context.DailyExchangeCurrencySummaries
            .Where(r => ids.Contains(r.DailyExchangeSummaryId))
            .ToListAsync();

        // F4 (stress test 22 Dec 2026): each past day carries its transfers too (fundings, banking,
        // settlements), read in one query for the whole range. Without them 21 of 30 Nairobi days
        // showed money that "appeared" or "vanished"; only today's view had them.
        var rangeStart = BureauClock.DayStartUtc(from.Date);
        var rangeEnd = BureauClock.DayStartUtc(to.Date.AddDays(1));
        var moves = await _context.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && !m.IsDeleted && m.MovementDate >= rangeStart && m.MovementDate < rangeEnd)
            .Select(m => new { m.MovementDate, m.Currency, m.MovementType, m.Reference, Delta = m.BalanceAfter - m.BalanceBefore })
            .ToListAsync();
        var byDay = moves.GroupBy(m => BureauClock.ToLocal(m.MovementDate).Date).ToDictionary(g => g.Key, g => g.ToList());

        return new ApiResponse<List<DailySummaryDto>>(true, "Success",
            summaries.Select(s =>
            {
                var dto = MapToDailySummaryDto(s, allRows.Where(r => r.DailyExchangeSummaryId == s.Id).ToList(), baseCur);
                var dayMoves = byDay.TryGetValue(s.Date.Date, out var dm) ? dm : new();
                // A closed day counts what moved up to its close (as the close itself did).
                var counted = s.IsClosed && s.ClosedAt is { } at ? dayMoves.Where(m => m.MovementDate < at) : dayMoves;
                return dto with { Transfers = TransfersOf(counted.Select(m => (m.Currency, m.MovementType, m.Reference, m.Delta))) };
            }).ToList());
    }

    /// <summary>
    /// S5 and S6 for a day's sheet:
    ///  - what moved in or out of the float other than by trades, per currency (fundings, withdrawals,
    ///    settlements and corrections: the sheet used to count trades only, so it didn't add up on a
    ///    day the float was funded);
    ///  - the recorded opening count against the float as the day began: the float at the end of the
    ///    day's movements (now, or when it closed) less everything that moved that day.
    /// </summary>
    private async Task<DailySummaryDto> WithDayExtrasAsync(Guid companyId, DailySummaryDto d, DateTime? closedAtUtc, bool recordedOpening = false)
    {
        var dayStart = BureauClock.DayStartUtc(d.Date.Date);
        var dayEnd = closedAtUtc ?? BureauClock.DayStartUtc(d.Date.Date.AddDays(1));
        var moves = await _context.FloatMovements.AsNoTracking()
            .Where(m => m.CompanyId == companyId && !m.IsDeleted && m.MovementDate >= dayStart && m.MovementDate < dayEnd)
            .Select(m => new { m.Currency, m.MovementType, m.Reference, Delta = m.BalanceAfter - m.BalanceBefore })
            .ToListAsync();
        var transfers = TransfersOf(moves.Select(m => (m.Currency, m.MovementType, m.Reference, m.Delta)));
        decimal? homeOff = null, usdOff = null;
        if (recordedOpening)
        {
            var moved = moves.GroupBy(m => m.Currency).ToDictionary(g => g.Key, g => g.Sum(m => m.Delta));
            // ClosingKes/Usd is the float at the end of those movements (live: now; closed: at closing).
            homeOff = d.OpeningKes - (d.ClosingKes - moved.GetValueOrDefault(d.BaseCurrency));
            usdOff = d.OpeningUsd - (d.ClosingUsd - moved.GetValueOrDefault(Currency.USD));
        }
        return d with { Transfers = transfers, OpeningKesVariance = homeOff, OpeningUsdVariance = usdOff };
    }

    /// <summary>What moved in or out of the float other than by trades, per currency, for one day's movements.</summary>
    /// <remarks>
    /// A void and its trade on the SAME day cancel out, and that trade isn't on the sheet. A void of an
    /// earlier day's trade moves today's float with nothing else on the sheet to show for it, so it is
    /// shown here (S4, 23 Dec 2026: 20 of 90 day sheets didn't add up because every void was left out).
    /// </remarks>
    internal static List<FloatTransferDayDto> TransfersOf(IEnumerable<(Currency Currency, FloatMovementType Type, string? Reference, decimal Delta)> dayMoves)
    {
        static bool Trade(FloatMovementType t) => t is FloatMovementType.ExchangeIn or FloatMovementType.ExchangeOut;
        var moves = dayMoves.ToList();
        var tradedToday = moves.Where(m => Trade(m.Type) && m.Reference != null).Select(m => m.Reference!).ToHashSet();
        return moves
            .Where(m => !Trade(m.Type)
                        && !((m.Reference ?? "").StartsWith("VOID-") && tradedToday.Contains(m.Reference!["VOID-".Length..])))
            .GroupBy(m => m.Currency)
            .Select(g => new FloatTransferDayDto(g.Key, CurrencyInfo.Code(g.Key),
                g.Where(m => m.Delta > 0).Sum(m => m.Delta), -g.Where(m => m.Delta < 0).Sum(m => m.Delta)))
            .Where(t => t.In != 0 || t.Out != 0)
            .OrderBy(t => t.Currency)
            .ToList();
    }

    /// <summary>
    /// S4: the manager reopens today. The closing counts and variances are cleared (they no longer
    /// describe the day), and a note keeps when it was reopened and what had been counted.
    /// </summary>
    public async Task<ApiResponse<DailySummaryDto>> ReopenDayAsync(Guid companyId, Guid userId)
    {
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var today = BureauClock.TodayLocal;
        var summary = await _context.DailyExchangeSummaries
            .FirstOrDefaultAsync(d => d.CompanyId == companyId && d.Date == today && !d.IsDeleted);
        if (summary is not { IsClosed: true })
            return new ApiResponse<DailySummaryDto>(false, "Today isn't closed.", null);
        var counted = $"{CurrencyInfo.Code(baseCur)} {summary.ActualKesCount:N2}, USD {summary.ActualUsdCount:N2}";
        summary.Notes = $"{summary.Notes}{(string.IsNullOrWhiteSpace(summary.Notes) ? "" : " | ")}Reopened at {BureauClock.LocalNow:HH:mm} (had been closed at {(summary.ClosedAt is { } c ? BureauClock.ToLocal(c).ToString("HH:mm") : "?")} on a count of {counted}).";
        if (summary.Notes.Length > 2000) summary.Notes = summary.Notes[^2000..];
        summary.IsClosed = false;
        summary.ClosedAt = null;
        summary.ClosedByUserId = null;
        summary.ActualKesCount = summary.ActualUsdCount = null;
        summary.KesVariance = summary.UsdVariance = null;
        summary.UpdatedAt = DateTime.UtcNow;
        foreach (var r in await DayCurrencyRowsAsync(summary.Id)) { r.ActualCount = null; r.Variance = null; }
        await _context.SaveChangesAsync();
        return await GetTodaySummaryAsync(companyId) is { Success: true } live
            ? new ApiResponse<DailySummaryDto>(true, "Day reopened", live.Data)
            : new ApiResponse<DailySummaryDto>(true, "Day reopened", null);
    }
}
