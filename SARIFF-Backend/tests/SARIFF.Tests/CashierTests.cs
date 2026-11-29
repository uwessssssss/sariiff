using System.IdentityModel.Tokens.Jwt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// Cashiers: each with their own login under the bureau, so the manager's audit shows who did what.
/// (Owner, 29 Nov: "instead of sharing login credentials let each have their own credentials, so the
/// manager will have audit to see who did that"; "I want to charge cashier users".)
/// </summary>
public class CashierTests
{
    private const string CashierPhone = "+254733000111";
    private const string CashierPassword = "Cashier#2026";

    private static async Task<(SignInWorld W, StaffService Staff)> MakeAsync(int seats = 2)
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        w.Co.CashierSeats = seats;
        await w.Db.SaveChangesAsync();
        return (w, new StaffService(w.Db));
    }

    private static async Task<StaffMemberDto> Hire(StaffService s, Guid co, string name = "Fatuma Ali", string phone = CashierPhone)
    {
        var r = await s.CreateAsync(co, new CreateStaffDto(name, phone, CashierPassword));
        Assert.True(r.Success, r.Message);
        return r.Data!;
    }

    /// <summary>The cashier signs in on a device they already trust (no SMS code: the in-memory
    /// database can't run the code step; CashierPostgresTests covers the code itself).</summary>
    private static async Task<TokenResponseDto> CashierSignIn(SignInWorld w, string phone = CashierPhone)
    {
        var staff = await w.Db.StaffMembers.SingleAsync(x => x.CompanyId == w.Co.Id && x.PhoneNumber == phone);
        const string device = "cashier-device-0123456789abcdef";
        if (!await w.Db.TrustedDevices.AnyAsync(d => d.UserId == staff.Id && d.DeviceId == device && !d.IsDeleted))
        {
            w.Db.TrustedDevices.Add(new TrustedDevice { UserId = staff.Id, DeviceId = device, Platform = "web", DeviceName = "Counter", TrustedUntil = DateTime.UtcNow.AddDays(30) });
            await w.Db.SaveChangesAsync();
        }
        var r = await w.SignInAsync(w.Co.Code, phone, CashierPassword, device);
        Assert.True(r.Success, r.Message);
        return Assert.IsType<TokenResponseDto>(r.Data);
    }

    private static string? Claim(string token, string type) =>
        new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.FirstOrDefault(c => c.Type == type)?.Value;

    // ---------------------------------------------------------------- seats

    [Fact]
    public async Task No_seats_no_cashier_then_only_as_many_as_the_seats_paid_for()
    {
        var (w, s) = await MakeAsync(seats: 0);
        var none = await s.CreateAsync(w.Co.Id, new CreateStaffDto("Fatuma Ali", CashierPhone, CashierPassword));
        Assert.False(none.Success);
        Assert.Contains("no cashier seats", none.Message);

        w.Co.CashierSeats = 2;
        await w.Db.SaveChangesAsync();
        var a = await Hire(s, w.Co.Id, "Fatuma Ali", "+254733000111");
        await Hire(s, w.Co.Id, "Juma Said", "+254733000222");
        var third = await s.CreateAsync(w.Co.Id, new CreateStaffDto("Third Person", "+254733000333", CashierPassword));
        Assert.False(third.Success);
        Assert.Contains("All 2 cashier seats are in use", third.Message);

        // Switch one off: the seat is free again.
        Assert.True((await s.UpdateAsync(w.Co.Id, a.Id, new UpdateStaffDto(IsActive: false))).Success);
        Assert.True((await s.CreateAsync(w.Co.Id, new CreateStaffDto("Third Person", "+254733000333", CashierPassword))).Success);
        // ...and switching the first back on now needs a seat that isn't there.
        Assert.False((await s.UpdateAsync(w.Co.Id, a.Id, new UpdateStaffDto(IsActive: true))).Success);
    }

    [Fact]
    public async Task Billing_counts_the_most_active_at_once_so_switching_off_before_the_bill_saves_nothing()
    {
        var (w, s) = await MakeAsync(seats: 3);
        var a = await Hire(s, w.Co.Id, "A Cashier", "+254733000111");
        var b = await Hire(s, w.Co.Id, "B Cashier", "+254733000222");
        var c = await Hire(s, w.Co.Id, "C Cashier", "+254733000333");
        Assert.True((await s.UpdateAsync(w.Co.Id, b.Id, new UpdateStaffDto(IsActive: false))).Success);
        Assert.True((await s.DeleteAsync(w.Co.Id, c.Id)).Success);

        var overview = (await s.OverviewAsync(w.Co.Id)).Data!;
        Assert.Equal(1, overview.Active);
        Assert.Equal(3, overview.PeakThisMonth);   // three were on at once this month
        var usage = (await s.SeatUsageAsync()).Data!.Single(u => u.CompanyId == w.Co.Id);
        Assert.Equal(3, usage.Seats);
        Assert.Equal(1, usage.Active);
        Assert.Equal(3, usage.PeakThisMonth);
        Assert.Equal(0, usage.PeakLastMonth);

        // Next month starts from who is still on: one.
        var next = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
        Assert.Equal(1, await s.PeakActiveAsync(w.Co.Id, next, next.AddMonths(1)));
    }

    [Fact]
    public async Task The_super_admin_cannot_set_fewer_seats_than_cashiers_switched_on()
    {
        var (w, s) = await MakeAsync(seats: 2);
        await Hire(s, w.Co.Id, "A Cashier", "+254733000111");
        await Hire(s, w.Co.Id, "B Cashier", "+254733000222");
        Assert.False((await s.SetSeatsAsync(w.Co.Id, 1)).Success);
        Assert.False((await s.SetSeatsAsync(w.Co.Id, -1)).Success);
        var ok = await s.SetSeatsAsync(w.Co.Id, 5);
        Assert.True(ok.Success, ok.Message);
        Assert.Equal(5, ok.Data!.Seats);
    }

    [Fact]
    public async Task A_cashier_needs_their_own_phone()
    {
        var (w, s) = await MakeAsync();
        Assert.False((await s.CreateAsync(w.Co.Id, new CreateStaffDto("Fatuma Ali", w.Co.WhatsAppNumber, CashierPassword))).Success);
        await Hire(s, w.Co.Id);
        Assert.False((await s.CreateAsync(w.Co.Id, new CreateStaffDto("Juma Said", CashierPhone, CashierPassword))).Success);
        Assert.False((await s.CreateAsync(w.Co.Id, new CreateStaffDto("Juma Said", "+254733000222", "short"))).Success);
    }

    // ---------------------------------------------------------------- sign-in

    [Fact]
    public async Task A_cashier_signs_in_with_the_bureau_code_their_phone_and_password_and_is_themselves()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        var t = await CashierSignIn(w);

        Assert.Equal("Cashier", t.StaffRole);
        Assert.Equal("Fatuma Ali", t.OwnerName);
        Assert.Equal(w.Co.Id, t.CompanyId);
        Assert.Equal(hired.Id.ToString(), Claim(t.AccessToken, System.Security.Claims.ClaimTypes.NameIdentifier) ?? Claim(t.AccessToken, "nameid"));
        Assert.Equal("Cashier", Claim(t.AccessToken, "staff_role"));
        Assert.Equal(w.Co.Id.ToString(), Claim(t.AccessToken, "company_id"));
        var session = await w.Db.UserSessions.SingleAsync(x => !x.IsRevoked);
        Assert.Equal(hired.Id, session.UserId);
    }

    [Fact]
    public async Task The_manager_still_signs_in_as_before_and_is_the_manager()
    {
        var (w, s) = await MakeAsync();
        await Hire(s, w.Co.Id);
        var t = await w.OfficeSignInOnTrustedDeviceAsync();
        Assert.Equal("Manager", t.StaffRole);
        Assert.Equal("Manager", Claim(t.AccessToken, "staff_role"));
        Assert.Equal(w.Co.OwnerName, t.OwnerName);
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_cashier_not_the_bureau()
    {
        var (w, s) = await MakeAsync();
        await Hire(s, w.Co.Id);
        for (var i = 0; i < 5; i++)
            Assert.False((await w.SignInAsync(w.Co.Code, CashierPhone, "Wrong#2026")).Success);
        var staff = await w.Db.StaffMembers.SingleAsync();
        Assert.NotNull(staff.LockedUntil);
        Assert.False((await w.SignInAsync(w.Co.Code, CashierPhone, CashierPassword)).Success);   // locked
        var co = await w.Db.Companies.SingleAsync(c => c.Id == w.Co.Id);
        Assert.Null(co.LockedUntil);
        Assert.True((await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password)).Success);   // the manager is fine
    }

    [Fact]
    public async Task An_unknown_phone_with_the_bureau_code_is_refused_like_any_bad_login()
    {
        var (w, _) = await MakeAsync();
        var r = await w.SignInAsync(w.Co.Code, "+254799999999", CashierPassword);
        Assert.False(r.Success);
        Assert.Equal("Invalid credentials", r.Message);
    }

    [Fact]
    public async Task Switching_a_cashier_off_ends_their_sessions_and_their_refresh_and_they_cannot_sign_in()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        var t = await CashierSignIn(w);
        Assert.True((await s.UpdateAsync(w.Co.Id, hired.Id, new UpdateStaffDto(IsActive: false))).Success);

        Assert.All(await w.Db.UserSessions.Where(x => x.UserId == hired.Id).ToListAsync(), x => Assert.True(x.IsRevoked));
        Assert.False((await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip)).Success);
        Assert.False((await w.SignInAsync(w.Co.Code, CashierPhone, CashierPassword)).Success);
        Assert.False(await w.Db.TrustedDevices.AnyAsync(d => d.UserId == hired.Id && !d.IsDeleted));
    }

    [Fact]
    public async Task A_cashier_refresh_stays_a_cashier()
    {
        var (w, s) = await MakeAsync();
        await Hire(s, w.Co.Id);
        var t = await CashierSignIn(w);
        var r = await w.Auth.RefreshTokenAsync(new RefreshTokenDto(t.RefreshToken), SignInWorld.Ip);
        Assert.True(r.Success, r.Message);
        Assert.Equal("Cashier", r.Data!.StaffRole);
        Assert.Equal("Cashier", Claim(r.Data.AccessToken, "staff_role"));
    }

    [Fact]
    public async Task A_cashier_signing_out_leaves_the_manager_signed_in_and_the_other_way_round()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        await CashierSignIn(w);
        await w.OfficeSignInOnTrustedDeviceAsync();

        await w.Auth.LogoutAsync(hired.Id, UserRole.OfficeUser);
        Assert.True(await w.Db.UserSessions.AnyAsync(x => x.UserId == w.Co.Id && !x.IsRevoked));
        Assert.False(await w.Db.UserSessions.AnyAsync(x => x.UserId == hired.Id && !x.IsRevoked));

        await CashierSignIn(w);
        await w.Auth.LogoutAsync(w.Co.Id, UserRole.OfficeUser);
        Assert.True(await w.Db.UserSessions.AnyAsync(x => x.UserId == hired.Id && !x.IsRevoked));
    }

    [Fact]
    public async Task A_new_password_signs_the_cashier_out_and_the_old_one_stops_working()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        await CashierSignIn(w);
        Assert.True((await s.UpdateAsync(w.Co.Id, hired.Id, new UpdateStaffDto(NewPassword: "Another#2026"))).Success);
        Assert.False(await w.Db.UserSessions.AnyAsync(x => x.UserId == hired.Id && !x.IsRevoked));
        Assert.False((await w.SignInAsync(w.Co.Code, CashierPhone, CashierPassword, "cashier-device-0123456789abcdef")).Success);
        // Its trusted devices were forgotten too: the new password now asks for an SMS code.
        var again = await w.SignInAsync(w.Co.Code, CashierPhone, "Another#2026", "cashier-device-0123456789abcdef");
        Assert.True(again.Success, again.Message);
        Assert.IsNotType<TokenResponseDto>(again.Data);
    }

    [Fact]
    public async Task Another_bureaus_manager_cannot_touch_these_cashiers()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        Assert.False((await s.UpdateAsync(Guid.NewGuid(), hired.Id, new UpdateStaffDto(IsActive: false))).Success);
        Assert.False((await s.DeleteAsync(Guid.NewGuid(), hired.Id)).Success);
        Assert.True((await w.Db.StaffMembers.SingleAsync()).IsActive);
    }

    // ---------------------------------------------------------------- audit

    [Fact]
    public async Task The_audit_names_who_did_each_thing_and_filters_by_person()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        w.Db.AuditLogs.AddRange(
            new AuditLog { CompanyId = w.Co.Id, UserId = hired.Id, UserRole = UserRole.OfficeUser, Action = AuditAction.Create, EntityType = "Transaction", NewValues = "{\"Code\":\"TXN-0001\",\"Description\":\"Deposit\",\"Amount\":5000}" },
            new AuditLog { CompanyId = w.Co.Id, UserId = w.Co.Id, UserRole = UserRole.OfficeUser, Action = AuditAction.Update, EntityType = "ExchangeRate", NewValues = "{\"BuyRate\":129.5,\"SellRate\":130}" },
            new AuditLog { CompanyId = Guid.NewGuid(), UserId = Guid.NewGuid(), Action = AuditAction.Create, EntityType = "Transaction" });   // another bureau
        await w.Db.SaveChangesAsync();
        await CashierSignIn(w);

        var all = (await s.AuditAsync(w.Co.Id, null, null, null, null, 1, 50)).Data!;
        var deposit = all.Items.Single(i => i.EntityType == "Transaction");
        Assert.Equal("Fatuma Ali", deposit.Who);
        Assert.Equal("Cashier", deposit.WhoRole);
        Assert.Contains("TXN-0001", deposit.Details);
        Assert.Contains("Deposit", deposit.Details);
        var rate = all.Items.Single(i => i.EntityType == "ExchangeRate");
        Assert.Equal("Manager", rate.WhoRole);
        Assert.Contains(all.Items, i => i.Action == "SignIn" && i.Who == "Fatuma Ali");
        Assert.DoesNotContain(all.Items, i => i.Who == "Unknown");   // the other bureau's line isn't here
        Assert.Contains(all.People, p => p.Id == hired.Id && p.Role == "Cashier");

        var hers = (await s.AuditAsync(w.Co.Id, hired.Id, null, null, null, 1, 50)).Data!;
        Assert.All(hers.Items, i => Assert.Equal(hired.Id, i.UserId));
        Assert.Contains(hers.Items, i => i.EntityType == "Transaction");

        // A cashier who has left still has their name on what they did.
        Assert.True((await s.DeleteAsync(w.Co.Id, hired.Id)).Success);
        var later = (await s.AuditAsync(w.Co.Id, null, null, null, "Transaction", 1, 50)).Data!;
        Assert.Equal("Fatuma Ali (removed)", later.Items.Single().Who);
    }

    [Fact]
    public async Task Every_posting_says_who_posted_it_the_cashier_by_name_or_the_manager()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        b.Company.CashierSeats = 1;
        b.Db.CashAccounts.Single(c => c.Id == b.Cash.Id).Balance = 10_000m;
        await b.Db.SaveChangesAsync();
        var hired = (await new StaffService(b.Db).CreateAsync(b.Co, new CreateStaffDto("Fatuma Ali", CashierPhone, CashierPassword))).Data!;

        var byHer = await b.Transactions().CreateAsync(b.Co, hired.Id,
            Bureau.Posting(TransactionType.Credit, AccountType.Cash, b.Cash.Id, AccountType.Bank, b.Bank.Id, 1_000m));
        Assert.True(byHer.Success, byHer.Message);
        Assert.Equal(hired.Id, byHer.Data!.CreatedByUserId);
        Assert.Equal("Fatuma Ali", byHer.Data.CreatedByName);

        var byManager = await b.Transactions().CreateAsync(b.Co, b.Co,
            Bureau.Posting(TransactionType.Credit, AccountType.Cash, b.Cash.Id, AccountType.Bank, b.Bank.Id, 1_000m));
        Assert.True(byManager.Success, byManager.Message);
        Assert.EndsWith("(manager)", byManager.Data!.CreatedByName);

        var list = (await b.Transactions().GetAllAsync(b.Co, 1, 10, null)).Data!;
        Assert.Contains(list.Items, t => t.CreatedByName == "Fatuma Ali");
    }

    [Fact]
    public async Task A_bank_statement_line_says_who_posted_it()
    {
        var b = await Bureau.CreateAsync(Currency.KES);
        b.Company.CashierSeats = 1;
        b.Db.CashAccounts.Single(c => c.Id == b.Cash.Id).Balance = 10_000m;
        await b.Db.SaveChangesAsync();
        var hired = (await new StaffService(b.Db).CreateAsync(b.Co, new CreateStaffDto("Fatuma Ali", CashierPhone, CashierPassword))).Data!;
        Assert.True((await b.Transactions().CreateAsync(b.Co, hired.Id,
            Bureau.Posting(TransactionType.Credit, AccountType.Cash, b.Cash.Id, AccountType.Bank, b.Bank.Id, 1_000m))).Success);
        Assert.True((await b.Transactions().CreateAsync(b.Co, b.Co,
            Bureau.Posting(TransactionType.Credit, AccountType.Cash, b.Cash.Id, AccountType.Bank, b.Bank.Id, 500m))).Success);

        var st = (await new BankAccountService(b.Db).GetStatementAsync(b.Co, b.Bank.Id, new StatementFilterDto(null, null, null, null))).Data!;
        Assert.Contains(st.Transactions, l => l.Amount == 1_000m && l.CreatedByName == "Fatuma Ali");
        Assert.Contains(st.Transactions, l => l.Amount == 500m && l.CreatedByName != null && l.CreatedByName.EndsWith("(manager)"));
    }

    // ---------------------------------------------------------------- manager alerts

    private static (ManagerAlerts Alerts, CountingSms Sms) Alerts(AppDbContext db)
    {
        var sms = new CountingSms();
        return (new ManagerAlerts(db, sms, NullLogger<ManagerAlerts>.Instance), sms);
    }

    [Fact]
    public async Task A_cashier_moving_the_rate_more_than_2_percent_texts_the_manager_and_the_manager_moving_it_does_not()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        var (alerts, sms) = Alerts(w.Db);

        Assert.False(await alerts.RateChangedAsync(w.Co.Id, hired.Id, Currency.USD, (129m, 130m), 130m, 131m));   // under 1%
        Assert.Empty(sms.Messages);
        Assert.True(await alerts.RateChangedAsync(w.Co.Id, hired.Id, Currency.USD, (129m, 130m), 135m, 136m));     // ~4.7%
        Assert.Contains("Fatuma Ali changed the USD rate from 129/130 to 135/136", sms.Messages.Single());
        Assert.False(await alerts.RateChangedAsync(w.Co.Id, w.Co.Id, Currency.USD, (129m, 130m), 150m, 151m));     // the manager
        Assert.False(await alerts.RateChangedAsync(w.Co.Id, hired.Id, Currency.USD, null, 150m, 151m));            // the first rate ever
        Assert.Single(sms.Messages);
    }

    [Fact]
    public async Task A_locked_rate_stops_a_cashier_but_not_the_manager()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        var (alerts, _) = Alerts(w.Db);
        Assert.Null(await alerts.RateRefusalAsync(w.Co.Id, hired.Id));
        w.Co.IsRateLocked = true;
        await w.Db.SaveChangesAsync();
        Assert.NotNull(await alerts.RateRefusalAsync(w.Co.Id, hired.Id));
        Assert.Null(await alerts.RateRefusalAsync(w.Co.Id, w.Co.Id));
    }

    [Fact]
    public async Task A_cashier_reversal_texts_the_manager_with_the_code_amount_and_reason()
    {
        var (w, s) = await MakeAsync();
        var hired = await Hire(s, w.Co.Id);
        var t = TestDb.Txn(DateTime.UtcNow, TransactionType.Debit, 5_000m, Currency.KES,
            AccountType.Cash, Guid.NewGuid(), AccountType.Bank, Guid.NewGuid(), companyId: w.Co.Id);
        t.Code = "TXN-0042";
        w.Db.Transactions.Add(t);
        await w.Db.SaveChangesAsync();
        var (alerts, sms) = Alerts(w.Db);
        Assert.True(await alerts.ReversedAsync(w.Co.Id, hired.Id, t.Id, "Wrong client"));
        Assert.Contains("Fatuma Ali reversed TXN-0042", sms.Messages.Single());
        Assert.Contains("Wrong client", sms.Messages.Single());
        Assert.False(await alerts.ReversedAsync(w.Co.Id, w.Co.Id, t.Id, "manager"));   // the manager's own reversal: no SMS
        Assert.Single(sms.Messages);
    }
}

/// <summary>The SMS code step for a cashier, on PostgreSQL (the code is taken in one SQL statement).</summary>
public class CashierPostgresTests : IClassFixture<PostgresDatabase>
{
    private readonly PostgresDatabase _pg;
    public CashierPostgresTests(PostgresDatabase pg) => _pg = pg;

    [PostgresFact]
    public async Task A_cashier_gets_their_own_sms_code_and_the_code_makes_them_themselves()
    {
        await using var db = _pg.NewContext();
        var w = await SignInWorld.MakeAsync(db);
        w.Co.CashierSeats = 1;
        await db.SaveChangesAsync();
        var phone = $"+2547{Random.Shared.Next(10_000_000, 99_999_999)}";
        var hired = (await new StaffService(db).CreateAsync(w.Co.Id, new CreateStaffDto("Fatuma Ali", phone, "Cashier#2026"))).Data!;

        var step1 = await w.SignInAsync(w.Co.Code, phone, "Cashier#2026");
        Assert.True(step1.Success, step1.Message);
        Assert.IsNotType<TokenResponseDto>(step1.Data);   // a code was sent, no token yet
        var code = await db.OtpCodes.Where(o => o.PhoneNumber == phone).OrderByDescending(o => o.CreatedAt).FirstAsync();
        Assert.Equal(w.Co.Code, code.UserCode);   // to the cashier's phone, not the bureau's

        var step2 = await w.Auth.VerifyOtpAsync(new OtpVerifyWithCodeDto(w.Co.Code, phone, w.Sms.LastCode!, "cashier-pc-0123456789abcdef"), SignInWorld.Ip, "test");
        Assert.True(step2.Success, step2.Message);
        Assert.Equal("Cashier", step2.Data!.StaffRole);
        Assert.Equal("Fatuma Ali", step2.Data.OwnerName);
        var session = await db.UserSessions.Where(x => x.UserId == hired.Id).SingleAsync();
        Assert.Equal(w.Co.Id, session.CompanyId);
        Assert.True(await db.TrustedDevices.AnyAsync(d => d.UserId == hired.Id));   // their device, not the bureau's
        Assert.False(await db.TrustedDevices.AnyAsync(d => d.UserId == w.Co.Id));
    }

    [PostgresFact]
    public async Task A_cashier_switched_off_between_the_password_and_the_code_gets_no_token()
    {
        await using var db = _pg.NewContext();
        var w = await SignInWorld.MakeAsync(db);
        w.Co.CashierSeats = 1;
        await db.SaveChangesAsync();
        var phone = $"+2547{Random.Shared.Next(10_000_000, 99_999_999)}";
        var staff = new StaffService(db);
        var hired = (await staff.CreateAsync(w.Co.Id, new CreateStaffDto("Juma Said", phone, "Cashier#2026"))).Data!;
        Assert.True((await w.SignInAsync(w.Co.Code, phone, "Cashier#2026")).Success);
        Assert.True((await staff.UpdateAsync(w.Co.Id, hired.Id, new UpdateStaffDto(IsActive: false))).Success);
        var step2 = await w.Auth.VerifyOtpAsync(new OtpVerifyWithCodeDto(w.Co.Code, phone, w.Sms.LastCode!), SignInWorld.Ip, "test");
        Assert.False(step2.Success);
    }
}

