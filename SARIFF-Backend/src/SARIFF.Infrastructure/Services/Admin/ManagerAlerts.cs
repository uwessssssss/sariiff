using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// What a cashier does while the manager is away, that the manager should hear about at once:
///  - a rate change of more than <see cref="RateAlertPercent"/>% (or any change while the manager
///    has locked the rate: that one is refused);
///  - a reversal (a posting, an exchange void, an expense deletion);
///  - a float withdrawal;
///  - a rate of their own (negotiated, float purchase, two-currency posting) more than
///    <see cref="RateAlertPercent"/>% off the board.
/// The manager gets a push on their phone and a line in their alerts list (web and phone). No SMS:
/// that would cost the bureau money on every alert. Nothing here ever stops the money from saving:
/// an alert that fails is logged and the work goes on.
/// </summary>
public class ManagerAlerts
{
    public const decimal RateAlertPercent = 2m;

    private readonly AppDbContext _db;
    private readonly IPushNotificationService _push;
    private readonly ILogger<ManagerAlerts> _log;

    public ManagerAlerts(AppDbContext db, IPushNotificationService push, ILogger<ManagerAlerts> log)
    {
        _db = db;
        _push = push;
        _log = log;
    }

    private async Task<Guid?> CashierIdAsync(Guid companyId, Guid userId) =>
        userId == companyId ? null
            : await _db.StaffMembers.IgnoreQueryFilters().Where(s => s.Id == userId && s.CompanyId == companyId)
                .Select(s => (Guid?)s.Id).FirstOrDefaultAsync();

    /// <summary>The cashier's name, or null when the person is the manager (the bureau's own login).</summary>
    public async Task<string?> CashierNameAsync(Guid companyId, Guid userId) =>
        userId == companyId ? null
            : await _db.StaffMembers.IgnoreQueryFilters().Where(s => s.Id == userId && s.CompanyId == companyId)
                .Select(s => s.FullName).FirstOrDefaultAsync();

    /// <summary>Refuses a cashier's rate change while the manager has locked the rate.</summary>
    public async Task<string?> RateRefusalAsync(Guid companyId, Guid userId)
    {
        if (await CashierNameAsync(companyId, userId) == null) return null;
        var locked = await _db.Companies.Where(c => c.Id == companyId).Select(c => c.IsRateLocked).FirstOrDefaultAsync();
        return locked ? "The manager has locked today's rate. Ask the manager to change it." : null;
    }

    public async Task<(decimal Buy, decimal Sell)?> CurrentRateAsync(Guid companyId, Currency foreign)
    {
        var r = await _db.ExchangeRates.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && x.ForeignCurrency == foreign)
            .OrderByDescending(x => x.EffectiveFrom).Select(x => new { x.BuyRate, x.SellRate }).FirstOrDefaultAsync();
        return r == null ? null : (r.BuyRate, r.SellRate);
    }

    /// <summary>After a cashier set a rate: tell the manager when it moved more than the allowed percentage.</summary>
    public async Task<bool> RateChangedAsync(Guid companyId, Guid userId, Currency foreign, (decimal Buy, decimal Sell)? before, decimal buy, decimal sell)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null || before is not { } b || b.Buy <= 0 || b.Sell <= 0) return false;
        var move = Math.Max(Math.Abs(buy - b.Buy) / b.Buy, Math.Abs(sell - b.Sell) / b.Sell) * 100m;
        if (move <= RateAlertPercent) return false;
        return await TellManagerAsync(companyId, userId, "Rate", null, $"{CurrencyInfo.Code(foreign)} rate moved {move:0.#}%",
            $"{who} changed the {CurrencyInfo.Code(foreign)} rate from {b.Buy:0.####}/{b.Sell:0.####} to {buy:0.####}/{sell:0.####} ({move:0.#}% move) at {BureauClock.LocalNow:HH:mm}.");
    }

    /// <summary>After a cashier reversed a posting: tell the manager what and why.</summary>
    public async Task<bool> ReversedAsync(Guid companyId, Guid userId, Guid transactionId, string? reason)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var t = await _db.Transactions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == transactionId && x.CompanyId == companyId)
            .Select(x => new { x.Code, x.Amount, x.Currency }).FirstOrDefaultAsync();
        var what = t == null ? "a posting" : $"{t.Code} ({CurrencyInfo.Code(t.Currency)} {t.Amount:N2})";
        return await TellManagerAsync(companyId, userId, "Reversal", transactionId, $"{who} reversed a posting",
            $"{who} reversed {what} at {BureauClock.LocalNow:HH:mm}. Reason: {(string.IsNullOrWhiteSpace(reason) ? "none given" : reason.Trim())}");
    }

    /// <summary>After a cashier voided an exchange.</summary>
    public async Task<bool> ExchangeVoidedAsync(Guid companyId, Guid userId, Guid exchangeId, string? reason)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var code = await _db.ExchangeTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == exchangeId && x.CompanyId == companyId).Select(x => x.Code).FirstOrDefaultAsync();
        return await TellManagerAsync(companyId, userId, "Void", exchangeId, $"{who} voided an exchange",
            $"{who} voided exchange {code ?? "(unknown)"} at {BureauClock.LocalNow:HH:mm}. Reason: {(string.IsNullOrWhiteSpace(reason) ? "none given" : reason.Trim())}");
    }

    /// <summary>After a cashier took money out of the exchange float (owner, 17 Dec 2026: allowed, but the manager hears of it).</summary>
    public async Task<bool> FloatWithdrawnAsync(Guid companyId, Guid userId, Currency currency, decimal amount, string? notes)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var code = CurrencyInfo.Code(currency);
        return await TellManagerAsync(companyId, userId, "Float", null, $"{who} withdrew {code} {amount:N2} from the float",
            $"{who} withdrew {code} {amount:N2} from the exchange float at {BureauClock.LocalNow:HH:mm}.{(string.IsNullOrWhiteSpace(notes) ? "" : $" Note: {notes.Trim()}")}");
    }

    /// <summary>
    /// After a cashier used a rate of their own (a negotiated exchange rate, a float purchase rate, a
    /// two-currency posting): tell the manager when it is more than <see cref="RateAlertPercent"/>% from
    /// the board. <paramref name="offPercent"/> is how far it was.
    /// </summary>
    public async Task<bool> OwnRateAsync(Guid companyId, Guid userId, string what, decimal offPercent, string detail)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null || offPercent <= RateAlertPercent) return false;
        return await TellManagerAsync(companyId, userId, "Rate", null, $"{who}: {what} {offPercent:0.#}% off today's rate",
            $"{who} {detail} at {BureauClock.LocalNow:HH:mm}: {offPercent:0.#}% away from today's rate.");
    }

    /// <summary>
    /// A client's credit limit and a cashier (owner, 18 Dec 2026): the manager hears when their approval
    /// PIN let a cashier take a client past their limit, and when a wrong manager PIN was typed for one.
    /// </summary>
    public async Task<bool> CreditLimitAsync(Guid companyId, Guid userId, ClientCreditCheck check, bool approved, string? what)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var owes = check.Unvalued.Count > 0
            ? $"{string.Join(" and ", check.Unvalued)} (no rate set)"
            : $"{CurrencyInfo.Code(check.Home)} {check.Owed:N2}";
        var limit = $"{CurrencyInfo.Code(check.Home)} {check.Limit:N2}";
        return approved
            ? await TellManagerAsync(companyId, userId, "Credit", check.ClientId, $"{check.ClientName} is past their credit limit",
                $"{who} used your approval PIN at {BureauClock.LocalNow:HH:mm}: {check.ClientName} now owes {owes}, past their limit of {limit}.{(what == null ? "" : $" ({what})")}")
            : await TellManagerAsync(companyId, userId, "Credit", check.ClientId, $"Wrong manager PIN for {check.ClientName}",
                $"{who} typed a wrong manager PIN at {BureauClock.LocalNow:HH:mm} to take {check.ClientName} to {owes}, past their limit of {limit}. Nothing was posted.");
    }

    /// <summary>After a cashier deleted (reversed) an expense.</summary>
    public async Task<bool> ExpenseDeletedAsync(Guid companyId, Guid userId, Guid expenseId, string code, Currency currency, decimal amount, string? reason)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        return await TellManagerAsync(companyId, userId, "Reversal", expenseId, $"{who} deleted an expense",
            $"{who} deleted expense {code} ({CurrencyInfo.Code(currency)} {amount:N2}) at {BureauClock.LocalNow:HH:mm}; the money went back to where it was paid from. Reason: {(string.IsNullOrWhiteSpace(reason) ? "none given" : reason.Trim())}");
    }

    /// <summary>Keeps the alert for the manager's list, then pushes it to the manager's phones (the bureau's own login).</summary>
    private async Task<bool> TellManagerAsync(Guid companyId, Guid userId, string kind, Guid? entityId, string title, string body)
    {
        try
        {
            _db.OfficeAlerts.Add(new OfficeAlert
            {
                CompanyId = companyId, Kind = kind, Title = title.Length > 120 ? title[..120] : title, Body = body,
                StaffMemberId = await CashierIdAsync(companyId, userId), EntityId = entityId,
            });
            await _db.SaveChangesAsync();
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Manager alert not kept for {Company}", companyId);
            return false;
        }
        // The manager's devices are registered under the bureau's own id (the manager's user id).
        await _push.SendToUserAsync(companyId, title, body, new Dictionary<string, string> { ["type"] = "manager_alert", ["screen"] = "Staff", ["kind"] = kind });
        return true;
    }

    // ---------------------------------------------------------------- the manager's alerts list

    public async Task<OfficeAlertPageDto> ListAsync(Guid companyId, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = _db.OfficeAlerts.AsNoTracking().Where(a => a.CompanyId == companyId && !a.IsDeleted);
        var total = await q.CountAsync();
        var unread = await q.CountAsync(a => a.ReadAt == null);
        var items = await q.OrderByDescending(a => a.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new OfficeAlertDto(a.Id, a.CreatedAt, a.Kind, a.Title, a.Body, a.ReadAt != null)).ToListAsync();
        return new OfficeAlertPageDto(items, total, unread, page, pageSize);
    }

    public Task<int> UnreadCountAsync(Guid companyId) =>
        _db.OfficeAlerts.CountAsync(a => a.CompanyId == companyId && !a.IsDeleted && a.ReadAt == null);

    /// <summary>Marks one alert (or, with no id, all of them) as read. Only the bureau's own alerts.</summary>
    public async Task<int> MarkReadAsync(Guid companyId, Guid? alertId)
    {
        var q = _db.OfficeAlerts.Where(a => a.CompanyId == companyId && a.ReadAt == null);
        if (alertId.HasValue) { var id = alertId.Value; q = q.Where(a => a.Id == id); }
        var list = await q.ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var a in list) a.ReadAt = now;
        await _db.SaveChangesAsync();
        return list.Count;
    }
}
