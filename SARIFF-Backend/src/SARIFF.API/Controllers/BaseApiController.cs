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

[ApiController]
[Route("api/[controller]")]
public abstract class BaseApiController : ControllerBase
{
    // SECURITY: Only read from JWT claims (set by TenantMiddleware).
    // NEVER fall back to request headers — that's an IDOR vulnerability.
    protected Guid? CompanyId => HttpContext.Items["CompanyId"] as Guid?;
    protected Guid? UserId => HttpContext.Items["UserId"] as Guid?;
    protected string? UserRole => HttpContext.Items["UserRole"] as string;
    // "::ffff:1.2.3.4" (IPv4 seen through an IPv6 socket) is stored and shown as "1.2.3.4"
    protected string IpAddress => HttpContext.Connection.RemoteIpAddress is { } ra ? SARIFF.Infrastructure.Services.IpAccess.Normalize(ra.ToString()) : "unknown";
    protected string? UserAgent => HttpContext.Request.Headers["User-Agent"].FirstOrDefault();
    /// <summary>A cashier (their own login under the bureau), not the manager.</summary>
    protected bool IsCashier => User.FindFirst(AuthService.StaffRoleClaim)?.Value == AuthService.CashierRole;

    /// <summary>A statement's "newest N lines": 1 to 5,000, or all of them when not asked.</summary>
    protected static int? ClampTake(int? take) => take is > 0 ? Math.Min(take.Value, 5000) : null;

    /// <summary>A 403 for a part of a request only the manager may do (the rest of the endpoint is open to cashiers).</summary>
    protected IActionResult ManagerOnlyResult(string what) =>
        StatusCode(403, new ApiResponse<object>(false, $"Only the manager can {what}.", null));

    /// <summary>
    /// Cap page size to prevent abuse (e.g. pageSize=1000000)
    /// </summary>
    protected static int ClampPageSize(int pageSize, int max = 200) => Math.Clamp(pageSize, 1, max);
    protected static int ClampPage(int page) => Math.Max(1, page);

    /// <summary>
    /// Server-side transaction PIN check. Returns a 400 to send back when the bureau
    /// has a PIN switched on and this user hasn't just entered it; null to carry on.
    /// </summary>
    protected async Task<IActionResult?> PinRequiredAsync(AppDbContext db)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return Unauthorized();
        var pin = await db.Companies.AsNoTracking()
            .Where(c => c.Id == CompanyId.Value)
            .Select(c => new { c.IsTransactionPinEnabled, c.TransactionPinHash })
            .FirstOrDefaultAsync();
        if (pin == null || !pin.IsTransactionPinEnabled || string.IsNullOrEmpty(pin.TransactionPinHash)) return null;
        if (await PinGate.ClaimAsync(db, CompanyId.Value, UserId.Value))
        {
            HttpContext.Items[PinClaimedKey] = true;
            return null;
        }
        return BadRequest(new ApiResponse<object>(false, "Enter the transaction PIN to continue.", null));
    }

    private const string PinClaimedKey = "PinClaimed";

    /// <summary>
    /// May this request take a client past their credit limit (owner, 18 Dec 2026)? The manager may.
    /// A cashier may only with the manager's approval PIN, typed on their screen; a wrong one is
    /// refused (and counted), and nothing goes past the limit.
    /// </summary>
    protected async Task<(bool MayExceed, string? PinRefusal)> CreditApprovalAsync(AppDbContext db, string? managerPin)
    {
        if (!IsCashier) return (true, null);
        if (string.IsNullOrWhiteSpace(managerPin) || !CompanyId.HasValue) return (false, null);
        var refusal = await ManagerPin.CheckAsync(db, CompanyId.Value, managerPin.Trim());
        return (refusal == null, refusal);
    }

    /// <summary>
    /// After a posting or reversal: when it was refused for a client's credit limit, the refusal carries
    /// the numbers (CreditLimitRefusalDto) so the screen can ask for the manager's PIN. When a cashier
    /// went past the limit with the manager's PIN, or typed a wrong one, the manager hears of it.
    /// Null when there is nothing to change about the usual answer.
    /// </summary>
    protected async Task<IActionResult?> CreditOutcomeAsync(AppDbContext db, ITransactionService transactions, bool succeeded,
        string? managerPin, (bool MayExceed, string? PinRefusal) approval, string message, string? what)
    {
        if (!CompanyId.HasValue || !UserId.HasValue) return null;
        // Owner, 22 Dec 2026 (stress test decision 1): any credit a cashier gives reaches the manager.
        if (succeeded && transactions.LastCreditBreach == null && transactions.LastCreditGiven is { } given && IsCashier)
            await HttpContext.RequestServices.GetRequiredService<ManagerAlerts>().CreditGivenAsync(CompanyId.Value, UserId.Value, given, what);
        if (transactions.LastCreditBreach is not { } breach) return null;
        var alerts = HttpContext.RequestServices.GetRequiredService<ManagerAlerts>();
        if (succeeded)
        {
            if (IsCashier && approval.MayExceed) await alerts.CreditLimitAsync(CompanyId.Value, UserId.Value, breach, approved: true, what);
            return null;
        }
        var pinTyped = !string.IsNullOrWhiteSpace(managerPin);
        if (pinTyped && approval.PinRefusal != null)
            await alerts.CreditLimitAsync(CompanyId.Value, UserId.Value, breach, approved: false, what);
        var pinSet = await db.Companies.AsNoTracking().Where(c => c.Id == CompanyId).Select(c => c.ManagerPinHash != null).FirstOrDefaultAsync();
        var dto = new CreditLimitRefusalDto("CREDIT_LIMIT", breach.ClientId, breach.ClientName, breach.Home, breach.Owed, breach.Limit,
            Math.Max(0m, breach.Owed - breach.Limit), breach.Unvalued.ToList(), pinSet, pinTyped && approval.PinRefusal != null);
        return BadRequest(new ApiResponse<CreditLimitRefusalDto>(false, approval.PinRefusal ?? message, dto));
    }

    /// <summary>
    /// After the gated action: on success the PIN approval stays used up; on failure it
    /// is handed back, so a form error doesn't make staff type the PIN again.
    /// </summary>
    protected async Task PinOutcomeAsync(AppDbContext db, bool succeeded)
    {
        if (succeeded || !HttpContext.Items.ContainsKey(PinClaimedKey) || !CompanyId.HasValue || !UserId.HasValue) return;
        try { await PinGate.RestoreAsync(db, CompanyId.Value, UserId.Value); }
        catch { /* worst case they enter the PIN again */ }
    }
}
