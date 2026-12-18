using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// Client credit limits (owner, 18 Dec 2026). Every client may owe the bureau up to their limit:
/// by default KES 100,000 (UGX 2,800,000 in Uganda); the manager may set up to KES 1,000,000
/// (UGX 28,000,000). Past the limit only the manager may post, or a cashier with the manager's
/// approval PIN. What a client owes is every balance below zero, valued at today's mid rate.
/// The cashier/manager split and the PIN on the screen are proved in tests/e2e/requirements.mjs.
/// </summary>
public class CreditLimitTests
{
    private static async Task<Bureau> ReadyAsync(Currency home = Currency.KES)
    {
        var b = await Bureau.CreateAsync(home);
        await b.RateAsync(Currency.USD, home == Currency.UGX ? 3_600m : 128m, home == Currency.UGX ? 3_800m : 132m);
        b.Cash.Balance = 50_000_000; b.CashUsd.Balance = 10_000; await b.Db.SaveChangesAsync();
        return b;
    }

    private static CreateTransactionDto Withdraw(Bureau b, decimal amount, Currency? cur = null) =>
        Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash,
            cur == Currency.USD ? b.CashUsd.Id : cur == Currency.EUR ? b.CashEur.Id : b.Cash.Id, amount, cur ?? b.Home);

    // CL1 -----------------------------------------------------------------------------------
    [Fact]
    public async Task CL1_The_default_limit_is_KES_100000_and_only_the_manager_may_go_past_it()
    {
        var b = await ReadyAsync();
        var t = b.Transactions();

        Assert.True((await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 100_000m))).Success);   // exactly at the limit
        Assert.Equal(-100_000m, b.Amina.BalanceKES);

        var past = await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 1m));
        Assert.False(past.Success);
        Assert.Contains("past their credit limit of KES 100,000.00", past.Message);
        Assert.Equal(-100_000m, b.Amina.BalanceKES);
        Assert.NotNull(t.LastCreditBreach);
        Assert.Equal((100_001m, 100_000m), (t.LastCreditBreach!.Owed, t.LastCreditBreach.Limit));

        var mgr = b.Transactions();
        Assert.True((await mgr.CreateAsync(b.Co, b.UserId, Withdraw(b, 1m), mayExceedCreditLimit: true)).Success);
        Assert.Equal(-100_001m, b.Amina.BalanceKES);
        Assert.NotNull(mgr.LastCreditBreach);   // kept, so the controller can tell the manager
    }

    // CL2 -----------------------------------------------------------------------------------
    [Fact]
    public async Task CL2_A_Ugandan_bureau_starts_every_client_at_UGX_2800000()
    {
        Assert.Equal(2_800_000m, CreditLimits.Default(Currency.UGX));
        Assert.Equal(28_000_000m, CreditLimits.Max(Currency.UGX));
        var b = await ReadyAsync(Currency.UGX);
        var t = b.Transactions();
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 2_800_000m))).Success);
        var past = await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 1_000m));
        Assert.False(past.Success);
        Assert.Contains("past their credit limit of UGX 2,800,000.00", past.Message);
    }

    // CL3 -----------------------------------------------------------------------------------
    [Fact]
    public async Task CL3_A_limit_the_manager_raised_lets_the_regular_borrow_without_approval()
    {
        var b = await ReadyAsync();
        b.Amina.CreditLimit = 500_000m; await b.Db.SaveChangesAsync();
        var t = b.Transactions();
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 450_000m))).Success);
        Assert.Null(t.LastCreditBreach);
        var past = await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 60_000m));
        Assert.False(past.Success);
        Assert.Contains("would owe the bureau KES 510,000.00, past their credit limit of KES 500,000.00", past.Message);

        // A limit of 0: no credit at all.
        b.Baraka.CreditLimit = 0m; await b.Db.SaveChangesAsync();
        var none = await t.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Baraka.Id, AccountType.Cash, b.Cash.Id, 1m));
        Assert.False(none.Success);
    }

    // CL4 -----------------------------------------------------------------------------------
    /// <summary>Owing in two currencies counts together: KES 60,000 plus USD 400 at mid 130 is KES 112,000.</summary>
    [Fact]
    public async Task CL4_Debts_in_every_currency_count_together_at_the_mid_rate()
    {
        var b = await ReadyAsync();
        var t = b.Transactions();
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 60_000m))).Success);
        var usd = await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 400m, Currency.USD));
        Assert.False(usd.Success);
        Assert.Contains("would owe the bureau KES 112,000.00", usd.Message);
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 300m, Currency.USD))).Success);   // 60,000 + 39,000 = 99,000
        Assert.Equal(-300m, b.Amina.BalanceUSD);
    }

    // CL5 -----------------------------------------------------------------------------------
    /// <summary>A currency owed that has no rate can't be valued, so it needs the manager.</summary>
    [Fact]
    public async Task CL5_Owing_a_currency_with_no_rate_set_needs_the_manager()
    {
        var b = await ReadyAsync();
        b.CashEur.Balance = 1_000; await b.Db.SaveChangesAsync();
        var t = b.Transactions();
        var eur = await t.CreateAsync(b.Co, b.UserId, Withdraw(b, 10m, Currency.EUR));
        Assert.False(eur.Success);
        Assert.Contains("EUR, which has no rate set", eur.Message);
        Assert.Equal(new[] { Currency.EUR }, t.LastCreditBreach!.Unvalued);
    }

    // CL6 -----------------------------------------------------------------------------------
    [Fact]
    public async Task CL6_The_managers_approval_PIN_is_checked_and_locks_after_five_wrong_tries()
    {
        var b = await ReadyAsync();
        Assert.Contains("hasn't set an approval PIN", await ManagerPin.CheckAsync(b.Db, b.Co, "1234"));

        ManagerPin.Set(b.Company, "4826"); await b.Db.SaveChangesAsync();
        Assert.Null(await ManagerPin.CheckAsync(b.Db, b.Co, "4826"));
        Assert.Contains("4 tries left", await ManagerPin.CheckAsync(b.Db, b.Co, "1111"));
        for (var i = 0; i < 4; i++) await ManagerPin.CheckAsync(b.Db, b.Co, "1111");
        Assert.Contains("Too many wrong manager PINs", await ManagerPin.CheckAsync(b.Db, b.Co, "4826"));   // even the right one waits
        Assert.False(ManagerPin.IsValidShape("12a4"));
    }

    // CL7 -----------------------------------------------------------------------------------
    [Fact]
    public async Task CL7_A_limit_runs_from_zero_to_the_maximum_and_the_client_shows_it()
    {
        var b = await ReadyAsync();
        var clients = new ClientService(b.Db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NoOp<SARIFF.Core.Interfaces.ITransactionService>.Create(), new CapturingSms(), new FakeConfig());
        UpdateClientDto Limit(decimal? l) => new(null, null, b.Amina.WhatsAppNumber, null, null, l);

        var shown = await clients.GetByIdAsync(b.Co, b.Amina.Id);
        Assert.Equal((100_000m, true), (shown.Data!.CreditLimit, shown.Data.CreditLimitIsDefault));

        Assert.False((await clients.UpdateAsync(b.Co, b.Amina.Id, Limit(1_000_001m))).Success);
        Assert.False((await clients.UpdateAsync(b.Co, b.Amina.Id, Limit(-1m))).Success);
        var raised = await clients.UpdateAsync(b.Co, b.Amina.Id, Limit(500_000m));
        Assert.True(raised.Success, raised.Message);
        Assert.Equal((500_000m, false), (raised.Data!.CreditLimit, raised.Data.CreditLimitIsDefault));
        Assert.Equal(500_000m, (await b.Db.Users.SingleAsync(u => u.Id == b.Amina.Id)).CreditLimit);
    }
}
