using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// Speed (audit of 16 Dec 2026, group 2): the server now loads only what a screen shows and has
/// the database sum the rest. These tests hold the figures to what the whole-history version gave:
/// each one works the expected numbers out from every posting by hand.
/// (How fast it is with a busy bureau is measured by tests/e2e/perf.mjs.)
/// </summary>
public class SpeedTests
{
    private static DateTime DaysAgo(int days) => DateTime.UtcNow.AddDays(-days);

    // SP1 (H8) ------------------------------------------------------------------------------------
    /// <summary>Reconciliation counts per account, now two grouped queries: a float transfer (one
    /// account on both sides) counts once, a posting between two tills counts on each.</summary>
    [Fact]
    public async Task SP1_Reconciliation_counts_each_posting_once_per_account()
    {
        var b = await CreateAsync();
        b.Bank.Balance = 100_000; b.Cash.Balance = 50_000; await b.Db.SaveChangesAsync();
        var t = b.Transactions();
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Bank, b.Bank.Id, 1_000))).Success);
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Bank, b.Bank.Id, 2_000))).Success);
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Bank, b.Bank.Id, AccountType.Cash, b.Cash.Id, 5_000))).Success);   // bank → till
        await b.FloatAsync(home: 0);
        Assert.True((await b.Exchange().FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.KES, 4_000m, AccountType.Bank, b.Bank.Id, null, null))).Success);
        var first = b.Db.Transactions.OrderBy(x => x.CreatedAt).First();
        first.ReconciliationStatus = ReconciliationStatus.Matched;
        await b.Db.SaveChangesAsync();

        var rows = (await new ReconciliationService(b.Db).GetAccountsWithStatsAsync(b.Co)).Data!;

        var bank = rows.Single(r => r.AccountType == AccountType.Bank && r.Id == b.Bank.Id);
        Assert.Equal((3, 1, 0), (bank.PendingCount, bank.MatchedCount, bank.UnmatchedCount));   // 2 deposits, to the till, float (once)
        var cash = rows.Single(r => r.AccountType == AccountType.Cash && r.Id == b.Cash.Id);
        Assert.Equal((1, 0, 0), (cash.PendingCount, cash.MatchedCount, cash.UnmatchedCount));
    }

    // SP2 (M19) -----------------------------------------------------------------------------------
    /// <summary>The client portal builds only the lines a screen shows; every balance on them is
    /// the same as on the full ledger worked out here line by line.</summary>
    [Fact]
    public async Task SP2_Client_portal_lines_keep_their_real_balances_when_only_part_is_built()
    {
        var b = await CreateAsync();
        b.Amina.OpeningBalanceKES = 1_000; b.Amina.BalanceKES = 1_000; b.Cash.Balance = 1_000_000;
        await b.Db.SaveChangesAsync();
        var t = b.Transactions();
        // 30 postings over 30 days, oldest first: deposits, and every third a withdrawal.
        var expected = new List<(decimal Amount, decimal After)>();
        var running = 1_000m;
        for (var i = 0; i < 30; i++)
        {
            var amount = 100m + i * 10;
            var withdraw = i % 3 == 2;
            var r = await t.CreateAsync(b.Co, b.UserId, Posting(withdraw ? TransactionType.Debit : TransactionType.Credit, AccountType.Client, b.Amina.Id,
                AccountType.Cash, b.Cash.Id, amount, description: $"line {i}", date: DaysAgo(30 - i)));
            Assert.True(r.Success, r.Message);
            running += withdraw ? -amount : amount;
            expected.Add((amount, running));
        }
        Assert.Equal(running, b.Amina.BalanceKES);
        var newestFirst = Enumerable.Reverse(expected).ToList();
        var portal = new ClientPortalService(b.Db);

        // Every page, as the list shows it (newest first).
        for (var page = 1; page <= 5; page++)
        {
            var got = (await portal.GetTransactionsAsync(b.Co, b.Amina.Id, page, 7, new TransactionFilters())).Data!;
            Assert.Equal(30, got.TotalCount);
            var want = newestFirst.Skip((page - 1) * 7).Take(7).ToList();
            Assert.Equal(want.Select(w => w.Amount), got.Items.Select(x => x.Amount));
            Assert.Equal(want.Select(w => w.After), got.Items.Select(x => x.BalanceAfter));
        }

        // The dashboard's last 10.
        var dash = (await portal.GetDashboardAsync(b.Co, b.Amina.Id)).Data!;
        Assert.Equal(newestFirst.Take(10).Select(w => w.After), dash.RecentTransactions.Select(x => x.BalanceAfter));
        Assert.Equal(running, dash.Profile.BalanceKES);
        Assert.Equal(expected.Select((w, i) => i % 3 == 2 ? 0 : w.Amount).Sum(), dash.Profile.TotalInKES);   // deposits only

        // One old line on its own (receipt / detail).
        var oldId = b.Db.Transactions.Single(x => x.Description == "line 4").Id;
        Assert.Equal(expected[4].After, (await portal.GetTransactionByIdAsync(b.Co, b.Amina.Id, oldId)).Data!.BalanceAfter);

        // A statement from 10 days ago opens on the balance at that day's start.
        var from = BureauClock.TodayLocal.AddDays(-10);
        var st = (await portal.GetStatementAsync(b.Co, b.Amina.Id, from, BureauClock.TodayLocal, Currency.KES)).Data!;
        var firstIn = st.Transactions.Last();   // newest first on the statement
        Assert.Equal(firstIn.BalanceBefore, st.OpeningBalance);
        Assert.Equal(running, st.ClosingBalance);
    }

    // SP3 (M17) -----------------------------------------------------------------------------------
    /// <summary>The P&L loads only the period's postings: accounts with history before it still
    /// start the period with that history (not as accounts opened in the period).</summary>
    [Fact]
    public async Task SP3_The_PL_net_worth_starts_from_the_history_before_the_period()
    {
        var b = await CreateAsync();   // no exchange float: no stock to revalue, so the check is available for any period
        b.Cash.Balance = 10_000; await b.Db.SaveChangesAsync();   // the till's opening, no posting
        var t = b.Transactions();
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 5_000, date: DaysAgo(40)))).Success);
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 1_000, date: DaysAgo(35)))).Success);
        Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 2_000))).Success);

        var r = (await new ProfitLossService(b.Db).GetAsync(b.Co, BureauClock.TodayLocal.AddDays(-7), BureauClock.TodayLocal)).Data!;

        Assert.True(r.NetWorth.Ok, $"{r.NetWorth.Message} | difference {r.NetWorth.Difference}");
        // At the start: till 10,000 + 5,000 − 1,000, less the 4,000 Amina is owed = 10,000.
        Assert.Equal(10_000m, r.NetWorth.Opening);
        Assert.Equal(10_000m, r.NetWorth.Closing);
        Assert.Equal(0m, r.NetWorth.OpeningBalances);   // nothing was opened in the period
    }

    // SP4 (M20) -----------------------------------------------------------------------------------
    /// <summary>A currency the bureau used only on the second side of an old posting still shows
    /// (found by "is there any?" per currency, not by reading the whole ledger).</summary>
    [Fact]
    public async Task SP4_A_currency_used_only_as_a_counter_currency_is_still_in_use()
    {
        var b = await CreateAsync();
        await b.TestRatesAsync();
        b.Amina.BalanceKES = 100_000; await b.Db.SaveChangesAsync();
        var row = Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Client, b.Baraka.Id, 14_000, Currency.KES,
            counterAmount: 100, counterCurrency: Currency.EUR, rate: 140, date: DaysAgo(200));
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, row)).Success);
        b.Db.ClientCurrencyBalances.RemoveRange(b.Db.ClientCurrencyBalances);   // nothing held in EUR any more
        await b.Db.SaveChangesAsync();

        var svc = new DashboardService(b.Db, b.Transactions(), new ExchangeRateService(b.Db));
        var cur = (await svc.GetCompanyCurrenciesAsync(b.Co)).Data!;

        Assert.Contains(cur.Currencies, c => c.Currency == Currency.EUR);
    }

    // SP5 (H7) ------------------------------------------------------------------------------------
    /// <summary>A till statement can carry only its newest lines; the opening, totals and closing
    /// still cover the whole period, and it says how many lines the period has.</summary>
    [Fact]
    public async Task SP5_A_statement_sends_its_newest_lines_with_the_whole_periods_totals()
    {
        var b = await CreateAsync();
        var t = b.Transactions();
        for (var i = 1; i <= 5; i++)
            Assert.True((await t.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 100m * i, date: DaysAgo(6 - i)))).Success);

        var svc = new CashAccountService(b.Db);
        var all = (await svc.GetStatementAsync(b.Co, Currency.KES, new StatementFilterDto(null, null, Currency.KES, null))).Data!;
        var newest = (await svc.GetStatementAsync(b.Co, Currency.KES, new StatementFilterDto(null, null, Currency.KES, null, Take: 2))).Data!;

        Assert.Equal((5, 5), (all.Transactions.Count, all.TotalLines));
        Assert.Equal((2, 5), (newest.Transactions.Count, newest.TotalLines));
        Assert.Equal(all.Transactions.Take(2).Select(l => l.Amount), newest.Transactions.Select(l => l.Amount));   // 500, 400
        Assert.Equal((all.OpeningBalance, all.ClosingBalance, all.TotalDebit, all.TotalCredit),
            (newest.OpeningBalance, newest.ClosingBalance, newest.TotalDebit, newest.TotalCredit));
        Assert.Equal(1_500m, newest.TotalDebit);
    }
}
