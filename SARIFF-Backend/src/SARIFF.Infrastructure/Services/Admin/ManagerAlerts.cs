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
    /// <summary>Most a board rate may move in one change without the manager confirming it (S1).</summary>
    public const decimal RateMoveLimitPercent = 10m;
    /// <summary>Most a purchase rate may be from the board's mid (N5).</summary>
    public const decimal PurchaseRateLimitPercent = 10m;
    /// <summary>What a refusal carries when the manager may confirm and resend (S1).</summary>
    public sealed record ConfirmNeeded(bool ConfirmRequired, decimal MovePercent);

    public static decimal MovePercent((decimal Buy, decimal Sell) before, decimal buy, decimal sell) =>
        Math.Round(Math.Max(Math.Abs(buy - before.Buy) / before.Buy, Math.Abs(sell - before.Sell) / before.Sell) * 100m, 1);

    /// <summary>
    /// S6 (stress test, 19 Dec 2026): a cashier's opening count that doesn't match the float as the
    /// day began was recorded silently. The manager hears of it.
    /// </summary>
    public async Task<bool> OpeningCountOffAsync(Guid companyId, Guid userId, Currency home, decimal? homeOff, decimal? usdOff)
    {
        var parts = new List<string>();
        if (homeOff is { } h && h != 0) parts.Add($"{CurrencyInfo.Code(home)} {(h > 0 ? "over" : "short")} by {Math.Abs(h):N2}");
        if (usdOff is { } u && u != 0) parts.Add($"USD {(u > 0 ? "over" : "short")} by {Math.Abs(u):N2}");
        var who = await CashierNameAsync(companyId, userId);
        if (parts.Count == 0 || who == null) return false;
        return await TellManagerAsync(companyId, userId, "Float", null, "Opening count doesn't match",
            $"{who}'s opening count is {string.Join(", ", parts)} against the float as the day began ({BureauClock.LocalNow:HH:mm}).");
    }

    /// <summary>F6 (stress test 22 Dec 2026): a cashier's close with a counted float that doesn't match (L2).</summary>
    public async Task<bool> ClosingCountOffAsync(Guid companyId, Guid userId, Currency home, decimal? homeOff, decimal? usdOff)
    {
        var parts = new List<string>();
        if (homeOff is { } h && h != 0) parts.Add($"{CurrencyInfo.Code(home)} {(h > 0 ? "over" : "short")} by {Math.Abs(h):N2}");
        if (usdOff is { } u && u != 0) parts.Add($"USD {(u > 0 ? "over" : "short")} by {Math.Abs(u):N2}");
        var who = await CashierNameAsync(companyId, userId);
        if (parts.Count == 0 || who == null) return false;
        return await TellManagerAsync(companyId, userId, "Float", null, "Closing count doesn't match",
            $"{who} closed the day at {BureauClock.LocalNow:HH:mm} with the count {string.Join(", ", parts)} against the books.");
    }

    /// <summary>F6: a cashier's trade at or over the bureau's large-transaction limit (it was only flagged on the receipt).</summary>
    public async Task<bool> LargeTradeAsync(Guid companyId, Guid userId, Guid exchangeId, string code, string what)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        return await TellManagerAsync(companyId, userId, "Exchange", exchangeId, $"Large exchange by {who}",
            $"{who} recorded {code}: {what} at {BureauClock.LocalNow:HH:mm}. It is over the large-transaction limit (CBK record).");
    }

    /// <summary>
    /// S1 (stress test, 19 Dec 2026): a cashier set USD 1300/1320 for 130/132 and a USD 50 buy paid
    /// out KES 65,000. A move of more than 10% from the current rate is refused to a cashier, and
    /// needs the manager's confirmation. Null when it may go ahead; the message, and whether the
    /// manager may confirm it, when not. A first rate has nothing to compare with.
    /// </summary>
    public async Task<(string Message, bool CanConfirm)?> RateMoveRefusalAsync(Guid companyId, Guid userId, Currency foreign,
        (decimal Buy, decimal Sell)? before, decimal buy, decimal sell, bool confirmed)
    {
        if (before is not { } b || b.Buy <= 0 || b.Sell <= 0) return null;
        var move = MovePercent(b, buy, sell);
        if (move <= RateMoveLimitPercent) return null;
        var code = CurrencyInfo.Code(foreign);
        var what = $"{code} {buy:0.####}/{sell:0.####} is {move:0.#}% away from the current {b.Buy:0.####}/{b.Sell:0.####}";
        if (await CashierNameAsync(companyId, userId) != null)
            return ($"{what}. A change of more than {RateMoveLimitPercent:0}% needs the manager: check for a typo, or ask the manager to set it.", false);
        return confirmed ? null : ($"{what}. Check for a typo, then confirm the new rate if it is right.", true);
    }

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

    /// <summary>The rate the bureau's day began on: the last one set before today, else today's first.</summary>
    public async Task<(decimal Buy, decimal Sell)?> DayStartRateAsync(Guid companyId, Currency foreign)
    {
        var dayStart = BureauClock.TodayStartUtc;
        var rates = _db.ExchangeRates.AsNoTracking().Where(x => x.CompanyId == companyId && x.ForeignCurrency == foreign && x.BuyRate > 0 && x.SellRate > 0);
        var r = await rates.Where(x => x.EffectiveFrom < dayStart).OrderByDescending(x => x.EffectiveFrom).Select(x => new { x.BuyRate, x.SellRate }).FirstOrDefaultAsync()
             ?? await rates.Where(x => x.EffectiveFrom >= dayStart).OrderBy(x => x.EffectiveFrom).Select(x => new { x.BuyRate, x.SellRate }).FirstOrDefaultAsync();
        return r == null ? null : (r.BuyRate, r.SellRate);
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
        if (who == null) return false;
        // M7: a cashier's first rate for a currency has nothing to be compared with, so the manager
        // hears of it every time (it used to send nothing).
        if (before is not { } b || b.Buy <= 0 || b.Sell <= 0)
            return await TellManagerAsync(companyId, userId, "Rate", null, $"First {CurrencyInfo.Code(foreign)} rate set",
                $"{who} set the first {CurrencyInfo.Code(foreign)} rate: {buy:0.####}/{sell:0.####} at {BureauClock.LocalNow:HH:mm}.");
        var move = MovePercent(b, buy, sell);
        if (move > RateAlertPercent)
            return await TellManagerAsync(companyId, userId, "Rate", null, $"{CurrencyInfo.Code(foreign)} rate moved {move:0.#}%",
                $"{who} changed the {CurrencyInfo.Code(foreign)} rate from {b.Buy:0.####}/{b.Sell:0.####} to {buy:0.####}/{sell:0.####} ({move:0.#}% move) at {BureauClock.LocalNow:HH:mm}.");

        // F6 (M7): small steps add up. Three 1.9% steps moved the rate 5.8% with no alert. Compared
        // with the rate the day began on, tell the manager once: on the step that crosses the line.
        if (await DayStartRateAsync(companyId, foreign) is not { } start) return false;
        var fromStart = MovePercent(start, buy, sell);
        var beforeFromStart = MovePercent(start, b.Buy, b.Sell);
        if (fromStart <= RateAlertPercent || beforeFromStart > RateAlertPercent) return false;
        return await TellManagerAsync(companyId, userId, "Rate", null, $"{CurrencyInfo.Code(foreign)} rate moved {fromStart:0.#}% today",
            $"{who} changed the {CurrencyInfo.Code(foreign)} rate to {buy:0.####}/{sell:0.####} at {BureauClock.LocalNow:HH:mm}: {fromStart:0.#}% from {start.Buy:0.####}/{start.Sell:0.####}, where the day began, in steps of {RateAlertPercent:0.#}% or less.");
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
    /// Owner, 22 Dec 2026 (stress test decision 1): a cashier's posting left a client owing the bureau
    /// (more), under their credit limit. Past the limit, <see cref="CreditLimitAsync"/> says so instead.
    /// </summary>
    public async Task<bool> CreditGivenAsync(Guid companyId, Guid userId, ClientCreditCheck check, string? what)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var owes = check.Unvalued.Count > 0
            ? $"{string.Join(" and ", check.Unvalued)} (no rate set)"
            : $"{CurrencyInfo.Code(check.Home)} {check.Owed:N2}";
        return await TellManagerAsync(companyId, userId, "Credit", check.ClientId, $"{check.ClientName} now owes the bureau",
            $"{who}'s {what ?? "posting"} at {BureauClock.LocalNow:HH:mm} left {check.ClientName} owing {owes} (limit {CurrencyInfo.Code(check.Home)} {check.Limit:N2}).");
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

    /// <summary>After a cashier used up their transaction-PIN tries (stress test F2). Only that cashier is locked.</summary>
    public async Task<bool> PinLockedAsync(Guid companyId, Guid userId)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var mins = (int)PinGate.FailureWindow.TotalMinutes;
        return await TellManagerAsync(companyId, userId, "Pin", userId, $"{who} is locked out of the PIN",
            $"{who} typed {PinGate.MaxFailures} wrong transaction PINs by {BureauClock.LocalNow:HH:mm}. Their money actions are locked for {mins} minutes; you and the other cashiers can keep working.");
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
    /// <summary>How many were marked read; -1 when the one asked for isn't this bureau's (F18: a 404).</summary>
    public async Task<int> MarkReadAsync(Guid companyId, Guid? alertId)
    {
        if (alertId is { } one && !await _db.OfficeAlerts.AnyAsync(a => a.CompanyId == companyId && a.Id == one)) return -1;
        var q = _db.OfficeAlerts.Where(a => a.CompanyId == companyId && a.ReadAt == null);
        if (alertId.HasValue) { var id = alertId.Value; q = q.Where(a => a.Id == id); }
        var list = await q.ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var a in list) a.ReadAt = now;
        await _db.SaveChangesAsync();
        return list.Count;
    }
}
