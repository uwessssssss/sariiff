using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using SARIFF.API;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;
using Xunit;

namespace SARIFF.Tests;

/// <summary>
/// The IP lists are cached process-wide, so every test that sets one runs alone and clears the
/// cache when it ends: a list left behind would refuse other tests' super admin sign-ins.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class IpAccessCollection
{
    public const string Name = "IP access (shared cache)";
}

/// <summary>Audit group 4, 19 Dec 2026: M10 trusted-device ids, M11 the admin IP allow-list,
/// M12 who may tell us the client's IP, and the low findings L1 and L3.</summary>
[Collection(IpAccessCollection.Name)]
public class SecurityHardeningTests
{
    private const string Device = "device-0123456789abcdef";

    // ---------------- M10: the trusted-device id is a secret ----------------

    [Fact]
    public async Task M10_A_device_trusted_before_the_change_still_skips_the_code_and_is_rewritten_as_a_hash()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        w.Db.TrustedDevices.Add(new TrustedDevice { UserId = w.Co.Id, DeviceId = Device, Platform = "web", DeviceName = "Old row", TrustedUntil = DateTime.UtcNow.AddDays(30) });
        await w.Db.SaveChangesAsync();

        var r = await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password, Device);
        Assert.IsType<TokenResponseDto>(r.Data);

        var row = await w.Db.TrustedDevices.SingleAsync(d => d.UserId == w.Co.Id);
        Assert.Equal(DeviceTrust.Hash(Device), row.DeviceId);
        Assert.DoesNotContain(Device, row.DeviceId);

        // and it keeps working from the hash
        Assert.IsType<TokenResponseDto>((await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password, Device)).Data);
    }

    [Fact]
    public async Task M10_Sending_the_stored_hash_back_does_not_skip_the_code()
    {
        var w = await SignInWorld.MakeAsync(TestDb.InMemory());
        w.Db.TrustedDevices.Add(new TrustedDevice { UserId = w.Co.Id, DeviceId = DeviceTrust.Hash(Device), Platform = "web", DeviceName = "Counter", TrustedUntil = DateTime.UtcNow.AddDays(30) });
        await w.Db.SaveChangesAsync();

        var stolen = DeviceTrust.Hash(Device);   // what someone who read the table would have
        var r = await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password, stolen);
        Assert.True(r.Success, r.Message);
        Assert.IsNotType<TokenResponseDto>(r.Data);   // asked for the SMS code instead
        Assert.NotNull(w.Sms.LastCode);
    }

    [Fact]
    public async Task M10_The_audit_log_never_shows_a_device_id()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new AuditInterceptor(null))
            .Options;
        await using var db = new AppDbContext(options);
        var device = new TrustedDevice { UserId = Guid.NewGuid(), DeviceId = "raw-secret-device-id-0001", Platform = "web", DeviceName = "Counter" };
        db.TrustedDevices.Add(device);
        await db.SaveChangesAsync();
        device.DeviceId = "raw-secret-device-id-0002";
        await db.SaveChangesAsync();

        var logs = await db.AuditLogs.Where(a => a.EntityType == nameof(TrustedDevice)).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, a => Assert.DoesNotContain("raw-secret-device-id", (a.OldValues ?? "") + (a.NewValues ?? "")));
        Assert.Contains(logs, a => (a.NewValues ?? "").Contains("(changed)"));
    }

    [Fact]
    public void M10_The_devices_list_does_not_return_the_id()
    {
        var src = File.ReadAllText(Path.Combine(RepoRoot(), "SARIFF-Backend/src/SARIFF.API/Controllers/TrustedDeviceController.cs"));
        Assert.DoesNotContain("d.DeviceId", src);
    }

    // ---------------- M11: the admin allow-list ----------------

    [Fact]
    public async Task M11_With_an_allow_list_super_admin_traffic_from_elsewhere_is_refused_and_bureaus_are_not()
    {
        try
        {
            await using var db = TestDb.InMemory();
            db.AdminIpWhitelists.Add(new AdminIpWhitelist { IpAddress = "196.201.214.1", IsActive = true });
            await db.SaveChangesAsync();
            IpAccess.Invalidate();

            Assert.Equal(IpAccess.AdminRefusal, (await IpAccess.RefusalAsync(db, "41.210.141.7", superAdminTraffic: true)).Refusal);
            Assert.Null((await IpAccess.RefusalAsync(db, "196.201.214.1", superAdminTraffic: true)).Refusal);
            Assert.Null((await IpAccess.RefusalAsync(db, "41.210.141.7", superAdminTraffic: false)).Refusal);
        }
        finally { IpAccess.Invalidate(); }
    }

    [Fact]
    public async Task M11_If_the_lists_cannot_be_read_super_admin_traffic_is_refused_and_bureaus_get_through()
    {
        try
        {
            var db = TestDb.InMemory();
            await db.DisposeAsync();   // any read now throws
            IpAccess.Invalidate();

            var admin = await IpAccess.RefusalAsync(db, "196.201.214.1", superAdminTraffic: true);
            Assert.Equal(IpAccess.AdminCheckFailed, admin.Refusal);
            Assert.NotNull(admin.Error);

            IpAccess.Invalidate();
            var bureau = await IpAccess.RefusalAsync(db, "41.210.141.7", superAdminTraffic: false);
            Assert.Null(bureau.Refusal);
            Assert.NotNull(bureau.Error);
        }
        finally { IpAccess.Invalidate(); }
    }

    [Fact]
    public async Task M11_A_blocked_ip_is_refused_for_everyone()
    {
        try
        {
            await using var db = TestDb.InMemory();
            db.BlockedIPs.Add(new BlockedIP { IpAddress = "102.68.79.12", Reason = "brute force", IsActive = true });
            await db.SaveChangesAsync();
            IpAccess.Invalidate();
            Assert.Equal(IpAccess.BlockedRefusal, (await IpAccess.RefusalAsync(db, "102.68.79.12", superAdminTraffic: false)).Refusal);
            Assert.Equal(IpAccess.BlockedRefusal, (await IpAccess.RefusalAsync(db, "102.68.79.12", superAdminTraffic: true)).Refusal);
        }
        finally { IpAccess.Invalidate(); }
    }

    [Fact]
    public async Task M11_The_super_admin_sign_in_itself_is_held_to_the_allow_list()
    {
        try
        {
            var w = await SignInWorld.MakeAsync(TestDb.InMemory());
            w.Db.AdminIpWhitelists.Add(new AdminIpWhitelist { IpAddress = "196.201.214.1", IsActive = true });
            await w.Db.SaveChangesAsync();
            IpAccess.Invalidate();

            var refused = await w.SignInAsync(w.Admin.Code, w.Admin.WhatsAppNumber, SignInWorld.Password);   // from 1.2.3.4
            Assert.False(refused.Success);
            Assert.Equal(IpAccess.AdminRefusal, refused.Message);
            Assert.Null(w.Sms.LastCode);   // no code sent

            w.Db.AdminIpWhitelists.Add(new AdminIpWhitelist { IpAddress = SignInWorld.Ip, IsActive = true });
            await w.Db.SaveChangesAsync();
            IpAccess.Invalidate();
            Assert.True((await w.SignInAsync(w.Admin.Code, w.Admin.WhatsAppNumber, SignInWorld.Password)).Success);

            // a bureau signing in from an unlisted IP is untouched by the admin list
            Assert.True((await w.SignInAsync(w.Co.Code, w.Co.WhatsAppNumber, SignInWorld.Password)).Success);
        }
        finally { IpAccess.Invalidate(); }
    }

    [Fact]
    public void M11_The_gate_runs_after_sign_in_is_read_so_a_super_admin_token_counts_on_any_path()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "SARIFF-Backend/src/SARIFF.API/Program.cs"));
        var auth = program.IndexOf("app.UseAuthentication();", StringComparison.Ordinal);
        var gate = program.IndexOf("IpAccess.RefusalAsync", StringComparison.Ordinal);
        var authz = program.IndexOf("app.UseAuthorization();", StringComparison.Ordinal);
        Assert.True(auth > 0 && gate > auth && authz > gate, $"order: authentication {auth}, gate {gate}, authorization {authz}");
        Assert.Contains("ctx.User.IsInRole(\"SuperAdmin\")", program);
        Assert.DoesNotContain("let the request through rather than lock everyone out", program);
    }

    // ---------------- M12: who may set the client's IP ----------------

    private static ForwardedHeadersOptions Forwarded(params (string Key, string Value)[] settings)
    {
        var config = new FakeConfig();
        foreach (var (k, v) in settings) config[k] = v;
        var o = new ForwardedHeadersOptions();
        ForwardedProxies.Apply(o, config);
        return o;
    }

    [Fact]
    public void M12_With_no_setting_only_this_machine_may_forward_the_client_ip()
    {
        var o = Forwarded();
        Assert.True(o.KnownProxies.Count + o.KnownIPNetworks.Count > 0, "nothing trusted would mean everything is");
        Assert.All(o.KnownProxies, ip => Assert.True(IPAddress.IsLoopback(ip)));
        Assert.All(o.KnownIPNetworks, n => Assert.True(IPAddress.IsLoopback(n.BaseAddress)));
    }

    [Fact]
    public void M12_Listed_proxies_are_the_only_ones_believed()
    {
        var o = Forwarded(("ForwardedHeaders:KnownProxies", "10.0.0.2, 10.0.0.3"));
        Assert.Empty(o.KnownIPNetworks);
        Assert.Equal(new[] { IPAddress.Parse("10.0.0.2"), IPAddress.Parse("10.0.0.3") }, o.KnownProxies.ToArray());
    }

    [Fact]
    public void M12_On_Render_the_header_is_believed_as_before()
    {
        var o = Forwarded(("RENDER", "true"));
        Assert.Empty(o.KnownIPNetworks);
        Assert.Empty(o.KnownProxies);
    }

    [Fact]
    public void M12_A_mistyped_proxy_stops_the_server_starting()
    {
        Assert.Throws<InvalidOperationException>(() => Forwarded(("ForwardedHeaders:KnownProxies", "10.0.0.2,proxy.local")));
    }

    // ---------------- L1, L3 ----------------

    [Theory]
    [InlineData(typeof(SARIFF.API.Controllers.IncomeController), "DeleteAccount")]
    [InlineData(typeof(SARIFF.API.Controllers.ExpenseController), "DeleteCategory")]
    public void L1_Removing_an_income_account_or_expense_category_is_manager_only(Type controller, string method)
    {
        var m = controller.GetMethod(method)!;
        var policies = m.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Select(a => a.Policy);
        Assert.Contains("ManagerOnly", policies);
    }

    private static ClaimsPrincipal Who(string role, string? staffRole)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (staffRole != null) claims.Add(new Claim(AuthService.StaffRoleClaim, staffRole));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    [Fact]
    public void L3_Manager_only_needs_a_token_that_says_manager()
    {
        Assert.True(StaffPolicy.IsManager(Who("OfficeUser", AuthService.ManagerRole)));
        Assert.False(StaffPolicy.IsManager(Who("OfficeUser", AuthService.CashierRole)));
        Assert.False(StaffPolicy.IsManager(Who("OfficeUser", null)));   // no staff role: refused now
        Assert.False(StaffPolicy.IsManager(Who("Client", AuthService.ManagerRole)));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "SARIFF-Backend"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root not found");
    }
}
