using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>
/// L10 (audit 16 Dec 2026; owner 20 Dec "go"): rates are stored to 6 decimals, so the trade is
/// worked out on the rate as stored. Rate × amount on the receipt then gives the amount paid.
/// </summary>
public class RatePrecisionTests
{
    private static CreateExchangeDto Trade(ExchangeDirection dir, decimal amount, decimal custom) =>
        new(null, ExchangeType.Cash, dir, amount, custom, null, "Walk In Customer", null, Currency.USD);

    private static async Task<(Bureau B, ExchangeService Fx)> ReadyAsync()
    {
        var b = await CreateAsync();
        await b.RateAsync(Currency.USD, 128.5m, 129.5m);
        await b.FloatAsync(home: 20_000_000, usd: 200_000, usdCostPerUnit: 128m);
        return (b, b.Exchange());
    }

    [Fact]
    public async Task L10_A_custom_buy_rate_with_many_decimals_is_used_as_stored_so_the_receipt_adds_up()
    {
        var (b, fx) = await ReadyAsync();
        // USD 100,000 at 128.1234567: worked out in full that paid KES 12,812,345.67, but the
        // receipt said 128.123457, which gives 12,812,345.70.
        var r = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeDirection.ForeignToKes, 100_000, 128.1234567m));
        Assert.True(r.Success, r.Message);
        Assert.Equal(128.123457m, r.Data!.ExchangeRate);
        Assert.Equal(12_812_345.70m, r.Data.AmountReceived);
        Assert.Equal(Math.Round(100_000 * r.Data.ExchangeRate, 2, MidpointRounding.AwayFromZero), r.Data.AmountReceived);
    }

    [Fact]
    public async Task L10_A_custom_sell_rate_is_used_as_stored_too()
    {
        var (b, fx) = await ReadyAsync();
        var r = await fx.CreateExchangeAsync(b.Co, b.UserId, Trade(ExchangeDirection.KesToForeign, 10_000_000, 129.1234567m));
        Assert.True(r.Success, r.Message);
        Assert.Equal(129.123457m, r.Data!.ExchangeRate);
        Assert.Equal(Math.Round(10_000_000 / 129.123457m, 2, MidpointRounding.AwayFromZero), r.Data.AmountReceived);
    }

    [Fact]
    public async Task L10_Todays_rate_is_saved_as_stored_so_trades_on_it_add_up()
    {
        var (b, fx) = await ReadyAsync();
        var set = await fx.SetRateAsync(b.Co, b.UserId, new SetExchangeRateDto(128.1234567m, 129.9876543m, Currency.USD));
        Assert.True(set.Success, set.Message);
        var now = (await fx.GetCurrentRateAsync(b.Co, Currency.USD)).Data!;
        Assert.Equal(128.123457m, now.BuyRate);
        Assert.Equal(129.987654m, now.SellRate);
    }

    [Theory]
    [InlineData("128.1234565", "128.123457")]   // half away from zero, like the amounts
    [InlineData("0.0345678912", "0.034568")]
    [InlineData("129.5", "129.5")]
    public void L10_Rates_round_to_the_six_stored_decimals(string typed, string stored) =>
        Assert.Equal(decimal.Parse(stored, System.Globalization.CultureInfo.InvariantCulture),
            RatePrecision.Round(decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture)));
}
