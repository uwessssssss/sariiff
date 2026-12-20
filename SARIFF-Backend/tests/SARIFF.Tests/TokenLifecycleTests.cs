using System.IdentityModel.Tokens.Jwt;
using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// Sign-in tokens, audit L4–L6 and L8 (owner 20 Dec 2026, "Merge and go"):
/// L4 each token names its session; L5 refresh families with a 30-day cap and reuse detection;
/// L6 a password lock doesn't stop the account's trusted device; L8 "Sign out everywhere" stops
/// the phone-login token at once.
/// </summary>
public class TokenLifecycleTests
{
    private static async Task<UserSession> LiveSessionAsync(SignInWorld w, Guid userId) =>
        await w.Db.UserSessions.SingleAsync(s => s.UserId == userId && !s.IsRevoked);

    // ---------------- L4 ----------------

    [Fact]
    public async Task L4_Every_access_token_names_its_own_session()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var t = await w.ClientSignInAsync();
        var session = await LiveSessionAsync(w, w.Client.Id);
        var claim = new JwtSecurityTokenHandler().ReadJwtToken(t.AccessToken).Claims.FirstOrDefault(c => c.Type == AuthService.SessionClaim);
        Assert.Equal(session.Id.ToString(), claim?.Value);

        var r = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);
        Assert.True(r.Success, r.Message);
        var next = await LiveSessionAsync(w, w.Client.Id);
        Assert.NotEqual(session.Id, next.Id);
        Assert.Equal(next.Id.ToString(), new JwtSecurityTokenHandler().ReadJwtToken(r.Data!.AccessToken).Claims.First(c => c.Type == AuthService.SessionClaim).Value);
    }

    [Fact]
    public void L4_Signing_a_person_out_anywhere_also_clears_each_of_their_sessions_cached_answer()
    {
        var cashier = Guid.NewGuid(); var other = Guid.NewGuid();
        var s1 = Guid.NewGuid(); var s2 = Guid.NewGuid(); var s3 = Guid.NewGuid();
        SessionAliveCache.SetSession(s1, cashier, "OfficeUser", true);
        SessionAliveCache.SetSession(s2, cashier, "OfficeUser", true);
        SessionAliveCache.SetSession(s3, other, "OfficeUser", true);

        // e.g. the manager switches the cashier off (StaffService clears the person)
        SessionAliveCache.Invalidate(cashier, "OfficeUser");

        Assert.False(SessionAliveCache.TryGetSession(s1, out _));
        Assert.False(SessionAliveCache.TryGetSession(s2, out _));
        Assert.True(SessionAliveCache.TryGetSession(s3, out var alive) && alive);

        SessionAliveCache.Invalidate(s3, SessionAliveCache.SessionRole);   // one session alone
        Assert.False(SessionAliveCache.TryGetSession(s3, out _));
    }

    // ---------------- L5 ----------------

    [Fact]
    public async Task L5_A_refresh_stays_in_its_sign_ins_family_and_never_outlives_30_days()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var t = await w.ClientSignInAsync();
        var first = await LiveSessionAsync(w, w.Client.Id);
        Assert.NotNull(first.FamilyId);
        Assert.NotNull(first.FamilyStartedAt);

        // the sign-in was 29 days ago: the next session ends when the 30 days do, not in 7
        first.FamilyStartedAt = DateTime.UtcNow.AddDays(-29);
        await w.Db.SaveChangesAsync();
        var r = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);
        Assert.True(r.Success, r.Message);
        var second = await LiveSessionAsync(w, w.Client.Id);
        Assert.Equal(first.FamilyId, second.FamilyId);
        Assert.Equal(first.FamilyStartedAt, second.FamilyStartedAt);
        Assert.True(second.ExpiresAt <= first.FamilyStartedAt!.Value.AddDays(30).AddSeconds(1), $"expires {second.ExpiresAt:u}");
        Assert.True(second.ExpiresAt < DateTime.UtcNow.AddDays(2));

        // past 30 days: refused with a plain reason
        second.FamilyStartedAt = DateTime.UtcNow.AddDays(-31);
        await w.Db.SaveChangesAsync();
        var old = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(r.Data!.RefreshToken), SignInWorld.Ip);
        Assert.False(old.Success);
        Assert.Equal(AuthService.SessionTooOldMessage, old.Message);
    }

    [Fact]
    public async Task L5_A_session_from_before_families_gets_one_from_its_own_start()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var t = await w.ClientSignInAsync();
        var s = await LiveSessionAsync(w, w.Client.Id);
        s.FamilyId = null; s.FamilyStartedAt = null; s.CreatedAt = DateTime.UtcNow.AddDays(-3);
        await w.Db.SaveChangesAsync();

        Assert.True((await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip)).Success);
        var next = await LiveSessionAsync(w, w.Client.Id);
        Assert.Equal(s.Id, next.FamilyId);
        Assert.Equal(s.CreatedAt, next.FamilyStartedAt);
    }

    [Fact]
    public async Task L5_A_swapped_refresh_token_sent_again_later_ends_the_whole_family()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var t = await w.ClientSignInAsync();
        var other = await w.ClientSignInAsync();   // another device: a separate family, untouched
        var r = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);
        Assert.True(r.Success, r.Message);

        var swapped = await w.Db.UserSessions.SingleAsync(s => s.RotatedAt != null);
        swapped.RotatedAt = DateTime.UtcNow.AddMinutes(-5);
        await w.Db.SaveChangesAsync();

        var stolen = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);
        Assert.False(stolen.Success);
        Assert.Equal(AuthService.RefreshReusedMessage, stolen.Message);
        Assert.False((await w.Auth.RefreshTokenAsync(new RefreshTokenDto(r.Data!.RefreshToken), SignInWorld.Ip)).Success, "the family's newest token still worked");
        Assert.True((await w.Auth.RefreshTokenAsync(new RefreshTokenDto(other.RefreshToken), SignInWorld.Ip)).Success, "another device's sign-in was ended too");
    }

    [Fact]
    public async Task L5_The_same_token_twice_within_the_grace_moment_is_refused_but_ends_nothing()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var t = await w.ClientSignInAsync();
        var r = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);
        Assert.True(r.Success, r.Message);

        var twin = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);   // a second tab, same moment
        Assert.False(twin.Success);
        Assert.NotEqual(AuthService.RefreshReusedMessage, twin.Message);
        Assert.True((await w.Auth.RefreshTokenAsync(new RefreshTokenDto(r.Data!.RefreshToken), SignInWorld.Ip)).Success);
    }

    [Fact]
    public async Task L5_A_signed_out_refresh_token_is_refused_without_ending_anything_else()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var a = await w.ClientSignInAsync();
        var b = await w.ClientSignInAsync();
        await w.Auth.LogoutAsync(w.Client.Id, UserRole.Client, a.RefreshToken);
        var again = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(a.RefreshToken), SignInWorld.Ip);
        Assert.False(again.Success);
        Assert.NotEqual(AuthService.RefreshReusedMessage, again.Message);
        Assert.True((await w.Auth.RefreshTokenAsync(new RefreshTokenDto(b.RefreshToken), SignInWorld.Ip)).Success);
    }

    // ---------------- L6 ----------------

    private const string Device = "counter-pc-0123456789";

    [Fact]
    public async Task L6_A_locked_manager_still_signs_in_from_their_trusted_device_and_nobody_else_does()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        w.Db.TrustedDevices.Add(new TrustedDevice { UserId = w.Co.Id, DeviceId = DeviceTrust.Hash(Device), Platform = "web", DeviceName = "Counter", TrustedUntil = DateTime.UtcNow.AddDays(30) });
        await w.Db.SaveChangesAsync();

        // someone who knows the code and phone locks the account
        for (var i = 0; i < 5; i++)
            Assert.False((await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, "Wrong#2026")).Success);
        Assert.NotNull((await w.Db.Companies.SingleAsync(c => c.Id == w.Co.Id)).LockedUntil);

        var elsewhere = await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password);
        Assert.False(elsewhere.Success);
        Assert.StartsWith("Account is locked", elsewhere.Message);

        Assert.False((await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, "Wrong#2026", Device)).Success, "the device skipped the password");

        var counter = await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password, Device);
        Assert.IsType<TokenResponseDto>(counter.Data);
        Assert.Null((await w.Db.Companies.SingleAsync(c => c.Id == w.Co.Id)).LockedUntil);
    }

    [Fact]
    public async Task L6_A_hash_of_the_device_does_not_waive_the_lock()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        w.Db.TrustedDevices.Add(new TrustedDevice { UserId = w.Co.Id, DeviceId = DeviceTrust.Hash(Device), Platform = "web", DeviceName = "Counter", TrustedUntil = DateTime.UtcNow.AddDays(30) });
        var co = await w.Db.Companies.SingleAsync(c => c.Id == w.Co.Id);
        co.LockedUntil = DateTime.UtcNow.AddMinutes(30);
        await w.Db.SaveChangesAsync();

        var r = await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password, DeviceTrust.Hash(Device));
        Assert.False(r.Success);
        Assert.StartsWith("Account is locked", r.Message);
    }

    // ---------------- L8 ----------------

    [Fact]
    public async Task L8_Sign_out_everywhere_records_its_time_and_ends_the_bureau_sessions()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var identity = new ClientIdentity { PhoneNumber = "+256701234567" };
        w.Db.ClientIdentities.Add(identity);
        w.Db.UserSessions.Add(new UserSession { CompanyId = w.Co.Id, UserId = w.Client.Id, UserRole = UserRole.Client, ClientIdentityId = identity.Id,
            RefreshTokenHash = Guid.NewGuid().ToString(), ExpiresAt = DateTime.UtcNow.AddDays(7), IpAddress = SignInWorld.Ip });
        await w.Db.SaveChangesAsync();

        var before = DateTime.UtcNow.AddSeconds(-1);
        Assert.True((await w.Auth.SignOutEverywhereAsync(identity.Id)).Success);
        var stored = await w.Db.ClientIdentities.SingleAsync(i => i.Id == identity.Id);
        Assert.True(stored.SignedOutAt > before);
        Assert.False(await w.Db.UserSessions.AnyAsync(s => s.ClientIdentityId == identity.Id && !s.IsRevoked));
    }

    [Fact]
    public void L8_A_phone_login_token_from_before_the_sign_out_is_refused_and_a_new_one_is_not()
    {
        var cut = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);
        long Ms(DateTime t) => new DateTimeOffset(t).ToUnixTimeMilliseconds();
        Assert.True(IdentitySignOutCache.StillGood(Ms(cut.AddMinutes(-5)), null));            // never signed out
        Assert.True(IdentitySignOutCache.StillGood(null, null));                              // old token, never signed out
        Assert.False(IdentitySignOutCache.StillGood(Ms(cut.AddMinutes(-5)), cut));            // issued before
        Assert.False(IdentitySignOutCache.StillGood(null, cut));                              // old token with no stamp
        Assert.True(IdentitySignOutCache.StillGood(Ms(cut.AddSeconds(2)), cut));              // signed in again after
        Assert.True(IdentitySignOutCache.StillGood(Ms(cut.AddSeconds(2)), DateTime.SpecifyKind(cut, DateTimeKind.Unspecified)));   // as read from the database
    }

    [Fact]
    public async Task L8_Every_token_carries_when_it_was_issued()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        var t = await w.ClientSignInAsync();
        var issued = new JwtSecurityTokenHandler().ReadJwtToken(t.AccessToken).Claims.First(c => c.Type == AuthService.IssuedClaim).Value;
        var ms = long.Parse(issued);
        Assert.InRange(ms, DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000);
    }
}
