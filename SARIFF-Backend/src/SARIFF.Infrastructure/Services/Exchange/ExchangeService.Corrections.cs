using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// One-off super-admin corrections of older exchanges (legacy buy profit, client-account exchanges).
/// Split out of ExchangeService.Trades.cs (audit L19: files over 800 lines); no behaviour change.
/// </summary>
public partial class ExchangeService
{
    public async Task<ApiResponse<List<LegacyProfitCorrectionDto>>> CorrectLegacyBuyProfitAsync(Guid? companyId, bool apply)
    {
        // Since the average-cost fix a buy always books exactly 0, so any COMPLETED buy
        // with profit is a legacy row. Voided rows are skipped: their profit was already
        // taken back off the float when they were voided. Old SELLS keep their
        // (sell − buy) × quantity figure — close to average-cost profit when stock is
        // bought at the board rate, and there's no stored purchase cost to do better.
        var legacy = await _context.ExchangeTransactions
            .Where(e => !e.IsDeleted && e.Status == "Completed" && e.Profit != 0
                        && e.Direction == ExchangeDirection.ForeignToKes
                        && (companyId == null || e.CompanyId == companyId))
            .ToListAsync();

        var report = new List<LegacyProfitCorrectionDto>();
        foreach (var group in legacy.GroupBy(e => e.CompanyId))
        {
            var float_ = await _context.ExchangeFloats.FirstOrDefaultAsync(f => f.CompanyId == group.Key);
            var name = await _context.Companies.Where(c => c.Id == group.Key).Select(c => c.Name).FirstOrDefaultAsync() ?? "?";
            var removedBase = group.Where(e => e.ProfitCurrency != Currency.USD).Sum(e => e.Profit);
            var removedUsd = group.Where(e => e.ProfitCurrency == Currency.USD).Sum(e => e.Profit);
            var before = float_?.KesProfit ?? 0m;
            var after = before - removedBase;

            string? warning = null;
            if (float_ == null) warning = "No float record; exchanges corrected, nothing to adjust.";
            else if (after < 0)
                warning = $"Profit goes negative ({after:N2}): about {-after:N2} of double-counted profit was already settled out. Review the settlements.";
            if (removedUsd != 0)
                warning = (warning == null ? "" : warning + " ") + $"Also removes USD profit {removedUsd:N2}.";

            report.Add(new LegacyProfitCorrectionDto(group.Key, name, group.Count(), removedBase, before, after, warning));

            if (!apply) continue;
            foreach (var e in group)
            {
                e.Notes = $"{e.Notes} [Profit {e.Profit:N2} removed {BureauClock.TodayLocal:yyyy-MM-dd}: buys book no profit under average cost]".Trim();
                e.Profit = 0;
                e.UpdatedAt = DateTime.UtcNow;
            }
            if (float_ != null)
            {
                float_.KesProfit = after;
                float_.UsdProfit -= removedUsd;
                float_.UpdatedAt = DateTime.UtcNow;
            }
        }

        if (apply && report.Count > 0)
        {
            await _context.SaveChangesAsync();
            await _systemLog.LogInfoAsync("ExchangeService",
                $"Legacy exchange profit corrected for {report.Count} bureau(s), {report.Sum(r => r.BuyExchangesCorrected)} buys.");
        }

        return new ApiResponse<List<LegacyProfitCorrectionDto>>(true,
            apply ? "Correction applied" : "Dry run — nothing written. Call again with apply=true to write it.", report);
    }

    /// <summary>
    /// One-off (16 Dec 2026): client-account exchanges made before the fix also moved the float,
    /// so the bureau's currency was on the books twice (in the till and in the float). For each
    /// completed one that did and was not corrected yet: undo its float movement exactly as a
    /// void would, and re-book its profit as the spread against the mid rate in force that day.
    /// The client's balances and statement lines are untouched: they were right.
    /// Dry run unless apply is true.
    /// </summary>
    public async Task<ApiResponse<List<AccountExchangeCorrectionDto>>> CorrectAccountExchangesAsync(Guid? companyId, bool apply, Guid userId)
    {
        var candidates = await _context.ExchangeTransactions
            .Where(e => !e.IsDeleted && e.Status == "Completed" && e.ExchangeType == ExchangeType.FromAccount
                        && (companyId == null || e.CompanyId == companyId))
            .OrderBy(e => e.TransactionDate)
            .ToListAsync();
        var codes = candidates.Select(e => e.Code).ToList();
        var moved = await _context.FloatMovements
            .Where(m => m.Reference != null && codes.Contains(m.Reference)
                        && (m.MovementType == FloatMovementType.ExchangeIn || m.MovementType == FloatMovementType.ExchangeOut))
            .Select(m => new { m.CompanyId, m.Reference }).Distinct().ToListAsync();
        var fixedAlready = await _context.FloatMovements
            .Where(m => m.Reference != null && m.Reference.StartsWith("FIX-"))
            .Select(m => new { m.CompanyId, Code = m.Reference!.Substring(4) }).Distinct().ToListAsync();
        var todo = candidates
            .Where(e => moved.Any(m => m.CompanyId == e.CompanyId && m.Reference == e.Code)
                        && !fixedAlready.Any(x => x.CompanyId == e.CompanyId && x.Code == e.Code))
            .ToList();
        // Client-account exchanges that no longer move the float (made since 16 Dec, or already
        // corrected) but whose profit was still added to the float's settleable profit, so Settle
        // Profit could pay it out of float cash. Their profit comes out of it; nothing else moves.
        var profitOnly = candidates.Where(e => e.ProfitInFloat && !todo.Contains(e)).ToList();

        var report = new List<AccountExchangeCorrectionDto>();
        foreach (var co in todo.Select(e => e.CompanyId).Concat(profitOnly.Select(e => e.CompanyId)).Distinct())
        {
            var group = todo.Where(e => e.CompanyId == co).ToList();
            var profitGroup = profitOnly.Where(e => e.CompanyId == co).ToList();
            var baseCur = await _context.BaseCurrencyAsync(co);
            var float_ = await _context.ExchangeFloats.FirstOrDefaultAsync(f => f.CompanyId == co);
            var name = await _context.Companies.Where(c => c.Id == co).Select(c => c.Name).FirstOrDefaultAsync() ?? "?";
            var rates = await _context.ExchangeRates.Where(r => r.CompanyId == co && !r.IsDeleted).OrderBy(r => r.EffectiveFrom).ToListAsync();
            if (float_ == null)
            {
                report.Add(new AccountExchangeCorrectionDto(co, name, 0, new(), 0, 0, 0, "", "No float record: nothing to undo.", 0));
                continue;
            }

            var homeBefore = float_.KesBalance;
            var stockBefore = new Dictionary<Currency, decimal>();
            var profitBefore = group.Sum(e => e.Profit);
            decimal profitAfter = 0;
            var warnings = new List<string>();
            foreach (var e in group)
            {
                var foreign = e.CurrencyGiven == baseCur ? e.CurrencyReceived : e.CurrencyGiven;
                var other = IsOtherCurrency(foreign, baseCur) ? await GetOrCreateOtherFloatAsync(co, foreign) : null;
                if (!stockBefore.ContainsKey(foreign)) stockBefore[foreign] = FloatBalance(float_, other, foreign, baseCur);

                var mine = rates.Where(r => r.ForeignCurrency == foreign).ToList();
                var rate = mine.LastOrDefault(r => r.EffectiveFrom <= e.TransactionDate) ?? mine.FirstOrDefault();
                if (rate == null) { warnings.Add($"{e.Code}: no {foreign} rate on record, skipped."); continue; }
                var mid = (rate.BuyRate + rate.SellRate) / 2m;
                decimal Value(decimal amount, Currency c) => c == baseCur ? amount : amount * mid;
                var newProfit = Math.Round(Value(e.AmountGiven, e.CurrencyGiven) - Value(e.AmountReceived, e.CurrencyReceived), 2, MidpointRounding.AwayFromZero);
                profitAfter += newProfit;

                var givenBefore = FloatBalance(float_, other, e.CurrencyGiven, baseCur);
                var receivedBefore = FloatBalance(float_, other, e.CurrencyReceived, baseCur);
                if (e.CurrencyGiven != baseCur)
                {
                    RemoveForeignAtCost(float_, other, foreign, e.AmountGiven, e.AmountReceived);   // at that buy's cost (F10)
                    float_.KesBalance += e.AmountReceived;
                }
                else
                {
                    float_.KesBalance -= e.AmountGiven;
                    AddForeign(float_, other, foreign, e.AmountReceived, Math.Max(0m, e.AmountGiven - e.Profit));
                }
                _context.FloatMovements.Add(new FloatMovement
                {
                    CompanyId = co, ExchangeFloatId = float_.Id, MovementDate = DateTime.UtcNow,
                    MovementType = FloatMovementType.Adjustment, Currency = e.CurrencyGiven, Amount = -e.AmountGiven,
                    BalanceBefore = givenBefore, BalanceAfter = FloatBalance(float_, other, e.CurrencyGiven, baseCur),
                    Reference = $"FIX-{e.Code}", Notes = $"Correction: client-account exchange {e.Code} no longer moves the float",
                    CreatedByUserId = userId
                });
                _context.FloatMovements.Add(new FloatMovement
                {
                    CompanyId = co, ExchangeFloatId = float_.Id, MovementDate = DateTime.UtcNow,
                    MovementType = FloatMovementType.Adjustment, Currency = e.CurrencyReceived, Amount = e.AmountReceived,
                    BalanceBefore = receivedBefore, BalanceAfter = FloatBalance(float_, other, e.CurrencyReceived, baseCur),
                    Reference = $"FIX-{e.Code}", Notes = $"Correction: client-account exchange {e.Code} no longer moves the float",
                    CreatedByUserId = userId
                });
                if (e.ProfitInFloat) float_.KesProfit -= e.Profit;
                e.ProfitInFloat = false;
                e.Notes = $"{e.Notes} [Corrected {BureauClock.TodayLocal:yyyy-MM-dd}: no longer moves the float; profit {e.Profit:N2} → {newProfit:N2}, the spread against mid {mid:0.####}]".Trim();
                e.Profit = newProfit;
                e.UpdatedAt = DateTime.UtcNow;
            }

            // Settleable profit that never reached the float.
            var profitRemoved = 0m;
            foreach (var e in profitGroup)
            {
                if (e.ProfitCurrency == Currency.USD) float_.UsdProfit -= e.Profit;
                else float_.KesProfit -= e.Profit;
                profitRemoved += e.Profit;
                e.ProfitInFloat = false;
                e.UpdatedAt = DateTime.UtcNow;
            }
            if (float_.KesProfit < 0)
                warnings.Add($"The float's unsettled profit goes below zero ({float_.KesProfit:N2}): client-account profit was already settled out of float cash. Review the settlements.");

            var stockChange = new List<string>();
            foreach (var (cur, before) in stockBefore)
            {
                var other = IsOtherCurrency(cur, baseCur) ? await GetOrCreateOtherFloatAsync(co, cur) : null;
                var after = FloatBalance(float_, other, cur, baseCur);
                stockChange.Add($"{cur} {before:N2} → {after:N2}");
                if (after < 0) warnings.Add($"The float's {cur} goes below zero ({after:N2}): that currency was already sold or withdrawn. Count the {cur} drawer and adjust.");
            }
            if (float_.KesBalance < 0) warnings.Add($"The float's {baseCur} goes below zero ({float_.KesBalance:N2}). Count the drawer and adjust.");
            float_.UpdatedAt = DateTime.UtcNow;

            report.Add(new AccountExchangeCorrectionDto(co, name, group.Count, group.Select(e => e.Code).ToList(),
                profitBefore, profitAfter, float_.KesBalance - homeBefore, string.Join(", ", stockChange),
                warnings.Count == 0 ? null : string.Join(" ", warnings), profitRemoved));
        }

        if (apply && report.Any(r => r.ExchangesCorrected > 0 || r.SettleableProfitRemoved != 0))
        {
            await _context.SaveChangesAsync();
            await _systemLog.LogInfoAsync("ExchangeService",
                $"Client-account exchanges taken out of the float for {report.Count} bureau(s), {report.Sum(r => r.ExchangesCorrected)} exchanges.");
        }
        else
        {
            _context.ChangeTracker.Clear();   // a dry run changes nothing
        }

        return new ApiResponse<List<AccountExchangeCorrectionDto>>(true,
            apply ? "Correction applied" : "Dry run — nothing written. Apply it to write the correction.", report);
    }
}
