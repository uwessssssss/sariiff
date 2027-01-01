using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

/// <summary>
/// Cashiers: people with their own login under a bureau. The bureau's own login is the manager.
///  - The manager creates, edits and switches off cashiers; the super admin sets how many
///    cashier seats the bureau pays for, and the manager can't switch on more than that.
///  - Billing counts the most cashiers active at any one time in the month (StaffSeatEvents),
///    so switching cashiers off before the billing date saves nothing.
///  - Switching a cashier off ends their sessions at once and forgets their trusted devices.
///  - The audit shows who did what: every change is already stamped with the person's id.
/// </summary>
public class StaffService : IStaffService
{
    private readonly AppDbContext _context;
    public StaffService(AppDbContext context) => _context = context;

    // ---------------------------------------------------------------- manager: cashiers

    public async Task<ApiResponse<StaffOverviewDto>> OverviewAsync(Guid companyId)
    {
        var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId);
        if (company == null) return new(false, "Bureau not found", null);
        var cashiers = await _context.StaffMembers.AsNoTracking().Where(s => s.CompanyId == companyId)
            .OrderBy(s => s.FullName).ToListAsync();
        var (start, end) = Month(DateTime.UtcNow);
        return new(true, "Success", new StaffOverviewDto(company.CashierSeats, cashiers.Count(c => c.IsActive),
            await PeakActiveAsync(companyId, start, end), cashiers.Select(Map).ToList()));
    }

    public async Task<ApiResponse<StaffMemberDto>> CreateAsync(Guid companyId, CreateStaffDto dto)
    {
        var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
        if (company == null) return new(false, "Bureau not found", null);
        var name = ValidationHelper.ValidateName(dto.FullName, "Full name");
        if (!name.IsValid) return new(false, name.Error!, null);
        var phone = ValidationHelper.ValidatePhone(dto.PhoneNumber, "Phone number");
        if (!phone.IsValid) return new(false, phone.Error!, null);
        var password = ValidationHelper.ValidatePassword(dto.Password);
        if (!password.IsValid) return new(false, password.Error!, null);
        var number = dto.PhoneNumber.Trim();
        if (await PhoneProblemAsync(company, null, number) is { } taken) return new(false, taken, null);
        if (await ActiveCountAsync(companyId) >= company.CashierSeats)
            return new(false, NoSeat(company.CashierSeats), null);

        var staff = new StaffMember
        {
            CompanyId = companyId, FullName = dto.FullName.Trim(), PhoneNumber = number,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password), IsActive = true,
        };
        _context.StaffMembers.Add(staff);
        _context.StaffSeatEvents.Add(new StaffSeatEvent { CompanyId = companyId, StaffMemberId = staff.Id, Active = true });
        await _context.SaveChangesAsync();
        return new(true, $"{staff.FullName} can now sign in with the bureau code {company.Code}, this phone and the password you set.", Map(staff));
    }

    public async Task<ApiResponse<StaffMemberDto>> UpdateAsync(Guid companyId, Guid staffId, UpdateStaffDto dto)
    {
        var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
        var staff = await _context.StaffMembers.FirstOrDefaultAsync(s => s.Id == staffId && s.CompanyId == companyId);
        if (company == null || staff == null) return new(false, "Cashier not found", null);

        if (dto.FullName != null)
        {
            var name = ValidationHelper.ValidateName(dto.FullName, "Full name");
            if (!name.IsValid) return new(false, name.Error!, null);
            staff.FullName = dto.FullName.Trim();
        }
        var signOut = false;
        if (dto.PhoneNumber != null && dto.PhoneNumber.Trim() != staff.PhoneNumber)
        {
            var phone = ValidationHelper.ValidatePhone(dto.PhoneNumber, "Phone number");
            if (!phone.IsValid) return new(false, phone.Error!, null);
            if (await PhoneProblemAsync(company, staff.Id, dto.PhoneNumber.Trim()) is { } taken) return new(false, taken, null);
            staff.PhoneNumber = dto.PhoneNumber.Trim();
            signOut = true;   // the login itself changed
        }
        if (!string.IsNullOrEmpty(dto.NewPassword))
        {
            var password = ValidationHelper.ValidatePassword(dto.NewPassword);
            if (!password.IsValid) return new(false, password.Error!, null);
            staff.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
            staff.FailedLoginAttempts = 0;
            staff.LockedUntil = null;
            signOut = true;
        }
        if (dto.IsActive.HasValue && dto.IsActive.Value != staff.IsActive)
        {
            if (dto.IsActive.Value && await ActiveCountAsync(companyId) >= company.CashierSeats)
                return new(false, NoSeat(company.CashierSeats), null);
            staff.IsActive = dto.IsActive.Value;
            _context.StaffSeatEvents.Add(new StaffSeatEvent { CompanyId = companyId, StaffMemberId = staff.Id, Active = staff.IsActive });
            if (!staff.IsActive) signOut = true;
        }
        staff.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        if (signOut) await SignOutAsync(staff.Id);
        return new(true, "Cashier updated", Map(staff));
    }

    public async Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid staffId)
    {
        var staff = await _context.StaffMembers.FirstOrDefaultAsync(s => s.Id == staffId && s.CompanyId == companyId);
        if (staff == null) return new(false, "Cashier not found", false);
        // The row stays (soft delete): the audit still shows their name on what they did.
        if (staff.IsActive)
            _context.StaffSeatEvents.Add(new StaffSeatEvent { CompanyId = companyId, StaffMemberId = staff.Id, Active = false });
        staff.IsActive = false;
        staff.IsDeleted = true;
        staff.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        await SignOutAsync(staff.Id);
        return new(true, "Cashier removed", true);
    }

    private async Task<string?> PhoneProblemAsync(Company company, Guid? self, string phone)
    {
        if (phone == company.WhatsAppNumber.Trim())
            return "That is the bureau's own (manager's) phone. A cashier needs their own phone number.";
        if (await _context.StaffMembers.AnyAsync(s => s.CompanyId == company.Id && s.Id != self && s.PhoneNumber == phone))
            return "Another cashier already uses that phone number.";
        return null;
    }

    private Task<int> ActiveCountAsync(Guid companyId) =>
        _context.StaffMembers.CountAsync(s => s.CompanyId == companyId && s.IsActive);

    private static string NoSeat(int seats) => seats == 0
        ? "Your bureau has no cashier seats yet. Ask Sarif to add cashier seats."
        : $"All {seats} cashier seat{(seats == 1 ? " is" : "s are")} in use. Switch a cashier off, or ask Sarif for another seat.";

    /// <summary>Ends every session of this cashier now, and forgets their trusted devices and PIN approvals.</summary>
    public async Task<ApiResponse<bool>> ChangeOwnPasswordAsync(Guid companyId, Guid userId, bool isCashier, ChangePasswordDto dto)
    {
        if (string.IsNullOrEmpty(dto.CurrentPassword) || string.IsNullOrEmpty(dto.NewPassword))
            return new(false, "Fill all password fields", false);
        if (dto.NewPassword != dto.ConfirmPassword)
            return new(false, "New passwords do not match", false);
        var check = ValidationHelper.ValidatePassword(dto.NewPassword);
        if (!check.IsValid) return new(false, check.Error!, false);

        if (isCashier)
        {
            var staff = await _context.StaffMembers.FirstOrDefaultAsync(s => s.Id == userId && s.CompanyId == companyId && s.IsActive && !s.IsDeleted);
            if (staff == null) return new(false, "Cashier not found", false);
            if (string.IsNullOrEmpty(staff.PasswordHash) || !BCrypt.Net.BCrypt.Verify(dto.CurrentPassword, staff.PasswordHash))
                return new(false, "Current password is incorrect", false);
            staff.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
            staff.FailedLoginAttempts = 0;
            staff.LockedUntil = null;
            staff.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            // The manager is the bureau's own login (its sessions carry the company id as the user id).
            var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId && c.Id == userId);
            if (company == null) return new(false, "Bureau not found", false);
            if (string.IsNullOrEmpty(company.PasswordHash) || !BCrypt.Net.BCrypt.Verify(dto.CurrentPassword, company.PasswordHash))
                return new(false, "Current password is incorrect", false);
            company.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
            company.FailedLoginAttempts = 0;
            company.LockedUntil = null;
        }
        await _context.SaveChangesAsync();
        // Every session of this login ends, this one included (the phone signs in again with the
        // new password). The other logins of the bureau are untouched.
        await SignOutAsync(userId);
        return new(true, "Password changed", true);
    }

    private async Task SignOutAsync(Guid staffId)
    {
        foreach (var s in await _context.UserSessions.Where(x => x.UserId == staffId && x.UserRole == UserRole.OfficeUser && !x.IsRevoked).ToListAsync())
            s.IsRevoked = true;
        foreach (var d in await _context.TrustedDevices.Where(x => x.UserId == staffId && !x.IsDeleted).ToListAsync())
            d.IsDeleted = true;
        _context.PinGrants.RemoveRange(await _context.PinGrants.Where(g => g.UserId == staffId).ToListAsync());
        await _context.SaveChangesAsync();
        SessionAliveCache.Invalidate(staffId, nameof(UserRole.OfficeUser));
    }

    private static StaffMemberDto Map(StaffMember s) => new(s.Id, s.FullName, s.PhoneNumber, s.IsActive, s.LastLoginAt, s.CreatedAt);

    // ---------------------------------------------------------------- super admin: seats and billing

    public async Task<ApiResponse<List<CashierSeatUsageDto>>> SeatUsageAsync()
    {
        var companies = await _context.Companies.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
        var staff = await _context.StaffMembers.AsNoTracking().Select(s => new { s.CompanyId, s.IsActive }).ToListAsync();
        var (start, end) = Month(DateTime.UtcNow);
        var (lastStart, lastEnd) = Month(start.AddDays(-1));
        var rows = new List<CashierSeatUsageDto>();
        foreach (var c in companies)
            rows.Add(new CashierSeatUsageDto(c.Id, c.Name, c.Code, c.CashierSeats,
                staff.Count(s => s.CompanyId == c.Id && s.IsActive), staff.Count(s => s.CompanyId == c.Id),
                await PeakActiveAsync(c.Id, start, end), await PeakActiveAsync(c.Id, lastStart, lastEnd)));
        return new(true, "Success", rows);
    }

    public async Task<ApiResponse<CashierSeatUsageDto>> SetSeatsAsync(Guid companyId, int seats)
    {
        if (seats < 0 || seats > 500) return new(false, "Seats must be between 0 and 500.", null);
        var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);
        if (company == null) return new(false, "Bureau not found", null);
        var active = await ActiveCountAsync(companyId);
        // Fewer seats than cashiers working would leave someone signed in without a seat.
        if (seats < active)
            return new(false, $"{active} cashier{(active == 1 ? " is" : "s are")} switched on. The manager must switch some off first, or set at least {active} seats.", null);
        company.CashierSeats = seats;
        company.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        var usage = (await SeatUsageAsync()).Data!.First(u => u.CompanyId == companyId);
        return new(true, "Cashier seats updated", usage);
    }

    /// <summary>
    /// The most cashiers active at the same moment between from and to: the count at the start
    /// (replaying every switch before it), then each switch on or off inside the period.
    /// </summary>
    public async Task<int> PeakActiveAsync(Guid companyId, DateTime fromUtc, DateTime toUtc)
    {
        var events = await _context.StaffSeatEvents.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.At < toUtc)
            .OrderBy(e => e.At).ThenBy(e => e.CreatedAt).ToListAsync();
        var state = new Dictionary<Guid, bool>();
        foreach (var e in events.Where(e => e.At < fromUtc)) state[e.StaffMemberId] = e.Active;
        var count = state.Values.Count(v => v);
        var peak = count;
        foreach (var e in events.Where(e => e.At >= fromUtc))
        {
            var was = state.TryGetValue(e.StaffMemberId, out var w) && w;
            if (e.Active && !was) count++;
            else if (!e.Active && was) count--;
            state[e.StaffMemberId] = e.Active;
            peak = Math.Max(peak, count);
        }
        return peak;
    }

    private static (DateTime Start, DateTime End) Month(DateTime utc)
    {
        var start = new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return (start, start.AddMonths(1));
    }

    // ---------------------------------------------------------------- manager: audit

    public async Task<ApiResponse<StaffAuditPageDto>> AuditAsync(Guid companyId, Guid? userId, DateTime? from, DateTime? to, string? entityType, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var company = await _context.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId);
        if (company == null) return new(false, "Bureau not found", null);

        var (f, t) = BureauClock.Range(from, to);
        var logs = _context.AuditLogs.AsNoTracking().Where(a => a.CompanyId == companyId);
        var logins = _context.LoginHistories.AsNoTracking().Where(l => l.CompanyId == companyId && l.IsSuccessful && l.UserRole == UserRole.OfficeUser);
        // Plain (non-nullable) copies for the query lambdas.
        if (f is DateTime start) { logs = logs.Where(a => a.CreatedAt >= start); logins = logins.Where(l => l.LoginAt >= start); }
        if (t is DateTime end) { logs = logs.Where(a => a.CreatedAt < end); logins = logins.Where(l => l.LoginAt < end); }
        if (userId.HasValue) { logs = logs.Where(a => a.UserId == userId); logins = logins.Where(l => l.UserId == userId); }
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            if (entityType == "SignIn") logs = logs.Where(a => false);
            else { logs = logs.Where(a => a.EntityType == entityType); logins = logins.Where(l => false); }
        }

        // Newest first across both; take enough of each to fill the page.
        var take = page * pageSize;
        var a1 = await logs.OrderByDescending(a => a.CreatedAt).Take(take).ToListAsync();
        var l1 = await logins.OrderByDescending(l => l.LoginAt).Take(take).ToListAsync();
        var total = await logs.CountAsync() + await logins.CountAsync();

        var staff = await _context.StaffMembers.IgnoreQueryFilters().AsNoTracking().Where(s => s.CompanyId == companyId)
            .Select(s => new { s.Id, s.FullName, s.IsDeleted }).ToListAsync();
        var otherIds = a1.Select(a => a.UserId).Where(id => id.HasValue && id != companyId && staff.All(s => s.Id != id)).Select(id => id!.Value).Distinct().ToList();
        var users = await _context.Users.IgnoreQueryFilters().AsNoTracking().Where(u => otherIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Role }).ToListAsync();
        (string Name, string Role) Who(Guid? id)
        {
            if (id == null) return ("System", "System");
            if (id == companyId) return (string.IsNullOrWhiteSpace(company.OwnerName) ? company.Name : company.OwnerName, "Manager");
            var s = staff.FirstOrDefault(x => x.Id == id);
            if (s != null) return (s.FullName + (s.IsDeleted ? " (removed)" : ""), "Cashier");
            var u = users.FirstOrDefault(x => x.Id == id);
            if (u != null) return u.Role == UserRole.SuperAdmin ? ("Sarif admin", "Super admin") : (u.FullName, "Client");
            return ("Unknown", "Unknown");
        }

        var rows = a1.Select(a => { var w = Who(a.UserId); return new StaffAuditEntryDto(a.CreatedAt, a.UserId, w.Name, w.Role, a.Action.ToString(), a.EntityType, a.EntityId,
                Summary(a, a.EntityType == nameof(StaffMember) ? staff.FirstOrDefault(x => x.Id == a.EntityId)?.FullName : null), a.IpAddress); })
            .Concat(l1.Select(l => { var w = Who(l.UserId); return new StaffAuditEntryDto(l.LoginAt, l.UserId, w.Name, w.Role, "SignIn", "SignIn", null, l.FailureReason == "Trusted device" ? "On a trusted device" : "With SMS code", l.IpAddress); }))
            .OrderByDescending(r => r.At)
            .Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var people = new List<StaffPersonDto> { new(companyId, Who(companyId).Name, "Manager") };
        people.AddRange(staff.OrderBy(s => s.FullName).Select(s => new StaffPersonDto(s.Id, s.FullName + (s.IsDeleted ? " (removed)" : ""), "Cashier")));
        return new(true, "Success", new StaffAuditPageDto(rows, total, page, pageSize, people));
    }

    // Bookkeeping columns a manager never needs to read about.
    private static readonly HashSet<string> Quiet = new(StringComparer.OrdinalIgnoreCase)
    { "UpdatedAt", "CreatedAt", "RowVersion", "LastLoginAt", "FailedLoginAttempts", "LockedUntil", "CompanyId", "Id" };

    /// <summary>
    /// A short line a manager can read: the code, description and amount where there are any; for a
    /// plain change, what it means in words ("Switched off", "Locked today's rate"), never column names.
    /// </summary>
    internal static string? Summary(AuditLog a, string? subject = null)
    {
        var json = a.NewValues ?? a.OldValues;
        if (string.IsNullOrEmpty(json)) return subject;
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? Get(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
            bool? Flag(string k) => doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

            var parts = new List<string?> { subject, Get("Code"), Get("Description") ?? Get("Name") ?? (subject == null ? Get("FullName") : null) ?? Get("AgentName"),
                Money(Get("Amount"), Get("Currency")),
                // An exchange: the client gives (the bureau takes in) and receives (the bureau pays out), as on the web's "+" line.
                Get("AmountGiven") is { } ag ? $"in {Money(ag, Get("CurrencyGiven"))} · out {Money(Get("AmountReceived"), Get("CurrencyReceived"))}" : null,
                Get("BuyRate") is { } br ? $"buy {br} / sell {Get("SellRate")}" : null,
                Get("DeleteReason") is { } why ? $"reason: {why}" : null };

            // What a plain change means, in words.
            if (Flag("IsDeleted") == true) parts.Add("Removed");
            // Switched on/off only means something on a change: everything new starts switched on.
            if (a.Action == AuditAction.Update && Flag("IsActive") is { } on) parts.Add(a.EntityType == "ExchangeRate" ? (on ? "Rate in use" : "Replaced by a new rate") : on ? "Switched on" : "Switched off");
            if (Flag("IsRateLocked") is { } locked) parts.Add(locked ? "Locked today's rate" : "Unlocked today's rate");
            if (Get("CashierSeats") is { } seats) parts.Add($"Cashier seats: {seats}");
            if (Get("IdentityLinkedAt") is not null) parts.Add("Client linked their phone sign-in");
            if (doc.RootElement.TryGetProperty("PasswordHash", out _)) parts.Add("Password changed");
            if (Get("PhoneNumber") is { } phone && a.Action == AuditAction.Update) parts.Add($"Phone: {phone}");

            var said = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).ToList();
            if (said.Count == (subject == null ? 0 : 1))
            {
                // Anything else: name the fields in words ("WhatsAppNumber" → "WhatsApp number"), skipping bookkeeping.
                var named = doc.RootElement.EnumerateObject().Select(p => p.Name)
                    .Where(n => !Quiet.Contains(n) && !n.EndsWith("Id") && n != "EffectiveTo" && n != "EffectiveFrom")
                    .Take(4).Select(Words).ToList();
                if (named.Count > 0) said.Add("Changed " + string.Join(", ", named));
                else if (a.EntityType == "ExchangeRate") said.Add("Replaced by a new rate");
            }
            var line = string.Join(" · ", said);
            return line.Length == 0 ? null : line.Length > 240 ? line[..240] : line;
        }
        catch { return subject; }
    }

    /// <summary>"KES 100,000.00" (as everywhere else in Sarif), or just "100,000.00" when the currency isn't recorded.</summary>
    private static string? Money(string? amount, string? currency)
    {
        if (amount == null || !decimal.TryParse(amount, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
        var n = v.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
        Currency? c = int.TryParse(currency, out var i) && Enum.IsDefined(typeof(Currency), i) ? (Currency)i
                    : Enum.TryParse<Currency>(currency, true, out var named) ? named : null;
        return c is { } cur ? $"{CurrencyInfo.Code(cur)} {n}" : n;
    }

    private static string Words(string name)
    {
        var w = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
        w = w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant();
        return w.Replace("Whats app", "WhatsApp").Replace("whats app", "WhatsApp");
    }
}
