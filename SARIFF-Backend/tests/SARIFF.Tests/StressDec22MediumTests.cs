using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// Stress test of 22 Dec 2026, medium findings F3–F7, and the owner's decisions of the same day:
/// any credit a cashier gives reaches the manager; deleting an expense is the manager's.
/// </summary>
public class StressDec22MediumTests
{
    private static CreateExchangeDto Buy(decimal usd) => new(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, usd, null, null, "Walk-in", null, Currency.USD);

    private static async Task<Bureau> FundedAsync(AppDbContext? db = null)
    {
        var b = await CreateAsync(db: db);
        await b.RateAsync(Currency.USD, 128.5m, 129.5m);
        b.Bank.OpeningBalance = b.Bank.Balance = 1_000_000;
        await b.Db.SaveChangesAsync();
        Assert.True((await b.Exchange().FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 500_000m, AccountType.Bank, b.Bank.Id, null, null))).Success);
        return b;
    }

    private static async Task<StaffMember> CashierAsync(Bureau b)
    {
        var s = new StaffMember { CompanyId = b.Co, FullName = "Grace Nakato", PhoneNumber = "0700000001", PasswordHash = "x" };
        b.Db.StaffMembers.Add(s);
        await b.Db.SaveChangesAsync();
        return s;
    }

    private static ManagerAlerts Alerts(Bureau b) =>
        new(b.Db, NoOp<SARIFF.Core.Interfaces.IPushNotificationService>.Create(), NullLogger<ManagerAlerts>.Instance);

    // ---------------- F4 ----------------

    [Fact]
    public async Task F4_A_past_day_on_the_float_sheet_history_carries_its_transfers()
    {
        var b = await FundedAsync();
        var fx = b.Exchange();
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(100))).Success);
        var f = (await fx.GetFloatAsync(b.Co)).Data!;
        Assert.True((await fx.RecordClosingFloatAsync(b.Co, b.UserId, new ClosingFloatDto(f.KesBalance, f.UsdBalance, null))).Success);

        var list = (await fx.GetDailySummariesAsync(b.Co, BureauClock.TodayLocal.AddDays(-7), BureauClock.TodayLocal)).Data!;
        var day = Assert.Single(list);
        var kes = Assert.Single(day.Transfers!, t => t.Currency == Currency.KES);
        Assert.Equal(500_000m, kes.In);   // the morning's funding, which the history used to leave out
        Assert.Equal(0m, kes.Out);
    }

    // ---------------- F5 ----------------

    [Fact]
    public async Task F5_A_bank_wallet_or_till_that_still_holds_money_cannot_be_deleted()
    {
        var b = await CreateAsync();
        b.BankUsd.OpeningBalance = b.BankUsd.Balance = 80_000;
        b.Wallet.OpeningBalance = b.Wallet.Balance = 150_000;
        b.Cash.OpeningBalance = b.Cash.Balance = 2_000;
        await b.Db.SaveChangesAsync();

        var bank = await new BankAccountService(b.Db).DeleteAsync(b.Co, b.BankUsd.Id);
        Assert.False(bank.Success);
        Assert.Contains("USD 80,000.00", bank.Message);
        var wallet = await new MpesaAgentService(b.Db).DeleteAsync(b.Co, b.Wallet.Id);
        Assert.False(wallet.Success);
        Assert.Contains("150,000.00", wallet.Message);
        Assert.False((await new CashAccountService(b.Db).DeleteAsync(b.Co, b.Cash.Id)).Success);
        Assert.False(b.BankUsd.IsDeleted || b.Wallet.IsDeleted || b.Cash.IsDeleted);

        b.BankUsd.OpeningBalance = b.BankUsd.Balance = 0;
        await b.Db.SaveChangesAsync();
        Assert.True((await new BankAccountService(b.Db).DeleteAsync(b.Co, b.BankUsd.Id)).Success, "at 0 it may go");
    }

    // ---------------- F6 ----------------

    [Fact]
    public async Task F6_A_cashier_s_close_that_is_short_reaches_the_manager()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        Assert.True(await Alerts(b).ClosingCountOffAsync(b.Co, grace.Id, Currency.KES, -5_000m, 0m));
        var a = await b.Db.OfficeAlerts.SingleAsync();
        Assert.Equal("Closing count doesn't match", a.Title);
        Assert.Contains("KES short by 5,000.00", a.Body);
        Assert.False(await Alerts(b).ClosingCountOffAsync(b.Co, grace.Id, Currency.KES, 0m, 0m), "a count that matches says nothing");
    }

    [Fact]
    public async Task F6_A_cashier_s_large_trade_reaches_the_manager()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        Assert.True(await Alerts(b).LargeTradeAsync(b.Co, grace.Id, Guid.NewGuid(), "EXC-0042", "USD 9,000.00 in, KES 1,156,500.00 out"));
        var a = await b.Db.OfficeAlerts.SingleAsync();
        Assert.Contains("Large exchange by Grace Nakato", a.Title);
        Assert.Contains("EXC-0042", a.Body);
    }

    [Fact]
    public async Task F6_Small_rate_steps_that_add_up_reach_the_manager_once()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        b.Db.ExchangeRates.Add(new ExchangeRate { CompanyId = b.Co, ForeignCurrency = Currency.USD, BuyRate = 100m, SellRate = 102m,
            EffectiveFrom = BureauClock.TodayStartUtc.AddHours(-12), IsActive = false });   // the rate the day began on
        await b.Db.SaveChangesAsync();
        var alerts = Alerts(b);

        // 1.9% steps (each under the 2% line): 100 → 101.9 → 103.84 → 105.81 (5.8% in all)
        var s1 = (Buy: 101.9m, Sell: 103.94m);
        var s2 = (Buy: Math.Round(s1.Buy * 1.019m, 4), Sell: Math.Round(s1.Sell * 1.019m, 4));
        var s3 = (Buy: Math.Round(s2.Buy * 1.019m, 4), Sell: Math.Round(s2.Sell * 1.019m, 4));
        Assert.False(await alerts.RateChangedAsync(b.Co, grace.Id, Currency.USD, (100m, 102m), s1.Buy, s1.Sell), "1.9% from the day's start");
        Assert.True(await alerts.RateChangedAsync(b.Co, grace.Id, Currency.USD, s1, s2.Buy, s2.Sell), "3.8% from the day's start: the step that crosses the line");
        var a = await b.Db.OfficeAlerts.SingleAsync();
        Assert.Contains("today", a.Title);
        Assert.Contains("where the day began", a.Body);
        Assert.False(await alerts.RateChangedAsync(b.Co, grace.Id, Currency.USD, s2, s3.Buy, s3.Sell), "told once, not on every further step");
        Assert.Equal(1, await b.Db.OfficeAlerts.CountAsync());
    }

    // ---------------- decisions ----------------

    [Fact]
    public async Task Decision1_A_cashier_s_posting_that_leaves_a_client_owing_is_known_and_alerted_under_the_limit()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        var tx = b.Transactions();
        b.Cash.Balance = 50_000;
        await b.Db.SaveChangesAsync();

        // Amina has nothing; a cashier pays her KES 3,000: well under the limit, so it goes through
        var r = await tx.CreateAsync(b.Co, grace.Id, Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 3_000));
        Assert.True(r.Success, r.Message);
        Assert.Null(tx.LastCreditBreach);
        var given = Assert.IsType<ClientCreditCheck>(tx.LastCreditGiven);
        Assert.Equal(3_000m, given.Owed);

        Assert.True(await Alerts(b).CreditGivenAsync(b.Co, grace.Id, given, r.Data!.Code));
        var a = await b.Db.OfficeAlerts.SingleAsync();
        Assert.Contains("now owes the bureau", a.Title);
        Assert.Contains("KES 3,000.00", a.Body);

        // a deposit that brings her back up is not credit
        var tx2 = b.Transactions();
        Assert.True((await tx2.CreateAsync(b.Co, grace.Id, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 3_000))).Success);
        Assert.Null(tx2.LastCreditGiven);
    }

    [Fact]
    public void Decision2_Deleting_an_expense_is_manager_only()
    {
        var m = typeof(SARIFF.API.Controllers.ExpenseController).GetMethod("Delete")!;
        var policies = m.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Select(a => a.Policy);
        Assert.Contains("ManagerOnly", policies);
    }
}

/// <summary>F3 on real PostgreSQL: a trade keyed while the manager closes the day either counts on the sheet or is refused.</summary>
public class StressDec22RacePostgresTests : IClassFixture<PostgresDatabase>
{
    private readonly PostgresDatabase _pg;
    public StressDec22RacePostgresTests(PostgresDatabase pg) => _pg = pg;

    private static CreateExchangeDto Buy(decimal usd) => new(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, usd, null, null, "Walk-in", null, Currency.USD);

    [PostgresFact]
    public async Task F3_Sixteen_trades_keyed_during_the_close_all_count_on_the_sheet_or_are_refused()
    {
        Guid co, user;
        await using (var db = _pg.NewContext())
        {
            var b = await CreateAsync(db: db);
            await b.RateAsync(Currency.USD, 128.5m, 129.5m);
            await b.FloatAsync(home: 5_000_000, usd: 10_000, usdCostPerUnit: 128m);
            co = b.Co; user = b.UserId;
        }
        ExchangeService Fx(AppDbContext db) => new(db, new SystemLogService(db, NullLogger<SystemLogService>.Instance));

        var trades = Enumerable.Range(0, 16).Select(async i =>
        {
            await Task.Delay(i * 3);
            await using var db = _pg.NewContext();
            return await Fx(db).CreateExchangeAsync(co, user, Buy(39));
        }).ToList();
        var close = Task.Run(async () =>
        {
            await Task.Delay(20);
            await using var db = _pg.NewContext();
            var f = await db.ExchangeFloats.AsNoTracking().SingleAsync(x => x.CompanyId == co);
            return await Fx(db).RecordClosingFloatAsync(co, user, new ClosingFloatDto(f.KesBalance, f.UsdBalance, null));
        });
        await Task.WhenAll(trades.Cast<Task>().Append(close));
        Assert.True(close.Result.Success, close.Result.Message);

        await using var check = _pg.NewContext();
        var sheet = await check.DailyExchangeSummaries.SingleAsync(d => d.CompanyId == co);
        var saved = await check.ExchangeTransactions.CountAsync(e => e.CompanyId == co && e.Status == "Completed" && !e.IsDeleted);
        Assert.Equal(saved, sheet.ExchangeCount);   // before: the sheet said 0 and the books held 1
        Assert.True(trades.All(t => t.Result.Success || t.Result.Message.Contains("closed")), string.Join(" | ", trades.Where(t => !t.Result.Success).Select(t => t.Result.Message)));
    }

    [PostgresFact]
    public async Task F3_The_opening_count_the_close_and_trades_at_the_same_moment_never_deadlock()
    {
        Guid co, user;
        await using (var db = _pg.NewContext())
        {
            var b = await CreateAsync(db: db);
            await b.RateAsync(Currency.USD, 128.5m, 129.5m);
            await b.FloatAsync(home: 5_000_000, usd: 10_000, usdCostPerUnit: 128m);
            co = b.Co; user = b.UserId;
        }
        ExchangeService Fx(AppDbContext db) => new(db, new SystemLogService(db, NullLogger<SystemLogService>.Instance));

        // the deep audit's case: four callers at once, opening and closing among them
        var work = new List<Task<bool>>();
        for (var i = 0; i < 6; i++)
        {
            work.Add(Task.Run(async () => { await using var db = _pg.NewContext(); await Fx(db).RecordOpeningFloatAsync(co, user, new OpeningFloatDto(5_000_000, 10_000, null)); return true; }));
            work.Add(Task.Run(async () => { await using var db = _pg.NewContext(); await Fx(db).RecordClosingFloatAsync(co, user, new ClosingFloatDto(5_000_000, 10_000, null)); return true; }));
            work.Add(Task.Run(async () => { await using var db = _pg.NewContext(); await Fx(db).CreateExchangeAsync(co, user, Buy(10)); return true; }));
        }
        var all = Task.WhenAll(work);
        var finished = await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(60)));
        Assert.Same(all, finished);   // nothing hung
        await all;                    // and nothing threw (a deadlock throws 40P01, which answered 503)
    }
}
