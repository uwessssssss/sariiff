using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>Stress test S7 and S9 (19 Dec 2026). S8 is in IdempotencyTests; all three run on Postgres in requirements.mjs.</summary>
public class ConflictRetryTests
{
    [Fact]
    public async Task S7_A_clash_is_tried_again_and_goes_through()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var tries = 0;
        var r = await ConflictRetry.RunAsync(b.Db, () => Task.FromResult(++tries < 3
            ? new ApiResponse<int>(false, ConflictRetry.Message, 0)
            : new ApiResponse<int>(true, "ok", 7)));
        Assert.True(r.Success);
        Assert.Equal(3, tries);
    }

    [Fact]
    public async Task S7_After_four_clashes_it_says_so_in_plain_words_and_other_refusals_are_not_retried()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var tries = 0;
        var busy = await ConflictRetry.RunAsync(b.Db, () => { tries++; return Task.FromResult(new ApiResponse<int>(false, ConflictRetry.Message, 0)); });
        Assert.Equal(ConflictRetry.Attempts, tries);
        Assert.Contains("busy with other postings", busy.Message);

        tries = 0;
        var other = await ConflictRetry.RunAsync(b.Db, () => { tries++; return Task.FromResult(new ApiResponse<int>(false, "Insufficient balance", 0)); });
        Assert.Equal(1, tries);
        Assert.Equal("Insufficient balance", other.Message);
    }

    [Fact]
    public async Task S9_An_identical_posting_moments_later_is_named_as_a_repeat_and_a_different_one_is_not()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        var dto = Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 900);
        Assert.Null(await TransactionService.RepeatRefusalAsync(b.Db, b.Co, b.UserId, dto));
        var first = await b.Transactions().CreateAsync(b.Co, b.UserId, dto);
        Assert.True(first.Success, first.Message);

        var repeat = await TransactionService.RepeatRefusalAsync(b.Db, b.Co, b.UserId, dto);
        Assert.NotNull(repeat);
        Assert.Contains(first.Data!.Code, repeat);
        Assert.Null(await TransactionService.RepeatRefusalAsync(b.Db, b.Co, b.UserId,
            Posting(TransactionType.Credit, AccountType.Client, b.Amina.Id, AccountType.Cash, b.Cash.Id, 901)));   // a different amount
        Assert.Null(await TransactionService.RepeatRefusalAsync(b.Db, b.Co, Guid.NewGuid(), dto));                  // someone else
    }
}
