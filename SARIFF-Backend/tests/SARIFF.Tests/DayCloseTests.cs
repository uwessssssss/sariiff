using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>Day close and openings (stress test S3–S6, 19 Dec 2026).</summary>
public class DayCloseTests
{
    private static async Task<Bureau> FundedAsync()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.TestRatesAsync();
        b.Bank.OpeningBalance = b.Bank.Balance = 1_000_000;
        await b.Db.SaveChangesAsync();
        Assert.True((await b.Exchange().FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 500_000m, AccountType.Bank, b.Bank.Id, null, null))).Success);
        return b;
    }
    private static CreateExchangeDto Buy(decimal usd) => new(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, usd, null, null, "Walk-in", null, Currency.USD);

    [Fact]
    public async Task DC1_S4_A_closed_day_refuses_money_until_the_manager_reopens_it()
    {
        var b = await FundedAsync();
        var fx = b.Exchange();
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(100))).Success);
        var f = (await fx.GetFloatAsync(b.Co)).Data!;
        Assert.True((await fx.RecordClosingFloatAsync(b.Co, b.UserId, new ClosingFloatDto(f.KesBalance, f.UsdBalance, null))).Success);

        var trade = await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(50));
        Assert.False(trade.Success);
        Assert.Contains("Today was closed", trade.Message);
        Assert.False((await fx.FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 1_000m, AccountType.Bank, b.Bank.Id, null, null))).Success);
        Assert.False((await b.Transactions().CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 500))).Success);
        // A posting dated yesterday, a day nobody closed, still goes through.
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 500,
            date: BureauClock.DayStartUtc(BureauClock.TodayLocal.AddDays(-1)).AddHours(12)))).Success);

        var reopened = await fx.ReopenDayAsync(b.Co, b.UserId);
        Assert.True(reopened.Success, reopened.Message);
        Assert.False(reopened.Data!.IsClosed);
        Assert.Null(reopened.Data.KesVariance);
        Assert.Contains("Reopened at", (await b.Db.DailyExchangeSummaries.SingleAsync()).Notes);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(50))).Success);
        Assert.False((await fx.ReopenDayAsync(b.Co, b.UserId)).Success);   // not closed
    }

    [Fact]
    public async Task DC2_S5_The_sheet_counts_fundings_so_opening_plus_movements_equals_closing()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.TestRatesAsync();
        b.Bank.OpeningBalance = b.Bank.Balance = 1_000_000;
        await b.Db.SaveChangesAsync();
        var fx = b.Exchange();
        Assert.True((await fx.RecordOpeningFloatAsync(b.Co, b.UserId, new OpeningFloatDto(0, 0, null))).Success);
        Assert.True((await fx.FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 500_000m, AccountType.Bank, b.Bank.Id, null, null))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(100))).Success);   // KES out, USD in
        Assert.True((await fx.WithdrawFloatAsync(b.Co, b.UserId, new WithdrawFloatDto(Currency.KES, 20_000m, AccountType.Bank, b.Bank.Id, null))).Success);

        var d = (await fx.GetTodaySummaryAsync(b.Co)).Data!;

        var kes = d.Transfers!.Single(t => t.Currency == Currency.KES);
        Assert.Equal((500_000m, 20_000m), (kes.In, kes.Out));
        Assert.Equal(d.ClosingKes, d.OpeningKes + d.KesVolumeIn - d.KesVolumeOut + kes.In - kes.Out);
        Assert.Equal(d.ClosingUsd, d.OpeningUsd + d.UsdVolumeIn - d.UsdVolumeOut);
        Assert.Equal(0m, d.OpeningKesVariance);
    }

    [Fact]
    public async Task DC3_S6_An_opening_count_that_does_not_match_is_shown_and_tells_the_manager()
    {
        var b = await FundedAsync();   // the float holds KES 500,000 as the day begins... after it was funded today
        var fx = b.Exchange();
        var r = await fx.RecordOpeningFloatAsync(b.Co, b.UserId, new OpeningFloatDto(499_500m, 0, null));
        Assert.True(r.Success, r.Message);
        // Funded today, so the float as the day began was 0: the count is 499,500 over that.
        Assert.Equal(499_500m, r.Data!.OpeningKesVariance);
        Assert.Contains("differs from the float as the day began", r.Message);

        var staff = new StaffMember { CompanyId = b.Co, FullName = "Grace Nakato", PhoneNumber = "0700000001", PasswordHash = "x" };
        b.Db.StaffMembers.Add(staff);
        await b.Db.SaveChangesAsync();
        var alerts = new ManagerAlerts(b.Db, NoOp<IPushNotificationService>.Create(), NullLogger<ManagerAlerts>.Instance);
        Assert.True(await alerts.OpeningCountOffAsync(b.Co, staff.Id, Currency.KES, -500m, null));
        Assert.Contains("KES short by 500.00", (await b.Db.OfficeAlerts.IgnoreQueryFilters().SingleAsync()).Body);
        Assert.False(await alerts.OpeningCountOffAsync(b.Co, staff.Id, Currency.KES, 0m, 0m));
    }

    [Fact]
    public async Task DC4_S3_A_tills_opening_can_change_only_until_it_has_postings()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.TestRatesAsync();
        var tills = new CashAccountService(b.Db);
        Assert.True((await tills.UpdateAsync(b.Co, b.Cash.Id, new UpdateCashAccountDto(5_000m))).Success);   // setting up: fine

        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 700))).Success);
        var r = await tills.UpdateAsync(b.Co, b.Cash.Id, new UpdateCashAccountDto(9_000m));

        Assert.False(r.Success);
        Assert.Contains("already has postings", r.Message);
        Assert.Equal(5_700m, (await b.Db.CashAccounts.SingleAsync(c => c.Id == b.Cash.Id)).Balance);
    }
}
