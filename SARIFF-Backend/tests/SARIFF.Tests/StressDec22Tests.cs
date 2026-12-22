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
/// Stress test of 22 Dec 2026, high findings (owner: "Yes, start with F1+F2").
/// F1: a cashier dated postings into the past and the future. F2: one cashier's wrong PINs
/// locked the whole bureau out of money.
/// </summary>
public class StressDec22Tests
{
    private static async Task<StaffMember> CashierAsync(Bureau b, string name = "Grace Nakato", string phone = "0700000001")
    {
        var s = new StaffMember { CompanyId = b.Co, FullName = name, PhoneNumber = phone, PasswordHash = "x" };
        b.Db.StaffMembers.Add(s);
        await b.Db.SaveChangesAsync();
        return s;
    }

    private static DateTime LocalDay(int offset) => BureauClock.DayStartUtc(BureauClock.TodayLocal.AddDays(offset)).AddHours(10);

    private static CreateTransactionDto Deposit(Bureau b, DateTime? date) =>
        Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 1_000, date: date);

    // ---------------- F1 ----------------

    [Fact]
    public async Task F1_A_cashier_enters_today_only()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        var tx = b.Transactions();

        var back = await tx.CreateAsync(b.Co, grace.Id, Deposit(b, LocalDay(-40)));
        Assert.False(back.Success);
        Assert.Contains("Cashiers enter today's money only", back.Message);
        Assert.False((await tx.CreateAsync(b.Co, grace.Id, Deposit(b, LocalDay(-1)))).Success);

        Assert.True((await tx.CreateAsync(b.Co, grace.Id, Deposit(b, null))).Success);
        Assert.True((await tx.CreateAsync(b.Co, grace.Id, Deposit(b, LocalDay(0)))).Success, "dated today");
        Assert.Equal(2, await b.Db.Transactions.CountAsync());
    }

    [Fact]
    public async Task F1_The_manager_may_back_date_but_nobody_dates_after_today()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        var tx = b.Transactions();

        Assert.True((await tx.CreateAsync(b.Co, b.UserId, Deposit(b, LocalDay(-40)))).Success, "the manager back-dates");

        var tomorrowManager = await tx.CreateAsync(b.Co, b.UserId, Deposit(b, LocalDay(1)));
        Assert.False(tomorrowManager.Success);
        Assert.Contains("can't be dated after today", tomorrowManager.Message);
        // 20 hours ahead, which the old 24-hour margin let through (if that is still today here, tomorrow)
        var ahead = DateTime.UtcNow.AddHours(20);
        if (BureauClock.ToLocal(ahead).Date <= BureauClock.TodayLocal) ahead = LocalDay(1);
        Assert.False((await tx.CreateAsync(b.Co, grace.Id, Deposit(b, ahead))).Success);
    }

    [Fact]
    public async Task F1_A_cashier_records_today_s_expenses_only_and_nobody_records_tomorrow_s()
    {
        var b = await CreateAsync();
        b.Cash.Balance = 50_000;
        await b.Db.SaveChangesAsync();
        var grace = await CashierAsync(b);
        var svc = new ExpenseService(b.Db, new SystemLogService(b.Db, NullLogger<SystemLogService>.Instance));
        CreateExpenseDto Exp(DateTime day) => new(b.Rent.Id, "Rent", "Landlord Ltd", 1_000, Currency.KES,
            PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, "INV-1", day);

        var back = await svc.CreateAsync(b.Co, grace.Id, Exp(BureauClock.TodayLocal.AddDays(-3)));
        Assert.False(back.Success);
        Assert.Contains("Cashiers enter today's money only", back.Message);
        Assert.False((await svc.CreateAsync(b.Co, b.UserId, Exp(BureauClock.TodayLocal.AddDays(1)))).Success, "tomorrow, even for the manager");

        Assert.True((await svc.CreateAsync(b.Co, grace.Id, Exp(BureauClock.TodayLocal))).Success);
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Exp(BureauClock.TodayLocal.AddDays(-3)))).Success, "the manager back-dates");
    }

    // ---------------- F2 ----------------

    [Fact]
    public async Task F2_One_cashier_s_wrong_PINs_lock_that_cashier_only()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        var john = await CashierAsync(b, "John Okello", "0700000002");
        var co = await b.Db.Companies.SingleAsync(c => c.Id == b.Co);

        for (var i = 0; i < PinGate.MaxFailures; i++)
            Assert.True(await PinGate.TryTakeAttemptAsync(b.Db, co, grace));
        Assert.False(await PinGate.TryTakeAttemptAsync(b.Db, co, grace), "a sixth try");
        Assert.Equal(15, PinGate.LockedMinutes(co, grace));

        Assert.Null(PinGate.LockedMinutes(co, john));
        Assert.Null(PinGate.LockedMinutes(co, (StaffMember?)null));   // the manager
        Assert.True(await PinGate.TryTakeAttemptAsync(b.Db, co, john));
        Assert.True(await PinGate.TryTakeAttemptAsync(b.Db, co, (StaffMember?)null));
        Assert.Equal(1, co.PinFailedAttempts);   // only the manager's own try is on the bureau
    }

    [Fact]
    public async Task F2_A_correct_PIN_gives_back_only_that_person_s_tries()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        var co = await b.Db.Companies.SingleAsync(c => c.Id == b.Co);
        for (var i = 0; i < 3; i++) Assert.True(await PinGate.TryTakeAttemptAsync(b.Db, co, grace));
        Assert.True(await PinGate.TryTakeAttemptAsync(b.Db, co, (StaffMember?)null));

        await PinGate.GrantAsync(b.Db, co, grace.Id);
        Assert.Equal(0, (await b.Db.StaffMembers.SingleAsync(s => s.Id == grace.Id)).PinFailedAttempts);
        Assert.Equal(1, co.PinFailedAttempts);
        Assert.Equal(PinGate.MaxFailures, PinGate.TriesLeft(co, grace));
        Assert.Equal(PinGate.MaxFailures - 1, PinGate.TriesLeft(co, null));
    }

    [Fact]
    public async Task F2_The_manager_hears_when_a_cashier_is_locked_out()
    {
        var b = await CreateAsync();
        var grace = await CashierAsync(b);
        var alerts = new ManagerAlerts(b.Db, NoOp<SARIFF.Core.Interfaces.IPushNotificationService>.Create(), NullLogger<ManagerAlerts>.Instance);
        Assert.True(await alerts.PinLockedAsync(b.Co, grace.Id));
        var a = await b.Db.OfficeAlerts.SingleAsync();
        Assert.Contains("Grace Nakato", a.Title);
        Assert.Contains("you and the other cashiers can keep working", a.Body);
        Assert.False(await alerts.PinLockedAsync(b.Co, b.Co), "no alert about the manager to the manager");
    }
}

/// <summary>F2 on real PostgreSQL: the per-cashier try is taken in one statement, so parallel guesses can't share one.</summary>
public class StressDec22PostgresTests : IClassFixture<PostgresDatabase>
{
    private readonly PostgresDatabase _pg;
    public StressDec22PostgresTests(PostgresDatabase pg) => _pg = pg;

    [PostgresFact]
    public async Task F2_Twenty_parallel_guesses_by_one_cashier_get_five_tries_and_leave_the_bureau_alone()
    {
        Guid co, cashierId;
        await using (var db = _pg.NewContext())
        {
            var b = await CreateAsync(db: db);
            var s = new StaffMember { CompanyId = b.Co, FullName = "Grace Nakato", PhoneNumber = "0700000009", PasswordHash = "x" };
            db.StaffMembers.Add(s);
            await db.SaveChangesAsync();
            co = b.Co; cashierId = s.Id;
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var db = _pg.NewContext();
            var company = await db.Companies.SingleAsync(c => c.Id == co);
            var cashier = await db.StaffMembers.SingleAsync(s => s.Id == cashierId);
            return await PinGate.TryTakeAttemptAsync(db, company, cashier);
        }));

        Assert.Equal(PinGate.MaxFailures, results.Count(r => r));
        await using var check = _pg.NewContext();
        Assert.Equal(PinGate.MaxFailures, (await check.StaffMembers.SingleAsync(s => s.Id == cashierId)).PinFailedAttempts);
        Assert.Equal(0, (await check.Companies.SingleAsync(c => c.Id == co)).PinFailedAttempts);
    }
}
