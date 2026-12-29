using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;
using SARIFF.Infrastructure.Services;

namespace SARIFF.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Npgsql's default pool allows 100 connections per instance — as many as a small
    /// PostgreSQL server accepts in total, so a busy minute could end in "too many clients"
    /// instead of requests briefly queueing. Unless the connection string sets its own
    /// "Maximum Pool Size", cap it (DB_MAX_POOL, default 40; the code counter adds 10).
    /// </summary>
    private static string? WithPoolCap(string? cs)
    {
        if (string.IsNullOrWhiteSpace(cs)) return cs;
        try
        {
            var b = new Npgsql.NpgsqlConnectionStringBuilder(cs);
            if (!cs.Contains("Pool Size", StringComparison.OrdinalIgnoreCase))
                b.MaxPoolSize = int.TryParse(Environment.GetEnvironmentVariable("DB_MAX_POOL"), out var n) && n > 0 ? n : 40;
            // Npgsql 10 asks for Kerberos encryption on every new connection. We sign in with a password
            // over TLS, and the .NET 10 image has no Kerberos library: an error line and a wasted trip.
            b.GssEncryptionMode = Npgsql.GssEncryptionMode.Disable;
            return b.ConnectionString;
        }
        catch (ArgumentException) { return cs; } // not a key=value string; leave it alone
    }

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Database
        var connectionString = WithPoolCap(configuration.GetConnectionString("DefaultConnection"));
        // Every financial change is written to the audit trail in the same save (AuditInterceptor).
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseNpgsql(connectionString)
            .AddInterceptors(new AuditInterceptor(sp.GetService<IAuditContext>())));

        // HTTP Client for Expo Push API
        services.AddHttpClient("ExpoPush", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // Services - Order matters for dependencies
        // Base services (no dependencies on other services)
        services.AddScoped<IPushNotificationService, PushNotificationService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<ISystemLogService, SystemLogService>();
        
        // Services with notification dependency
        services.AddScoped<AuthService>();
        services.AddScoped<IAuthService>(sp => sp.GetRequiredService<AuthService>());
        services.AddScoped<IClientIdentityService>(sp => sp.GetRequiredService<AuthService>());
        services.AddScoped<ICompanyService, CompanyService>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<ITransactionService, TransactionService>();
        
        // Account services
        services.AddScoped<IBankAccountService, BankAccountService>();
        services.AddScoped<IMpesaAgentService, MpesaAgentService>();
        services.AddScoped<ICashAccountService, CashAccountService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<IIncomeService, IncomeService>();
        services.AddScoped<IStaffService, StaffService>();
        services.AddScoped<ManagerAlerts>();
        
        // Services with transaction dependency
        services.AddScoped<IExchangeRateService, ExchangeRateService>();
        services.AddScoped<IExchangeService, ExchangeService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<ProfitLossService>();
        services.AddScoped<TrialBalanceService>();
        services.AddScoped<IDashboardService, DashboardService>();
        
        // Other services
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IReconciliationService, ReconciliationService>();
        services.AddScoped<IClientPortalService, ClientPortalService>();
        services.AddScoped<IClientAlertHelper, ClientAlertHelper>(); 
        services.AddScoped<StatementHelper>();
        services.AddScoped<ISuperAdminService, SuperAdminService>();
        services.AddSingleton<ISmsService, SmsService>();
        services.AddScoped<IBalanceAlertService, BalanceAlertService>();
        return services;
    }
}