using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// "Is it there already? No: save it" for requests that arrive at the same instant. Each looked
/// before the others had saved, so one phone number made 8 clients and 9 rates stayed active
/// (S10, stress test 23 Dec 2026). Whoever asks for the same thing in the same bureau waits until
/// the first has committed, then finds it there. Null (nothing to wait for) off PostgreSQL.
/// The caller commits; leaving without a commit rolls back and lets the next one in.
/// </summary>
public static class OnlyOne
{
    public static async Task<IDbContextTransaction?> AtATimeAsync(AppDbContext db, Guid companyId, string what)
    {
        if (!db.Database.IsNpgsql() || db.Database.CurrentTransaction != null) return null;
        var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))", $"{companyId}:{what}");
        return tx;
    }
}
