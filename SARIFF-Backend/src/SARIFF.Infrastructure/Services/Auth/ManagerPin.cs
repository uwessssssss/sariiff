using Microsoft.EntityFrameworkCore;
using SARIFF.Core.Entities;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// The manager's approval PIN (owner, 18 Dec 2026). A cashier can't take a client past their
/// credit limit; the manager can, on the spot, by typing this PIN on the cashier's screen. Kept
/// apart from the bureau's transaction PIN, which cashiers type for every posting.
/// Wrong tries are counted on the bureau's row (5 in 15 minutes, then locked), taken in one
/// database statement before the PIN is compared, as the transaction PIN does (PinGate).
/// </summary>
public static class ManagerPin
{
    public const int MaxFailures = PinGate.MaxFailures;
    public static readonly TimeSpan FailureWindow = PinGate.FailureWindow;

    public static bool IsValidShape(string? pin) => pin is { Length: 4 } && pin.All(char.IsDigit);

    public static int? LockedMinutes(Company company, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        if (company.ManagerPinFailuresSince is not { } since || now - since > FailureWindow) return null;
        return company.ManagerPinFailedAttempts >= MaxFailures
            ? (int)Math.Ceiling((since + FailureWindow - now).TotalMinutes)
            : null;
    }

    /// <summary>Set (or change) the PIN: a fresh start, no lockout.</summary>
    public static void Set(Company company, string pin)
    {
        company.ManagerPinHash = BCrypt.Net.BCrypt.HashPassword(pin);
        company.ManagerPinFailedAttempts = 0;
        company.ManagerPinFailuresSince = null;
        company.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Null when the PIN is right; otherwise why it was refused (none set, locked, wrong).</summary>
    public static async Task<string?> CheckAsync(AppDbContext db, Guid companyId, string? pin, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var company = await db.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
        if (company == null) return "Bureau not found.";
        if (string.IsNullOrEmpty(company.ManagerPinHash))
            return "The manager hasn't set an approval PIN yet (Settings, Manager approval PIN).";
        if (LockedMinutes(company, now) is { } mins)
            return $"Too many wrong manager PINs. Try again in {mins} minute{(mins == 1 ? "" : "s")}.";

        if (db.Database.IsRelational())
        {
            var windowStart = now - FailureWindow;
            await db.Companies
                .Where(c => c.Id == companyId && (c.ManagerPinFailuresSince == null || c.ManagerPinFailuresSince < windowStart))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.ManagerPinFailuresSince, (DateTime?)now).SetProperty(c => c.ManagerPinFailedAttempts, 0));
            var taken = await db.Companies
                .Where(c => c.Id == companyId && c.ManagerPinFailedAttempts < MaxFailures)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.ManagerPinFailedAttempts, c => c.ManagerPinFailedAttempts + 1));
            await db.Entry(company).ReloadAsync();
            if (taken == 0)
                return $"Too many wrong manager PINs. Try again in {LockedMinutes(company, now) ?? (int)FailureWindow.TotalMinutes} minutes.";
        }
        else
        {
            if (company.ManagerPinFailuresSince is not { } since || now - since > FailureWindow)
            { company.ManagerPinFailuresSince = now; company.ManagerPinFailedAttempts = 0; }
            company.ManagerPinFailedAttempts++;
            await db.SaveChangesAsync();
        }

        if (IsValidShape(pin) && BCrypt.Net.BCrypt.Verify(pin, company.ManagerPinHash))
        {
            company.ManagerPinFailedAttempts = 0;
            company.ManagerPinFailuresSince = null;
            await db.SaveChangesAsync();
            return null;
        }
        var left = MaxFailures - company.ManagerPinFailedAttempts;
        return left > 0
            ? $"That isn't the manager's PIN. {left} tr{(left == 1 ? "y" : "ies")} left."
            : "That isn't the manager's PIN. Locked for 15 minutes.";
    }
}
