using System.Collections.Concurrent;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// "Is this person still signed in?" per request, cached for 30 seconds.
///
/// Before (found Nov 2026): logging out only revoked the refresh token, so the access token
/// kept working for up to 60 minutes after "Log out" — a stolen or shared-computer token
/// stayed usable. Now every request from a super admin, office user or client needs at
/// least one live session for that person. Logging in, refreshing and logging out reset
/// the entry at once, so a new sign-in is never refused and a sign-out takes effect on
/// the next request (on this server; other servers within 30 seconds).
/// </summary>
public static class SessionAliveCache
{
    private static readonly ConcurrentDictionary<(Guid, string), (bool Alive, DateTime At)> Entries = new();
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);

    public static bool TryGet(Guid principal, string role, out bool alive)
    {
        if (Entries.TryGetValue((principal, role), out var e) && DateTime.UtcNow - e.At < Ttl)
        {
            alive = e.Alive;
            return true;
        }
        alive = false;
        return false;
    }

    public static void Set(Guid principal, string role, bool alive) => Entries[(principal, role)] = (alive, DateTime.UtcNow);

    // L4: answers for one session (tokens that name their session), kept with whose session it
    // is, so every place that signs a person out (switching a cashier off, a password change,
    // "sign out everywhere") clears these too by clearing the person.
    public const string SessionRole = "session";
    private static readonly ConcurrentDictionary<Guid, (Guid Principal, string Role, bool Alive, DateTime At)> Sessions = new();

    public static bool TryGetSession(Guid sessionId, out bool alive)
    {
        if (Sessions.TryGetValue(sessionId, out var e) && DateTime.UtcNow - e.At < Ttl)
        {
            alive = e.Alive;
            return true;
        }
        alive = false;
        return false;
    }

    public static void SetSession(Guid sessionId, Guid principal, string role, bool alive) =>
        Sessions[sessionId] = (principal, role, alive, DateTime.UtcNow);

    /// <summary>Forget a person's answers (and those of each of their sessions), or one session's with <see cref="SessionRole"/>.</summary>
    public static void Invalidate(Guid principal, string role)
    {
        if (role == SessionRole) { Sessions.TryRemove(principal, out _); return; }
        Entries.TryRemove((principal, role), out _);
        foreach (var e in Sessions)
            if (e.Value.Principal == principal && e.Value.Role == role) Sessions.TryRemove(e.Key, out _);
    }
}

/// <summary>
/// L8: when each phone login last pressed "Sign out everywhere" (null = never), cached 30 s like
/// the session answers; signing out everywhere clears it at once on this server.
/// </summary>
public static class IdentitySignOutCache
{
    private static readonly ConcurrentDictionary<Guid, (DateTime? SignedOutAt, DateTime At)> Entries = new();

    public static bool TryGet(Guid identityId, out DateTime? signedOutAt)
    {
        if (Entries.TryGetValue(identityId, out var e) && DateTime.UtcNow - e.At < SessionAliveCache.Ttl)
        {
            signedOutAt = e.SignedOutAt;
            return true;
        }
        signedOutAt = null;
        return false;
    }

    public static void Set(Guid identityId, DateTime? signedOutAt) => Entries[identityId] = (signedOutAt, DateTime.UtcNow);

    public static void Invalidate(Guid identityId) => Entries.TryRemove(identityId, out _);

    /// <summary>Is a token issued at <paramref name="issuedMs"/> (null: an old token with no stamp) still good?</summary>
    public static bool StillGood(long? issuedMs, DateTime? signedOutAt) =>
        signedOutAt is not { } cut || (issuedMs is { } ms && ms > new DateTimeOffset(DateTime.SpecifyKind(cut, DateTimeKind.Utc)).ToUnixTimeMilliseconds());
}
