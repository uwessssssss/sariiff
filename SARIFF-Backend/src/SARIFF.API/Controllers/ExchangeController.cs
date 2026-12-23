using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;

namespace SARIFF.API.Controllers;

// =====================================================
// EXCHANGE CONTROLLER - Forex Bureau Operations
// =====================================================

/// <summary>
/// Exchange Account Controller - Forex Bureau Operations
/// Handles exchange rates, float management, transactions, and reports
/// </summary>
[Authorize(Policy = "OfficeUserOnly")]
[Route("api/exchange")]
public class ExchangeController : BaseApiController
{
    private readonly IExchangeService _exchangeService;
    private readonly ILogger<ExchangeController> _logger;

    public ExchangeController(IExchangeService exchangeService, ILogger<ExchangeController> logger)
    {
        _exchangeService = exchangeService;
        _logger = logger;
    }

    // ==================== RATE MANAGEMENT ====================

    /// <summary>
    /// Get current active exchange rate
    /// </summary>
    [HttpGet("rate")]
    public async Task<IActionResult> GetCurrentRate([FromQuery] Currency? currency = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetCurrentRateAsync(CompanyId.Value, currency ?? Currency.USD);
        // "No rate set yet" is a normal state (a new bureau, or a currency it doesn't trade),
        // not a bad request: the body still says success:false, but the HTTP status is 200 so
        // every office page stops logging failed requests for each currency it checks.
        return Ok(result);
    }

    /// <summary>
    /// Set new exchange rate (deactivates previous)
    /// </summary>
    [HttpPost("rate")]
    public async Task<IActionResult> SetRate([FromBody] SetExchangeRateDto dto)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.BuyRate <= 0 || dto.SellRate <= 0)
            return BadRequest(new ApiResponse<object>(false, "Rates must be greater than 0", null));

        if (dto.BuyRate >= dto.SellRate)
            return BadRequest(new ApiResponse<object>(false, "Sell rate must be higher than buy rate", null));

        // A cashier may set the rate (the manager is often away), unless the manager locked it;
        // a move of more than 2% sends the manager an SMS.
        var alerts = HttpContext.RequestServices.GetRequiredService<ManagerAlerts>();
        if (await alerts.RateRefusalAsync(CompanyId.Value, UserId.Value) is { } locked)
            return BadRequest(new ApiResponse<object>(false, locked, null));
        var foreign = dto.ForeignCurrency ?? Currency.USD;
        var before = await alerts.CurrentRateAsync(CompanyId.Value, foreign);
        if (await alerts.RateMoveRefusalAsync(CompanyId.Value, UserId.Value, foreign, before, dto.BuyRate, dto.SellRate, dto.ConfirmLargeMove) is { } refused)
            return BadRequest(new ApiResponse<object>(false, refused.Message,
                refused.CanConfirm ? new ManagerAlerts.ConfirmNeeded(true, ManagerAlerts.MovePercent(before!.Value, dto.BuyRate, dto.SellRate)) : null));
        var result = await _exchangeService.SetRateAsync(CompanyId.Value, UserId.Value, dto);
        if (result.Success) await alerts.RateChangedAsync(CompanyId.Value, UserId.Value, foreign, before, dto.BuyRate, dto.SellRate);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get exchange rate history
    /// </summary>
    [HttpGet("rate/history")]
    public async Task<IActionResult> GetRateHistory([FromQuery] int days = 30)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetRateHistoryAsync(CompanyId.Value, days);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ==================== FLOAT MANAGEMENT ====================

    /// <summary>
    /// Get current float balances and profit
    /// </summary>
    [HttpGet("float")]
    public async Task<IActionResult> GetFloat()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetFloatAsync(CompanyId.Value);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Fund the exchange float (add KES or buy USD)
    /// </summary>
    [HttpPost("float/fund")]
    public async Task<IActionResult> FundFloat([FromBody] FundFloatDto dto)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.Amount <= 0)
            return BadRequest(new ApiResponse<object>(false, "Amount must be greater than 0", null));

        // No blanket "USD needs a rate" rule here: dollars already held in a USD till/bank move
        // into the float as they are. The service asks for a rate only when the float currency
        // is being BOUGHT with home-currency money.
        // A purchase rate sets what the stock cost, so it sets the profit: a rate like any other,
        // refused to a cashier while the manager has locked the rate, and reported when far off.
        var alerts = HttpContext.RequestServices.GetRequiredService<ManagerAlerts>();
        (decimal Buy, decimal Sell)? board = null;
        if (dto.PurchaseRate.HasValue)
        {
            if (await alerts.RateRefusalAsync(CompanyId.Value, UserId.Value) is { } locked)
                return BadRequest(new ApiResponse<object>(false, locked, null));
            board = await alerts.CurrentRateAsync(CompanyId.Value, dto.Currency);
            // N5 (fix list, 18 Dec 2026): a purchase rate of 1.3 against a 130 board was taken. The
            // purchase rate sets what the stock cost, so it is checked against the board's mid.
            if (board is not { } br || br.Buy <= 0 || br.Sell <= 0)
                return BadRequest(new ApiResponse<object>(false,
                    $"Set today's {CurrencyInfo.Code(dto.Currency)} rate first, so the purchase rate can be checked against it.", null));
            var boardMid = (br.Buy + br.Sell) / 2m;
            var off = Math.Abs(dto.PurchaseRate.Value - boardMid) / boardMid * 100m;
            if (off > ManagerAlerts.PurchaseRateLimitPercent)
                return BadRequest(new ApiResponse<object>(false,
                    $"A purchase rate of {dto.PurchaseRate.Value:0.####} is {off:0.#}% away from the {CurrencyInfo.Code(dto.Currency)} mid of {boardMid:0.####} (at most {ManagerAlerts.PurchaseRateLimitPercent:0}%). Check for a typo, or update today's rate first.", null));
        }
        var result = await _exchangeService.FundFloatAsync(CompanyId.Value, UserId.Value, dto);
        if (result.Success && dto.PurchaseRate is { } pr && board is { } b && b.Buy > 0 && b.Sell > 0)
        {
            var mid = (b.Buy + b.Sell) / 2m;
            await alerts.OwnRateAsync(CompanyId.Value, UserId.Value, "float purchase rate", Math.Abs(pr - mid) / mid * 100m,
                $"funded the float with {CurrencyInfo.Code(dto.Currency)} {dto.Amount:N2} bought at {pr:0.####} (mid {mid:0.####})");
        }
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Withdraw from exchange float
    /// </summary>
    [HttpPost("float/withdraw")]
    public async Task<IActionResult> WithdrawFloat([FromBody] WithdrawFloatDto dto)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.Amount <= 0)
            return BadRequest(new ApiResponse<object>(false, "Amount must be greater than 0", null));

        var result = await _exchangeService.WithdrawFloatAsync(CompanyId.Value, UserId.Value, dto);
        // Cashiers may withdraw (they need to during the day); the manager hears of every one.
        if (result.Success)
            await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>().FloatWithdrawnAsync(CompanyId.Value, UserId.Value, dto.Currency, dto.Amount, dto.Notes);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Settle accumulated profit to another account
    /// </summary>
    [HttpPost("float/settle-profit")]
    [Authorize(Policy = "ManagerOnly")]   // owner, 17 Dec 2026: moving profit out is the manager's call
    public async Task<IActionResult> SettleProfit([FromBody] SettleProfitDto dto)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.Amount <= 0)
            return BadRequest(new ApiResponse<object>(false, "Amount must be greater than 0", null));

        var result = await _exchangeService.SettleProfitAsync(CompanyId.Value, UserId.Value, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get float movement history
    /// </summary>
    [HttpGet("float/movements")]
    public async Task<IActionResult> GetFloatMovements([FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 100)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetFloatMovementsAsync(CompanyId.Value, from, to, page, pageSize);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ==================== EXCHANGE TRANSACTIONS ====================

    /// <summary>
    /// Create a new exchange transaction
    /// </summary>
    [HttpPost("transaction")]
    public async Task<IActionResult> CreateExchange([FromBody] CreateExchangeDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.Amount <= 0)
            return BadRequest(new ApiResponse<object>(false, "Amount must be greater than 0", null));

        if (dto.ClientId == Guid.Empty)
            return BadRequest(new ApiResponse<object>(false, "Client is required", null));

        // A negotiated rate is a rate change for one trade: refused to a cashier while the manager
        // has locked the rate, and reported when far from the board (a cashier sold at 119 while
        // locked at 128/132, audit 16 Dec 2026).
        var alerts = HttpContext.RequestServices.GetRequiredService<ManagerAlerts>();
        var foreign = dto.ForeignCurrency ?? Currency.USD;
        (decimal Buy, decimal Sell)? board = null;
        if (dto.CustomRate.HasValue)
        {
            if (await alerts.RateRefusalAsync(CompanyId.Value, UserId.Value) is { } locked)
                return BadRequest(new ApiResponse<object>(false, locked, null));
            board = await alerts.CurrentRateAsync(CompanyId.Value, foreign);
        }

        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;
        var result = await _exchangeService.CreateExchangeAsync(CompanyId.Value, UserId.Value, dto);
        await PinOutcomeAsync(db, result.Success);
        if (result.Success && dto.CustomRate is { } custom && board is { } b)
        {
            var buys = dto.Direction == ExchangeDirection.ForeignToKes;
            var standard = buys ? b.Buy : b.Sell;
            if (standard > 0)
                await alerts.OwnRateAsync(CompanyId.Value, UserId.Value, $"{CurrencyInfo.Code(foreign)} {(buys ? "buy" : "sell")} rate", Math.Abs(custom - standard) / standard * 100m,
                    $"{(buys ? "bought" : "sold")} {CurrencyInfo.Code(foreign)} at {custom:0.####} instead of {standard:0.####} ({result.Data?.Code})");
        }
        if (result.Success && result.Data is { IsLargeTransaction: true } big)   // F6: the manager hears of it
            await alerts.LargeTradeAsync(CompanyId.Value, UserId.Value, big.Id, big.Code,
                $"{CurrencyInfo.Code(big.CurrencyGiven)} {big.AmountGiven:N2} in, {CurrencyInfo.Code(big.CurrencyReceived)} {big.AmountReceived:N2} out");
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get exchange transactions with filtering and pagination
    /// </summary>
    [HttpGet("transactions")]
    public async Task<IActionResult> GetExchanges(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 15,
        [FromQuery] string? search = null,
        [FromQuery] ExchangeType? type = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetExchangesAsync(CompanyId.Value, page, pageSize, search, type, from, to);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get a single exchange transaction by ID
    /// </summary>
    [HttpGet("transaction/{id}")]
    public async Task<IActionResult> GetExchange(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetExchangeByIdAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : NotFound(result);
    }

    /// <summary>
    /// Void an exchange transaction
    /// </summary>
    [HttpPost("transaction/{id}/void")]
    public async Task<IActionResult> VoidExchange(Guid id, [FromBody] VoidExchangeDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (string.IsNullOrWhiteSpace(dto.Reason))
            return BadRequest(new ApiResponse<object>(false, "Void reason is required", null));

        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;
        var result = await _exchangeService.VoidExchangeAsync(CompanyId.Value, UserId.Value, id, dto.Reason);
        await PinOutcomeAsync(db, result.Success);
        if (result.Success) await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>().ExchangeVoidedAsync(CompanyId.Value, UserId.Value, id, dto.Reason);
        return result.Success ? Ok(result) : result.Message == "Exchange transaction not found" ? NotFound(result) : BadRequest(result);   // S11
    }

    // ==================== DAILY OPERATIONS ====================

    /// <summary>
    /// Get today's summary (volume, profit, opening/closing)
    /// </summary>
    [HttpGet("daily/today")]
    public async Task<IActionResult> GetTodaySummary()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetTodaySummaryAsync(CompanyId.Value);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Record opening float (start of day)
    /// </summary>
    [HttpPost("daily/opening")]
    public async Task<IActionResult> RecordOpeningFloat([FromBody] OpeningFloatDto dto, [FromServices] ManagerAlerts alerts)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.KesCount < 0 || dto.UsdCount < 0)
            return BadRequest(new ApiResponse<object>(false, "Counts cannot be negative", null));

        var result = await _exchangeService.RecordOpeningFloatAsync(CompanyId.Value, UserId.Value, dto);
        if (result.Success && result.Data is { } d)
            await alerts.OpeningCountOffAsync(CompanyId.Value, UserId.Value, d.BaseCurrency, d.OpeningKesVariance, d.OpeningUsdVariance);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Reopen today after it was closed (S4: a closed day now refuses trades, fundings and
    /// postings). Manager only; the closing counts are cleared and a note kept.
    /// </summary>
    [HttpPost("daily/reopen")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> ReopenDay()
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        var result = await _exchangeService.ReopenDayAsync(CompanyId.Value, UserId.Value);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Record closing float (end of day)
    /// </summary>
    [HttpPost("daily/closing")]
    public async Task<IActionResult> RecordClosingFloat([FromBody] ClosingFloatDto dto, [FromServices] ManagerAlerts alerts)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        if (dto.KesCount < 0 || dto.UsdCount < 0)
            return BadRequest(new ApiResponse<object>(false, "Counts cannot be negative", null));

        var result = await _exchangeService.RecordClosingFloatAsync(CompanyId.Value, UserId.Value, dto);
        if (result.Success && result.Data is { } d)   // F6 (L2): a short or over close reaches the manager
            await alerts.ClosingCountOffAsync(CompanyId.Value, UserId.Value, d.BaseCurrency, d.KesVariance, d.UsdVariance);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get daily summaries for a date range
    /// </summary>
    [HttpGet("daily/summaries")]
    public async Task<IActionResult> GetDailySummaries([FromQuery] DateTime from, [FromQuery] DateTime to)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetDailySummariesAsync(CompanyId.Value, from, to);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ==================== REPORTS ====================

    /// <summary>
    /// Get profit report for a date range
    /// </summary>
    [HttpGet("reports/profit")]
    [SARIFF.API.Middleware.HeavyReport]
    [Authorize(Policy = "ManagerOnly")]   // M6: the bureau's profit is the manager's, like the P&L
    public async Task<IActionResult> GetProfitReport([FromQuery] DateTime from, [FromQuery] DateTime to)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetProfitReportAsync(CompanyId.Value, from, to);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get large transactions report (for compliance)
    /// </summary>
    [HttpGet("reports/large-transactions")]
    [SARIFF.API.Middleware.HeavyReport]
    public async Task<IActionResult> GetLargeTransactions(
        [FromQuery] DateTime from,
        [FromQuery] DateTime to,
        [FromQuery] decimal threshold = 500000)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetLargeTransactionsAsync(CompanyId.Value, from, to, threshold);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get exchange history for a specific client
    /// </summary>
    [HttpGet("reports/client/{clientId}")]
    public async Task<IActionResult> GetClientExchangeHistory(Guid clientId)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetClientExchangeHistoryAsync(CompanyId.Value, clientId);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Get USD position (inventory value and unrealized P&L)
    /// </summary>
    [HttpGet("position/usd")]
    public async Task<IActionResult> GetUsdPosition()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetUsdPositionAsync(CompanyId.Value);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ==================== ALERTS ====================

    /// <summary>
    /// Get active float alerts
    /// </summary>
    [HttpGet("alerts")]
    public async Task<IActionResult> GetAlerts()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.GetAlertsAsync(CompanyId.Value);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Update alert thresholds
    /// </summary>
    [HttpPut("alerts/thresholds")]
    [Authorize(Policy = "ManagerOnly")]   // the large-transaction limit is a control on cashiers (owner, 17 Dec 2026)
    public async Task<IActionResult> UpdateAlertThresholds([FromBody] UpdateAlertThresholdsDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.UpdateAlertThresholdsAsync(
            CompanyId.Value, dto.LowKesThreshold, dto.LowUsdThreshold, dto.LargeTransactionThreshold);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    // ==================== CALCULATOR ====================

    /// <summary>
    /// Calculate exchange amount without creating transaction
    /// </summary>
    [HttpPost("calculate")]
    public async Task<IActionResult> Calculate([FromBody] CalculateExchangeDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _exchangeService.CalculateAsync(CompanyId.Value, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}
