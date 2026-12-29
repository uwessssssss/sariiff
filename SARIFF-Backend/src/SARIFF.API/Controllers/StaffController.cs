using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;

namespace SARIFF.API.Controllers;

/// <summary>
/// The bureau's cashiers (each with their own login), the rate lock, and the audit of who did what.
/// The manager manages them; a cashier can only ask who they are.
/// </summary>
[Authorize(Policy = "OfficeUserOnly")]
[Route("api/staff")]
public class StaffController : BaseApiController
{
    private readonly IStaffService _staff;
    public StaffController(IStaffService staff) => _staff = staff;

    /// <summary>Who is signed in: the manager or a cashier, and whether the rate is locked.</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me([FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == CompanyId);
        if (company == null) return Unauthorized();
        var name = IsCashier
            ? await db.StaffMembers.Where(s => s.Id == UserId).Select(s => s.FullName).FirstOrDefaultAsync()
            : company.OwnerName;
        return Ok(new ApiResponse<object>(true, "Success", new
        {
            role = IsCashier ? AuthService.CashierRole : AuthService.ManagerRole,
            name,
            bureau = company.Name,
            rateLocked = company.IsRateLocked,
        }));
    }

    /// <summary>The signed-in manager or cashier changes their own password.</summary>
    [HttpPost("me/change-password")]
    public async Task<IActionResult> ChangeOwnPassword([FromBody] ChangePasswordDto dto)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        var r = await _staff.ChangeOwnPasswordAsync(CompanyId.Value, UserId.Value, IsCashier, dto);
        return r.Success ? Ok(r) : BadRequest(r);
    }

    [HttpGet]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Overview()
    {
        if (!CompanyId.HasValue) return Unauthorized();
        return Ok(await _staff.OverviewAsync(CompanyId.Value));
    }

    [HttpPost]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Create([FromBody] CreateStaffDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var r = await _staff.CreateAsync(CompanyId.Value, dto);
        return r.Success ? Ok(r) : BadRequest(r);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateStaffDto dto)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var r = await _staff.UpdateAsync(CompanyId.Value, id, dto);
        return r.Success ? Ok(r) : BadRequest(r);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var r = await _staff.DeleteAsync(CompanyId.Value, id);
        return r.Success ? Ok(r) : BadRequest(r);
    }

    /// <summary>Lock or unlock today's rate: while locked, cashiers can't change it.</summary>
    [HttpPut("rate-lock")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> RateLock([FromBody] RateLockDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == CompanyId);
        if (company == null) return Unauthorized();
        company.IsRateLocked = dto.Locked;
        company.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<bool>(true, dto.Locked ? "Rate locked: cashiers can't change it" : "Rate unlocked", dto.Locked));
    }

    /// <summary>Has the manager set an approval PIN (for taking a client past their credit limit)?</summary>
    [HttpGet("manager-pin")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> ManagerPinStatus([FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var set = await db.Companies.AsNoTracking().Where(c => c.Id == CompanyId).Select(c => c.ManagerPinHash != null).FirstOrDefaultAsync();
        return Ok(new ApiResponse<bool>(true, set ? "Approval PIN is set" : "No approval PIN yet", set));
    }

    /// <summary>
    /// Set or change the manager's approval PIN (4 digits). It takes the bureau's login password too,
    /// so a cashier at an unlocked screen can't set one (owner, 18 Dec 2026).
    /// </summary>
    [HttpPut("manager-pin")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> SetManagerPin([FromBody] SetManagerPinDto dto, [FromServices] AppDbContext db)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == CompanyId);
        if (company == null) return Unauthorized();
        if (!ManagerPin.IsValidShape(dto.Pin))
            return BadRequest(new ApiResponse<bool>(false, "The approval PIN is exactly 4 digits.", false));
        if (string.IsNullOrEmpty(dto.Password) || !BCrypt.Net.BCrypt.Verify(dto.Password, company.PasswordHash))
            return BadRequest(new ApiResponse<bool>(false, "That isn't the bureau's login password.", false));
        if (!string.IsNullOrEmpty(company.TransactionPinHash) && BCrypt.Net.BCrypt.Verify(dto.Pin, company.TransactionPinHash))
            return BadRequest(new ApiResponse<bool>(false, "Choose a PIN that differs from the transaction PIN cashiers use.", false));
        ManagerPin.Set(company, dto.Pin);
        await db.SaveChangesAsync();
        return Ok(new ApiResponse<bool>(true, "Approval PIN saved", true));
    }

    /// <summary>Who did what: every change and sign-in, newest first, filterable by person, date and kind.</summary>
    [HttpGet("audit")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Audit([FromQuery] Guid? userId, [FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate,
        [FromQuery] string? entityType, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var r = await _staff.AuditAsync(CompanyId.Value, userId, startDate, endDate, entityType, page, pageSize);
        return r.Success ? Ok(r) : BadRequest(r);
    }

    // ---------------------------------------------------------------- the manager's alerts (no SMS)

    /// <summary>What cashiers did that the manager should know at once, newest first, with the unread count.</summary>
    [HttpGet("alerts")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> Alerts([FromServices] ManagerAlerts alerts, [FromQuery] int page = 1, [FromQuery] int pageSize = 30)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        return Ok(new ApiResponse<OfficeAlertPageDto>(true, "ok", await alerts.ListAsync(CompanyId.Value, page, pageSize)));
    }

    [HttpGet("alerts/unread-count")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> AlertsUnread([FromServices] ManagerAlerts alerts)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        return Ok(new ApiResponse<int>(true, "ok", await alerts.UnreadCountAsync(CompanyId.Value)));
    }

    [HttpPost("alerts/{id:guid}/read")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> AlertRead(Guid id, [FromServices] ManagerAlerts alerts)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        var marked = await alerts.MarkReadAsync(CompanyId.Value, id);
        return marked < 0 ? NotFound(new ApiResponse<int>(false, "Alert not found", 0)) : Ok(new ApiResponse<int>(true, "ok", marked));
    }

    [HttpPost("alerts/read-all")]
    [Authorize(Policy = "ManagerOnly")]
    public async Task<IActionResult> AlertsReadAll([FromServices] ManagerAlerts alerts)
    {
        if (!CompanyId.HasValue) return Unauthorized();
        return Ok(new ApiResponse<int>(true, "ok", await alerts.MarkReadAsync(CompanyId.Value, null)));
    }
}

public record RateLockDto(bool Locked);
public record SetManagerPinDto(string Pin, string Password);
