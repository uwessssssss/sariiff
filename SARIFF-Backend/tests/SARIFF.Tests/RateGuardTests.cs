using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// Rate guards (19 Dec 2026): stress test S1, fix list N1, N2, M7. N5, M6 and M9 sit in the
/// controllers and are proven on the running API (requirements.mjs).
/// </summary>
public class RateGuardTests
{
    private static ManagerAlerts Alerts(Bureau b) => new(b.Db, NoOp<IPushNotificationService>.Create(), NullLogger<ManagerAlerts>.Instance);

    private static async Task<Guid> CashierAsync(Bureau b)
    {
        var s = new StaffMember { CompanyId = b.Co, FullName = "Grace Nakato", PhoneNumber = "0700000001", PasswordHash = "x" };
        b.Db.StaffMembers.Add(s);
        await b.Db.SaveChangesAsync();
        return s.Id;
    }

    [Fact]
    public async Task RG1_S1_A_board_rate_typo_is_refused_to_a_cashier_and_needs_the_managers_confirmation()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 130m, 132m);
        var cashier = await CashierAsync(b);
        var a = Alerts(b);
        var before = await a.CurrentRateAsync(b.Co, Currency.USD);

        var typo = await a.RateMoveRefusalAsync(b.Co, cashier, Currency.USD, before, 1300m, 1320m, confirmed: true);
        Assert.NotNull(typo);
        Assert.False(typo!.Value.CanConfirm);   // a cashier can't confirm it away
        Assert.Contains("900% away from the current 130/132", typo.Value.Message);

        var manager = await a.RateMoveRefusalAsync(b.Co, b.UserId, Currency.USD, before, 1300m, 1320m, confirmed: false);
        Assert.True(manager!.Value.CanConfirm);
        Assert.Null(await a.RateMoveRefusalAsync(b.Co, b.UserId, Currency.USD, before, 1300m, 1320m, confirmed: true));

        Assert.Null(await a.RateMoveRefusalAsync(b.Co, cashier, Currency.USD, before, 131m, 133m, confirmed: false));   // an ordinary move
        Assert.Null(await a.RateMoveRefusalAsync(b.Co, cashier, Currency.EUR, null, 140m, 144m, confirmed: false));      // a first rate
    }

    [Fact]
    public async Task RG2_M7_A_cashiers_first_rate_for_a_currency_tells_the_manager()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var cashier = await CashierAsync(b);

        Assert.True(await Alerts(b).RateChangedAsync(b.Co, cashier, Currency.EUR, null, 140m, 144m));

        var alert = await b.Db.OfficeAlerts.IgnoreQueryFilters().SingleAsync(x => x.CompanyId == b.Co);
        Assert.Equal("First EUR rate set", alert.Title);
        Assert.Contains("Grace Nakato set the first EUR rate: 140/144", alert.Body);
        Assert.False(await Alerts(b).RateChangedAsync(b.Co, b.UserId, Currency.EUR, null, 160m, 164m));   // the manager's own
    }

    [Fact]
    public async Task RG3_N1_A_two_currency_posting_needs_a_rate_to_be_checked_against()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 128m, 132m);
        b.Amina.OpeningBalanceKES = b.Amina.BalanceKES = 100_000;
        await b.Db.SaveChangesAsync();
        var t = b.Transactions();

        // EUR has no rate: USD 100 against EUR 50,000 used to go straight through.
        var none = await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.CashEur.Id, 1_000, Currency.KES, 500m, Currency.EUR));
        Assert.False(none.Success);
        Assert.Contains("Set today's rate for EUR first", none.Message);

        var ok = await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.CashUsd.Id, 13_000, Currency.KES, 100m, Currency.USD));
        Assert.True(ok.Success, ok.Message);
    }

    [Fact]
    public async Task RG4_N2_Under_a_rate_lock_a_cashiers_conversion_may_be_only_2_percent_off()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 128m, 132m);   // mid 130
        b.Amina.OpeningBalanceKES = b.Amina.BalanceKES = 100_000;
        b.Company.IsRateLocked = true;
        await b.Db.SaveChangesAsync();
        var cashier = await CashierAsync(b);
        var t = b.Transactions();
        // KES 14,000 for USD 100 is 7.1% off the mid of 130 (the fix list's 7.7% case, near enough).
        CreateTransactionDtoFor(out var off, b, 14_000m);

        var locked = await t.CreateAsync(b.Co, cashier, off);
        Assert.False(locked.Success);
        Assert.Contains("at most 2% while the manager has locked the rate", locked.Message);

        Assert.True((await t.CreateAsync(b.Co, b.UserId, off)).Success);   // the manager: the 10% typo guard only
        b.Company.IsRateLocked = false;
        await b.Db.SaveChangesAsync();
        CreateTransactionDtoFor(out var again, b, 14_000m);
        Assert.True((await t.CreateAsync(b.Co, cashier, again)).Success);   // unlocked: 10%
    }

    private static void CreateTransactionDtoFor(out SARIFF.Core.DTOs.CreateTransactionDto dto, Bureau b, decimal kes) =>
        dto = Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.CashUsd.Id, kes, Currency.KES, 100m, Currency.USD);   // USD 100 cash in, the client credited in KES
}
