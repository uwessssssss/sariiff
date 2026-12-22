using SARIFF.Core.DTOs;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// S7 (stress test, 19 Dec 2026): 21 money calls sent at once by 4 staff, and 12 came back
/// "Balance was modified by another operation. Please retry." The books stayed right (each
/// refusal rolled back), but staff had to press again. A refused attempt has saved nothing, so the
/// server tries again itself (up to 4 times, with a short random pause so the clashing requests
/// spread out) before passing the refusal on.
/// </summary>
public static class ConflictRetry
{
    public const string Message = "Balance was modified by another operation. Please retry.";
    public const int Attempts = 5;   // F14 (stress test 22 Dec): 17 of ~6,000 refused at 4 under 45 sessions on one till

    /// <summary>Inside a caller's own database transaction nothing is retried: the caller's
    /// work is part of it, and only the caller can start it again.</summary>
    public static async Task<ApiResponse<T>> RunAsync<T>(AppDbContext db, Func<Task<ApiResponse<T>>> attempt)
    {
        for (var i = 1; ; i++)
        {
            var nested = db.Database.CurrentTransaction != null;
            var r = await attempt();
            if (r.Success || r.Message != Message || nested) return r;
            if (i >= Attempts)
                return r with { Message = $"The account was busy with other postings at the same moment; tried {Attempts} times. Please try again." };
            await Task.Delay(Random.Shared.Next(20, 80) * i);   // a short random wait, longer each time, spreads the clash out
        }
    }
}
