using Microsoft.EntityFrameworkCore;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// A closed day is closed (stress test S4, 19 Dec 2026). The day close counted the float and said
/// it "locks the day", but nothing looked at it: trades, fundings and postings went on after it,
/// so the counted closing no longer matched the books. Anything that moves money into a closed day
/// is refused until the manager reopens it.
/// </summary>
public static class DayLock
{
    /// <summary>Null when money may move on that bureau-local day (today when not given); else why not.</summary>
    public static async Task<string?> RefusalAsync(AppDbContext db, Guid companyId, DateTime? whenUtc = null)
    {
        var day = whenUtc is { } w ? BureauClock.ToLocal(w).Date : BureauClock.TodayLocal;
        var closed = await db.DailyExchangeSummaries.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.Date == day && !d.IsDeleted && d.IsClosed)
            .Select(d => new { d.ClosedAt })
            .FirstOrDefaultAsync();
        if (closed == null) return null;
        var at = closed.ClosedAt is { } c ? $" at {BureauClock.ToLocal(c):HH:mm}" : "";
        var which = day == BureauClock.TodayLocal ? "Today" : $"{day:d MMM yyyy}";
        return $"{which} was closed{at}: its float was counted, so nothing more can be recorded on it. The manager can reopen the day.";
    }
}
