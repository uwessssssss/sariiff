using SARIFF.Core.Enums;

namespace SARIFF.Core.DTOs;

/// <summary>
/// The trial balance at the end of a day (rebuilt 19 Dec 2026, fix list TB1–TB7).
///   - Per currency, every account's closing balance in one column, debit or credit. Debits must
///     equal credits.
///   - In the home currency, at the valuation rate: net assets against what explains them
///     (opening balances, exchange profit, spread, other income, expenses, revaluation). Whatever
///     is left is "not explained".
///   - Checks that can fail on their own: each account against its postings, the float against its
///     movements from zero, every funding against its bank or till side, every exchange against
///     its two float legs.
/// </summary>
public record TrialBalanceDto(
    DateTime GeneratedAt,
    Currency HomeCurrency,
    bool Ok,
    List<TrialBalanceCurrencyDto> Currencies,
    // Plain-language problems. Empty when everything is posted correctly.
    List<string> Problems,
    DateTime AsOf,                         // the bureau-local day the balances are at the end of
    bool IsToday,                          // the account, float, funding and exchange checks run on today's books
    List<TrialBalanceCheckDto> Checks,
    TrialBalanceHomeDto Home);

public record TrialBalanceCurrencyDto(
    Currency Currency,
    string Code,
    List<TrialBalanceLineDto> Lines,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal Difference,   // TotalDebit − TotalCredit: must be 0
    bool Ok);

public record TrialBalanceLineDto(
    string Group,            // Tills, Banks, Mobile money, Exchange float, Client accounts, Income, Expenses, Opening balances, Currency conversion, Unknown accounts
    string Name,
    decimal Debit,           // the closing balance, when it is a debit
    decimal Credit,          // the closing balance, when it is a credit
    decimal? ByPostings,     // opening + postings (+ movements for the float), in the account's own sense; today only
    decimal? Held,           // what the account holds now; today only
    decimal? Mismatch,       // Held − ByPostings: must be 0
    int? Count = null);      // client lines: how many clients

/// <summary>One check. Ok is null when it didn't run (a past day, or nothing to check).</summary>
public record TrialBalanceCheckDto(string Name, bool? Ok, string Detail);

/// <summary>
/// The home-currency trial balance: everything at the valuation rate (the day's official rate, else
/// the bureau's mid), with the lines that explain it taken from the P&amp;L from the books' first
/// day to the as-of day. "Not explained" must be 0.
/// </summary>
public record TrialBalanceHomeDto(
    bool Available,
    string? Reason,
    DateTime From,
    List<TrialBalanceHomeLineDto> Lines,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NotExplained,
    bool Ok);

public record TrialBalanceHomeLineDto(string Name, decimal Debit, decimal Credit, string? Note);
