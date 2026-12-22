
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Sessions and tokens: refresh, sign-out, trusted devices, one-time codes, JWTs and the login log.
/// Split out of AuthService.cs (audit L19: files over 800 lines); no behaviour change.
/// </summary>
public partial class AuthService
{
    public async Task<ApiResponse<TokenResponseDto>> RefreshTokenAsync(RefreshTokenDto request, string ipAddress)
    {
        var tokenHash = HashToken(request.RefreshToken);
        var now = DateTime.UtcNow;
        var session = await _context.UserSessions.FirstOrDefaultAsync(s => s.RefreshTokenHash == tokenHash);

        // L5: a refresh token that was already swapped for a new one, sent again after the grace
        // moment, is a copy someone else holds. End the whole family: the real device signs in
        // again, the copy stops working.
        if (session is { IsRevoked: true, RotatedAt: { } rotatedAt } && now - rotatedAt > RefreshReuseGrace)
        {
            await EndFamilyAsync(session);
            _logger.LogWarning("Refresh token reused {Seconds}s after it was swapped; family {Family} signed out",
                (int)(now - rotatedAt).TotalSeconds, session.FamilyId ?? session.Id);
            return new ApiResponse<TokenResponseDto>(false, RefreshReusedMessage, null);
        }
        if (session == null || session.IsRevoked || session.ExpiresAt <= now)
            return new ApiResponse<TokenResponseDto>(false, "Invalid or expired refresh token", null);
        if ((session.FamilyStartedAt ?? session.CreatedAt).AddDays(SessionMaxDays) <= now)
            return new ApiResponse<TokenResponseDto>(false, SessionTooOldMessage, null);

        string name, code;
        string? ownerName = null;  // NEW
        string? staffRole = null;
        Guid? companyId = session.CompanyId;

        if (session.UserRole == UserRole.SuperAdmin && session.UserId.HasValue)
        {
            var user = await _context.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == session.UserId && !u.IsDeleted && u.IsActive);
            if (user == null)
                return new ApiResponse<TokenResponseDto>(false, "Account no longer active", null);
            name = user.FullName;
            code = user.Code;
            ownerName = user.FullName;
        }
        else if (session.UserRole == UserRole.OfficeUser && session.CompanyId.HasValue)
        {
            var company = await _context.Companies.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == session.CompanyId && !c.IsDeleted && c.IsActive);
            if (company == null)
                return new ApiResponse<TokenResponseDto>(false, "Company no longer active", null);
            if (SubscriptionBlock(company) is string refreshBlock)
                return new ApiResponse<TokenResponseDto>(false, refreshBlock, null);
            name = company.Name;
            code = company.Code;
            ownerName = company.OwnerName;
            staffRole = ManagerRole;
            if (session.UserId.HasValue && session.UserId != session.CompanyId)
            {
                // A cashier: still there and switched on.
                var staff = await _context.StaffMembers.FirstOrDefaultAsync(s => s.Id == session.UserId && s.CompanyId == company.Id && s.IsActive);
                if (staff == null)
                    return new ApiResponse<TokenResponseDto>(false, "Account no longer active", null);
                ownerName = staff.FullName;
                staffRole = CashierRole;
            }
        }
        else // Client
        {
            var client = await _context.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == session.UserId && !u.IsDeleted && u.IsActive);
            if (client == null)
                return new ApiResponse<TokenResponseDto>(false, "Account no longer active", null);
            var clientCompany = await _context.Companies.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == client.CompanyId && !c.IsDeleted && c.IsActive);
            if (clientCompany == null || SubscriptionBlock(clientCompany) != null)
                return new ApiResponse<TokenResponseDto>(false, "Your bureau's account is not active", null);
            name = client.FullName;
            code = client.Code;
            companyId = client.CompanyId;
            ownerName = null;
        }

        // Single use, taken in one statement: the same token sent twice at once used to give
        // two sessions (both requests read "not revoked yet").
        if (_context.Database.IsRelational())
        {
            var taken = await _context.UserSessions.Where(s => s.Id == session.Id && !s.IsRevoked)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.IsRevoked, true).SetProperty(s => s.RotatedAt, (DateTime?)now));
            if (taken == 0)
                return new ApiResponse<TokenResponseDto>(false, "Invalid or expired refresh token", null);
        }
        session.IsRevoked = true;
        session.RotatedAt = now;
        SessionAliveCache.Invalidate(session.Id, SessionCacheRole);
        var newSession = CreateSession(session.CompanyId, session.UserId, session.UserRole, ipAddress, session.UserAgent,
            session.ClientIdentityId, previous: session);
        _context.UserSessions.Add(newSession);
        await _context.SaveChangesAsync();

        var token = GenerateJwtToken(session.CompanyId, session.UserId, session.UserRole, name, code, session.ClientIdentityId, staffRole: staffRole, sessionId: newSession.Id);
        
        return new ApiResponse<TokenResponseDto>(true, "Token refreshed", new TokenResponseDto(
            token, 
            newSession.RefreshToken, 
            newSession.ExpiresAt, 
            session.UserRole, 
            name, 
            code, 
            companyId,
            ownerName,  // NEW: Include owner name
            staffRole
        ));
    }

    public async Task<ApiResponse<bool>> LogoutAsync(Guid userId, UserRole? role = null, string? refreshToken = null)
    {
        // Only THIS person's sessions. It used to match "UserId == id OR CompanyId == id":
        // an office user's id is the bureau's id, and every client session carries its
        // bureau's id — so one office logout signed out all of that bureau's clients.
        var q = _context.UserSessions.Where(s => !s.IsRevoked);
        q = role switch
        {
            // The person's own sessions: the manager's carry the bureau's id, each cashier's their own.
            UserRole.OfficeUser => q.Where(s => s.UserRole == UserRole.OfficeUser && s.UserId == userId),
            UserRole r => q.Where(s => s.UserRole == r && s.UserId == userId),
            null => q.Where(s => s.UserId == userId),
        };
        // With the device's refresh token, only THAT device signs out. The apps sign out by
        // themselves after a few idle minutes; ending every session of the bureau meant an idle
        // counter tablet logged the back office out mid-work. (Without a token: every session,
        // as before, for callers that don't send one.)
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var hash = HashToken(refreshToken);
            q = q.Where(s => s.RefreshTokenHash == hash);
        }
        var sessions = await q.ToListAsync();
        
        foreach (var session in sessions)
        {
            session.IsRevoked = true;
        }
        
        if (sessions.Any())
            await _context.SaveChangesAsync();
        foreach (var r in sessions.Select(x => x.UserRole).Distinct())
            SessionAliveCache.Invalidate(userId, r.ToString());
        foreach (var x in sessions) SessionAliveCache.Invalidate(x.Id, SessionCacheRole);
        if (role.HasValue) SessionAliveCache.Invalidate(userId, role.Value.ToString());

        return new ApiResponse<bool>(true, "Logged out successfully", true);
    }

    // ==================== HELPERS ====================

    /// <summary>
    /// A device id may stand in for the SMS code only if it is long enough to be a random secret
    /// (16+ characters, as the phone login requires). The phone app fell back to the constant
    /// "unknown-device", which anyone with the password could send.
    /// </summary>
    private static bool IsTrustableDeviceId(string? deviceId) => deviceId is { Length: >= 16 and <= 200 };

    public const string SessionClaim = "session_id";
    public const string IssuedClaim = "issued_ms";
    /// <summary>Key the per-session "still signed in?" answers apart from the per-person ones.</summary>
    public const string SessionCacheRole = SessionAliveCache.SessionRole;
    public const int SessionIdleDays = 7;
    public const int SessionMaxDays = 30;
    /// <summary>Two tabs refreshing with the same token at once is normal; only later reuse is theft.</summary>
    public static readonly TimeSpan RefreshReuseGrace = TimeSpan.FromSeconds(30);
    public const string SessionTooOldMessage = "You signed in 30 days ago. Please sign in again.";
    public const string RefreshReusedMessage = "For your safety you were signed out on this account's other devices too. Please sign in again.";

    /// <summary>L5: revoke every live session of the family a reused refresh token belongs to.</summary>
    private async Task EndFamilyAsync(UserSession reused)
    {
        var family = reused.FamilyId ?? reused.Id;
        var live = await _context.UserSessions.Where(s => (s.FamilyId == family || s.Id == family) && !s.IsRevoked).ToListAsync();
        foreach (var x in live)
        {
            x.IsRevoked = true;
            SessionAliveCache.Invalidate(x.Id, SessionCacheRole);
        }
        if (reused.UserId is { } who) SessionAliveCache.Invalidate(who, reused.UserRole.ToString());
        if (live.Count > 0) await _context.SaveChangesAsync();
    }

    /// <summary>
    /// L6: a lock from wrong passwords doesn't stop the account's own trusted device. Someone
    /// who knows the code and phone could otherwise lock the manager out for 30 minutes at will;
    /// they can't send the device's secret, so the lock still holds against them.
    /// </summary>
    private async Task<bool> LockWaivedAsync(Guid accountId, bool isActive, DateTime? lockedUntil, string? deviceId) =>
        isActive && lockedUntil > DateTime.UtcNow && IsTrustableDeviceId(deviceId)
        && await FindTrustedDeviceAsync(accountId, deviceId!, activeOnly: true) != null;

    /// <summary>
    /// M10: the trusted-device id is a bearer secret (it skips the SMS code), so only its
    /// hash is stored. Rows written before this change hold the raw id; they still match
    /// once and are rewritten to the hash on that use.
    /// </summary>
    private async Task<TrustedDevice?> FindTrustedDeviceAsync(Guid userId, string rawDeviceId, bool activeOnly)
    {
        var hash = DeviceTrust.Hash(rawDeviceId);
        // An id shaped like a stored hash is never compared raw: someone who read the table
        // must not be able to send a hash back as if it were the device's id.
        var legacy = DeviceTrust.IsHashed(rawDeviceId) ? hash : rawDeviceId;
        var now = DateTime.UtcNow;
        var device = await _context.TrustedDevices.FirstOrDefaultAsync(d => d.UserId == userId
            && (d.DeviceId == hash || d.DeviceId == legacy)
            && (!activeOnly || (!d.IsDeleted && d.TrustedUntil > now)));
        if (device != null && device.DeviceId != hash) device.DeviceId = hash;
        return device;
    }

    // OTP rules. The web and mobile login screens describe these to users,
    // so keep their copy in sync if you change them.
    private const int OtpLifetimeMinutes = 5;
    private const int OtpMaxAttempts = 5;           // wrong guesses per code
    private const int OtpResendCooldownSeconds = 60; // between codes to one phone
    private const int OtpMaxPerHour = 10;            // codes per phone per hour

    /// <summary>
    /// Creates a new OTP for this phone, replacing any unused one. Refuses
    /// (returns an error message) if the phone asked for a code too recently
    /// or too often — this caps SMS spend and brute-force attempts.
    /// The caller is responsible for sending the SMS (exactly once).
    /// </summary>
    /// <remarks>
    /// With <paramref name="reuseRecent"/> (password sign-in), a second sign-in inside the
    /// cooldown returns (null, null) while the code sent moments ago is still valid: the
    /// caller then shows the code screen again without sending another SMS. Before, someone
    /// who went back and pressed "Sign in" again was stuck on "Please wait 55 seconds" with
    /// no way to type the code already on their phone.
    /// </remarks>
    private async Task<(string? Code, string? Error)> GenerateAndSaveOtpAsync(string phoneNumber, string userCode, UserRole role, bool reuseRecent = false)
    {
        var now = DateTime.UtcNow;
        var recent = await _context.OtpCodes
            .Where(o => o.PhoneNumber == phoneNumber && o.CreatedAt > now.AddHours(-1))
            .Select(o => o.CreatedAt)
            .ToListAsync();

        if (recent.Count > 0)
        {
            var waitSeconds = (int)Math.Ceiling(OtpResendCooldownSeconds - (now - recent.Max()).TotalSeconds);
            if (waitSeconds > 0)
            {
                if (reuseRecent && await _context.OtpCodes.AnyAsync(o =>
                        o.PhoneNumber == phoneNumber && o.UserCode == userCode && !o.IsUsed && o.ExpiresAt > now))
                    return (null, null);
                return (null, $"Please wait {waitSeconds} seconds before requesting a new code.");
            }

            if (recent.Count >= OtpMaxPerHour)
            {
                var waitMinutes = (int)Math.Ceiling((recent.Min().AddHours(1) - now).TotalMinutes);
                _logger.LogWarning("OTP hourly limit reached for {Code}", userCode);
                return (null, $"Too many codes requested. Try again in {Math.Max(waitMinutes, 1)} minutes.");
            }
        }

        var oldOtps = await _context.OtpCodes.Where(o => o.PhoneNumber == phoneNumber && o.UserCode == userCode && !o.IsUsed).ToListAsync();
        foreach (var o in oldOtps) o.IsUsed = true;

        // Cryptographically secure, full 100000–999999 range
        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        _context.OtpCodes.Add(new OtpCode
        {
            PhoneNumber = phoneNumber,
            UserCode = userCode,
            Code = HashOtp(phoneNumber, code), // never stored in plain text
            Role = role,
            ExpiresAt = now.AddMinutes(OtpLifetimeMinutes)
        });
        await _context.SaveChangesAsync();

        // NOTE: no SMS sent here. Previously this also called
        // _notificationService.SendOtpAsync, so every login sent two SMS.
        return (code, null);
    }

    private string GenerateJwtToken(Guid? companyId, Guid? userId, UserRole role, string name, string code,
        Guid? identityId = null, int? lifetimeMinutes = null, string? staffRole = null, Guid? sessionId = null)
    {
        // var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:SecretKey"]!));
        var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? _config["Jwt:SecretKey"]!;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var claims = new List<Claim>
        {
            new(ClaimTypes.Role, role.ToString()),
            new(ClaimTypes.Name, name),
            new("role_enum", ((int)role).ToString()),
            new("code", code)
        };
        if (companyId.HasValue) claims.Add(new Claim("company_id", companyId.Value.ToString()));
        if (userId.HasValue) claims.Add(new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()));
        if (identityId.HasValue) claims.Add(new Claim(IdentityClaim, identityId.Value.ToString()));
        if (staffRole != null) claims.Add(new Claim(StaffRoleClaim, staffRole));
        // L4: the session this token belongs to, so signing out one device ends that device's
        // token even while the person's other sessions stay open.
        if (sessionId.HasValue) claims.Add(new Claim(SessionClaim, sessionId.Value.ToString()));
        // L8: when it was issued (ms), checked against "Sign out everywhere".
        claims.Add(new Claim(IssuedClaim, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()));

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(lifetimeMinutes ?? int.Parse(_config["Jwt:ExpiryMinutes"] ?? "60")),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        );
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private UserSession CreateSession(Guid? companyId, Guid? userId, UserRole role, string ipAddress, string? userAgent,
        Guid? identityId = null, UserSession? previous = null)
    {
        var refreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var now = DateTime.UtcNow;
        // L5: a refresh continues its sign-in's family. A session from before families gets one
        // starting when it was created. Idle for 7 days ends it; 30 days after the sign-in it
        // ends regardless, however often it was refreshed.
        var familyId = previous?.FamilyId ?? previous?.Id ?? Guid.NewGuid();
        var familyStarted = previous?.FamilyStartedAt ?? previous?.CreatedAt ?? now;
        var expires = now.AddDays(SessionIdleDays);
        var cap = familyStarted.AddDays(SessionMaxDays);
        if (cap < expires) expires = cap;
        // A new session: the "still signed in?" answer for this person changes now.
        var principal = role == UserRole.OfficeUser ? companyId : userId;
        if (principal.HasValue) SessionAliveCache.Invalidate(principal.Value, role.ToString());
        return new UserSession
        {
            CompanyId = companyId,
            UserId = userId,
            UserRole = role,
            RefreshToken = refreshToken,
            RefreshTokenHash = HashToken(refreshToken),
            ExpiresAt = expires,
            FamilyId = familyId,
            FamilyStartedAt = familyStarted,
            IpAddress = ipAddress,
            UserAgent = userAgent,
            ClientIdentityId = identityId
        };
    }

    private string HashOtp(string phoneNumber, string code) => HashToken($"otp:{phoneNumber}:{code}");

    private string HashToken(string token)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(token)));
    }

    private async Task LogLoginAttempt(Guid? companyId, Guid? userId, UserRole role, string ipAddress, string? userAgent, bool success, string? failureReason)
    {
        _context.LoginHistories.Add(new LoginHistory
        {
            CompanyId = companyId,
            UserId = userId,
            UserRole = role,
            IpAddress = ipAddress,
            UserAgent = userAgent,
            IsSuccessful = success,
            FailureReason = failureReason,
            LoginAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();
    }
}
