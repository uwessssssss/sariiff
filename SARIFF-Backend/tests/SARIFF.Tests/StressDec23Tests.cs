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

/// <summary>Stress test 23 Dec 2026, S4 to S9 (S1, S3, S5 and S10 need PostgreSQL: below).</summary>
public class StressDec23Tests
{
    private static CreateExchangeDto Trade(ExchangeDirection d, decimal amount) => new(null, ExchangeType.Cash, d, amount, null, null, "Walk-in", null, Currency.USD);
    private static CreateExchangeDto Buy(decimal usd) => Trade(ExchangeDirection.ForeignToKes, usd);

    [Fact]
    public void S4_A_void_of_an_earlier_days_trade_shows_on_the_days_sheet_and_a_same_day_one_cancels_out()
    {
        var today = new (Currency, FloatMovementType, string?, decimal)[]
        {
            (Currency.USD, FloatMovementType.ExchangeIn, "EXC-2026-0009", 50m), (Currency.KES, FloatMovementType.ExchangeOut, "EXC-2026-0009", -6_400m),
            (Currency.USD, FloatMovementType.Adjustment, "VOID-EXC-2026-0009", -50m), (Currency.KES, FloatMovementType.Adjustment, "VOID-EXC-2026-0009", 6_400m),
            (Currency.USD, FloatMovementType.Adjustment, "VOID-EXC-2026-0002", -100m), (Currency.KES, FloatMovementType.Adjustment, "VOID-EXC-2026-0002", 12_800m),
            (Currency.KES, FloatMovementType.Fund, null, 1_000m),
        };
        var t = ExchangeService.TransfersOf(today).ToDictionary(x => x.Currency);
        Assert.Equal((0m, 100m), (t[Currency.USD].In, t[Currency.USD].Out));      // yesterday's trade only
        Assert.Equal((13_800m, 0m), (t[Currency.KES].In, t[Currency.KES].Out));   // and the funding
    }

    [Theory]
    [InlineData(200, 25_850, 100, 12_850, 13_000)]    // nothing sold since: that buy's own cost (F10)
    [InlineData(101, 13_178.99, 100, 13_300, 130.49)] // most sold since: the rest keeps its average, not 0
    [InlineData(100, 13_000, 100, 13_000, 0)]         // nothing left: nothing at cost
    public void S9_What_stays_after_a_voided_buy_keeps_a_real_cost(double held, double cost, double qty, double paid, double left) =>
        Assert.Equal((decimal)left, Math.Round(ExchangeService.CostLeft((decimal)held, (decimal)cost, (decimal)qty, (decimal)paid), 2));

    [Fact]
    public async Task S6_A_UGX_sale_may_pass_the_old_limit_and_the_calculator_quotes_what_the_trade_pays()
    {
        var b = await CreateAsync(Currency.UGX);
        await b.RateAsync(Currency.USD, 3_583.10m, 3_640.55m);
        await b.FloatAsync(home: 5_000_000_000m, usd: 900_000m, usdCostPerUnit: 3_600m);
        var sale = await b.Exchange().CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeDirection.KesToForeign, 1_100_000_000m));
        Assert.True(sale.Success, sale.Message);
        var quote = (await b.Exchange().CalculateAsync(b.Co, new CalculateExchangeDto(10.01m, ExchangeDirection.ForeignToKes))).Data!;
        var trade = (await b.Exchange().CreateExchangeAsync(b.Co, b.UserId, Buy(10.01m))).Data!;
        Assert.Equal(35_867m, quote.OutputAmount);
        Assert.Equal(quote.OutputAmount, trade.AmountReceived);
    }

    [Fact]
    public async Task S6_Buying_dollars_for_the_float_takes_whole_shillings_and_the_trial_balance_agrees()
    {
        var b = await CreateAsync(Currency.UGX);
        await b.RateAsync(Currency.USD, 3_600m, 3_700m);
        b.Cash.OpeningBalance = b.Cash.Balance = 1_000_000m;
        await b.Db.SaveChangesAsync();
        var r = await b.Exchange().FundFloatAsync(b.Co, b.UserId, new FundFloatDto(Currency.USD, 10.01m, AccountType.Cash, b.Cash.Id, 3_640.55m, null));
        Assert.True(r.Success, r.Message);
        Assert.Equal(1_000_000m - 36_442m, (await b.Db.CashAccounts.AsNoTracking().SingleAsync(c => c.Id == b.Cash.Id)).Balance);   // 36,441.9055
        var tb = (await new TrialBalanceService(b.Db, new ProfitLossService(b.Db)).GetAsync(b.Co)).Data!;
        Assert.Empty(tb.Problems);
    }

    [Fact]
    public async Task S6_A_UGX_wallet_opens_without_cents_and_a_UGX_invoice_totals_whole_shillings()
    {
        var b = await CreateAsync(Currency.UGX);
        var agent = new CreateMpesaAgentDto("Cents Agent", "+256772000111", "CENTS-1", null, MpesaAgentType.Standard, 5_000.37m, MobileMoneyProvider.MtnMoMo);
        Assert.Contains("whole shillings", (await new MpesaAgentService(b.Db).CreateAsync(b.Co, agent)).Message);
        Assert.True((await new MpesaAgentService(b.Db).CreateAsync(b.Co, agent with { OpeningBalance = 5_000m })).Success);
        var inv = await new InvoiceService(b.Db).CreateAsync(b.Co, new CreateInvoiceDto(null, "Okello", null, null, null, BureauClock.TodayLocal.AddDays(9), Currency.UGX,
            new List<InvoiceItemDto> { new("Fee", 1, 1_001m) }, 18, 0, null, null));
        Assert.Equal(1_181m, inv.Data!.Total);
    }

    [Fact]
    public async Task S7_A_balance_left_with_cents_can_be_paid_out_in_full_but_other_cents_are_still_refused()
    {
        var b = await CreateAsync(Currency.UGX);
        b.Cash.OpeningBalance = b.Cash.Balance = 1_000_000m;
        b.Db.ClientCurrencyBalances.Add(new ClientCurrencyBalance { CompanyId = b.Co, ClientId = b.Amina.Id, Currency = Currency.UGX, Balance = 10_000.37m, OpeningBalance = 10_000.37m });
        await b.Db.SaveChangesAsync();
        Task<ApiResponse<TransactionResponseDto>> PayOut(decimal n) => b.Transactions().CreateAsync(b.Co, b.UserId,
            Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, n, Currency.UGX));
        Assert.Contains("whole shillings", (await PayOut(9_000.37m)).Message);
        Assert.True((await PayOut(10_000m)).Success);
        var rest = await PayOut(0.37m);
        Assert.True(rest.Success, rest.Message);
        Assert.Equal(0m, (await b.Db.ClientCurrencyBalances.AsNoTracking().SingleAsync(x => x.ClientId == b.Amina.Id)).Balance);
        Assert.False((await PayOut(0.37m)).Success);   // nothing left to empty
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task S8_A_statements_newest_lines_read_exactly_as_they_do_on_the_whole_statement(bool client)
    {
        var b = await CreateAsync();
        await b.TestRatesAsync();
        b.Cash.OpeningBalance = b.Cash.Balance = 50_000m; b.CashUsd.OpeningBalance = b.CashUsd.Balance = 500m;
        await b.Db.SaveChangesAsync();
        for (var i = 1; i <= 9; i++)
        {
            var p = i % 3 == 0
                ? Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 100 + i)
                : i % 4 == 0
                    ? Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.CashUsd.Id, 1_300m, Currency.KES, 10m, Currency.USD, rate: 130m)
                    : Posting(TransactionType.Debit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 1_000 + i);
            var r = await b.Transactions().CreateAsync(b.Co, b.UserId, p);
            Assert.True(r.Success, r.Message);
        }
        var clients = new ClientService(b.Db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NoOp<SARIFF.Core.Interfaces.ITransactionService>.Create(), new CapturingSms(), new FakeConfig());
        async Task<StatementDto> Get(int? take, DateTime? from = null)
        {
            var f = new StatementFilterDto(from, null, Currency.KES, null, take);
            return client ? (await clients.GetStatementAsync(b.Co, b.Amina.Id, f)).Data! : (await new CashAccountService(b.Db).GetStatementAsync(b.Co, Currency.KES, f)).Data!;
        }
        foreach (var from in new DateTime?[] { null, BureauClock.TodayLocal })
        {
            var all = await Get(null, from);
            foreach (var take in new[] { 1, 4, 100 })
            {
                var some = await Get(take, from);
                Assert.Equal(all.Transactions.Take(take), some.Transactions);
                Assert.Equal((all.OpeningBalance, all.ClosingBalance, all.TotalDebit, all.TotalCredit, all.NetMovement, all.TotalLines),
                    (some.OpeningBalance, some.ClosingBalance, some.TotalDebit, some.TotalCredit, some.NetMovement, some.TotalLines));
            }
        }
    }
}

/// <summary>The same stress test's races, on real PostgreSQL.</summary>
public class StressDec23PostgresTests : IClassFixture<PostgresDatabase>
{
    private readonly PostgresDatabase _pg;
    public StressDec23PostgresTests(PostgresDatabase pg) => _pg = pg;

    private static SystemLogService Log(AppDbContext db) => new(db, NullLogger<SystemLogService>.Instance);
    private static ExchangeService Fx(AppDbContext db) => new(db, Log(db));
    private static CreateExchangeDto Buy(decimal usd) => new(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, usd, null, null, "Walk-in", null, Currency.USD);

    private sealed record Setup(Guid Co, Guid User, Guid Till, Guid Rent);
    private async Task<Setup> BureauAsync()
    {
        await using var db = _pg.NewContext();
        var b = await CreateAsync(db: db);
        await b.RateAsync(Currency.USD, 128.5m, 129.5m);
        await b.FloatAsync(home: 5_000_000, usd: 10_000, usdCostPerUnit: 128m);
        b.Cash.OpeningBalance = b.Cash.Balance = 1_000_000m;
        await db.SaveChangesAsync();
        return new Setup(b.Co, b.UserId, b.Cash.Id, b.Rent.Id);
    }
    private async Task<T[]> AtOnce<T>(int n, Func<AppDbContext, int, Task<T>> run) =>
        await Task.WhenAll(Enumerable.Range(0, n).Select(i => Task.Run(async () => { await using var db = _pg.NewContext(); return await run(db, i); })));
    private static CreateExpenseDto Cost(Setup s, decimal n) => new(s.Rent, "Rent", null, n, Currency.KES, PaymentMethod.Cash, AccountType.Cash, s.Till, null, DateTime.UtcNow);

    [PostgresFact]
    public async Task S1_One_trade_voided_eight_times_at_once_is_paid_back_once()
    {
        var s = await BureauAsync();
        for (var round = 0; round < 5; round++)
        {
            Guid id;
            await using (var db = _pg.NewContext()) id = (await Fx(db).CreateExchangeAsync(s.Co, s.User, Buy(100))).Data!.Id;
            var all = await AtOnce(8, (db, _) => Fx(db).VoidExchangeAsync(s.Co, s.User, id, "both pressed"));
            Assert.Equal(1, all.Count(r => r.Success));
        }
        await using var check = _pg.NewContext();
        var f = await check.ExchangeFloats.AsNoTracking().SingleAsync(x => x.CompanyId == s.Co);
        Assert.Equal((10_000m, 5_000_000m), (f.UsdBalance, f.KesBalance));
    }

    [PostgresFact]
    public async Task S3_Sixteen_expenses_from_one_till_at_once_all_save_and_a_double_delete_refunds_once()
    {
        var s = await BureauAsync();
        var all = await AtOnce(16, (db, i) => new ExpenseService(db, Log(db)).CreateAsync(s.Co, s.User, Cost(s, 100 + i)));
        Assert.All(all, r => Assert.True(r.Success, r.Message));
        Assert.Equal(16, all.Select(r => r.Data!.Code).Distinct().Count());
        async Task<decimal> Till() { await using var db = _pg.NewContext(); return (await db.CashAccounts.AsNoTracking().SingleAsync(c => c.Id == s.Till)).Balance; }
        Assert.Equal(1_000_000m - all.Sum(r => r.Data!.Amount), await Till());

        var before = await Till();
        var deletes = await AtOnce(6, (db, _) => new ExpenseService(db, Log(db)).DeleteAsync(s.Co, all[0].Data!.Id, s.User, "twice"));
        Assert.Equal(1, deletes.Count(r => r.Success));
        Assert.Equal(before + all[0].Data!.Amount, await Till());
    }

    [PostgresFact]
    public async Task S5_Trades_and_expenses_save_when_their_code_counters_fell_behind()
    {
        var s = await BureauAsync();
        for (var i = 0; i < 5; i++)
        {
            await using var db = _pg.NewContext();
            Assert.True((await Fx(db).CreateExchangeAsync(s.Co, s.User, Buy(10 + i))).Success);
            Assert.True((await new ExpenseService(db, Log(db)).CreateAsync(s.Co, s.User, Cost(s, 50 + i))).Success);
        }
        async Task Behind() { await using var db = _pg.NewContext(); await db.Database.ExecuteSqlRawAsync("UPDATE \"CodeCounters\" SET \"Value\" = GREATEST(0, \"Value\" - 3) WHERE \"Scope\" LIKE {0}", s.Co + "%"); }
        await Behind();
        await using (var db = _pg.NewContext()) { var r = await Fx(db).CreateExchangeAsync(s.Co, s.User, Buy(20)); Assert.True(r.Success, r.Message); }
        await Behind();
        await using (var db = _pg.NewContext()) { var r = await new ExpenseService(db, Log(db)).CreateAsync(s.Co, s.User, Cost(s, 60)); Assert.True(r.Success, r.Message); }
    }

    [PostgresFact]
    public async Task S10_The_same_client_or_rate_sent_eight_times_at_once_exists_once()
    {
        var s = await BureauAsync();
        var phone = $"+2547{Random.Shared.Next(10_000_000, 99_999_999)}";
        ClientService Clients(AppDbContext db) => new(db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NoOp<SARIFF.Core.Interfaces.ITransactionService>.Create(), new CapturingSms(), new FakeConfig());
        var made = await AtOnce(8, (db, _) => Clients(db).CreateAsync(s.Co, new CreateClientDto("Twin Client", phone, null, null, ClientType.Temporary, null)));
        Assert.Equal(1, made.Count(r => r.Success));

        var rates = await AtOnce(8, (db, i) => Fx(db).SetRateAsync(s.Co, s.User, new SetExchangeRateDto(128m + i / 10m, 131m + i / 10m, Currency.USD)));
        Assert.All(rates, r => Assert.True(r.Success, r.Message));
        await using var check = _pg.NewContext();
        Assert.Equal(1, await check.ExchangeRates.CountAsync(r => r.CompanyId == s.Co && r.IsActive && r.ForeignCurrency == Currency.USD));
    }

    [PostgresFact]
    public async Task S8_The_trial_balance_still_catches_every_kind_of_wrong_float_leg()
    {
        var s = await BureauAsync();
        var codes = new List<string>();
        await using (var db = _pg.NewContext())
        {
            for (var i = 0; i < 6; i++) codes.Add((await Fx(db).CreateExchangeAsync(s.Co, s.User, Buy(100 + i))).Data!.Code);
            var last = await db.ExchangeTransactions.SingleAsync(e => e.CompanyId == s.Co && e.Code == codes[5]);
            Assert.True((await Fx(db).VoidExchangeAsync(s.Co, s.User, last.Id, "test")).Success);
        }
        async Task<(bool Ok, List<string> Problems)> Legs()
        {
            await using var db = _pg.NewContext();
            var tb = (await new TrialBalanceService(db, new ProfitLossService(db)).GetAsync(s.Co)).Data!;
            return (tb.Checks.Single(c => c.Name == "Every exchange has both of its float legs").Ok == true, tb.Problems.Where(p => p.StartsWith("Exchange EXC")).ToList());
        }
        var clean = await Legs();
        Assert.True(clean.Ok, string.Join(" | ", clean.Problems));

        await using (var db = _pg.NewContext())
        {
            var legs = await db.FloatMovements.Where(m => m.CompanyId == s.Co && m.Reference != null).ToListAsync();
            FloatMovement Leg(int i, bool home) => legs.Single(m => m.Reference == codes[i] && (m.Currency == Currency.KES) == home);
            Leg(0, true).BalanceAfter += 5m;                     // home leg five shillings out
            Leg(1, false).BalanceAfter += 1m;                    // foreign leg a dollar out
            db.FloatMovements.Remove(Leg(2, false));             // foreign leg missing
            db.FloatMovements.RemoveRange(legs.Where(m => m.Reference == codes[3]));   // both missing
            Leg(4, false).Currency = Currency.EUR;               // foreign leg in the wrong currency
            db.FloatMovements.Remove(legs.First(m => m.Reference == "VOID-" + codes[5]));   // void only half undone
            await db.SaveChangesAsync();
        }
        var bad = await Legs();
        Assert.False(bad.Ok);
        Assert.All(codes, c => Assert.Contains(bad.Problems, p => p.StartsWith($"Exchange {c}")));
        Assert.Equal(6, bad.Problems.Count);
    }
}
