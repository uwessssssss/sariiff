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
[Route("api/transaction")]
public class TransactionController : BaseApiController
{
    private readonly ITransactionService _transactionService;

    public TransactionController(ITransactionService transactionService) => _transactionService = transactionService;

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTransactionDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        // S9: with no request key, an identical posting a moment ago is a repeat, not a second one.
        if (string.IsNullOrWhiteSpace(Request.Headers["Idempotency-Key"].FirstOrDefault())
            && await TransactionService.RepeatRefusalAsync(db, CompanyId.Value, UserId.Value, dto) is { } repeat)
            return Conflict(new ApiResponse<object>(false, repeat, null));
        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;
        var approval = await CreditApprovalAsync(db, dto.ManagerPin);
        var result = await _transactionService.CreateAsync(CompanyId.Value, UserId.Value, dto, mayExceedCreditLimit: approval.MayExceed);
        await PinOutcomeAsync(db, result.Success);
        if (await CreditOutcomeAsync(db, _transactionService, result.Success, dto.ManagerPin, approval, result.Message,
                result.Data?.Code ?? $"{CurrencyInfo.Code(dto.Currency)} {dto.Amount:N2}") is { } creditBlock)
            return creditBlock;
        // A cashier's two-currency posting more than 2% off today's rates: the manager hears of it.
        if (result.Success && dto.CounterCurrency is { } cc && cc != dto.Currency && dto.CounterAmount is { } ca
            && await TransactionService.RateGapPercentAsync(db, CompanyId.Value, dto.Amount, dto.Currency, ca, cc) is { } gap)
            await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>().OwnRateAsync(CompanyId.Value, UserId.Value,
                "two-currency posting", gap, $"posted {CurrencyInfo.Code(dto.Currency)} {dto.Amount:N2} against {CurrencyInfo.Code(cc)} {ca:N2} ({result.Data?.Code})");
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _transactionService.GetByIdAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : NotFound(result);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] DateTime? startDate = null, [FromQuery] DateTime? endDate = null, [FromQuery] TransactionType? type = null, [FromQuery] Currency? currency = null, [FromQuery] string? search = null, [FromQuery] AccountType? accountType = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        // The phone's search box sends "search"; it was ignored and every transaction listed.
        // accountType: postings with that kind of account on either side (e.g. 5 = income).
        var filter = new ReportFilterDto(startDate, endDate, type, currency, accountType, null, search);
        var result = await _transactionService.GetAllAsync(CompanyId.Value, ClampPage(page), ClampPageSize(pageSize, 1000), filter);
        return Ok(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateTransactionDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _transactionService.UpdateAsync(CompanyId.Value, id, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromBody] DeleteTransactionDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;
        var approval = await CreditApprovalAsync(db, dto.ManagerPin);
        var result = await _transactionService.DeleteAsync(CompanyId.Value, id, UserId.Value, dto, mayExceedCreditLimit: approval.MayExceed);
        await PinOutcomeAsync(db, result.Success);
        if (await CreditOutcomeAsync(db, _transactionService, result.Success, dto.ManagerPin, approval, result.Message, "a reversal") is { } creditBlock)
            return creditBlock;
        if (result.Success) await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>().ReversedAsync(CompanyId.Value, UserId.Value, id, dto.Reason);
        return result.Success ? Ok(result) : result.Message == "Transaction not found" ? NotFound(result) : BadRequest(result);   // S11
    }

    [HttpGet("today")]
    public async Task<IActionResult> GetTodaySummary()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _transactionService.GetTodaySummaryAsync(CompanyId.Value);
        return Ok(result);
    }

    [HttpGet("recent")]
    public async Task<IActionResult> GetRecent([FromQuery] int count = 10)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _transactionService.GetRecentAsync(CompanyId.Value, count);
        return Ok(result);
    }
}
