using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// The trial balance (owner, 18 Dec 2026: "In and out must be equal when everything is posted
/// correctly. The difference must be zero."). TB1 posts every kind of entry the bureau makes and
/// expects 0 in every currency; TB2–TB4 break the books three ways and expect it to say so.
/// </summary>
public class TrialBalanceTests
{
    private static async Task<TrialBalanceDto> TrialAsync(Bureau b) => (await new TrialBalanceService(b.Db).GetAsync(b.Co)).Data!;

    /// <summary>Accounts opened with a balance, as the screens do it: the opening and the balance together.</summary>
    private static async Task<Bureau> OpenedAsync()
    {
        var b = await CreateAsync();
        await b.RateAsync(Currency.USD, 128m, 132m);
        await b.FloatAsync(home: 1_000_000);
        b.Cash.OpeningBalance = b.Cash.Balance = 200_000;
        b.CashUsd.OpeningBalance = b.CashUsd.Balance = 1_000;
        b.Bank.OpeningBalance = b.Bank.Balance = 500_000;
        b.Amina.OpeningBalanceKES = b.Amina.BalanceKES = 50_000;
        b.Amina.OpeningBalanceUSD = b.Amina.BalanceUSD = 300;
        await b.Db.SaveChangesAsync();
        return b;
    }

    [Fact]
    public async Task TB1_Everything_posted_correctly_balances_to_zero_in_every_currency()
    {
        var b = await OpenedAsync();
        var t = b.Transactions();
        var fx = b.Exchange();
        async Task Ok(Task<ApiResponse<TransactionResponseDto>> r) { var x = await r; Assert.True(x.Success, x.Message); }

        // Deposits and withdrawals, through a till and a bank.
        await Ok(t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 20_000)));
        await Ok(t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Bank, b.Bank.Id, 15_000)));
        await Ok(t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Baraka.Id, AccountType.Cash, b.CashUsd.Id, 200, Currency.USD)));
        // A transfer between the bureau's own accounts.
        await Ok(t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Bank, b.Bank.Id, AccountType.Cash, b.Cash.Id, 30_000)));
        // A conversion across currencies: Amina pays USD 100, Baraka receives KES 12,900.
        await Ok(t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Client, b.Baraka.Id, 100, Currency.USD,
            counterAmount: 12_900, counterCurrency: Currency.KES)));
        // An expense paid from the till, then deleted (a reversal).
        var expenses = new ExpenseService(b.Db, new SystemLogService(b.Db, NullLogger<SystemLogService>.Instance));
        var e1 = await expenses.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "Rent", "Landlord", 40_000m, Currency.KES,
            PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, null, DateTime.UtcNow));
        Assert.True(e1.Success, e1.Message);
        var e2 = await expenses.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "Rent twice", "Landlord", 5_000m, Currency.KES,
            PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, null, DateTime.UtcNow));
        Assert.True((await expenses.DeleteAsync(b.Co, e2.Data!.Id, b.UserId, "paid twice")).Success);
        // The float: funded from the bank, a cash trade each way, a conversion inside a client account,
        // profit settled to the bank.
        Assert.True((await fx.FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 100_000m, AccountType.Bank, b.Bank.Id, null, null))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, 500, null, null, "Walk-in", null, Currency.USD))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(null, ExchangeType.Cash, ExchangeDirection.KesToForeign, 26_400, null, null, "Walk-in", null, Currency.USD))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(b.Amina.Id, ExchangeType.FromAccount, ExchangeDirection.ForeignToKes, 50, null, null, null, null, Currency.USD))).Success);
        Assert.True((await fx.SettleProfitAsync(b.Co, b.UserId, new SettleProfitDto(Currency.KES, 500m, AccountType.Bank, b.Bank.Id, null))).Success);
        // A posting reversed.
        var dep = await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Baraka.Id, AccountType.Cash, b.Cash.Id, 3_000));
        Assert.True((await t.DeleteAsync(b.Co, dep.Data!.Id, b.UserId, new DeleteTransactionDto("wrong client"), b.Baraka.Id)).Success);

        var tb = await TrialAsync(b);

        Assert.True(tb.Ok, string.Join(" | ", tb.Problems));
        Assert.Empty(tb.Problems);
        Assert.Contains(tb.Currencies, c => c.Currency == Currency.KES);
        Assert.Contains(tb.Currencies, c => c.Currency == Currency.USD);
        foreach (var c in tb.Currencies)
        {
            Assert.Equal(0m, c.Difference);
            Assert.Equal(c.TotalDebit, c.TotalCredit);
            Assert.All(c.Lines, l => Assert.True(l.Mismatch is null or 0m, $"{c.Code} {l.Name}: {l.Mismatch}"));
        }
        // The till's line agrees with the till: what it holds is its opening plus its postings.
        var till = tb.Currencies.Single(c => c.Currency == Currency.KES).Lines.Single(l => l.Name == "Cash KES");
        Assert.Equal(b.Cash.Balance, till.Held);
        Assert.Equal(b.Cash.Balance, till.ByPostings);
    }

    [Fact]
    public async Task TB2_A_balance_changed_without_a_posting_is_named()
    {
        var b = await OpenedAsync();
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 1_000))).Success);
        b.Cash.Balance -= 700;   // cash taken out of the books with nothing posted
        await b.Db.SaveChangesAsync();

        var tb = await TrialAsync(b);

        Assert.False(tb.Ok);
        var till = tb.Currencies.Single(c => c.Currency == Currency.KES).Lines.Single(l => l.Name == "Cash KES");
        Assert.Equal((200_300m, 201_000m, -700m), (till.Held!.Value, till.ByPostings!.Value, till.Mismatch!.Value));
        Assert.Contains(tb.Problems, p => p.Contains("Cash KES") && p.Contains("changed without a posting"));
    }

    [Fact]
    public async Task TB3_A_posting_with_only_one_side_shows_as_a_difference()
    {
        var b = await OpenedAsync();
        b.Db.Transactions.Add(new Transaction
        {
            CompanyId = b.Co, Code = "TXN-ONE-SIDE", Reference = "MANUAL", TransactionDate = DateTime.UtcNow,
            TransactionType = TransactionType.Debit, Amount = 2_500, Currency = Currency.KES, Description = "typed straight in",
            SourceAccountType = AccountType.Cash, SourceAccountId = b.Cash.Id, DestAccountType = AccountType.Cash, DestAccountId = b.Cash.Id,
            CreatedByUserId = b.UserId,
        });
        b.Cash.Balance += 2_500;
        await b.Db.SaveChangesAsync();

        var tb = await TrialAsync(b);

        Assert.False(tb.Ok);
        var kes = tb.Currencies.Single(c => c.Currency == Currency.KES);
        Assert.Equal(2_500m, kes.Difference);
        Assert.Contains(tb.Problems, p => p.StartsWith("KES: debits") && p.Contains("Difference 2,500.00"));
        Assert.Contains(tb.Problems, p => p.Contains("no other side recorded"));
    }

    [Fact]
    public async Task TB4_Two_sides_that_disagree_in_one_currency_show_as_a_difference()
    {
        var b = await OpenedAsync();
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 1_000))).Success);
        // The till side written as 1,100 (same currency): the two sides no longer agree.
        var row = b.Db.Transactions.Single(x => x.Amount == 1_000);
        row.CounterAmount = 1_100; row.CounterCurrency = Currency.KES;
        await b.Db.SaveChangesAsync();

        var tb = await TrialAsync(b);

        Assert.False(tb.Ok);
        Assert.Equal(100m, Math.Abs(tb.Currencies.Single(c => c.Currency == Currency.KES).Difference));
    }
}
