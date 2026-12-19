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
    private static TrialBalanceService Service(Bureau b) => new(b.Db, new ProfitLossService(b.Db));
    private static async Task<TrialBalanceDto> TrialAsync(Bureau b, DateTime? asOf = null)
    {
        var r = await Service(b).GetAsync(b.Co, asOf);
        Assert.True(r.Success, r.Message);
        return r.Data!;
    }
    private static string Why(TrialBalanceDto tb) => string.Join(" | ", tb.Problems.Concat(tb.Checks.Where(c => c.Ok == false).Select(c => $"{c.Name}: {c.Detail}")));

    /// <summary>Accounts opened with a balance, as the screens do it: the opening and the balance together.</summary>
    private static async Task<Bureau> OpenedAsync()
    {
        var b = await CreateAsync();
        await b.RateAsync(Currency.USD, 128m, 132m);
        b.Cash.OpeningBalance = b.Cash.Balance = 200_000;
        b.CashUsd.OpeningBalance = b.CashUsd.Balance = 1_000;
        b.Bank.OpeningBalance = b.Bank.Balance = 1_500_000;
        b.Amina.OpeningBalanceKES = b.Amina.BalanceKES = 50_000;
        b.Amina.OpeningBalanceUSD = b.Amina.BalanceUSD = 300;
        await b.Db.SaveChangesAsync();
        // The float starts at 0 and is funded from the bank, as the screens do it (it used to be put
        // straight into the float here, which the trial balance now rightly calls not explained).
        var funded = await b.Exchange().FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 1_000_000m, AccountType.Bank, b.Bank.Id, null, null));
        Assert.True(funded.Success, funded.Message);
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

        Assert.True(tb.Ok, Why(tb));
        Assert.Empty(tb.Problems);
        Assert.All(tb.Checks, c => Assert.True(c.Ok, $"{c.Name}: {c.Detail}"));
        Assert.True(tb.Home.Available, tb.Home.Reason);
        Assert.Equal(0m, tb.Home.NotExplained);
        Assert.Equal(tb.Home.TotalDebit, tb.Home.TotalCredit);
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
        Assert.Equal(b.Cash.Balance, till.Debit);    // the closing balance, not the turnover (TB6)
        Assert.Equal(0m, till.Credit);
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

    // ---------------- 19 Dec 2026: the fix list's trial-balance items ----------------

    [Fact]
    public async Task TB5_Fix_TB1_A_float_changed_in_the_database_is_not_balanced()
    {
        var b = await OpenedAsync();
        Assert.True((await TrialAsync(b)).Ok);
        var f = b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co);
        f.KesBalance += 5_000;   // the tamper test: nothing posted, no movement
        await b.Db.SaveChangesAsync();

        var tb = await TrialAsync(b);

        Assert.False(tb.Ok);
        Assert.False(tb.Checks.Single(c => c.Name.StartsWith("The float holds")).Ok);
        Assert.Contains(tb.Problems, p => p.Contains("The float holds KES 1,005,000.00") && p.Contains("5,000.00 is not explained"));
        var line = tb.Currencies.Single(c => c.Currency == Currency.KES).Lines.Single(l => l.Group == "Exchange float");
        Assert.Equal((1_005_000m, 1_000_000m, 5_000m), (line.Held!.Value, line.ByPostings!.Value, line.Mismatch!.Value));
    }

    [Fact]
    public async Task TB6_Fix_TB2_A_funding_whose_bank_side_differs_or_is_gone_is_not_balanced()
    {
        var b = await OpenedAsync();
        var move = b.Db.FloatMovements.Single(m => m.MovementType == FloatMovementType.Fund);
        var post = b.Db.Transactions.Single(t => t.Reference == "FLOAT-TXN");
        Assert.Equal(post.Id, move.TransactionId);   // the two sides name each other

        post.Amount = 990_000;            // the bank side reads less than the float took in
        b.Bank.Balance += 10_000;         // and the bank agrees with its postings, so only the pairing can see it
        await b.Db.SaveChangesAsync();
        var tb = await TrialAsync(b);
        Assert.False(tb.Ok);
        Assert.False(tb.Checks.Single(c => c.Name.StartsWith("Every float funding")).Ok);
        Assert.Contains(tb.Problems, p => p.Contains("funding of KES 1,000,000.00") && p.Contains("is KES 990,000.00, not 1,000,000.00"));

        post.IsDeleted = true;            // the bank side gone altogether
        b.Bank.Balance += 990_000;
        await b.Db.SaveChangesAsync();
        tb = await TrialAsync(b);
        Assert.False(tb.Ok);
        Assert.Contains(tb.Problems, p => p.Contains("funding of KES 1,000,000.00") && p.Contains("has no bank or till side"));
    }

    [Fact]
    public async Task TB7_Fix_TB2_A_funding_bought_at_a_purchase_rate_is_checked_and_old_ones_pair_by_account_and_time()
    {
        var b = await OpenedAsync();
        var fx = b.Exchange();
        var r = await fx.FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.USD, 1_000m, AccountType.Bank, b.Bank.Id, 129.5m, null));
        Assert.True(r.Success, r.Message);
        var move = b.Db.FloatMovements.Single(m => m.MovementType == FloatMovementType.Fund && m.Currency == Currency.USD);
        Assert.Equal(129.5m, move.Rate);
        Assert.True((await TrialAsync(b)).Ok, Why(await TrialAsync(b)));

        // A funding from before 19 Dec: no id on the movement. It still finds its posting.
        foreach (var m in b.Db.FloatMovements.Where(m => m.MovementType == FloatMovementType.Fund)) { m.TransactionId = null; m.Rate = null; }
        await b.Db.SaveChangesAsync();
        var tb = await TrialAsync(b);
        Assert.True(tb.Ok, Why(tb));
        Assert.Contains("can't be checked for their rate", tb.Checks.Single(c => c.Name.StartsWith("Every float funding")).Detail);

        // The rate kept, and the bank side not what Amount × Rate makes.
        move.Rate = 129.5m; move.TransactionId = b.Db.Transactions.Single(t => t.Reference == "FLOAT-TXN" && t.Amount == 129_500m).Id;
        b.Db.Transactions.Single(t => t.Id == move.TransactionId).Amount = 1_300m;   // a rate of 1.3, as in the fix list
        b.Bank.Balance += 128_200m;
        await b.Db.SaveChangesAsync();
        tb = await TrialAsync(b);
        Assert.False(tb.Ok);
        Assert.Contains(tb.Problems, p => p.Contains("funding of USD 1,000.00") && p.Contains("not 129,500.00"));
    }

    [Fact]
    public async Task TB8_Fix_TB3_As_of_a_day_shows_only_what_was_posted_by_its_end()
    {
        var b = await OpenedAsync();
        var t = b.Transactions();
        var day1 = BureauClock.TodayLocal.AddDays(-30);
        var day20 = day1.AddDays(19);
        var r1 = await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 7_000, date: BureauClock.DayStartUtc(day1).AddHours(10)));
        var r2 = await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 9_000, date: BureauClock.DayStartUtc(day20).AddHours(10)));
        Assert.True(r1.Success && r2.Success, r1.Message + r2.Message);

        var tb = await TrialAsync(b, day1.AddDays(9));

        Assert.Equal(day1.AddDays(9), tb.AsOf);
        Assert.False(tb.IsToday);
        var kes = tb.Currencies.Single(c => c.Currency == Currency.KES);
        // The till was opened today, so on the 10th it holds only the posting of the 1st.
        Assert.Equal(7_000m, kes.Lines.Single(l => l.Name == "Cash KES").Debit);
        Assert.Equal(kes.TotalDebit, kes.TotalCredit);
        Assert.All(kes.Lines, l => Assert.Null(l.Held));
        Assert.Contains(tb.Checks, c => c.Name.StartsWith("Every account holds") && c.Ok == null);

        Assert.Equal(216_000m, (await TrialAsync(b)).Currencies.Single(c => c.Currency == Currency.KES).Lines.Single(l => l.Name == "Cash KES").Debit);
        Assert.False((await Service(b).GetAsync(b.Co, BureauClock.TodayLocal.AddDays(1))).Success);
    }

    [Fact]
    public async Task TB9_Fix_TB5_An_exchange_missing_a_float_leg_is_not_balanced()
    {
        var b = await OpenedAsync();
        var fx = b.Exchange();
        var sale = await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, 500, null, null, "Walk-in", null, Currency.USD));
        Assert.True(sale.Success, sale.Message);
        Assert.True((await TrialAsync(b)).Ok, Why(await TrialAsync(b)));

        var code = b.Db.ExchangeTransactions.Single().Code;
        var leg = b.Db.FloatMovements.Single(m => m.Reference == code && m.MovementType == FloatMovementType.ExchangeOut);
        b.Db.FloatMovements.Remove(leg);   // the KES-out leg gone, and the float put back to match the rest
        b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co).KesBalance += -(leg.BalanceAfter - leg.BalanceBefore);
        await b.Db.SaveChangesAsync();

        var tb = await TrialAsync(b);

        Assert.False(tb.Ok);
        Assert.False(tb.Checks.Single(c => c.Name.StartsWith("Every exchange")).Ok);
        Assert.Contains(tb.Problems, p => p.Contains($"Exchange {code}") && p.Contains("KES out 0.00"));
    }

    [Fact]
    public async Task TB10_Fix_TB6_Closing_balances_in_one_column_and_clients_owed_apart_from_clients_overdrawn()
    {
        var b = await OpenedAsync();
        b.Baraka.OpeningBalanceUSD = b.Baraka.BalanceUSD = -50;   // owes the bureau USD 50
        await b.Db.SaveChangesAsync();

        var usd = (await TrialAsync(b)).Currencies.Single(c => c.Currency == Currency.USD);

        var owed = usd.Lines.Single(l => l.Name.StartsWith("Clients in credit"));
        var over = usd.Lines.Single(l => l.Name.StartsWith("Clients overdrawn"));
        Assert.Equal((0m, 300m, 1), (owed.Debit, owed.Credit, owed.Count!.Value));
        Assert.Equal((50m, 0m, 1), (over.Debit, over.Credit, over.Count!.Value));
        Assert.All(usd.Lines, l => Assert.True(l.Debit == 0 || l.Credit == 0, $"{l.Name} has both columns"));
        Assert.Equal(usd.TotalDebit, usd.TotalCredit);
    }

    [Fact]
    public async Task TB11_Fix_TB4_The_home_currency_total_carries_the_P_and_L_exchange_profit_and_nothing_unexplained()
    {
        var b = await OpenedAsync();
        var fx = b.Exchange();
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, 500, null, null, "Walk-in", null, Currency.USD))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(null, ExchangeType.Cash, ExchangeDirection.KesToForeign, 26_400, null, null, "Walk-in", null, Currency.USD))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(b.Amina.Id, ExchangeType.FromAccount, ExchangeDirection.ForeignToKes, 50, null, null, null, null, Currency.USD))).Success);

        var tb = await TrialAsync(b);
        var pl = (await new ProfitLossService(b.Db).GetAsync(b.Co, tb.Home.From, BureauClock.TodayLocal)).Data!;

        Assert.True(tb.Home.Available, tb.Home.Reason);
        Assert.True(tb.Home.Ok, Why(tb));
        Assert.NotEqual(0m, pl.TotalExchangeProfit);
        Assert.Equal(pl.TotalExchangeProfit, tb.Home.Lines.Single(l => l.Name == "Exchange profit").Credit);
        Assert.Equal(pl.TotalCurrencySpread, tb.Home.Lines.SingleOrDefault(l => l.Name == "Currency spread")?.Credit ?? 0m);
        Assert.Equal(tb.Home.TotalDebit, tb.Home.TotalCredit);
        Assert.DoesNotContain(tb.Home.Lines, l => l.Name == "Not explained");
    }
}
