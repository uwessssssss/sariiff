using SARIFF.Core.DTOs;
using SARIFF.Core.Enums;

namespace SARIFF.Core.Interfaces;

public interface IAuthService
{
    // UNIFIED LOGIN - One endpoint for ALL users
    Task<ApiResponse<object>> UnifiedLoginAsync(UnifiedLoginDto request, string ipAddress, string? userAgent);
    
    // OTP verification (for SuperAdmin/OfficeUser after login)
    Task<ApiResponse<TokenResponseDto>> VerifyOtpAsync(OtpVerifyWithCodeDto request, string ipAddress, string? userAgent);
    
    // Token management
    Task<ApiResponse<TokenResponseDto>> RefreshTokenAsync(RefreshTokenDto request, string ipAddress);
    Task<ApiResponse<bool>> LogoutAsync(Guid userId, UserRole? role = null, string? refreshToken = null);
}

public interface ICompanyService
{
    Task<ApiResponse<CompanyResponseDto>> CreateAsync(CreateCompanyDto dto);
    Task<ApiResponse<CompanyResponseDto>> GetByIdAsync(Guid id);
    Task<ApiResponse<PagedResult<CompanyResponseDto>>> GetAllAsync(int page, int pageSize, string? search = null);
    Task<ApiResponse<CompanyResponseDto>> UpdateAsync(Guid id, UpdateCompanyDto dto);
    Task<ApiResponse<bool>> ActivateAsync(Guid id);
    Task<ApiResponse<bool>> DeactivateAsync(Guid id);
    Task<ApiResponse<bool>> ResetPasswordAsync(Guid id, AdminResetPasswordDto dto);
    Task<ApiResponse<CompanySummaryDto>> GetSummaryAsync(Guid id);
    Task<ApiResponse<List<CompanySummaryDto>>> GetAllSummariesAsync();
}

public interface IClientService
{
    Task<ApiResponse<ClientResponseDto>> CreateAsync(Guid companyId, CreateClientDto dto);
    Task<ApiResponse<ClientResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<PagedResult<ClientResponseDto>>> GetAllAsync(Guid companyId, int page, int pageSize, string? search = null, string? filter = null);
    Task<ApiResponse<ClientResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateClientDto dto);
    Task<ApiResponse<bool>> ConvertToPermamentAsync(Guid companyId, Guid id, ConvertClientDto dto);
    Task<ApiResponse<bool>> ResetPasswordAsync(Guid companyId, Guid id, ResetClientPasswordDto dto);
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id);
    Task<ApiResponse<ClientStatsDto>> GetStatsAsync(Guid companyId);
    Task<ApiResponse<StatementDto>> GetStatementAsync(Guid companyId, Guid id, StatementFilterDto filter);
    Task<ApiResponse<bool>> ReverseTransactionAsync(Guid companyId, Guid clientId, Guid transactionId, Guid userId, string? reason, bool mayExceedCreditLimit = false);
    Task<ApiResponse<List<ClientLookupDto>>> GetLookupAsync(Guid companyId, string? search = null);
}

public interface IBankAccountService
{
    Task<ApiResponse<BankAccountResponseDto>> CreateAsync(Guid companyId, CreateBankAccountDto dto);
    Task<ApiResponse<BankAccountResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<List<BankAccountResponseDto>>> GetAllAsync(Guid companyId);
    Task<ApiResponse<BankAccountResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateBankAccountDto dto);
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id);
    Task<ApiResponse<BankAccountStatsDto>> GetStatsAsync(Guid companyId);
    Task<ApiResponse<StatementDto>> GetStatementAsync(Guid companyId, Guid id, StatementFilterDto filter);
}

public interface IMpesaAgentService
{
    Task<ApiResponse<MpesaAgentResponseDto>> CreateAsync(Guid companyId, CreateMpesaAgentDto dto);
    Task<ApiResponse<MpesaAgentResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<List<MpesaAgentResponseDto>>> GetAllAsync(Guid companyId);
    Task<ApiResponse<MpesaAgentResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateMpesaAgentDto dto);
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id);
    Task<ApiResponse<MpesaAgentStatsDto>> GetStatsAsync(Guid companyId);
    Task<ApiResponse<StatementDto>> GetStatementAsync(Guid companyId, Guid id, StatementFilterDto filter);
}

public interface ICashAccountService
{
    // NEW: Create cash account with opening balance
    Task<ApiResponse<CashAccountResponseDto>> CreateAsync(Guid companyId, CreateCashAccountDto dto);
    
    // NEW: Get by ID
    Task<ApiResponse<CashAccountResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    
    // NEW: Get by currency
    Task<ApiResponse<CashAccountResponseDto>> GetByCurrencyAsync(Guid companyId, Currency currency);
    
    // Existing
    Task<ApiResponse<List<CashAccountResponseDto>>> GetAllAsync(Guid companyId);
    
    // NEW: Update opening balance
    Task<ApiResponse<CashAccountResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateCashAccountDto dto);
    
    // NEW: Delete
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id);
    
    // Existing
    Task<ApiResponse<CashStatsDto>> GetStatsAsync(Guid companyId);
    Task<ApiResponse<StatementDto>> GetStatementAsync(Guid companyId, Currency currency, StatementFilterDto filter);
}
public interface ITransactionService
{
    /// <param name="ledgerAccounts">True only for the Income and Expense services: they post to income and
    /// expense accounts. The general posting screen may not (a till could gain money "from" an expense).</param>
    /// <param name="mayExceedCreditLimit">True when the manager posts it, or approved it with their PIN: a client may then
    /// go past their credit limit. Otherwise such a posting is refused and <see cref="LastCreditBreach"/> says why.</param>
    Task<ApiResponse<TransactionResponseDto>> CreateAsync(Guid companyId, Guid userId, CreateTransactionDto dto, bool ledgerAccounts = false, bool mayExceedCreditLimit = false);
    /// <summary>The client this request's posting or reversal took (or would have taken) past their credit limit.</summary>
    ClientCreditCheck? LastCreditBreach { get; }
    /// <summary>The last posting or reversal (this request) that left a client owing more than before, under the limit or not.</summary>
    ClientCreditCheck? LastCreditGiven { get; }
    Task<ApiResponse<TransactionResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<PagedResult<TransactionResponseDto>>> GetAllAsync(Guid companyId, int page, int pageSize, ReportFilterDto? filter = null);
    Task<ApiResponse<TransactionResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateTransactionDto dto);
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id, Guid userId, DeleteTransactionDto dto, Guid? clientContext = null, bool mayExceedCreditLimit = false);
    Task<ApiResponse<TransactionSummaryDto>> GetTodaySummaryAsync(Guid companyId);
    Task<ApiResponse<List<TransactionResponseDto>>> GetRecentAsync(Guid companyId, int count = 10);
    /// <summary>Many transactions as response rows, with account names loaded in a few queries (not one per row).</summary>
    Task<List<TransactionResponseDto>> ToResponsesAsync(IReadOnlyCollection<SARIFF.Core.Entities.Transaction> transactions);
}

/// <summary>

/// </summary>
public interface IExpenseService
{
    // Categories
    Task<ApiResponse<ExpenseCategoryResponseDto>> CreateCategoryAsync(Guid companyId, CreateExpenseCategoryDto dto);
    Task<ApiResponse<List<ExpenseCategoryResponseDto>>> GetCategoriesAsync(Guid companyId);
    Task<ApiResponse<ExpenseCategoryResponseDto>> UpdateCategoryAsync(Guid companyId, Guid id, UpdateExpenseCategoryDto dto);
    Task<ApiResponse<bool>> DeleteCategoryAsync(Guid companyId, Guid id);
    
    // Expenses
    Task<ApiResponse<ExpenseResponseDto>> CreateAsync(Guid companyId, Guid userId, CreateExpenseDto dto);
    Task<ApiResponse<ExpenseResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<PagedResult<ExpenseResponseDto>>> GetAllAsync(Guid companyId, int page, int pageSize, ReportFilterDto? filter = null);
    Task<ApiResponse<ExpenseStatsDto>> GetStatsAsync(Guid companyId);
    Task<ApiResponse<ExpenseResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateExpenseDto dto);
    
    // FIXED: DeleteAsync now requires userId for proper audit trail
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id, Guid userId, string? reason = null);
}

public interface IExchangeRateService
{
    Task<ApiResponse<ExchangeRateResponseDto>> SetRateAsync(Guid companyId, Guid userId, SetExchangeRateDto dto);
    Task<ApiResponse<ExchangeRateResponseDto>> GetCurrentRateAsync(Guid companyId, Currency foreignCurrency = Currency.USD);
    Task<ApiResponse<List<ExchangeRateResponseDto>>> GetHistoryAsync(Guid companyId);
    Task<ApiResponse<CurrencyConvertResultDto>> ConvertAsync(Guid companyId, CurrencyConvertDto dto);
}
/// <summary>

/// Handles float management, exchange transactions, daily operations, and reporting
/// </summary>
public interface IExchangeService
{
    // Rate Management
    Task<ApiResponse<ExchangeRateResponseDto>> SetRateAsync(Guid companyId, Guid userId, SetExchangeRateDto dto);
    Task<ApiResponse<ExchangeRateResponseDto>> GetCurrentRateAsync(Guid companyId, Currency foreignCurrency = Currency.USD);
    Task<ApiResponse<CalculationResultDto>> CalculateAsync(Guid companyId, CalculateExchangeDto dto);
    Task<ApiResponse<List<ExchangeRateResponseDto>>> GetRateHistoryAsync(Guid companyId, int days = 30);
    
    // Float Management
    Task<ApiResponse<ExchangeFloatDto>> GetFloatAsync(Guid companyId);
    Task<ApiResponse<ExchangeFloatDto>> FundFloatAsync(Guid companyId, Guid userId, FundFloatDto dto);
    Task<ApiResponse<ExchangeFloatDto>> WithdrawFloatAsync(Guid companyId, Guid userId, WithdrawFloatDto dto);
    Task<ApiResponse<ExchangeFloatDto>> SettleProfitAsync(Guid companyId, Guid userId, SettleProfitDto dto);
    Task<ApiResponse<List<FloatMovementDto>>> GetFloatMovementsAsync(Guid companyId, DateTime? from, DateTime? to, int page = 1, int pageSize = 100);
    
    // Exchange Transactions
    Task<ApiResponse<ExchangeResponseDto>> CreateExchangeAsync(Guid companyId, Guid userId, CreateExchangeDto dto);
    Task<ApiResponse<PagedResult<ExchangeResponseDto>>> GetExchangesAsync(Guid companyId, int page, int pageSize, string? search, ExchangeType? type, DateTime? from, DateTime? to);
    Task<ApiResponse<ExchangeResponseDto>> GetExchangeByIdAsync(Guid companyId, Guid exchangeId);
    Task<ApiResponse<bool>> VoidExchangeAsync(Guid companyId, Guid userId, Guid exchangeId, string reason);
    
    // Daily Operations
    Task<ApiResponse<DailySummaryDto>> GetTodaySummaryAsync(Guid companyId);
    Task<ApiResponse<DailySummaryDto>> RecordOpeningFloatAsync(Guid companyId, Guid userId, OpeningFloatDto dto);
    Task<ApiResponse<DailySummaryDto>> RecordClosingFloatAsync(Guid companyId, Guid userId, ClosingFloatDto dto);
    /// <summary>The manager reopens today after it was closed (S4): its counts are cleared.</summary>
    Task<ApiResponse<DailySummaryDto>> ReopenDayAsync(Guid companyId, Guid userId);
    Task<ApiResponse<List<DailySummaryDto>>> GetDailySummariesAsync(Guid companyId, DateTime from, DateTime to);
    
    // Reports
    Task<ApiResponse<ProfitReportDto>> GetProfitReportAsync(Guid companyId, DateTime from, DateTime to);
    Task<ApiResponse<List<LargeTransactionReportDto>>> GetLargeTransactionsAsync(Guid companyId, DateTime from, DateTime to, decimal threshold);
    Task<ApiResponse<ClientExchangeHistoryDto>> GetClientExchangeHistoryAsync(Guid companyId, Guid clientId);
    Task<ApiResponse<UsdPositionDto>> GetUsdPositionAsync(Guid companyId);
    
    // Alerts
    Task<ApiResponse<List<FloatAlertDto>>> GetAlertsAsync(Guid companyId);
    Task<ApiResponse<bool>> UpdateAlertThresholdsAsync(Guid companyId, decimal lowKes, decimal lowUsd, decimal largeTransaction);

    /// <summary>
    /// One-off fix for exchanges recorded before average-cost profit: buys used to
    /// book (sell − buy) × quantity, so every buy-then-sell was counted twice.
    /// Dry run unless apply is true.
    /// </summary>
    Task<ApiResponse<List<LegacyProfitCorrectionDto>>> CorrectLegacyBuyProfitAsync(Guid? companyId, bool apply);
    Task<ApiResponse<List<AccountExchangeCorrectionDto>>> CorrectAccountExchangesAsync(Guid? companyId, bool apply, Guid userId);
}

public interface IInvoiceService
{
    Task<ApiResponse<InvoiceResponseDto>> CreateAsync(Guid companyId, CreateInvoiceDto dto);
    Task<ApiResponse<InvoiceResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<PagedResult<InvoiceResponseDto>>> GetAllAsync(Guid companyId, int page, int pageSize);
    Task<ApiResponse<InvoiceResponseDto>> UpdateStatusAsync(Guid companyId, Guid id, UpdateInvoiceStatusDto dto);
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id);
    Task<ApiResponse<byte[]>> GeneratePdfAsync(Guid companyId, Guid id);
}

public interface IReconciliationService
{
    // EXISTING
    Task<ApiResponse<ReconciliationResponseDto>> CreateAsync(Guid companyId, CreateReconciliationDto dto);
    Task<ApiResponse<ReconciliationResponseDto>> GetByIdAsync(Guid companyId, Guid id);
    Task<ApiResponse<List<ReconciliationResponseDto>>> GetAllAsync(Guid companyId, AccountType? accountType = null);
    Task<ApiResponse<ReconciliationResponseDto>> CompleteAsync(Guid companyId, Guid id, Guid userId, CompleteReconciliationDto dto);
    Task<ApiResponse<decimal>> GetExpectedBalanceAsync(Guid companyId, AccountType accountType, Guid accountId);
    
    // NEW: Transaction-level reconciliation
    Task<ApiResponse<List<AccountReconciliationSummaryDto>>> GetAccountsWithStatsAsync(Guid companyId);
    Task<ApiResponse<PagedResult<TransactionReconciliationDto>>> GetAccountTransactionsAsync(
        Guid companyId, AccountType accountType, Guid accountId, ReconciliationFilterDto? filter, int page = 1, int pageSize = 50);
    Task<ApiResponse<AccountReconciliationBalanceDto>> GetAccountBalanceSummaryAsync(Guid companyId, AccountType accountType, Guid accountId);
    Task<ApiResponse<TransactionReconciliationDto>> ReconcileTransactionAsync(Guid companyId, Guid transactionId, Guid userId, ReconcileTransactionDto dto);
    Task<ApiResponse<int>> BulkReconcileAsync(Guid companyId, Guid userId, BulkReconcileDto dto);
}

public interface IReportService
{
    Task<ApiResponse<DailyReportDto>> GetDailyReportAsync(Guid companyId, DateTime date);
    Task<ApiResponse<PagedResult<TransactionResponseDto>>> GetTransactionReportAsync(Guid companyId, ReportFilterDto filter, int page, int pageSize);
    Task<ApiResponse<ClientBalanceReportDto>> GetClientBalanceReportAsync(Guid companyId, string? balanceType = null);
    Task<ApiResponse<AccountSummaryReportDto>> GetAccountSummaryReportAsync(Guid companyId);
    Task<ApiResponse<byte[]>> ExportToPdfAsync(Guid companyId, string reportType, ReportFilterDto filter);
    Task<ApiResponse<byte[]>> ExportToExcelAsync(Guid companyId, string reportType, ReportFilterDto filter);
}

public interface IDashboardService
{
    Task<ApiResponse<DashboardStatsDto>> GetOfficeUserDashboardAsync(Guid companyId);
    Task<ApiResponse<SuperAdminDashboardDto>> GetSuperAdminDashboardAsync();
    // Currencies this company actually uses (derived from real activity), so
    // frontends never show empty columns for currencies nobody transacts in.
    Task<ApiResponse<CompanyCurrenciesDto>> GetCompanyCurrenciesAsync(Guid companyId);
}

public interface INotificationService
{
    Task<bool> SendTransactionNotificationAsync(Guid companyId, Guid clientId, TransactionResponseDto transaction);
    Task<bool> SendOtpAsync(string phoneNumber, string code);
    Task<bool> SendWelcomeMessageAsync(Guid companyId, string phoneNumber, string companyName);
    Task<bool> SendLoginAlertAsync(string phoneNumber, string userName, string ipAddress, DateTime loginTime);
    Task<bool> SendSystemErrorAlertAsync(string message, string details);
    
    // NEW: Send credentials to newly created office user (company)
    Task<bool> SendOfficeUserCredentialsAsync(Guid companyId, string phoneNumber, string companyName, string code, string password, string websiteUrl);
    
    // NEW: Send credentials to newly created permanent client
    Task<bool> SendClientCredentialsAsync(Guid companyId, Guid clientId, string phoneNumber, string fullName, string code, string password, string companyName, string websiteUrl);
    
    // NEW: Send transaction processed notification to permanent client
    
    // NEW: Send reversal notification to permanent client  
    Task<bool> SendReversalNotificationAsync(Guid companyId, Guid clientId, string phoneNumber, string clientName, string companyName, string originalCode, string reversalCode, decimal amount, string currency, string reason);
    
    // Balance alert notifications for office users
    Task NotifyCompanyAsync(Guid companyId, string title, string body, Dictionary<string, string>? data = null);
    Task CreateClientAlertAsync(Guid companyId, Guid clientId, string type, string title, string body, Guid? relatedTransactionId = null);
}

public interface IAuditService
{
    Task LogAsync(Guid? companyId, Guid? userId, UserRole? role, AuditAction action, string entityType, Guid? entityId, object? oldValues, object? newValues, string? ipAddress, string? userAgent);
    Task<ApiResponse<PagedResult<AdminAuditLogDto>>> GetAuditLogsAsync(int page, int pageSize, Guid? companyId = null);
    Task<ApiResponse<PagedResult<AdminLoginHistoryDto>>> GetLoginHistoryAsync(int page, int pageSize, Guid? companyId = null);
}

public interface ISystemLogService
{
    // Core logging methods
    Task LogErrorAsync(string source, string message, string? stackTrace = null, 
        Guid? companyId = null, Guid? userId = null, string? ipAddress = null, string? requestPath = null);
    Task LogCriticalAsync(string source, string message, string? stackTrace = null,
        Guid? companyId = null, Guid? userId = null);
    Task LogWarningAsync(string source, string message, Guid? companyId = null, Guid? userId = null);
    Task LogInfoAsync(string source, string message, Guid? companyId = null, Guid? userId = null);
    
    // Transaction-specific logging
    Task LogTransactionErrorAsync(Guid companyId, string transactionCode, string errorMessage, 
        string? details = null, Guid? userId = null);
    Task LogTransactionWarningAsync(Guid companyId, string transactionCode, string warningMessage, Guid? userId = null);
    Task LogTransactionSuccessAsync(Guid companyId, string transactionCode, decimal amount, 
        string currency, string transactionType, Guid? userId = null);
    
    // Auth logging
    Task LogLoginFailureAsync(string code, string reason, string ipAddress, Guid? companyId = null);
    Task LogLoginSuccessAsync(string code, string role, string ipAddress, Guid? companyId = null, Guid? userId = null);
    Task LogAccountLockedAsync(string code, int failedAttempts, string ipAddress, Guid? companyId = null);
    
    // Business operation logging
    Task LogReconciliationErrorAsync(Guid companyId, string errorMessage, string? details = null);
    Task LogClientErrorAsync(Guid companyId, string clientCode, string errorMessage, Guid? userId = null);
    Task LogAccountErrorAsync(Guid companyId, string accountType, string accountName, string errorMessage);
    Task LogInvoiceErrorAsync(Guid companyId, string invoiceNumber, string errorMessage);
    Task LogExpenseErrorAsync(Guid companyId, string errorMessage, Guid? userId = null);
    Task LogCompanyErrorAsync(Guid companyId, string errorMessage);
    
    // Security logging
    Task LogSecurityAlertAsync(string alertType, string message, string? ipAddress = null, 
        Guid? companyId = null, Guid? userId = null);
    Task LogSuspiciousActivityAsync(string activity, string ipAddress, Guid? companyId = null);
    
    // API logging
    Task LogApiErrorAsync(string endpoint, string method, string errorMessage, 
        string? stackTrace = null, string? ipAddress = null, Guid? companyId = null, Guid? userId = null);
    
    // Query methods
    Task<ApiResponse<PagedResult<SystemLogResponseDto>>> GetLogsAsync(int page, int pageSize, string? level = null, bool includeResolved = false);
    /// <summary>Mark one log entry resolved — and, with similar = true, every unresolved entry with the
    /// same level, source and message (the same bug). Returns how many entries were marked.</summary>
    Task<ApiResponse<int>> ResolveAsync(Guid logId, Guid? resolvedByUserId, bool similar = true);
    Task<int> GetErrorCountLast24HoursAsync(Guid? companyId = null);
    Task<List<SystemLogResponseDto>> GetRecentErrorsAsync(int count = 10, Guid? companyId = null);
}
public interface ISuperAdminService
{
    // Dashboard
    Task<ApiResponse<SuperAdminDashboardExtendedDto>> GetDashboardAsync();
    
    // Companies
    Task<ApiResponse<PagedResult<CompanyStatsDto>>> GetAllCompaniesWithStatsAsync(
        int page, int pageSize, string? search = null, string? status = null, Currency? baseCurrency = null);
    Task<ApiResponse<CompanyDetailDto>> GetCompanyDetailAsync(Guid companyId);
    Task<ApiResponse<CompanyDetailDto>> SetBaseCurrencyAsync(Guid companyId, SetBaseCurrencyDto dto);
    Task<ApiResponse<bool>> UpdateSubscriptionAsync(Guid companyId, UpdateSubscriptionDto dto);
    Task<ApiResponse<bool>> SuspendCompanyAsync(Guid companyId, SuspendCompanyDto dto);
    Task<ApiResponse<bool>> ActivateCompanyAsync(Guid companyId);
    Task<ApiResponse<bool>> ResetOfficeUserPasswordAsync(Guid companyId, AdminResetPasswordDto dto);
    
    // System Health
    Task<ApiResponse<SystemHealthDto>> GetSystemHealthAsync();
    
    // Security
    Task<ApiResponse<SecurityOverviewDto>> GetSecurityOverviewAsync();
    Task<ApiResponse<PagedResult<SecurityAlertDto>>> GetSecurityAlertsAsync(int page, int pageSize, bool? resolved = null);
    Task<ApiResponse<bool>> ResolveSecurityAlertAsync(Guid alertId, ResolveAlertDto dto);
    Task<ApiResponse<bool>> BlockIPAsync(BlockIPDto dto);
    Task<ApiResponse<bool>> UnblockIPAsync(Guid id);
    Task<ApiResponse<List<IPWhitelistDto>>> GetIPWhitelistAsync();
    Task<ApiResponse<bool>> AddIPToWhitelistAsync(AddIPWhitelistDto dto, Guid addedByUserId);
    Task<ApiResponse<bool>> RemoveIPFromWhitelistAsync(Guid id);
    
    // Financial
    Task<ApiResponse<FinancialOverviewDto>> GetFinancialOverviewAsync();
    Task<ApiResponse<PagedResult<PaymentHistoryDto>>> GetPaymentHistoryAsync(int page, int pageSize, Guid? companyId = null);
    Task<ApiResponse<PaymentHistoryDto>> RecordPaymentAsync(RecordPaymentDto dto);
    
    // Analytics
    Task<ApiResponse<AnalyticsOverviewDto>> GetAnalyticsOverviewAsync(DateTime? startDate = null, DateTime? endDate = null);
    
    // Audit Logs (extended)
    Task<ApiResponse<PagedResult<AdminAuditLogDto>>> GetAuditLogsExtendedAsync(
        int page, int pageSize, AuditLogFilterDto? filter = null);
    Task<ApiResponse<byte[]>> ExportAuditLogsAsync(AuditLogFilterDto? filter = null);
}
/// <summary>
/// Push notifications via Expo. Implementations must be fail-safe (never throw).
/// </summary>
public interface IPushNotificationService
{
    Task SendToUserAsync(Guid userId, string title, string body, Dictionary<string, string>? data = null);
    Task SendToTokensAsync(IEnumerable<string> tokens, string title, string body, Dictionary<string, string>? data = null);
}
/// <summary>
/// Phone login above the per-bureau client accounts. See the spec
/// "One login, several bureaus": money never crosses bureaus, no bureau learns
/// about another, and linking needs the phone (SMS) plus that bureau's code + password.
/// </summary>
public interface IClientIdentityService
{
    Task<ApiResponse<bool>> RequestCodeAsync(IdentityRequestCodeDto dto);
    Task<ApiResponse<IdentityTokenDto>> VerifyCodeAsync(IdentityVerifyCodeDto dto, string ipAddress, string? userAgent);
    Task<ApiResponse<IdentityTokenDto>> DeviceLoginAsync(IdentityDeviceLoginDto dto, string ipAddress, string? userAgent);
    Task<ApiResponse<List<IdentityBureauDto>>> GetBureausAsync(Guid identityId);
    Task<ApiResponse<IdentityBureauDto>> LinkAsync(Guid identityId, IdentityLinkDto dto, string ipAddress, string? userAgent);
    Task<ApiResponse<TokenResponseDto>> SelectAsync(Guid identityId, Guid companyId, string ipAddress, string? userAgent);
    Task<ApiResponse<bool>> UnlinkAsync(Guid identityId, Guid companyId);
    Task<ApiResponse<bool>> SignOutEverywhereAsync(Guid identityId);
    /// <summary>Office side: cut a client's phone-login link (lost phone). Reveals nothing else.</summary>
    Task<ApiResponse<bool>> OfficeUnlinkAsync(Guid companyId, Guid clientId);
    /// <summary>Remove trusted devices after a password change at any linked bureau.</summary>
    Task ForgetDevicesForClientAsync(Guid clientId);
}

/// <summary>The bureau's own income accounts, income received into them, statements and the summary.</summary>
public interface IIncomeService
{
    Task<ApiResponse<List<IncomeAccountResponseDto>>> GetAccountsAsync(Guid companyId);
    Task<ApiResponse<IncomeAccountResponseDto>> CreateAccountAsync(Guid companyId, CreateIncomeAccountDto dto);
    Task<ApiResponse<IncomeAccountResponseDto>> UpdateAccountAsync(Guid companyId, Guid id, UpdateIncomeAccountDto dto);
    Task<ApiResponse<bool>> DeleteAccountAsync(Guid companyId, Guid id);
    Task<ApiResponse<TransactionResponseDto>> RecordAsync(Guid companyId, Guid userId, RecordIncomeDto dto);
    Task<ApiResponse<IncomeSummaryDto>> SummaryAsync(Guid companyId, DateTime? from, DateTime? to);
    Task<ApiResponse<IncomeStatementDto>> StatementAsync(Guid companyId, Guid accountId, DateTime? from, DateTime? to);
}

/// <summary>Cashiers: their own logins under a bureau, seats the super admin sets, and the manager's audit.</summary>
public interface IStaffService
{
    Task<ApiResponse<StaffOverviewDto>> OverviewAsync(Guid companyId);
    Task<ApiResponse<StaffMemberDto>> CreateAsync(Guid companyId, CreateStaffDto dto);
    Task<ApiResponse<StaffMemberDto>> UpdateAsync(Guid companyId, Guid staffId, UpdateStaffDto dto);
    Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid staffId);
    /// <summary>The signed-in manager or cashier changes their own password (current password required).</summary>
    Task<ApiResponse<bool>> ChangeOwnPasswordAsync(Guid companyId, Guid userId, bool isCashier, ChangePasswordDto dto);
    Task<ApiResponse<StaffAuditPageDto>> AuditAsync(Guid companyId, Guid? userId, DateTime? from, DateTime? to, string? entityType, int page, int pageSize);
    Task<ApiResponse<List<CashierSeatUsageDto>>> SeatUsageAsync();
    Task<ApiResponse<CashierSeatUsageDto>> SetSeatsAsync(Guid companyId, int seats);
    /// <summary>The most cashiers active at any one time between from and to (UTC).</summary>
    Task<int> PeakActiveAsync(Guid companyId, DateTime fromUtc, DateTime toUtc);
}
