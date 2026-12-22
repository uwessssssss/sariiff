using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// Stress test 22 Dec 2026, F8: a statement screen asks for its newest lines only (the totals still
/// cover the whole period). The client statement endpoint had no line count at all.
/// </summary>
public class StressDec22SpeedTests
{
    [Fact]
    public async Task F8_A_client_statement_can_be_asked_for_its_newest_lines_with_whole_period_totals()
    {
        var b = await CreateAsync();
        await b.TestRatesAsync();
        for (var i = 0; i < 5; i++)
            Assert.True((await b.Transactions().CreateAsync(b.Co, b.UserId,
                Posting(TransactionType.Debit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 100 + i, Currency.KES))).Success);
        var clients = new ClientService(b.Db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NoOp<SARIFF.Core.Interfaces.ITransactionService>.Create(), new CapturingSms(), new FakeConfig());

        var all = (await clients.GetStatementAsync(b.Co, b.Amina.Id, new StatementFilterDto(null, null, Currency.KES, null))).Data!;
        var two = (await clients.GetStatementAsync(b.Co, b.Amina.Id, new StatementFilterDto(null, null, Currency.KES, null, 2))).Data!;

        Assert.Equal(5, all.Transactions.Count);
        Assert.Equal(2, two.Transactions.Count);
        Assert.Equal(5, two.TotalLines);
        Assert.Equal(all.Transactions.Take(2).Select(t => t.Amount), two.Transactions.Select(t => t.Amount));   // the newest
        Assert.Equal((all.TotalCredit, all.ClosingBalance), (two.TotalCredit, two.ClosingBalance));             // whole-period totals
    }

    [Fact]
    public void F8_The_client_statement_endpoint_takes_a_line_count()
    {
        var m = typeof(SARIFF.API.Controllers.ClientController).GetMethod("GetStatement")!;
        Assert.Contains(m.GetParameters(), p => p.Name == "take" && p.ParameterType == typeof(int?));
    }
}
