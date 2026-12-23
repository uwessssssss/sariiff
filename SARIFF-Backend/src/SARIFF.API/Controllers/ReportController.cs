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

[Authorize(Policy = "OfficeUserOnly")] 
[Route("api/report")]
public class ReportController : BaseApiController
{
    private readonly IReportService _reportService;
    private readonly ProfitLossService _profitLoss;
    private readonly TrialBalanceService _trialBalance;

    public ReportController(IReportService reportService, ProfitLossService profitLoss, TrialBalanceService trialBalance)
    {
        _reportService = reportService;
        _profitLoss = profitLoss;
        _trialBalance = trialBalance;
    }

    /// <summary>
    /// The trial balance at the end of a day: closing balances per currency (debits must equal
    /// credits), the home-currency total, and checks on today's books. Managers only, like the P&amp;L.
    /// </summary>
    [HttpGet("trial-balance")]
    [SARIFF.API.Middleware.HeavyReport]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> GetTrialBalance([FromQuery] DateTime? asOf = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        // asOf: a bureau-local day (YYYY-MM-DD); the balances are at its end (audit TB3). Omitted: today.
        var result = await _trialBalance.GetAsync(CompanyId.Value, asOf?.Date);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Profit and loss for a period (bureau-local dates, both included). Default: this month to
    /// date. Managers only (owner, 16 Dec 2026): what the bureau earns is not for cashiers.
    /// </summary>
    [HttpGet("profit-loss")]
    [SARIFF.API.Middleware.HeavyReport]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> GetProfitLoss([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var today = BureauClock.TodayLocal;
        var result = await _profitLoss.GetAsync(CompanyId.Value, from ?? new DateTime(today.Year, today.Month, 1), to ?? today);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("official-rates")]
    public async Task<IActionResult> GetOfficialRates([FromQuery] DateTime? date = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        return Ok(await _profitLoss.GetOfficialRatesAsync(CompanyId.Value, date ?? BureauClock.TodayLocal));
    }

    /// <summary>The manager enters the central bank's rate for a day; cashiers can't.</summary>
    [HttpPut("official-rates")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> SetOfficialRate([FromBody] SetOfficialRateDto dto)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        var result = await _profitLoss.SetOfficialRateAsync(CompanyId.Value, UserId.Value, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("daily")]
    public async Task<IActionResult> GetDailyReport([FromQuery] DateTime? date = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _reportService.GetDailyReportAsync(CompanyId.Value, date ?? BureauClock.TodayLocal);
        return Ok(result);
    }

    [HttpGet("transactions")]
    public async Task<IActionResult> GetTransactionReport([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null, [FromQuery] TransactionType? type = null, [FromQuery] Currency? currency = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var filter = new ReportFilterDto(startDate, endDate, type, currency, null);
        var result = await _reportService.GetTransactionReportAsync(CompanyId.Value, filter, ClampPage(page), ClampPageSize(pageSize, 1000));
        return Ok(result);
    }

    [HttpGet("client-balances")]
    public async Task<IActionResult> GetClientBalanceReport([FromQuery] string? balanceType = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _reportService.GetClientBalanceReportAsync(CompanyId.Value, balanceType);
        return Ok(result);
    }

    [HttpGet("account-summary")]
    public async Task<IActionResult> GetAccountSummaryReport()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _reportService.GetAccountSummaryReportAsync(CompanyId.Value);
        return Ok(result);
    }
}
