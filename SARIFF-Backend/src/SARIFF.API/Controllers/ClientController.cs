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
[Route("api/client")]
public class ClientController : BaseApiController
{
    private readonly IClientService _clientService;

    public ClientController(IClientService clientService) => _clientService = clientService;

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateClientDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        // An opening balance is money the bureau owes from nothing: the manager's call.
        if (IsCashier && (dto.OpeningBalanceKES != 0 || dto.OpeningBalanceUSD != 0 || dto.OpeningBalanceHome != 0))
            return ManagerOnlyResult("give a new client an opening balance");
        var result = await _clientService.CreateAsync(CompanyId.Value, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.GetByIdAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : NotFound(result);
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int page = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, [FromQuery] string? filter = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.GetAllAsync(CompanyId.Value, page, pageSize, search, filter);
        return Ok(result);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateClientDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var now = await db.Users.AsNoTracking().Where(u => u.Id == id && u.CompanyId == CompanyId.Value)
            .Select(u => new { u.WhatsAppNumber, u.CreditLimit }).FirstOrDefaultAsync();
        var home = await db.BaseCurrencyAsync(CompanyId.Value);
        var limitChanges = now != null && dto.CreditLimit.HasValue
            && dto.CreditLimit.Value != CreditLimits.Effective(now.CreditLimit, home);
        if (IsCashier)
        {
            // The login phone and the credit limit are the manager's: a new phone plus a new password
            // handed a client's account (and money) to whoever holds that phone (audit, 16 Dec 2026).
            if (now != null && !string.IsNullOrWhiteSpace(dto.WhatsAppNumber)
                && PhoneDigits(dto.WhatsAppNumber) != PhoneDigits(now.WhatsAppNumber))
                return ManagerOnlyResult("change a client's phone number");
            if (limitChanges)
                return ManagerOnlyResult("change a client's credit limit");
        }
        // A credit limit is how much the client may owe the bureau: the manager sets it with the
        // PIN when the bureau has one (owner, 18 Dec 2026). An unchanged limit isn't sent on.
        if (!limitChanges) dto = dto with { CreditLimit = null };
        else if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;
        var result = await _clientService.UpdateAsync(CompanyId.Value, id, dto);
        if (limitChanges) await PinOutcomeAsync(db, result.Success);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("{id:guid}/convert")]
    public async Task<IActionResult> Convert(Guid id, [FromBody] ConvertClientDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.ConvertToPermamentAsync(CompanyId.Value, id, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpPost("{id:guid}/reset-password")]
    [Authorize(Policy = "ManagerOnly")]   // a new password hands over the client's account (audit, 16 Dec 2026)
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetClientPasswordDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.ResetPasswordAsync(CompanyId.Value, id, dto);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "ManagerOnly")]   // cashiers can't delete clients
    public async Task<IActionResult> Delete(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.DeleteAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    [HttpGet("stats")]
    public async Task<IActionResult> GetStats()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.GetStatsAsync(CompanyId.Value);
        return Ok(result);
    }

    [HttpGet("{id:guid}/statement")]
    [SARIFF.API.Middleware.HeavyReport]
    public async Task<IActionResult> GetStatement(Guid id, 
        [FromQuery] DateTime? startDate, 
        [FromQuery] DateTime? endDate,
        [FromQuery] Currency? currency,
        [FromQuery] TransactionType? transactionType,
        [FromQuery] int? take = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        // take: only the newest lines (a screen); none = every line (a PDF). Stress test F8.
        var result = await _clientService.GetStatementAsync(CompanyId.Value, id, new StatementFilterDto(startDate, endDate, currency, transactionType, ClampTake(take)));
        return result.Success ? Ok(result) : NotFound(result);
    }

    /// <summary>Cut this client's phone-login link (e.g. a lost phone). Balances are untouched.</summary>
    [HttpPost("{id:guid}/unlink-phone-login")]
    public async Task<IActionResult> UnlinkPhoneLogin(Guid id, [FromServices] IClientIdentityService identity)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await identity.OfficeUnlinkAsync(CompanyId.Value, id);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Reverse a client transaction from the client statement.
    /// This is the ONLY way to delete transactions involving client accounts.
    /// General DELETE /api/transaction/{id} blocks client transactions.
    /// </summary>
    [HttpDelete("{clientId:guid}/transaction/{transactionId:guid}")]
    public async Task<IActionResult> ReverseTransaction(Guid clientId, Guid transactionId, [FromBody] DeleteTransactionDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        if (await PinRequiredAsync(db) is { } pinBlock) return pinBlock;
        var approval = await CreditApprovalAsync(db, dto.ManagerPin);
        var result = await _clientService.ReverseTransactionAsync(CompanyId.Value, clientId, transactionId, UserId.Value, dto.Reason, approval.MayExceed);
        await PinOutcomeAsync(db, result.Success);
        if (await CreditOutcomeAsync(db, HttpContext.RequestServices.GetRequiredService<ITransactionService>(), result.Success, dto.ManagerPin, approval, result.Message, "a reversal") is { } creditBlock)
            return creditBlock;
        if (result.Success) await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>().ReversedAsync(CompanyId.Value, UserId.Value, transactionId, dto.Reason);
        return result.Success ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// PERF: Lightweight client list for dropdowns — returns only id, code, name, phone, isActive.
    /// No balance calculation, no transaction totals. Use this for TransactionForm, ExchangeSection, etc.
    /// </summary>
    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string? search = null)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var result = await _clientService.GetLookupAsync(CompanyId.Value, search);
        return Ok(result);
    }

    /// <summary>The subscriber part of a phone (last 9 digits), so "0712…" and "+254712…" are the same number.</summary>
    private static string PhoneDigits(string? phone)
    {
        var d = new string((phone ?? "").Where(char.IsDigit).ToArray());
        return d.Length > 9 ? d[^9..] : d;
    }
}
