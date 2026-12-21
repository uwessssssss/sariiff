using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>Counts the SQL commands a context sends.</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    public int Count;
    public List<string> Sql { get; } = new();

    private void Seen(DbCommand c) { Interlocked.Increment(ref Count); lock (Sql) Sql.Add(c.CommandText); }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    { Seen(command); return ValueTask.FromResult(result); }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<object> result, CancellationToken cancellationToken = default)
    { Seen(command); return ValueTask.FromResult(result); }

    public void Reset() { Count = 0; lock (Sql) Sql.Clear(); }
}

/// <summary>
/// Audit L11–L13 (owner 21 Dec 2026, "go"): account lists, history-wide reports and text search,
/// run on real PostgreSQL so the SQL itself is what's tested.
/// </summary>
public class QuerySpeedPostgresTests : IClassFixture<PostgresDatabase>
{
    private readonly PostgresDatabase _pg;
    public QuerySpeedPostgresTests(PostgresDatabase pg) => _pg = pg;

    private (AppDbContext Db, CommandCounter Counter) Counted()
    {
        var counter = new CommandCounter();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_pg.ConnectionString).AddInterceptors(counter).Options);
        return (db, counter);
    }

    private static async Task<List<BankAccount>> ExtraBanksAsync(Bureau b, int n)
    {
        var banks = Enumerable.Range(1, n).Select(i => new BankAccount
        {
            CompanyId = b.Co, Currency = Currency.KES, Code = $"BA-X{i}", BankName = $"Bank {i}", AccountNumber = $"55{i:D6}", AccountName = "Test Bureau",
        }).ToList();
        b.Db.BankAccounts.AddRange(banks);
        await b.Db.SaveChangesAsync();
        foreach (var bank in banks)
            Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId,
                Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Bank, bank.Id, 1_000))).Success);
        return banks;
    }

    [PostgresFact]
    public async Task L11_The_bank_list_costs_the_same_queries_for_8_accounts_as_for_2_and_its_totals_match_each_account()
    {
        var (db, counter) = Counted();
        await using var _ = db;
        var b = await CreateAsync(db: db);
        var svc = new BankAccountService(db);

        counter.Reset();
        var few = await svc.GetAllAsync(b.Co);
        var fewQueries = counter.Count;

        var extra = await ExtraBanksAsync(b, 6);
        counter.Reset();
        var many = await svc.GetAllAsync(b.Co);
        Assert.Equal(fewQueries, counter.Count);   // before: 2 more queries for every account
        Assert.Equal(few.Data!.Count + 6, many.Data!.Count);

        foreach (var row in many.Data!)
        {
            var one = (await svc.GetByIdAsync(b.Co, row.Id)).Data!;
            Assert.Equal(one.TotalDebit, row.TotalDebit);
            Assert.Equal(one.TotalCredit, row.TotalCredit);
            Assert.Equal(one.NetMovement, row.NetMovement);
        }
        Assert.All(many.Data!.Where(r => extra.Any(e => e.Id == r.Id)), r => Assert.Equal(1_000m, r.TotalDebit));
    }

    [PostgresFact]
    public async Task L11_The_wallet_and_till_lists_are_one_pass_too_and_match_each_account()
    {
        var (db, counter) = Counted();
        await using var _ = db;
        var b = await CreateAsync(db: db);
        await b.TestRatesAsync();
        var tx = b.Transactions();
        Assert.True((await tx.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Mpesa, b.Wallet.Id, 2_500))).Success);
        Assert.True((await tx.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 4_000))).Success);

        var wallets = new MpesaAgentService(db);
        var tills = new CashAccountService(db);
        counter.Reset();
        var w = (await wallets.GetAllAsync(b.Co)).Data!;
        var wq = counter.Count;
        counter.Reset();
        var t = (await tills.GetAllAsync(b.Co)).Data!;
        var tq = counter.Count;
        Assert.True(wq <= 4, $"wallet list: {wq} queries");   // the wallets, two totals, the home currency
        Assert.True(tq <= 3, $"till list: {tq} queries for {t.Count} tills");   // the tills, two totals

        foreach (var row in w)
            Assert.Equal((await wallets.GetByIdAsync(b.Co, row.Id)).Data!.NetMovement, row.NetMovement);
        foreach (var row in t)
            Assert.Equal((await tills.GetByIdAsync(b.Co, row.Id)).Data!.NetMovement, row.NetMovement);
        Assert.Equal(4_000m, t.Single(x => x.Id == b.Cash.Id).TotalDebit);
    }

    [PostgresFact]
    public async Task L12_Expense_stats_are_summed_in_the_database_and_count_this_month_only_once()
    {
        var (db, counter) = Counted();
        await using var _ = db;
        var b = await CreateAsync(db: db);
        var today = BureauClock.TodayLocal;
        var monthStart = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Expenses.AddRange(
            new Expense { CompanyId = b.Co, Code = "EXP-1", CategoryId = b.Rent.Id, Description = "Rent", Amount = 1_000, Currency = Currency.KES, ExpenseDate = monthStart },
            new Expense { CompanyId = b.Co, Code = "EXP-2", CategoryId = b.Rent.Id, Description = "Rent", Amount = 300, Currency = Currency.KES, ExpenseDate = monthStart.AddDays(-1) },
            new Expense { CompanyId = b.Co, Code = "EXP-3", CategoryId = b.Rent.Id, Description = "Fees", Amount = 20, Currency = Currency.USD, ExpenseDate = monthStart.AddMonths(-2) },
            new Expense { CompanyId = b.Co, Code = "EXP-4", CategoryId = b.Rent.Id, Description = "Gone", Amount = 999, Currency = Currency.KES, ExpenseDate = monthStart, IsDeleted = true });
        await db.SaveChangesAsync();

        counter.Reset();
        var s = (await new ExpenseService(db, new SystemLogService(db, Microsoft.Extensions.Logging.Abstractions.NullLogger<SystemLogService>.Instance)).GetStatsAsync(b.Co)).Data!;
        Assert.Equal(1_300m, s.TotalKES);
        Assert.Equal(20m, s.TotalUSD);
        Assert.Equal(1_000m, s.ThisMonthKES);
        Assert.Equal(0m, s.ThisMonthUSD);
        Assert.DoesNotContain(counter.Sql, q => q.Contains("\"Description\"") && q.Contains("FROM \"Expenses\""));   // no whole rows loaded
    }

    [PostgresFact]
    public async Task L12_Large_exchanges_are_picked_in_the_database_and_client_history_totals_come_from_it()
    {
        var (db, counter) = Counted();
        await using var _ = db;
        var b = await CreateAsync(db: db);
        ExchangeTransaction Ex(string code, decimal given, Currency cg, decimal received, Currency cr, int daysAgo, Guid? client = null) => new()
        {
            CompanyId = b.Co, Code = code, Direction = cg == Currency.KES ? ExchangeDirection.KesToForeign : ExchangeDirection.ForeignToKes, Status = "Completed",
            AmountGiven = given, CurrencyGiven = cg, AmountReceived = received, CurrencyReceived = cr, Profit = 10, ProfitCurrency = Currency.KES,
            ClientId = client, TransactionDate = DateTime.UtcNow.AddDays(-daysAgo),
        };
        db.ExchangeTransactions.AddRange(
            Ex("EXC-BIG-1", 2_000_000, Currency.KES, 15_000, Currency.USD, 3, b.Amina.Id),
            Ex("EXC-BIG-2", 10_000, Currency.USD, 1_285_000, Currency.KES, 2, b.Amina.Id),
            Ex("EXC-SMALL", 100, Currency.USD, 12_850, Currency.KES, 1, b.Amina.Id));
        await db.SaveChangesAsync();
        var fx = b.Exchange();

        var large = (await fx.GetLargeTransactionsAsync(b.Co, DateTime.UtcNow.AddDays(-10), DateTime.UtcNow, 1_000_000)).Data!;
        Assert.Equal(new[] { "EXC-BIG-1", "EXC-BIG-2" }, large.Select(l => l.Code).OrderBy(c => c));

        counter.Reset();
        var h = (await fx.GetClientExchangeHistoryAsync(b.Co, b.Amina.Id)).Data!;
        Assert.Equal(3, h.TotalExchanges);
        Assert.Equal(2_000_000m + 1_285_000m + 12_850m, h.TotalKesExchanged);
        Assert.Equal(15_000m + 10_000m + 100m, h.TotalUsdExchanged);
        Assert.Equal(30m, h.TotalProfitGenerated);
        Assert.Equal("EXC-SMALL", h.RecentExchanges.First().Code);
        Assert.True(h.FirstExchange < h.LastExchange);
        Assert.Contains(counter.Sql, q => q.Contains("FROM \"ExchangeTransactions\"") && q.Contains("LIMIT"));   // the list is the latest 20, not all
        Assert.Contains(counter.Sql, q => q.Contains("FROM \"ExchangeTransactions\"") && q.Contains("sum("));   // totals summed by the database
    }

    [PostgresFact]
    public async Task L13_Search_is_a_LIKE_the_indexes_can_serve_and_still_finds_any_case_and_literal_symbols()
    {
        var (db, counter) = Counted();
        await using var _ = db;
        var b = await CreateAsync(db: db);
        var tx = b.Transactions();
        Assert.True((await tx.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 100, description: "Rent for MARCH"))).Success);
        Assert.True((await tx.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 100, description: "Fee 50% off"))).Success);
        Assert.True((await tx.CreateAsync(b.Co, b.UserId, Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 100, description: "Fee 505 off"))).Success);

        async Task<List<string>> Find(string term)
        {
            var r = await tx.GetAllAsync(b.Co, 1, 50, new ReportFilterDto(null, null, null, null, null, Search: term));
            return r.Data!.Items.Select(i => i.Description).ToList();
        }

        counter.Reset();
        Assert.Equal(new[] { "Rent for MARCH" }, await Find("march"));
        Assert.Contains(counter.Sql, q => q.Contains("LIKE") && q.Contains("lower("));
        Assert.DoesNotContain(counter.Sql, q => q.Contains("strpos"));
        Assert.Equal(new[] { "Fee 50% off" }, await Find("50%"));   // % is a character, not "anything"
        Assert.Equal(2, (await Find("fee 50")).Count);

        // clients and exchanges search the same way
        counter.Reset();
        var clients = new ClientService(db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NoOp<SARIFF.Core.Interfaces.ITransactionService>.Create(), new CapturingSms(), new FakeConfig());
        var found = (await clients.GetAllAsync(b.Co, 1, 20, b.Amina.FullName.ToUpperInvariant())).Data!;
        Assert.Contains(found.Items, c => c.Id == b.Amina.Id);
        Assert.DoesNotContain(counter.Sql, q => q.Contains("strpos"));
    }

    [Theory]
    [InlineData("  Rent ", "%rent%")]
    [InlineData("50%", "%50\\%%")]
    [InlineData("a_b", "%a\\_b%")]
    [InlineData("c:\\x", "%c:\\\\x%")]
    public void L13_A_typed_term_becomes_a_literal_pattern(string typed, string pattern) =>
        Assert.Equal(pattern, SearchText.Pattern(typed));
}
