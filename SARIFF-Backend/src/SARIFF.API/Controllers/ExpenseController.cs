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

/// <summary>
/// Office expenses: categories, recording, listing, deleting (with audit trail) and totals.
/// </summary>
[Authorize(Policy = "OfficeUserOnly")]
[Route("api/expense")]
public class ExpenseController : BaseApiController
{
    private readonly IExpenseService _expenseService;
    private readonly ILogger<ExpenseController> _logger;

    public ExpenseController(IExpenseService expenseService, ILogger<ExpenseController> logger)
    {
        _expenseService = expenseService;
        _logger = logger;
    }

    [HttpPost("category")]
    public async Task<IActionResult> CreateCategory([FromBody] CreateExpenseCategoryDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _expenseService.CreateCategoryAsync(CompanyId.Value, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("category")]
    public async Task<IActionResult> GetCategories()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _expenseService.GetCategoriesAsync(CompanyId.Value);
        return Ok(result);
    }

    [HttpPut("category/{id:guid}")]
    public async Task<IActionResult> UpdateCategory(Guid id, [FromBody] UpdateExpenseCategoryDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _expenseService.UpdateCategoryAsync(CompanyId.Value, id, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpDelete("category/{id:guid}")]
    [Authorize(Policy = "ManagerOnly")]   // L1: removing an expense category is the manager's call
    public async Task<IActionResult> DeleteCategory(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _expenseService.DeleteCategoryAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateExpenseDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        // M9 (fix list, 18 Dec 2026): an expense takes money out of a till, bank or wallet like any
        // payment, so it takes the PIN when the bureau has one (deleting one already did).
        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;

        _logger.LogInformation("Creating expense for company {CompanyId}, amount {Amount} {Currency}",
            CompanyId.Value, dto.Amount, dto.Currency);

        var result = await _expenseService.CreateAsync(CompanyId.Value, UserId.Value, dto);
        await PinOutcomeAsync(db, result.Success);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _expenseService.GetByIdAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : NotFound(result);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int page = 1, 
        [FromQuery] int pageSize = 10,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] Currency? currency = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        
        var filter = new ReportFilterDto(startDate, endDate, null, currency,null,null);
        var result = await _expenseService.GetAllAsync(CompanyId.Value, page, pageSize, filter);
        return Ok(result);
    }

    [HttpGet("stats")]
    public async Task<IActionResult> GetStats()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _expenseService.GetStatsAsync(CompanyId.Value);
        return Ok(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateExpenseDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        // M9: changing an expense's amount moves money like creating one, so it takes the PIN too.
        var companyId = CompanyId.Value;
        var amountChanges = dto.Amount is { } newAmount && await db.Expenses.AsNoTracking()
            .AnyAsync(e => e.Id == id && e.CompanyId == companyId && e.Amount != newAmount);
        if (amountChanges && await PinRequiredAsync(db) is { } pinBlock) return pinBlock;

        _logger.LogInformation("Updating expense {Id} for company {CompanyId}", id, CompanyId.Value);

        var result = await _expenseService.UpdateAsync(CompanyId.Value, id, dto);
        if (amountChanges) await PinOutcomeAsync(db, result.Success);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// FIXED: Now passes UserId for proper audit trail and reversal tracking
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "ManagerOnly")]   // owner, 22 Dec 2026 (stress test decision 2): the money goes back to the till, so the manager's call
    public async Task<IActionResult> Delete(Guid id, [FromQuery] string? reason, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();

        // Deleting an expense puts the money back where it was paid from: a reversal like any
        // other, so it takes a reason and the PIN, and the manager hears of it (audit, 16 Dec 2026).
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            return BadRequest(new ApiResponse<object>(false, "Say why the expense is being deleted.", null));
        if (reason.Trim().Length > 500)
            return BadRequest(new ApiResponse<object>(false, "Keep the reason under 500 characters.", null));
        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;

        _logger.LogInformation("Deleting expense {Id} for company {CompanyId} by user {UserId}", 
            id, CompanyId.Value, UserId.Value);

        var before = await db.Expenses.AsNoTracking().Where(e => e.Id == id && e.CompanyId == CompanyId.Value)
            .Select(e => new { e.Code, e.Currency, e.Amount }).FirstOrDefaultAsync();
        var result = await _expenseService.DeleteAsync(CompanyId.Value, id, UserId.Value, reason.Trim());
        await PinOutcomeAsync(db, result.Success);
        if (result.Success && before != null)
            await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>()
                .ExpenseDeletedAsync(CompanyId.Value, UserId.Value, id, before.Code, before.Currency, before.Amount, reason);
        return result.Success ? Ok(result) : BadRequest(result);
    }
}
