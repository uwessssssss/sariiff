using Microsoft.EntityFrameworkCore;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Stress test F1 (22 Dec 2026): what day a posting or expense may carry.
///  - Nobody dates an entry after today (bureau time). Before, anything up to 24 hours ahead was
///    taken, so a cashier could put money into tomorrow.
///  - A cashier enters today only. Back-dating changes a past day's sheet, P&amp;L and statements,
///    so it is the manager's to do. Before, a cashier could date an entry 40 days back.
///  - A closed day stays closed for everyone (<see cref="DayLock"/>).
/// </summary>
public static class EntryDate
{
    /// <summary>Null when <paramref name="userId"/> may date an entry <paramref name="whenUtc"/>; else why not.</summary>
    public static async Task<string?> RefusalAsync(AppDbContext db, Guid companyId, Guid userId, DateTime? whenUtc)
    {
        if (whenUtc is not { } when) return null;   // no date: today
        var day = BureauClock.ToLocal(DateTime.SpecifyKind(when, when.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : when.Kind)).Date;
        var today = BureauClock.TodayLocal;
        if (day > today)
            return $"An entry can't be dated after today ({today:d MMM yyyy}).";
        if (day < today && await IsCashierAsync(db, companyId, userId))
            return $"Cashiers enter today's money only. Ask the manager to enter one dated {day:d MMM yyyy}.";
        return null;
    }

    public static async Task<bool> IsCashierAsync(AppDbContext db, Guid companyId, Guid userId) =>
        userId != companyId && await db.StaffMembers.IgnoreQueryFilters().AnyAsync(s => s.Id == userId && s.CompanyId == companyId);
}
