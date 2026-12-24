using Microsoft.EntityFrameworkCore;
using SARIFF.Core.Entities;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// 24 Dec 2026, move to .NET 10: the PostgreSQL package dropped the call that guarded balances
/// against two saves at once. These hold the replacement to the same behaviour.
/// </summary>
public class RowGuardTests : IClassFixture<PostgresDatabase>
{
    private readonly PostgresDatabase _pg;
    public RowGuardTests(PostgresDatabase pg) => _pg = pg;

    [PostgresFact]
    public void Every_table_that_holds_a_balance_is_guarded()
    {
        using var db = _pg.NewContext();
        foreach (var t in new[] { typeof(ClientCurrencyBalance), typeof(User), typeof(BankAccount), typeof(MpesaAgent), typeof(CashAccount), typeof(ExchangeFloatBalance), typeof(ExchangeFloat) })
        {
            var p = db.Model.FindEntityType(t)!.FindProperty("xmin");
            Assert.True(p is { IsConcurrencyToken: true } && p.GetColumnName() == "xmin", $"{t.Name} has no guard");
        }
    }

    [PostgresFact]
    public async Task A_save_over_somebody_elses_balance_is_refused()
    {
        Guid till;
        await using (var db = _pg.NewContext())
        {
            var b = await Bureau.CreateAsync(db: db);
            b.Cash.Balance = 1_000m;
            await db.SaveChangesAsync();
            till = b.Cash.Id;
        }
        await using var one = _pg.NewContext();
        await using var two = _pg.NewContext();
        (await one.CashAccounts.SingleAsync(c => c.Id == till)).Balance += 100m;
        (await two.CashAccounts.SingleAsync(c => c.Id == till)).Balance += 7m;
        await one.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => two.SaveChangesAsync());
        await using var check = _pg.NewContext();
        Assert.Equal(1_100m, (await check.CashAccounts.SingleAsync(c => c.Id == till)).Balance);
    }
}
