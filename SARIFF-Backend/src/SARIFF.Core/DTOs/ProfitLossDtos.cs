using SARIFF.Core.Enums;

namespace SARIFF.Core.DTOs;

/// <summary>One line of the profit and loss: a currency's trades, an income account, an expense category.</summary>
public record ProfitLossLineDto(string Name, decimal Amount, int Count);

/// <summary>One foreign currency held in the exchange float, revalued at the period's end.</summary>
public record RevaluationLineDto(
    Currency Currency,
    decimal Quantity,
    decimal AverageCost,
    decimal Rate,
    string RateSource,            // "Official rate" or "Bureau mid"
    decimal MarketValue,
    decimal Unrealised,           // at the period's end
    decimal? OpeningUnrealised,   // at the end of the day before the period
    decimal? Change);             // Unrealised − OpeningUnrealised: this period's revaluation

/// <summary>Foreign money outside the float (tills, banks, mobile money, less what clients are owed
/// in it), revalued at mid: NetHeld is the bureau's net position at the period's end.</summary>
public record OtherRevaluationLineDto(Currency Currency, decimal NetHeld, decimal Rate, string RateSource, decimal? Change);

public record RevaluationDto(
    bool Available,               // false when the opening position is not on record
    string? Reason,
    decimal ClosingUnrealised,
    decimal? PeriodChange,        // float and other balances together
    List<RevaluationLineDto> Lines,
    List<OtherRevaluationLineDto> OtherBalances);

/// <summary>
/// Net worth (everything held at the valuation rate, less what clients are owed) at the start and
/// end of the period, and how much of its change the P&L, revaluation and opening balances explain.
/// </summary>
public record NetWorthCheckDto(
    bool Available,
    string? Reason,
    decimal Opening,
    decimal Closing,
    decimal Change,
    decimal OperatingProfit,
    decimal Revaluation,
    decimal OpeningBalances,
    decimal Corrections,          // records put right in the period (client-account exchanges taken out of the float)
    decimal Difference,
    bool Ok,
    string Message);

/// <summary>Operating profit for one day of the period (one month when the period is long).</summary>
public record ProfitTrendPointDto(DateTime Date, decimal Profit);

/// <summary>Stored unsettled profit against what the trades and settlements add up to.</summary>
public record ProfitCheckDto(bool Ok, decimal StoredUnsettled, decimal ExpectedUnsettled, decimal Difference, string Message);

/// <summary>
/// Profit and loss for a period, in the home currency (16 Dec 2026).
///   Realised exchange profit + spread on cross-currency postings + other income = revenue; less expenses = operating profit
///   (what may be settled out); plus the period's revaluation of foreign stock = profit
///   including revaluation (shown, never settled).
/// </summary>
public record ProfitLossReportDto(
    DateTime From,
    DateTime To,
    Currency HomeCurrency,
    List<ProfitLossLineDto> ExchangeProfit,
    decimal TotalExchangeProfit,
    List<ProfitLossLineDto> CurrencySpread,
    decimal TotalCurrencySpread,
    List<ProfitLossLineDto> OtherIncome,
    decimal TotalOtherIncome,
    decimal TotalRevenue,
    List<ProfitLossLineDto> Expenses,
    decimal TotalExpenses,
    decimal OperatingProfit,
    RevaluationDto Revaluation,
    decimal? ProfitIncludingRevaluation,
    ProfitCheckDto Check,
    List<string> Notes,
    List<ProfitTrendPointDto> Trend,
    bool TrendByMonth,
    NetWorthCheckDto NetWorth);

/// <summary>Rate 0 removes the day's official rate.</summary>
public record SetOfficialRateDto(DateTime Date, Currency Currency, decimal Rate);

public record OfficialRateDto(DateTime Date, Currency Currency, decimal Rate);
