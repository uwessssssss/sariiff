using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.API.Controllers;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;
using Xunit;
using static SARIFF.Tests.Bureau;

namespace SARIFF.Tests;

/// <summary>Stress test 22 Dec 2026, low findings F10–F18.</summary>
public class StressDec22LowTests
{
    private static CreateExchangeDto Buy(decimal usd) => new(null, ExchangeType.Cash, ExchangeDirection.ForeignToKes, usd, null, null, "Walk-in", null, Currency.USD);

    [Fact]
    public async Task F10_Voiding_a_buy_takes_out_what_that_buy_cost_not_todays_average()
    {
        var b = await CreateAsync();
        var fx = b.Exchange();
        await b.RateAsync(Currency.USD, 128.5m, 129.5m);
        await b.FloatAsync(home: 5_000_000);
        var first = (await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(100))).Data!;          // cost 12,850
        await b.RateAsync(Currency.USD, 130m, 131m);
        Assert.True((await fx.CreateExchangeAsync(b.Co, b.UserId, Buy(100))).Success);         // cost 13,000; average 129.25

        Assert.True((await fx.VoidExchangeAsync(b.Co, b.UserId, first.Id, "keyed twice")).Success);

        var f = await b.Db.ExchangeFloats.AsNoTracking().SingleAsync(x => x.CompanyId == b.Co);
        Assert.Equal(100m, f.UsdBalance);
        Assert.Equal(13_000m, f.UsdTotalCost);    // was 12,925: 75 of cost lost on the void
        Assert.Equal(130m, f.UsdAverageCost);
    }

    [Fact]
    public void F11_F12_Amounts_follow_their_currency_decimals_and_limit()
    {
        Assert.False(ValidationHelper.ValidateAmount(10_000.37m, Currency.UGX).IsValid);
        Assert.Contains("whole shillings", ValidationHelper.ValidateAmount(10_000.37m, Currency.UGX).Error);
        Assert.True(ValidationHelper.ValidateAmount(10_000m, Currency.UGX).IsValid);
        Assert.True(ValidationHelper.ValidateAmount(10.37m, Currency.USD).IsValid);
        Assert.True(ValidationHelper.ValidateAmount(1_200_000_000m, Currency.UGX).IsValid);        // about USD 330,000
        Assert.False(ValidationHelper.ValidateAmount(1_200_000_000m, Currency.KES).IsValid);
        Assert.Equal(36_537m, CurrencyInfo.Round(36_536.50m, Currency.UGX));
        Assert.Equal(36_536.50m, CurrencyInfo.Round(36_536.50m, Currency.KES));
    }

    [Fact]
    public async Task F11_A_UGX_deposit_with_cents_is_refused_and_a_USD_trade_pays_whole_shillings()
    {
        var b = await CreateAsync(Currency.UGX);
        var cents = await b.Transactions().CreateAsync(b.Co, b.UserId,
            Posting(TransactionType.Debit, AccountType.Cash, b.Cash.Id, AccountType.Client, b.Amina.Id, 10_000.37m, Currency.UGX));
        Assert.False(cents.Success);
        Assert.Contains("whole shillings", cents.Message);

        await b.RateAsync(Currency.USD, 3_653.65m, 3_700m);
        await b.FloatAsync(home: 50_000_000);
        var trade = await b.Exchange().CreateExchangeAsync(b.Co, b.UserId, Buy(10));
        Assert.True(trade.Success, trade.Message);
        Assert.Equal(36_537m, trade.Data!.AmountReceived);   // was 36,536.50
    }

    [Fact]
    public void F14_A_busy_account_is_tried_five_times()
    {
        Assert.Equal(5, ConflictRetry.Attempts);
    }

    [Fact]
    public void F16_A_name_with_brackets_or_a_comma_is_accepted()
    {
        Assert.True(ValidationHelper.ValidateName("Kamau (Jnr)").IsValid);
        Assert.True(ValidationHelper.ValidateName("Okello, Peter").IsValid);
        Assert.False(ValidationHelper.ValidateName("R2D2").IsValid);
    }

    [Fact]
    public async Task F15_Invoice_notes_and_alert_thresholds_have_sensible_limits()
    {
        var b = await CreateAsync();
        var alerts = new BalanceAlertService(b.Db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NullLogger<BalanceAlertService>.Instance);
        var huge = await alerts.CreateRuleAsync(b.Co, b.UserId, new CreateBalanceAlertDto(null, (int)Currency.KES, 0, 100_000_000_000_000m, true));
        Assert.False(huge.Success);
        var owes = await alerts.CreateRuleAsync(b.Co, b.UserId, new CreateBalanceAlertDto(null, (int)Currency.KES, 0, 0m, true));
        Assert.True(owes.Success, owes.Message);   // "below 0" = owes anything: a real rule
        Assert.False((await b.Exchange().UpdateAlertThresholdsAsync(b.Co, 0, 0, 100_000_000_000_000m)).Success);
        Assert.True((await b.Exchange().UpdateAlertThresholdsAsync(b.Co, 50_000, 500, 1_000_000)).Success);
    }

    private static TransactionPinController Pin(AppDbContext db, Guid co, Guid user)
    {
        var http = new DefaultHttpContext();
        http.Items["CompanyId"] = co; http.Items["UserId"] = user; http.Items["UserRole"] = "OfficeUser";
        return new TransactionPinController(db) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    [Fact]
    public async Task F17_Switching_the_PIN_on_twice_leaves_it_on()
    {
        var b = await CreateAsync();
        var c = Pin(b.Db, b.Co, b.UserId);
        await c.SetPin(new SetTransactionPinDto("4826"));
        Assert.True((await b.Db.Companies.AsNoTracking().SingleAsync(x => x.Id == b.Co)).IsTransactionPinEnabled);   // setting switches it on
        await c.TogglePin(null, enabled: true);
        await c.TogglePin(null, enabled: true);
        Assert.True((await b.Db.Companies.AsNoTracking().SingleAsync(x => x.Id == b.Co)).IsTransactionPinEnabled);
        await c.TogglePin(null, enabled: false);
        await c.TogglePin(null, enabled: false);
        Assert.False((await b.Db.Companies.AsNoTracking().SingleAsync(x => x.Id == b.Co)).IsTransactionPinEnabled);
    }

    [Fact]
    public async Task F18_Not_found_answers_404()
    {
        var b = await CreateAsync();
        var alerts = new BalanceAlertService(b.Db, NoOp<SARIFF.Core.Interfaces.INotificationService>.Create(), NullLogger<BalanceAlertService>.Instance);
        var http = new DefaultHttpContext();
        http.Items["CompanyId"] = b.Co; http.Items["UserId"] = b.UserId; http.Items["UserRole"] = "OfficeUser";
        var c = new BalanceAlertController(alerts) { ControllerContext = new ControllerContext { HttpContext = http } };
        Assert.IsType<NotFoundObjectResult>(await c.ToggleRule(Guid.NewGuid()));
        Assert.IsType<NotFoundObjectResult>(await c.DeleteRule(Guid.NewGuid()));
        Assert.Equal(-1, await new ManagerAlerts(b.Db, NoOp<SARIFF.Core.Interfaces.IPushNotificationService>.Create(), NullLogger<ManagerAlerts>.Instance).MarkReadAsync(b.Co, Guid.NewGuid()));
    }
}
