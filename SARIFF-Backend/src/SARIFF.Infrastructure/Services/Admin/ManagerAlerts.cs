using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// What a cashier does while the manager is away, that the manager should hear about at once:
///  - a rate change of more than <see cref="RateAlertPercent"/>% (or any change while the manager
///    has locked the rate: that one is refused);
///  - a reversal.
/// The manager gets an SMS on the bureau's phone. Nothing here ever stops the money from saving:
/// an SMS that fails is logged and the work goes on.
/// </summary>
public class ManagerAlerts
{
    public const decimal RateAlertPercent = 2m;

    private readonly AppDbContext _db;
    private readonly ISmsService _sms;
    private readonly ILogger<ManagerAlerts> _log;

    public ManagerAlerts(AppDbContext db, ISmsService sms, ILogger<ManagerAlerts> log)
    {
        _db = db;
        _sms = sms;
        _log = log;
    }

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
        return await TellManagerAsync(companyId,
            $"Sarif: {who} changed the {CurrencyInfo.Code(foreign)} rate from {b.Buy:0.####}/{b.Sell:0.####} to {buy:0.####}/{sell:0.####} ({move:0.#}% move) at {BureauClock.LocalNow:HH:mm}.");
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
        return await TellManagerAsync(companyId,
            $"Sarif: {who} reversed {what} at {BureauClock.LocalNow:HH:mm}. Reason: {(string.IsNullOrWhiteSpace(reason) ? "none given" : reason.Trim())}");
    }

    /// <summary>After a cashier voided an exchange.</summary>
    public async Task<bool> ExchangeVoidedAsync(Guid companyId, Guid userId, Guid exchangeId, string? reason)
    {
        var who = await CashierNameAsync(companyId, userId);
        if (who == null) return false;
        var code = await _db.ExchangeTransactions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == exchangeId && x.CompanyId == companyId).Select(x => x.Code).FirstOrDefaultAsync();
        return await TellManagerAsync(companyId,
            $"Sarif: {who} voided exchange {code ?? "(unknown)"} at {BureauClock.LocalNow:HH:mm}. Reason: {(string.IsNullOrWhiteSpace(reason) ? "none given" : reason.Trim())}");
    }

    private async Task<bool> TellManagerAsync(Guid companyId, string message)
    {
        try
        {
            var phone = await _db.Companies.Where(c => c.Id == companyId).Select(c => c.WhatsAppNumber).FirstOrDefaultAsync();
            if (string.IsNullOrWhiteSpace(phone)) return false;
            return await _sms.SendSmsAsync(phone, message);
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Manager alert not sent for {Company}", companyId);
            return false;
        }
    }
}
