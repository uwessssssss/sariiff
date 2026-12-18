using SARIFF.Core.Enums;

namespace SARIFF.Core.DTOs;

/// <summary>
/// The trial balance: every posting's two sides added up per currency. Debits must equal credits
/// (difference 0), and every account must hold what its opening and postings say.
/// </summary>
public record TrialBalanceDto(
    DateTime GeneratedAt,
    Currency HomeCurrency,
    bool Ok,
    List<TrialBalanceCurrencyDto> Currencies,
    // Plain-language problems: an unbalanced currency, a posting with one side, an account that
    // holds something its postings don't explain. Empty when everything is posted correctly.
    List<string> Problems);

public record TrialBalanceCurrencyDto(
    Currency Currency,
    string Code,
    List<TrialBalanceLineDto> Lines,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal Difference,   // TotalDebit − TotalCredit: must be 0
    bool Ok);

public record TrialBalanceLineDto(
    string Group,            // Tills, Banks, Mobile money, Clients, Exchange float, Income, Expenses, Opening balances, Currency conversion
    string Name,
    decimal Debit,
    decimal Credit,
    decimal? ByPostings,     // opening + postings, in the account's own sense (null where no balance is kept)
    decimal? Held,           // what the account holds now
    decimal? Mismatch);      // Held − ByPostings: must be 0
