using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// Profit and loss (owner, 15–16 Dec 2026: "how is profit and loss calculated … how should it
/// work?" then "Go"). The figures are the worked example agreed in chat:
///   buy USD 1,000 @ 129, buy USD 1,000 @ 131 (average 130), sell USD 500 @ 132 → profit 1,000;
///   1,500 left at cost 195,000, revalued at mid (131 + 132) / 2 = 131.5 → unrealised 2,250.
/// </summary>
public class ProfitLossTests
{
    private static ProfitLossService Pl(Bureau b) => new(b.Db);
    private static DateTime Today => BureauClock.TodayLocal;

    private static async Task<ProfitLossReportDto> Report(Bureau b, DateTime? from = null, DateTime? to = null)
    {
        var r = await Pl(b).GetAsync(b.Co, from ?? Today, to ?? Today);
        Assert.True(r.Success, r.Message);
        return r.Data!;
    }

    private static CreateExchangeDto Walkin(ExchangeDirection dir, decimal amount) =>
        new(null, ExchangeType.Cash, dir, amount, null, null, "Walk-in", null);

    /// <summary>The agreed example. Returns the sale's id.</summary>
    private static async Task<Guid> WorkedExampleAsync(Bureau b, bool openingOnRecord = true)
    {
        if (openingOnRecord)
        {
            // Yesterday the bureau held no USD (as the migration records for an existing float).
            b.Db.PositionSnapshots.Add(new PositionSnapshot { CompanyId = b.Co, Currency = Currency.USD, Date = Today.AddDays(-1), Quantity = 0, TotalCost = 0 });
            await b.Db.SaveChangesAsync();
        }
        await b.FloatAsync(home: 1_000_000);
        var fx = b.Exchange();
        Assert.True((await fx.SetRateAsync(b.Co, b.UserId, new SetExchangeRateDto(129m, 130m, Currency.USD))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Walkin(ExchangeDirection.ForeignToKes, 1_000))).Success);
        Assert.True((await fx.SetRateAsync(b.Co, b.UserId, new SetExchangeRateDto(131m, 132m, Currency.USD))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Walkin(ExchangeDirection.ForeignToKes, 1_000))).Success);
        var sell = await fx.CreateExchangeAsync(b.Co, b.UserId, Walkin(ExchangeDirection.KesToForeign, 66_000));   // 500 USD @ 132
        Assert.True(sell.Success, sell.Message);
        Assert.Equal(1_000m, sell.Data!.Profit);
        return sell.Data.Id;
    }

    [Fact]
    public async Task Worked_example_realised_profit_revaluation_at_mid_and_the_total()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b);
        var r = await Report(b);

        var usd = Assert.Single(r.ExchangeProfit);
        Assert.Equal("USD trades", usd.Name);
        Assert.Equal(1_000m, usd.Amount);
        Assert.Equal(3, usd.Count);
        Assert.Equal(1_000m, r.TotalExchangeProfit);
        Assert.Equal(1_000m, r.TotalRevenue);
        Assert.Equal(0m, r.TotalExpenses);
        Assert.Equal(1_000m, r.OperatingProfit);

        Assert.True(r.Revaluation.Available, r.Revaluation.Reason);
        var line = Assert.Single(r.Revaluation.Lines);
        Assert.Equal(Currency.USD, line.Currency);
        Assert.Equal(1_500m, line.Quantity);
        Assert.Equal(130m, line.AverageCost);
        Assert.Equal(131.5m, line.Rate);
        Assert.Equal("Bureau mid", line.RateSource);
        Assert.Equal(197_250m, line.MarketValue);
        Assert.Equal(2_250m, line.Unrealised);
        Assert.Equal(0m, line.OpeningUnrealised);
        Assert.Equal(2_250m, line.Change);
        Assert.Equal(2_250m, r.Revaluation.PeriodChange);
        Assert.Equal(3_250m, r.ProfitIncludingRevaluation);
        Assert.True(r.Check.Ok, r.Check.Message);
        var point = Assert.Single(r.Trend);
        Assert.Equal(Today, point.Date);
        Assert.Equal(1_000m, point.Profit);
        Assert.False(r.TrendByMonth);
    }

    [Fact]
    public async Task A_long_period_trends_by_month_and_includes_empty_months()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var r = await Report(b, new DateTime(Today.Year - 1, 1, 15), Today);
        Assert.True(r.TrendByMonth);
        Assert.Equal(new DateTime(Today.Year - 1, 1, 1), r.Trend.First().Date);
        Assert.Equal(new DateTime(Today.Year, Today.Month, 1), r.Trend.Last().Date);
        Assert.All(r.Trend, p => Assert.Equal(0m, p.Profit));
    }

    [Fact]
    public async Task Every_float_change_keeps_the_days_closing_position()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b, openingOnRecord: false);
        var snap = Assert.Single(b.Db.PositionSnapshots.Where(s => s.CompanyId == b.Co && s.Currency == Currency.USD && s.Date == Today));
        Assert.Equal(1_500m, snap.Quantity);
        Assert.Equal(195_000m, snap.TotalCost);
    }

    [Fact]
    public async Task Without_a_recorded_opening_the_revaluation_is_not_counted_as_this_periods_profit()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b, openingOnRecord: false);
        var r = await Report(b);
        Assert.False(r.Revaluation.Available);
        Assert.Contains("not on record", r.Revaluation.Reason);
        Assert.Equal(2_250m, r.Revaluation.ClosingUnrealised);     // still shown as the position
        Assert.Null(r.Revaluation.PeriodChange);
        Assert.Null(r.ProfitIncludingRevaluation);
        Assert.Equal(1_000m, r.OperatingProfit);
    }

    [Fact]
    public async Task An_official_rate_replaces_the_bureau_mid_and_only_the_manager_path_sets_it()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b);
        var set = await Pl(b).SetOfficialRateAsync(b.Co, b.UserId, new SetOfficialRateDto(Today, Currency.USD, 140m));
        Assert.True(set.Success, set.Message);

        var line = Assert.Single((await Report(b)).Revaluation.Lines);
        Assert.Equal(140m, line.Rate);
        Assert.Equal("Official rate", line.RateSource);
        Assert.Equal(1_500m * 140m - 195_000m, line.Unrealised);    // 15,000

        Assert.False((await Pl(b).SetOfficialRateAsync(b.Co, b.UserId, new SetOfficialRateDto(Today, Currency.KES, 1m))).Success);
        Assert.False((await Pl(b).SetOfficialRateAsync(b.Co, b.UserId, new SetOfficialRateDto(Today.AddDays(1), Currency.USD, 140m))).Success);
        Assert.False((await Pl(b).SetOfficialRateAsync(b.Co, b.UserId, new SetOfficialRateDto(Today, Currency.USD, -1m))).Success);
        Assert.Equal(140m, Assert.Single((await Pl(b).GetOfficialRatesAsync(b.Co, Today)).Data!).Rate);

        Assert.True((await Pl(b).SetOfficialRateAsync(b.Co, b.UserId, new SetOfficialRateDto(Today, Currency.USD, 0m))).Success);   // 0 removes it
        Assert.Empty((await Pl(b).GetOfficialRatesAsync(b.Co, Today)).Data!);
        Assert.Equal("Bureau mid", Assert.Single((await Report(b)).Revaluation.Lines).RateSource);
    }

    [Fact]
    public async Task Other_income_and_expenses_count_client_money_never_does_and_a_reversal_takes_an_expense_back()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 129m, 131m);                         // mid 130
        b.Cash.Balance = 100_000m;
        b.CashUsd.Balance = 1_000m;
        await b.Db.SaveChangesAsync();

        // Income: commission 5,000 into M-Pesa.
        var incomeSvc = new IncomeService(b.Db, b.Transactions());
        var commission = (await incomeSvc.CreateAccountAsync(b.Co, new CreateIncomeAccountDto("Commission"))).Data!.Id;
        Assert.True((await incomeSvc.RecordAsync(b.Co, b.UserId, new RecordIncomeDto(commission, AccountType.Mpesa, b.Wallet.Id, Currency.KES, 5_000m, null, "Dec"))).Success);

        // Expenses: rent KES 20,000 and USD 100 (= KES 13,000 at mid 130).
        var exp = new ExpenseService(b.Db, new SystemLogService(b.Db, NullLogger<SystemLogService>.Instance));
        var rent = await exp.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "December rent", "Landlord", 20_000m, Currency.KES, PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, null, DateTime.UtcNow));
        Assert.True(rent.Success, rent.Message);
        var usdRent = await exp.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "Storage", null, 100m, Currency.USD, PaymentMethod.Cash, AccountType.Cash, b.CashUsd.Id, null, DateTime.UtcNow));
        Assert.True(usdRent.Success, usdRent.Message);

        // Client money: a deposit and a withdrawal are neither income nor expense.
        var txns = b.Transactions();
        Assert.True((await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Debit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 50_000m))).Success);
        Assert.True((await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 10_000m))).Success);

        var r = await Report(b);
        Assert.Equal(5_000m, r.TotalOtherIncome);
        Assert.Equal("Commission", Assert.Single(r.OtherIncome).Name);
        Assert.Equal(33_000m, r.TotalExpenses);
        Assert.Equal("Rent", Assert.Single(r.Expenses).Name);
        Assert.Equal(5_000m - 33_000m, r.OperatingProfit);

        // Reversing the KES rent takes it back (in the period of the reversal: today).
        Assert.True((await exp.DeleteAsync(b.Co, rent.Data!.Id, b.UserId)).Success);
        var after = await Report(b);
        Assert.Equal(13_000m, after.TotalExpenses);
        Assert.Equal(5_000m - 13_000m, after.OperatingProfit);
    }

    [Fact]
    public async Task Income_outside_the_period_is_left_out()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var incomeSvc = new IncomeService(b.Db, b.Transactions());
        var fees = (await incomeSvc.CreateAccountAsync(b.Co, new CreateIncomeAccountDto("Fees"))).Data!.Id;
        Assert.True((await incomeSvc.RecordAsync(b.Co, b.UserId, new RecordIncomeDto(fees, AccountType.Cash, b.Cash.Id, Currency.KES, 7_000m, DateTime.UtcNow.AddDays(-40), "old"))).Success);
        Assert.True((await incomeSvc.RecordAsync(b.Co, b.UserId, new RecordIncomeDto(fees, AccountType.Cash, b.Cash.Id, Currency.KES, 3_000m, null, "new"))).Success);

        Assert.Equal(3_000m, (await Report(b)).TotalOtherIncome);
        Assert.Equal(10_000m, (await Report(b, Today.AddDays(-60), Today)).TotalOtherIncome);
        Assert.False((await Pl(b).GetAsync(b.Co, Today, Today.AddDays(-1))).Success);   // end before start
    }

    [Fact]
    public async Task A_void_takes_the_sales_profit_back_on_the_day_of_the_void()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var saleId = await WorkedExampleAsync(b);
        var v = await b.Exchange().VoidExchangeAsync(b.Co, b.UserId, saleId, "wrong amount");
        Assert.True(v.Success, v.Message);

        var r = await Report(b);
        Assert.Equal(0m, r.TotalExchangeProfit);
        Assert.Contains(r.Notes, n => n.Contains("voided"));
        Assert.True(r.Check.Ok, r.Check.Message);
    }

    [Fact]
    public async Task The_check_flags_stored_profit_the_trades_do_not_support()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b);
        var fx = b.Exchange();
        Assert.True((await fx.SettleProfitAsync(b.Co, b.UserId, new SettleProfitDto(Currency.KES, 400, AccountType.Cash, b.Cash.Id, null))).Success);
        var ok = (await Report(b)).Check;
        Assert.True(ok.Ok, ok.Message);
        Assert.Equal(600m, ok.ExpectedUnsettled);

        var f = b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co);
        f.KesProfit += 500m;                                   // profit with no trade behind it
        await b.Db.SaveChangesAsync();
        var bad = (await Report(b)).Check;
        Assert.False(bad.Ok);
        Assert.Equal(500m, bad.Difference);
        Assert.Contains("Don't settle profit", bad.Message);
    }

    [Fact]
    public async Task A_uganda_bureau_reports_in_shillings_of_its_own()
    {
        var b = await Bureau.CreateAsync(Currency.UGX);
        await b.RateAsync(Currency.USD, 3_600m, 3_700m);
        var r = await Report(b);
        Assert.Equal(Currency.UGX, r.HomeCurrency);
        Assert.Equal(0m, r.OperatingProfit);
        Assert.True(r.Check.Ok, r.Check.Message);
    }

    [Fact]
    public async Task A_cross_currency_posting_earns_its_spread_against_mid_and_its_reversal_takes_it_back()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 130m, 132m);                       // mid 131
        var txns = b.Transactions();

        // A client sells the bureau USD 100 into their account: credited USD 100 (owed to them),
        // and pays KES 13,300 in cash: the bureau received 13,300 for what is worth 13,100.
        var buy = await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id,
            100m, Currency.USD, counterAmount: 13_300m, counterCurrency: Currency.KES, rate: 133m));
        Assert.True(buy.Success, buy.Message);
        // A same-currency deposit earns nothing.
        Assert.True((await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 5_000m))).Success);

        var r = await Report(b);
        var line = Assert.Single(r.CurrencySpread);
        Assert.Equal("KES/USD postings", line.Name);
        Assert.Equal(1, line.Count);
        Assert.Equal(200m, line.Amount);
        Assert.Equal(200m, r.TotalCurrencySpread);
        Assert.Equal(200m, r.TotalRevenue);
        Assert.Equal(200m, r.OperatingProfit);
        Assert.Equal(200m, Assert.Single(r.Trend).Profit);

        Assert.True((await txns.DeleteAsync(b.Co, buy.Data!.Id, b.UserId, new DeleteTransactionDto("entered twice"), b.Amina.Id)).Success);
        var after = await Report(b);
        Assert.Equal(0m, after.TotalCurrencySpread);
        Assert.Equal(2, Assert.Single(after.CurrencySpread).Count);
    }

    [Fact]
    public async Task Exchange_legs_and_float_transfers_are_never_counted_as_spread()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b);
        var fx = b.Exchange();
        Assert.True((await fx.SettleProfitAsync(b.Co, b.UserId, new SettleProfitDto(Currency.KES, 400, AccountType.Cash, b.Cash.Id, null))).Success);
        var r = await Report(b);
        Assert.Empty(r.CurrencySpread);
        Assert.Equal(1_000m, r.OperatingProfit);
    }

    [Fact]
    public void Only_a_manager_can_see_the_profit_and_loss()
    {
        var m = typeof(SARIFF.API.Controllers.ReportController).GetMethod(nameof(SARIFF.API.Controllers.ReportController.GetProfitLoss))!;
        var policies = m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Select(a => a.Policy).ToList();
        Assert.Contains("ManagerOnly", policies);
    }

    // ---------------- Net worth (every foreign balance at mid) ----------------

    [Fact]
    public async Task Net_worth_worked_example_is_fully_explained()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b);
        var n = (await Report(b)).NetWorth;
        Assert.True(n.Available, n.Reason);
        Assert.True(n.Ok, n.Message);
        Assert.Equal(0m, n.Opening);
        Assert.Equal(806_000m + 197_250m, n.Closing);       // float KES left + 1,500 USD at 131.5
        Assert.Equal(1_000_000m, n.OpeningBalances);        // the float's first money
        Assert.Equal(1_000m, n.OperatingProfit);
        Assert.Equal(2_250m, n.Revaluation);
        Assert.Equal(0m, n.Difference);
    }

    [Fact]
    public async Task Net_worth_a_day_of_income_expenses_and_client_money_is_fully_explained()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 129m, 131m);                         // mid 130
        b.Cash.Balance = 100_000m;
        b.CashUsd.Balance = 1_000m;
        await b.Db.SaveChangesAsync();
        var incomeSvc = new IncomeService(b.Db, b.Transactions());
        var commission = (await incomeSvc.CreateAccountAsync(b.Co, new CreateIncomeAccountDto("Commission"))).Data!.Id;
        Assert.True((await incomeSvc.RecordAsync(b.Co, b.UserId, new RecordIncomeDto(commission, AccountType.Mpesa, b.Wallet.Id, Currency.KES, 5_000m, null, "Dec"))).Success);
        var exp = new ExpenseService(b.Db, new SystemLogService(b.Db, NullLogger<SystemLogService>.Instance));
        var rent = await exp.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "December rent", "Landlord", 20_000m, Currency.KES, PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, null, DateTime.UtcNow));
        Assert.True((await exp.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "Storage", null, 100m, Currency.USD, PaymentMethod.Cash, AccountType.Cash, b.CashUsd.Id, null, DateTime.UtcNow))).Success);
        Assert.True((await exp.DeleteAsync(b.Co, rent.Data!.Id, b.UserId)).Success);
        var txns = b.Transactions();
        Assert.True((await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Debit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 50_000m))).Success);
        Assert.True((await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 10_000m))).Success);

        var n = (await Report(b)).NetWorth;
        Assert.True(n.Available, n.Reason);
        Assert.True(n.Ok, n.Message);
        // Cash 140,000 + M-Pesa 5,000 + USD 900 at 130 − Amina owed 40,000.
        Assert.Equal(222_000m, n.Closing);
        Assert.Equal(230_000m, n.OpeningBalances);          // cash 100,000 and USD 1,000 at 130, set up today
        Assert.Equal(-8_000m, n.OperatingProfit);           // commission 5,000 − USD rent 13,000
    }

    [Fact]
    public async Task Net_worth_a_cross_currency_posting_and_its_reversal_are_explained()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 130m, 132m);                       // mid 131
        var txns = b.Transactions();
        var buy = await txns.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id,
            100m, Currency.USD, counterAmount: 13_300m, counterCurrency: Currency.KES, rate: 133m));
        var n = (await Report(b)).NetWorth;
        Assert.True(n.Ok, n.Message);
        Assert.Equal(200m, n.Closing);                      // KES 13,300 held − USD 100 owed at 131
        Assert.True((await txns.DeleteAsync(b.Co, buy.Data!.Id, b.UserId, new DeleteTransactionDto("entered twice"), b.Amina.Id)).Success);
        var after = (await Report(b)).NetWorth;
        Assert.True(after.Ok, after.Message);
        Assert.Equal(0m, after.Closing);
    }

    [Fact]
    public async Task Net_worth_moving_usd_out_of_the_float_carries_its_gain_and_stays_explained()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await WorkedExampleAsync(b);
        var w = await b.Exchange().WithdrawFloatAsync(b.Co, b.UserId, new WithdrawFloatDto(Currency.USD, 500m, AccountType.Cash, b.CashUsd.Id, null));
        Assert.True(w.Success, w.Message);
        var r = await Report(b);
        var n = r.NetWorth;
        Assert.True(n.Ok, n.Message);
        Assert.Equal(1_003_250m, n.Closing);                 // unchanged: the USD only moved
        // Float: 1,000 USD left at 130 (unrealised 1,500) plus the 750 carried out with 500 USD.
        Assert.Equal(2_250m, Assert.Single(r.Revaluation.Lines).Change);
        Assert.Equal(2_250m, r.Revaluation.PeriodChange);
    }

    /// <summary>
    /// KNOWN DEFECT, found by this check (16 Dec 2026). Amina deposits USD 100 (into the USD till)
    /// and converts it to KES in her account at 129 (mid 130). Truly the bureau gained the KES 100
    /// spread. But Sarif also adds the USD 100 to the float's stock and takes KES 12,900 out of the
    /// float, though no money moved there: the same USD is now in the till AND the float, and net
    /// worth rises by 200. The check must flag exactly that 100 until client-account exchanges are
    /// fixed; then this test flips to expect a clean check.
    /// </summary>
    [Fact]
    public async Task Net_worth_check_flags_the_double_count_in_client_account_exchanges()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        b.Db.PositionSnapshots.Add(new PositionSnapshot { CompanyId = b.Co, Currency = Currency.USD, Date = Today.AddDays(-1), Quantity = 0, TotalCost = 0 });
        await b.Db.SaveChangesAsync();
        await b.FloatAsync(home: 1_000_000);
        var fx = b.Exchange();
        Assert.True((await fx.SetRateAsync(b.Co, b.UserId, new SetExchangeRateDto(129m, 131m, Currency.USD))).Success);
        // Amina deposits USD 100 into her account (cash in), then converts it to KES there.
        b.CashUsd.Balance = 0; await b.Db.SaveChangesAsync();
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.CashUsd.Id, 100m, Currency.USD))).Success);
        var r = await fx.CreateExchangeAsync(b.Co, b.UserId, new CreateExchangeDto(b.Amina.Id, ExchangeType.FromAccount, ExchangeDirection.ForeignToKes, 100m, null, null, null, null, null));
        Assert.True(r.Success, r.Message);

        var n = (await Report(b)).NetWorth;
        Assert.True(n.Available, n.Reason);
        Assert.False(n.Ok);
        Assert.Equal(1_000_200m, n.Closing);
        Assert.Equal(100m, n.Difference);
        Assert.Contains("against a client's account", n.Message);
    }
}
