using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SARIFF.Core.DTOs;

namespace SARIFF.API.Middleware;

/// <summary>
/// Reports that read years of records take turns: three at a time for the whole server, the rest wait.
/// Under the 384 MB cap (F9) 20 four-year reports opened at once ran out of memory and most answered
/// 500 (S8, stress test 23 Dec 2026). Postings and trades are never held up by this.
/// HEAVY_REPORTS in the host's environment changes how many run together.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class HeavyReportAttribute : Attribute, IAsyncResourceFilter
{
    private static readonly int Together =
        int.TryParse(Environment.GetEnvironmentVariable("HEAVY_REPORTS"), out var n) && n is > 0 and <= 100 ? n : 3;
    private static readonly SemaphoreSlim Turns = new(Together, Together);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(50);
    /// <summary>A phone on a slow line can take minutes to download its reply; its turn ends before that.</summary>
    private static readonly TimeSpan LongestTurn = TimeSpan.FromSeconds(20);

    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        try
        {
            if (!await Turns.WaitAsync(LongestWait, context.HttpContext.RequestAborted))
            {
                context.Result = new ObjectResult(new ApiResponse<object>(false, "Many reports are being prepared right now. Please try again in a minute.", null))
                    { StatusCode = StatusCodes.Status503ServiceUnavailable };
                return;
            }
        }
        catch (OperationCanceledException) { context.Result = new EmptyResult(); return; }   // they left while waiting

        var given = 0;
        void GiveBack() { if (Interlocked.Exchange(ref given, 1) == 0) Turns.Release(); }
        using var limit = new Timer(_ => GiveBack(), null, LongestTurn, Timeout.InfiniteTimeSpan);
        try { await next(); }
        finally { GiveBack(); }
    }
}
