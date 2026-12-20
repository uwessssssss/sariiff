using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// L9 (audit 16 Dec 2026; owner 20 Dec "Go"): a back-dated posting that takes money out of a
/// till, bank account or wallet must not leave its statement below zero on any day since.
/// </summary>
public class BackdatedBalanceTests
{
    private static DateTime DaysAgo(int n) => BureauClock.DayStartUtc(BureauClock.TodayLocal.AddDays(-n)).AddHours(9);

    private static CreateTransactionDto Deposit(Bureau b, decimal amount, DateTime? date = null) =>
        Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, amount, date: date);

    private static CreateTransactionDto Withdrawal(Bureau b, decimal amount, DateTime? date = null) =>
        Posting(TransactionType.Debit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, amount, date: date);

    [Fact]
    public async Task L9_A_withdrawal_dated_before_the_money_arrived_is_refused_and_nothing_moves()
    {
        var b = await CreateAsync();
        var svc = b.Transactions();
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 5_000))).Success);   // arrives today

        var r = await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 3_000, DaysAgo(5)));

        Assert.False(r.Success);
        Assert.Contains("below zero", r.Message);
        Assert.Contains("KES 3,000.00", r.Message);
        Assert.Equal(5_000m, b.Cash.Balance);
        Assert.Equal(1, await b.Db.Transactions.CountAsync());
    }

    [Fact]
    public async Task L9_A_back_dated_withdrawal_is_fine_when_the_money_was_there_all_along()
    {
        var b = await CreateAsync();
        var svc = b.Transactions();
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 5_000, DaysAgo(10)))).Success);
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 1_000))).Success);

        var r = await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 5_000, DaysAgo(5)));
        Assert.True(r.Success, r.Message);
        Assert.Equal(1_000m, b.Cash.Balance);
    }

    [Fact]
    public async Task L9_It_is_refused_when_a_later_day_would_dip_below_zero_though_today_has_enough()
    {
        var b = await CreateAsync();
        var svc = b.Transactions();
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 5_000, DaysAgo(10)))).Success);
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 4_000, DaysAgo(2)))).Success);   // till held 1,000 after this
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 3_000))).Success);                    // 4,000 today

        var r = await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 2_000, DaysAgo(5)));
        Assert.False(r.Success);
        Assert.Contains("held only KES 1,000.00", r.Message);
        Assert.Contains(BureauClock.TodayLocal.AddDays(-2).ToString("d MMM yyyy"), r.Message);
        Assert.Equal(4_000m, b.Cash.Balance);

        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 1_000, DaysAgo(5)))).Success, "exactly down to zero is allowed");
    }

    [Fact]
    public async Task L9_Money_coming_in_back_dated_and_today_postings_are_not_held_up()
    {
        var b = await CreateAsync();
        var svc = b.Transactions();
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 2_000))).Success);
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 2_000))).Success);
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Deposit(b, 700, DaysAgo(3)))).Success, "money in, back-dated");
        // dated today at midnight: the cash that came in later today counts
        Assert.True((await svc.CreateAsync(b.Co, b.UserId, Withdrawal(b, 700, BureauClock.TodayStartUtc))).Success);
        Assert.Equal(0m, b.Cash.Balance);
    }

    [Fact]
    public async Task L9_A_back_dated_expense_is_held_to_the_same_rule()
    {
        var b = await CreateAsync();
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId, Deposit(b, 5_000))).Success);   // arrives today
        var expenses = new ExpenseService(b.Db, new SystemLogService(b.Db, NullLogger<SystemLogService>.Instance));

        var r = await expenses.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "Rent", "Landlord Ltd", 2_000, Currency.KES,
            PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, "INV-9", BureauClock.TodayLocal.AddDays(-7)));
        Assert.False(r.Success);
        Assert.Contains("below zero", r.Message);
        Assert.Equal(5_000m, b.Cash.Balance);
        Assert.Empty(b.Db.Expenses);

        var today = await expenses.CreateAsync(b.Co, b.UserId, new CreateExpenseDto(b.Rent.Id, "Rent", "Landlord Ltd", 2_000, Currency.KES,
            PaymentMethod.Cash, AccountType.Cash, b.Cash.Id, "INV-9", BureauClock.TodayLocal));
        Assert.True(today.Success, today.Message);
    }

    [Fact]
    public void L9_The_lowest_point_walks_forward_from_the_end_of_the_posting_s_day()
    {
        var d1 = new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);
        var d2 = d1.AddDays(2);
        var moves = new List<BackdatedBalance.Move> { new(d1, d1, -4_000), new(d2, d2, 3_000) };
        var (low, at) = BackdatedBalance.Lowest(4_000, moves);   // 5,000 → 1,000 → 4,000
        Assert.Equal(1_000m, low);
        Assert.Equal(d1, at);

        var (low2, at2) = BackdatedBalance.Lowest(9_000, new List<BackdatedBalance.Move> { new(d1, d1, 9_000) });   // 0 → 9,000
        Assert.Equal(0m, low2);
        Assert.Null(at2);
    }
}
