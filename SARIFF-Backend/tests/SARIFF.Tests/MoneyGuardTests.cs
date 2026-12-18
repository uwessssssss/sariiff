using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// Money guards (audit of 16 Dec 2026, "SARIFF full quality audit"; owner's decisions of 17 Dec:
/// settling profit and the large-transaction limit are the manager's, float withdrawals alert the
/// manager, and a client may go below zero only when the manager allows them credit; since 18 Dec, within a credit limit).
/// Each test reproduces the audit's finding first: it fails on main at 0915d3d.
/// The manager-only endpoints and the manager's alerts are proved in tests/e2e/requirements.mjs.
/// </summary>
public class MoneyGuardTests
{
    private static async Task<Bureau> ReadyAsync()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        await b.RateAsync(Currency.USD, 128m, 132m);
        await b.FloatAsync(home: 1_000_000);
        return b;
    }

    private static CreateExchangeDto Trade(ExchangeType type, ExchangeDirection dir, decimal amount, Guid? client = null, decimal? custom = null) =>
        new(client, type, dir, amount, custom, null, client == null ? "Walk-in" : null, null, Currency.USD);

    // MG1 (H2) -----------------------------------------------------------------------------------
    /// <summary>
    /// Amina converts KES 13,000 to USD 100 from her account, withdraws the USD 100, then the
    /// exchange is voided. It used to go through: she ended at USD 0 and KES 13,000 handed back,
    /// owing the bureau USD 100 (the audit's KES −12,800 case).
    /// </summary>
    [Fact]
    public async Task MG1_A_void_after_the_client_withdrew_what_they_received_is_refused()
    {
        var b = await ReadyAsync();
        b.Amina.BalanceKES = 13_200; b.CashUsd.Balance = 500; await b.Db.SaveChangesAsync();
        var fx = b.Exchange();
        var ex = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.FromAccount, ExchangeDirection.KesToForeign, 13_200, b.Amina.Id));
        Assert.True(ex.Success, ex.Message);
        Assert.Equal(100m, b.Amina.BalanceUSD);
        var paidOut = await b.Transactions().CreateAsync(b.Co, b.UserId,
            Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.CashUsd.Id, 100m, Currency.USD));
        Assert.True(paidOut.Success, paidOut.Message);

        var v = await fx.VoidExchangeAsync(b.Co, b.UserId, ex.Data!.Id, "wrong client");

        Assert.False(v.Success);
        Assert.Contains("already used", v.Message);
        Assert.Equal((0m, 0m), (b.Amina.BalanceUSD, b.Amina.BalanceKES));
        Assert.Equal("Completed", b.Db.ExchangeTransactions.Single(e => e.Id == ex.Data.Id).Status);

        // Whatever the client's credit limit (owner, 18 Dec 2026): take it back from the client first.
        b.Amina.CreditLimit = 1_000_000m; await b.Db.SaveChangesAsync();
        Assert.False((await fx.VoidExchangeAsync(b.Co, b.UserId, ex.Data.Id, "wrong client")).Success);
        Assert.Equal((0m, 0m), (b.Amina.BalanceUSD, b.Amina.BalanceKES));
    }

    // MG2 (H3) -----------------------------------------------------------------------------------
    /// <summary>USD 100 against KES 50,000 (rate 500 at a 128/132 board) used to post.</summary>
    [Fact]
    public async Task MG2_A_two_currency_posting_must_be_near_the_bureaus_rate()
    {
        var b = await ReadyAsync();
        b.Amina.BalanceUSD = 1_000; b.Cash.Balance = 100_000; await b.Db.SaveChangesAsync();
        var t = b.Transactions();

        var wild = await t.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id,
            AccountType.Cash, b.Cash.Id, 100m, Currency.USD, counterAmount: 50_000m, counterCurrency: Currency.KES));
        Assert.False(wild.Success);
        Assert.Contains("away from today's rates", wild.Message);
        Assert.Equal(100_000m, b.Cash.Balance);

        // 13,100 is 0.8% off mid 130: a normal conversion with a spread.
        var fair = await t.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id,
            AccountType.Cash, b.Cash.Id, 100m, Currency.USD, counterAmount: 12_900m, counterCurrency: Currency.KES));
        Assert.True(fair.Success, fair.Message);
        Assert.Equal(0.77m, await TransactionService.RateGapPercentAsync(b.Db, b.Co, 100m, Currency.USD, 12_900m, Currency.KES));

        // No rate set for a currency: nothing to compare with, so not blocked.
        Assert.Null(await TransactionService.RateGapPercentAsync(b.Db, b.Co, 100m, Currency.EUR, 1m, Currency.KES));
    }

    // MG3 (H5) -----------------------------------------------------------------------------------
    /// <summary>A custom buy at 139 against the bureau's own 132 sell rate was accepted.</summary>
    [Fact]
    public async Task MG3_A_custom_rate_cannot_cross_the_bureaus_other_side()
    {
        var b = await ReadyAsync();
        var fx = b.Exchange();

        var buyHigh = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.Cash, ExchangeDirection.ForeignToKes, 100, custom: 139m));
        Assert.False(buyHigh.Success);
        Assert.Contains("above today's sell rate 132", buyHigh.Message);

        b.Db.ExchangeFloats.Single(f => f.CompanyId == b.Co).UsdBalance = 1_000; await b.Db.SaveChangesAsync();
        var sellLow = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.Cash, ExchangeDirection.KesToForeign, 12_000, custom: 120m));
        Assert.False(sellLow.Success);
        Assert.Contains("below today's buy rate 128", sellLow.Message);

        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.Cash, ExchangeDirection.ForeignToKes, 100, custom: 131m))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.Cash, ExchangeDirection.KesToForeign, 13_000, custom: 130m))).Success);
    }

    // MG4 (H6) -----------------------------------------------------------------------------------
    /// <summary>
    /// A bank holding 100,000 funds the float with 40,000: it holds 60,000. Its totals counted the
    /// single-account float posting on both legs, so net movement read 100,000.
    /// </summary>
    [Fact]
    public async Task MG4_Account_totals_count_a_single_account_posting_once()
    {
        var b = await ReadyAsync();
        b.Bank.Balance = 100_000; await b.Db.SaveChangesAsync();
        var funded = await b.Exchange().FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 40_000m, AccountType.Bank, b.Bank.Id, null, null));
        Assert.True(funded.Success, funded.Message);

        var bank = (await new BankAccountService(b.Db).GetByIdAsync(b.Co, b.Bank.Id)).Data!;

        Assert.Equal(60_000m, bank.Balance);
        Assert.Equal((0m, 40_000m), (bank.TotalDebit, bank.TotalCredit));
    }

    // MG5 (M2) -----------------------------------------------------------------------------------
    /// <summary>
    /// A client-account exchange earns a spread but no cash crosses the counter. Its profit went
    /// into the float's settleable profit, so Settle Profit paid KES 100 out of float cash that
    /// never received it (float 1,000,000 → 999,900).
    /// </summary>
    [Fact]
    public async Task MG5_Client_account_profit_cannot_be_settled_out_of_the_float()
    {
        var b = await ReadyAsync();
        b.Amina.BalanceUSD = 100; await b.Db.SaveChangesAsync();
        var fx = b.Exchange();
        var ex = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.FromAccount, ExchangeDirection.ForeignToKes, 100, b.Amina.Id));
        Assert.True(ex.Success, ex.Message);
        Assert.Equal(200m, ex.Data!.Profit);                     // 100 × 130 mid − 12,800 paid at 128

        var f = b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co);
        Assert.Equal(0m, f.KesProfit);
        Assert.False(b.Db.ExchangeTransactions.Single(e => e.Id == ex.Data.Id).ProfitInFloat);
        var settle = await fx.SettleProfitAsync(b.Co, b.UserId, new SettleProfitDto(Currency.KES, 200m, AccountType.Bank, b.Bank.Id, null));
        Assert.False(settle.Success);
        Assert.Equal(1_000_000m, f.KesBalance);

        // Voiding it takes nothing out of the float's profit either.
        Assert.True((await fx.VoidExchangeAsync(b.Co, b.UserId, ex.Data.Id, "wrong")).Success);
        Assert.Equal(0m, f.KesProfit);

        // A cash trade's profit is still settleable.
        f.UsdBalance = 100; f.UsdTotalCost = 12_800; f.UsdAverageCost = 128; await b.Db.SaveChangesAsync();
        var sale = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.Cash, ExchangeDirection.KesToForeign, 13_200));
        Assert.True(sale.Success, sale.Message);
        Assert.Equal(400m, f.KesProfit);
        Assert.True(b.Db.ExchangeTransactions.Single(e => e.Id == sale.Data!.Id).ProfitInFloat);
    }

    // MG6 (M2, data) -----------------------------------------------------------------------------
    /// <summary>
    /// Client-account exchanges made between 16 Dec and this fix put their profit in the float's
    /// settleable profit. The super admin's correction takes it out, once, and moves nothing else.
    /// </summary>
    [Fact]
    public async Task MG6_The_correction_takes_client_account_profit_out_of_the_floats_settleable_profit_once()
    {
        var b = await ReadyAsync();
        b.Amina.BalanceUSD = 100; await b.Db.SaveChangesAsync();
        var fx = b.Exchange();
        var ex = (await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.FromAccount, ExchangeDirection.ForeignToKes, 100, b.Amina.Id))).Data!;
        // As the code of 16 Dec booked it:
        var row = b.Db.ExchangeTransactions.Single(e => e.Id == ex.Id);
        row.ProfitInFloat = true;
        var f = b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co);
        f.KesProfit = 200;
        await b.Db.SaveChangesAsync();

        var preview = Assert.Single((await fx.CorrectAccountExchangesAsync(b.Co, apply: false, b.UserId)).Data!);
        Assert.Equal((0, 200m), (preview.ExchangesCorrected, preview.SettleableProfitRemoved));
        Assert.Equal(200m, b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co).KesProfit);   // a preview writes nothing

        Assert.True((await fx.CorrectAccountExchangesAsync(b.Co, apply: true, b.UserId)).Success);
        f = b.Db.ExchangeFloats.Single(x => x.CompanyId == b.Co);
        Assert.Equal((0m, 1_000_000m), (f.KesProfit, f.KesBalance));
        Assert.False(b.Db.ExchangeTransactions.Single(e => e.Id == ex.Id).ProfitInFloat);
        Assert.Empty((await fx.CorrectAccountExchangesAsync(b.Co, apply: false, b.UserId)).Data!);
    }

    // MG7 (M13) ----------------------------------------------------------------------------------
    /// <summary>The daily float sheet counted client-account exchanges, which don't move the float.</summary>
    [Fact]
    public async Task MG7_The_daily_float_sheet_counts_only_trades_that_crossed_the_counter()
    {
        var b = await ReadyAsync();
        b.Amina.BalanceUSD = 100; await b.Db.SaveChangesAsync();
        var fx = b.Exchange();
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.FromAccount, ExchangeDirection.ForeignToKes, 100, b.Amina.Id))).Success);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeType.Cash, ExchangeDirection.ForeignToKes, 50))).Success);

        var day = (await fx.GetTodaySummaryAsync(b.Co)).Data!;

        Assert.Equal(1, day.ExchangeCount);
        Assert.Equal((50m, 6_400m), (day.UsdVolumeIn, day.KesVolumeOut));
        // Opening + in − out = closing: the sheet adds up.
        Assert.Equal(day.ClosingKes, day.OpeningKes + day.KesVolumeIn - day.KesVolumeOut);
        Assert.Equal(day.ClosingUsd, day.OpeningUsd + day.UsdVolumeIn - day.UsdVolumeOut);
    }

    // MG8 (M14) ----------------------------------------------------------------------------------
    /// <summary>Deleting an expense left its posting Pending, so reconciliation expected the wrong balance.</summary>
    [Fact]
    public async Task MG8_A_deleted_expense_leaves_nothing_pending_in_reconciliation()
    {
        var b = await ReadyAsync();
        b.Bank.Balance = 50_000; await b.Db.SaveChangesAsync();
        var svc = new ExpenseService(b.Db, new SystemLogService(b.Db, NullLogger<SystemLogService>.Instance));
        var e = await svc.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "December rent", "Landlord", 20_000m, Currency.KES,
            PaymentMethod.Bank, AccountType.Bank, b.Bank.Id, null, DateTime.UtcNow));
        Assert.True(e.Success, e.Message);

        var d = await svc.DeleteAsync(b.Co, e.Data!.Id, b.UserId, "paid twice");

        Assert.True(d.Success, d.Message);
        var posting = await b.Db.Transactions.SingleAsync(t => t.Reference.StartsWith("EXP-"));
        Assert.Equal(ReconciliationStatus.Matched, posting.ReconciliationStatus);
        Assert.Contains("paid twice", posting.DeleteReason);
        Assert.Equal(0, await b.Db.Transactions.CountAsync(t => t.ReconciliationStatus == ReconciliationStatus.Pending));
        Assert.Equal(50_000m, b.Bank.Balance);
    }

    // MG9 (M15) ----------------------------------------------------------------------------------
    /// <summary>The general posting screen took an expense category as an account: a till gained money "from" it.</summary>
    [Fact]
    public async Task MG9_The_general_posting_screen_refuses_expense_and_income_accounts()
    {
        var b = await ReadyAsync();
        var t = b.Transactions();

        var fromExpense = await t.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Expense, b.Rent.Id, AccountType.Cash, b.Cash.Id, 5_000m));

        Assert.False(fromExpense.Success);
        Assert.Contains("Expenses page", fromExpense.Message);
        Assert.Equal(0m, b.Cash.Balance);
        Assert.Equal(0, await b.Db.Transactions.CountAsync());
    }

    // MG10 (M16) ---------------------------------------------------------------------------------
    /// <summary>
    /// A withdrawal could take any client below zero. Since 18 Dec a client may owe up to their credit
    /// limit (KES 100,000 by default); past it only the manager may post (CreditLimitTests has the rest).
    /// </summary>
    [Fact]
    public async Task MG10_A_client_goes_below_zero_only_within_their_credit_limit()
    {
        var b = await ReadyAsync();
        b.Amina.BalanceKES = 1_000; b.Cash.Balance = 300_000; await b.Db.SaveChangesAsync();
        var t = b.Transactions();
        CreateTransactionDto Withdraw(decimal amount) =>
            Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, amount);

        var over = await t.CreateAsync(b.Co, b.UserId, Withdraw(101_500m));
        Assert.False(over.Success);
        Assert.Contains("would owe the bureau KES 100,500.00, past their credit limit of KES 100,000.00", over.Message);
        Assert.Equal(1_000m, b.Amina.BalanceKES);

        Assert.True((await t.CreateAsync(b.Co, b.UserId, Withdraw(1_500m))).Success);   // within the limit
        Assert.Equal(-500m, b.Amina.BalanceKES);
    }

    // MG11 (M16, reversal) -----------------------------------------------------------------------
    /// <summary>
    /// Reversing a deposit the client already took out leaves them owing the bureau: allowed within
    /// their credit limit, refused past it.
    /// </summary>
    [Fact]
    public async Task MG11_Reversing_a_deposit_the_client_already_withdrew_stays_within_the_credit_limit()
    {
        var b = await ReadyAsync();
        b.Cash.Balance = 500_000; await b.Db.SaveChangesAsync();
        var t = b.Transactions();
        var deposit = await t.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 200_000m));
        Assert.True(deposit.Success, deposit.Message);
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Bureau.Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 150_000m))).Success);

        var rev = await t.DeleteAsync(b.Co, deposit.Data!.Id, b.UserId, new DeleteTransactionDto("posted to the wrong client"), b.Amina.Id);

        Assert.False(rev.Success);
        Assert.Contains("would owe the bureau KES 150,000.00, past their credit limit of KES 100,000.00", rev.Message);
        Assert.Equal(50_000m, b.Amina.BalanceKES);

        // The manager may (they post it, or approve a cashier's with their PIN).
        var mgr = await t.DeleteAsync(b.Co, deposit.Data.Id, b.UserId, new DeleteTransactionDto("posted to the wrong client"), b.Amina.Id, mayExceedCreditLimit: true);
        Assert.True(mgr.Success, mgr.Message);
        Assert.Equal(-150_000m, b.Amina.BalanceKES);
    }
}
