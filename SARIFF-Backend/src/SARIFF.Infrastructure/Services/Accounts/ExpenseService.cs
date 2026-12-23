using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

public class ExpenseService : IExpenseService
{
    private readonly AppDbContext _context;
    private readonly ISystemLogService _systemLog;

    public ExpenseService(AppDbContext context, ISystemLogService systemLog)
    {
        _context = context;
        _systemLog = systemLog;
    }

    public async Task<ApiResponse<ExpenseCategoryResponseDto>> CreateCategoryAsync(Guid companyId, CreateExpenseCategoryDto dto)
    {
        var problem = await CategoryProblemAsync(companyId, null, dto.Name, dto.Description);
        if (problem != null)
            return new ApiResponse<ExpenseCategoryResponseDto>(false, problem, null);

        var category = new ExpenseCategory
        {
            CompanyId = companyId,
            Name = dto.Name.Trim(),
            Description = dto.Description,
            IsActive = true
        };
        
        _context.ExpenseCategories.Add(category);
        await _context.SaveChangesAsync();

        return new ApiResponse<ExpenseCategoryResponseDto>(true, "Category created",
            new ExpenseCategoryResponseDto(category.Id, category.Name, category.Description, category.IsActive, 0, 0, 0));
    }

    public async Task<ApiResponse<List<ExpenseCategoryResponseDto>>> GetCategoriesAsync(Guid companyId)
    {
        var categories = await _context.ExpenseCategories
            .Where(c => c.CompanyId == companyId && !c.IsDeleted)
            .ToListAsync();
            
        var expenses = await _context.Expenses.AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted)
            .ToListAsync();

        var result = categories.Select(c => new ExpenseCategoryResponseDto(
            c.Id, c.Name, c.Description, c.IsActive,
            expenses.Where(e => e.CategoryId == c.Id && e.Currency == Currency.KES).Sum(e => e.Amount),
            expenses.Where(e => e.CategoryId == c.Id && e.Currency == Currency.USD).Sum(e => e.Amount),
            expenses.Count(e => e.CategoryId == c.Id),
            expenses.Where(e => e.CategoryId == c.Id)
                .GroupBy(e => e.Currency).OrderBy(g => g.Key)
                .Select(g => new CurrencyAmountDto(g.Key, CurrencyInfo.Code(g.Key), g.Sum(e => e.Amount)))
                .ToList())).ToList();

        return new ApiResponse<List<ExpenseCategoryResponseDto>>(true, "Success", result);
    }

    public async Task<ApiResponse<ExpenseCategoryResponseDto>> UpdateCategoryAsync(Guid companyId, Guid id, UpdateExpenseCategoryDto dto)
    {
        var category = await _context.ExpenseCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId && !c.IsDeleted);
            
        if (category == null) 
            return new ApiResponse<ExpenseCategoryResponseDto>(false, "Category not found", null);

        // Rename and description had no checks: blank, too long, or another category's name.
        // (The duplicate check runs only on a real rename, so switching an old look-alike
        // category off or editing its description still works.)
        var renamed = dto.Name != null && !string.Equals(dto.Name.Trim(), category.Name, StringComparison.OrdinalIgnoreCase);
        var problem = await CategoryProblemAsync(companyId, category.Id, dto.Name ?? category.Name, dto.Description, checkDuplicate: renamed);
        if (problem != null)
            return new ApiResponse<ExpenseCategoryResponseDto>(false, problem, null);
        if (dto.Name != null) category.Name = dto.Name.Trim();
        if (dto.Description != null) category.Description = dto.Description;
        if (dto.IsActive.HasValue) category.IsActive = dto.IsActive.Value;
        category.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        
        return new ApiResponse<ExpenseCategoryResponseDto>(true, "Category updated",
            new ExpenseCategoryResponseDto(category.Id, category.Name, category.Description, category.IsActive, 0, 0, 0));
    }

    /// <summary>Null when the name and description are fine. Names are unique ignoring case ("Rent" = "rent").</summary>
    private async Task<string?> CategoryProblemAsync(Guid companyId, Guid? self, string? name, string? description, bool checkDuplicate = true)
    {
        var nameCheck = ValidationHelper.ValidateLabel(name, "Category name", 100);   // the column holds 100
        if (!nameCheck.IsValid) return nameCheck.Error;
        var descCheck = ValidationHelper.ValidateText(description, "Description", 500);
        if (!descCheck.IsValid) return descCheck.Error;
        var lower = name!.Trim().ToLower();
        if (checkDuplicate && await _context.ExpenseCategories.AnyAsync(c => c.CompanyId == companyId && c.Id != self && !c.IsDeleted && c.Name.ToLower() == lower))
            return "Category already exists";
        return null;
    }

    public async Task<ApiResponse<bool>> DeleteCategoryAsync(Guid companyId, Guid id)
    {
        var category = await _context.ExpenseCategories
            .FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId && !c.IsDeleted);
            
        if (category == null) 
            return new ApiResponse<bool>(false, "Category not found", false);

        // Check for existing expenses
        var hasExpenses = await _context.Expenses
            .AnyAsync(e => e.CategoryId == id && e.CompanyId == companyId && !e.IsDeleted);
            
        if (hasExpenses)
            return new ApiResponse<bool>(false, "Cannot delete category with existing expenses", false);

        category.IsDeleted = true;
        category.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        
        return new ApiResponse<bool>(true, "Category deleted", true);
    }

    /// <summary>
    /// FIXED: Create expense with proper transaction tracking
    /// </summary>
    /// <summary>Two expenses paid from one till at the same moment both save: the paying account is
    /// locked, and a clash is tried again, as for postings (S3, 23 Dec 2026: 22 of 24 were refused).</summary>
    public Task<ApiResponse<ExpenseResponseDto>> CreateAsync(Guid companyId, Guid userId, CreateExpenseDto dto)
        => ConflictRetry.RunAsync(_context, () => CreateOnceAsync(companyId, userId, dto));

    /// <summary>The paying account's row, for the rest of the transaction (a till is found by its currency).</summary>
    private async Task LockPayingAccountAsync(Guid companyId, AccountType type, Guid accountId, Currency currency)
    {
        if (type == AccountType.Cash)
            accountId = await _context.CashAccounts.AsNoTracking()
                .Where(c => c.CompanyId == companyId && c.Currency == currency && !c.IsDeleted).Select(c => c.Id).FirstOrDefaultAsync();
        await BalanceLock.LockAsync(_context, (type, accountId));
    }

    private async Task<ApiResponse<ExpenseResponseDto>> CreateOnceAsync(Guid companyId, Guid userId, CreateExpenseDto dto)
    {
        if (await DayLock.RefusalAsync(_context, companyId, dto.ExpenseDate) is { } dayClosed) return new ApiResponse<ExpenseResponseDto>(false, dayClosed, null);
        // Input validation
        var validationError = ValidationHelper.FirstError(
            ValidationHelper.ValidateAmount(dto.Amount, dto.Currency, "Expense amount"),
            ValidationHelper.ValidateText(dto.Description, "Description", 500, required: true),
            ValidationHelper.ValidateText(dto.VendorPayee, "Vendor/Payee", 255),
            ValidationHelper.ValidateText(dto.Reference, "Reference", 50)
        );
        if (validationError != null)
            return new ApiResponse<ExpenseResponseDto>(false, validationError, null);
        if (!Enum.IsDefined(dto.PaymentMethod))
            return new ApiResponse<ExpenseResponseDto>(false, "Unknown payment method", null);
        // Same rule as any transaction (an expense writes one, F1): the manager may back-date, a
        // cashier enters today only, nobody dates after today; before 2000 is a typo. A missing
        // date used to be saved as year 1.
        if (dto.ExpenseDate < new DateTime(2000, 1, 1))
            return new ApiResponse<ExpenseResponseDto>(false, "That expense date is too far in the past", null);
        if (await EntryDate.RefusalAsync(_context, companyId, userId, dto.ExpenseDate) is { } badDate)
            return new ApiResponse<ExpenseResponseDto>(false, badDate, null);

        using var dbTransaction = await _context.Database.BeginTransactionAsync();
        
        try
        {
            await LockPayingAccountAsync(companyId, dto.PaymentAccountType, dto.PaymentAccountId, dto.Currency);
            var code = await CodeGenerator.GenerateExpenseCodeAsync(_context, companyId);
            var expenseDate = DateTime.SpecifyKind(dto.ExpenseDate, DateTimeKind.Utc);

            // Get category name
            var category = await _context.ExpenseCategories.FindAsync(dto.CategoryId);
            if (category == null || category.CompanyId != companyId)
                return new ApiResponse<ExpenseResponseDto>(false, "Invalid category", null);
            if (!category.IsActive)
                return new ApiResponse<ExpenseResponseDto>(false, $"Expense category {category.Name} is switched off.", null);
            // A switched-off bank account or wallet pays nothing new.
            if (dto.PaymentAccountType != AccountType.Cash &&
                await AccountActivity.SwitchedOffAsync(_context, companyId, dto.PaymentAccountType, dto.PaymentAccountId) is { } off)
                return new ApiResponse<ExpenseResponseDto>(false, off, null);

            var categoryName = category.Name;

            // Get payment account and validate
            decimal balanceBefore = 0;
            Guid paymentAccountId = dto.PaymentAccountId;
            // The balance is lowered only once every check has passed (L9 below can still refuse;
            // a lowered but unsaved balance could otherwise be saved by a later write).
            Action payOut;

            switch (dto.PaymentAccountType)
            {
                case AccountType.Cash:
                    var cash = await _context.CashAccounts.FirstOrDefaultAsync(c =>
                        c.CompanyId == companyId && c.Currency == dto.Currency && !c.IsDeleted);
                    if (cash == null)
                        return new ApiResponse<ExpenseResponseDto>(false, $"No cash account found for {dto.Currency}", null);
                    // The till chosen must be the one paying (it was looked up by currency only, so
                    // "Cash USD" with the currency left at KES quietly paid from the shilling till).
                    if (dto.PaymentAccountId != Guid.Empty && dto.PaymentAccountId != cash.Id)
                        return new ApiResponse<ExpenseResponseDto>(false,
                            $"That cash till doesn't hold {dto.Currency}. Choose the {dto.Currency} till or change the currency.", null);
                    balanceBefore = cash.Balance;
                    paymentAccountId = cash.Id;
                    
                    // Check sufficient balance
                    if (cash.Balance < dto.Amount)
                        return new ApiResponse<ExpenseResponseDto>(false, 
                            $"Insufficient balance. Available: {dto.Currency} {cash.Balance:N2}", null);
                    
                    payOut = () => cash.Balance -= dto.Amount;
                    break;

                case AccountType.Bank:
                    var bank = await _context.BankAccounts.FirstOrDefaultAsync(b =>
                        b.Id == dto.PaymentAccountId && b.CompanyId == companyId && !b.IsDeleted);
                    if (bank == null)
                        return new ApiResponse<ExpenseResponseDto>(false, "Bank account not found", null);
                    if (bank.Currency != dto.Currency)
                        return new ApiResponse<ExpenseResponseDto>(false, "Currency mismatch with bank account", null);
                    balanceBefore = bank.Balance;
                    
                    if (bank.Balance < dto.Amount)
                        return new ApiResponse<ExpenseResponseDto>(false, 
                            $"Insufficient balance. Available: {dto.Currency} {bank.Balance:N2}", null);
                    
                    payOut = () => bank.Balance -= dto.Amount;
                    break;

                case AccountType.Mpesa:
                    var mpesa = await _context.MpesaAgents.FirstOrDefaultAsync(m =>
                        m.Id == dto.PaymentAccountId && m.CompanyId == companyId && !m.IsDeleted);
                    if (mpesa == null)
                        return new ApiResponse<ExpenseResponseDto>(false, "Mobile money agent not found", null);
                    var mobileCurrency = MobileMoney.CurrencyOf(mpesa, await _context.BaseCurrencyAsync(companyId));
                    if (dto.Currency != mobileCurrency)
                        return new ApiResponse<ExpenseResponseDto>(false, $"{mpesa.AgentName} holds {mobileCurrency}, not {dto.Currency}", null);
                    balanceBefore = mpesa.Balance;
                    
                    if (mpesa.Balance < dto.Amount)
                        return new ApiResponse<ExpenseResponseDto>(false, 
                            $"Insufficient balance. Available: {mobileCurrency} {mpesa.Balance:N2}", null);
                    
                    payOut = () => mpesa.Balance -= dto.Amount;
                    break;

                default:
                    return new ApiResponse<ExpenseResponseDto>(false, "Invalid payment account type", null);
            }

            // L9: a back-dated expense must not leave the till, bank or wallet below zero on any day since.
            if (await BackdatedBalance.ShortfallAsync(_context, companyId, dto.PaymentAccountType, paymentAccountId,
                    dto.Currency, balanceBefore, -dto.Amount, expenseDate) is { } pastShort)
                return new ApiResponse<ExpenseResponseDto>(false, pastShort, null);
            payOut();

            decimal balanceAfter = balanceBefore - dto.Amount;

            // Create transaction code
            var txnCode = await CodeGenerator.GenerateTransactionCodeAsync(_context, companyId);

            // Create transaction record (Credit = money going OUT of payment account)
            var transaction = new Transaction
            {
                CompanyId = companyId,
                Code = txnCode,
                Reference = $"EXP-{code}",
                TransactionType = TransactionType.Credit, // Credit = money out
                TransactionDate = expenseDate,
                Description = ValidationHelper.Fit($"Expense: {categoryName} - {dto.Description}", 500),   // the column holds 500
                Notes = $"Vendor: {dto.VendorPayee ?? "N/A"} | Expense Code: {code}",
                Currency = dto.Currency,
                Amount = dto.Amount,
                // Source = Payment Account (where money comes FROM)
                SourceAccountType = dto.PaymentAccountType,
                SourceAccountId = paymentAccountId,
                SourceBalanceBefore = balanceBefore,
                SourceBalanceAfter = balanceAfter,
                // FIX #2: Dest = Expense category (proper double-entry, NOT same as source)
                DestAccountType = AccountType.Expense,
                DestAccountId = dto.CategoryId, // Expense category is the logical destination
                DestBalanceBefore = 0,
                DestBalanceAfter = dto.Amount,
                CreatedByUserId = userId,
                ReconciliationStatus = ReconciliationStatus.Pending
            };

            _context.Transactions.Add(transaction);

            // Create expense record
            var expense = new Expense
            {
                CompanyId = companyId,
                Code = code,
                CategoryId = dto.CategoryId,
                Description = dto.Description,
                VendorPayee = dto.VendorPayee,
                Amount = dto.Amount,
                Currency = dto.Currency,
                PaymentMethod = dto.PaymentMethod,
                PaymentAccountType = dto.PaymentAccountType,
                PaymentAccountId = paymentAccountId,
                Reference = dto.Reference,
                ExpenseDate = expenseDate,
                CreatedByUserId = userId,
                TransactionId = transaction.Id // Link to transaction
            };

            _context.Expenses.Add(expense);
            await _context.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            return new ApiResponse<ExpenseResponseDto>(true, "Expense recorded successfully", new ExpenseResponseDto(
                expense.Id, expense.Code, expense.CategoryId, categoryName, expense.Description, expense.VendorPayee,
                expense.Amount, expense.Currency, expense.PaymentMethod, dto.PaymentAccountType.ToString(),
                expense.Reference, expense.ExpenseDate, expense.CreatedAt));
        }
        catch (Exception ex)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            if (ex is DbUpdateConcurrencyException || await CodeGenerator.HealAsync(_context, companyId, ex))
                return new ApiResponse<ExpenseResponseDto>(false, ConflictRetry.Message, null);
            await _systemLog.LogExpenseErrorAsync(companyId, $"Failed to create expense: {ex.Message}", userId);
            return new ApiResponse<ExpenseResponseDto>(false, "Failed to create expense. Please try again.", null);
        }
    }

    public async Task<ApiResponse<ExpenseResponseDto>> GetByIdAsync(Guid companyId, Guid id)
    {
        var expense = await _context.Expenses
            .FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == companyId && !e.IsDeleted);
            
        if (expense == null) 
            return new ApiResponse<ExpenseResponseDto>(false, "Expense not found", null);

        var category = await _context.ExpenseCategories.FindAsync(expense.CategoryId);
        
        return new ApiResponse<ExpenseResponseDto>(true, "Success", new ExpenseResponseDto(
            expense.Id, expense.Code, expense.CategoryId, category?.Name ?? "Unknown", expense.Description,
            expense.VendorPayee, expense.Amount, expense.Currency, expense.PaymentMethod, 
            expense.PaymentAccountType.ToString(), expense.Reference, expense.ExpenseDate, expense.CreatedAt));
    }

    public async Task<ApiResponse<PagedResult<ExpenseResponseDto>>> GetAllAsync(Guid companyId, int page, int pageSize, ReportFilterDto? filter = null)
    {
        page = Math.Max(1, page);              // page 0 was a negative OFFSET (a server error on PostgreSQL)
        pageSize = Math.Clamp(pageSize, 1, 500);
        var query = _context.Expenses.Where(e => e.CompanyId == companyId && !e.IsDeleted);
        
        // Expense dates are calendar dates: compare whole days, end day included.
        if (filter?.StartDate is { } startDate) { var from = startDate.Date; query = query.Where(e => e.ExpenseDate >= from); }
        if (filter?.EndDate is { } endDate) { var toEx = endDate.Date.AddDays(1); query = query.Where(e => e.ExpenseDate < toEx); }
        if (filter?.Currency is { } currency) query = query.Where(e => e.Currency == currency);

        var totalCount = await query.CountAsync();
        var expenses = await query
            .OrderByDescending(e => e.ExpenseDate)
            .ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
            
        var categories = await _context.ExpenseCategories
            .Where(c => c.CompanyId == companyId)
            .ToDictionaryAsync(c => c.Id, c => c.Name);

        var items = expenses.Select(e => new ExpenseResponseDto(
            e.Id, e.Code, e.CategoryId, categories.GetValueOrDefault(e.CategoryId, "Unknown"), e.Description,
            e.VendorPayee, e.Amount, e.Currency, e.PaymentMethod, e.PaymentAccountType.ToString(), 
            e.Reference, e.ExpenseDate, e.CreatedAt)).ToList();

        return new ApiResponse<PagedResult<ExpenseResponseDto>>(true, "Success",
            new PagedResult<ExpenseResponseDto>(items, totalCount, page, pageSize));
    }

    public async Task<ApiResponse<ExpenseStatsDto>> GetStatsAsync(Guid companyId)
    {
        // L12: summed in the database per currency, instead of loading every expense ever made.
        // An expense date is a calendar day stored at midnight, so "this month" is the bureau's
        // month as those days are written.
        var today = BureauClock.TodayLocal;
        var monthStart = DateTime.SpecifyKind(new DateTime(today.Year, today.Month, 1), DateTimeKind.Utc);
        var nextMonth = monthStart.AddMonths(1);
        var totals = await _context.Expenses.AsNoTracking()
            .Where(e => e.CompanyId == companyId && !e.IsDeleted)
            .GroupBy(e => e.Currency)
            .Select(g => new
            {
                Currency = g.Key,
                All = g.Sum(e => e.Amount),
                Month = g.Sum(e => e.ExpenseDate >= monthStart && e.ExpenseDate < nextMonth ? e.Amount : 0m),
            })
            .ToListAsync();

        var categories = await _context.ExpenseCategories
            .CountAsync(c => c.CompanyId == companyId && c.IsActive && !c.IsDeleted);

        var kes = totals.FirstOrDefault(t => t.Currency == Currency.KES);
        var usd = totals.FirstOrDefault(t => t.Currency == Currency.USD);
        return new ApiResponse<ExpenseStatsDto>(true, "Success", new ExpenseStatsDto(
            kes?.All ?? 0,
            usd?.All ?? 0,
            kes?.Month ?? 0,
            usd?.Month ?? 0,
            categories,
            totals.OrderBy(t => t.Currency)
                .Select(t => new CurrencyExpenseTotalsDto(t.Currency, CurrencyInfo.Code(t.Currency), t.All, t.Month))
                .ToList()));
    }

    /// <summary>
    /// FIXED: Update expense with proper transaction handling
    /// Note: Only description, vendor, and reference can be updated
    /// Amount changes require delete + recreate for proper audit trail
    /// </summary>
    public async Task<ApiResponse<ExpenseResponseDto>> UpdateAsync(Guid companyId, Guid id, UpdateExpenseDto dto)
    {
        var expense = await _context.Expenses
            .FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == companyId && !e.IsDeleted);

        if (expense == null)
            return new ApiResponse<ExpenseResponseDto>(false, "Expense not found", null);

        // SECURITY: Do not allow amount changes through update
        // Amount changes would corrupt the transaction chain
        // User must delete and recreate expense for amount changes
        if (dto.Amount.HasValue && dto.Amount.Value != expense.Amount)
        {
            return new ApiResponse<ExpenseResponseDto>(false, 
                "Amount cannot be changed. Please delete and recreate the expense for amount changes.", null);
        }

        // The same limits as recording it (none were checked here).
        var validationError = ValidationHelper.FirstError(
            ValidationHelper.ValidateText(dto.Description, "Description", 500, required: dto.Description != null),
            ValidationHelper.ValidateText(dto.VendorPayee, "Vendor/Payee", 255),
            ValidationHelper.ValidateText(dto.Reference, "Reference", 50));
        if (validationError != null)
            return new ApiResponse<ExpenseResponseDto>(false, validationError, null);

        // Update allowed fields only
        if (dto.Description != null) expense.Description = dto.Description;
        if (dto.VendorPayee != null) expense.VendorPayee = dto.VendorPayee;
        if (dto.Reference != null) expense.Reference = dto.Reference;
        expense.UpdatedAt = DateTime.UtcNow;

        // Update linked transaction description
        if (expense.TransactionId.HasValue)
        {
            var transaction = await _context.Transactions.FindAsync(expense.TransactionId.Value);
            if (transaction != null)
            {
                var category = await _context.ExpenseCategories.FindAsync(expense.CategoryId);
                transaction.Description = ValidationHelper.Fit($"Expense: {category?.Name ?? "Unknown"} - {expense.Description}", 500);
                transaction.Notes = $"Vendor: {expense.VendorPayee ?? "N/A"} | Expense Code: {expense.Code}";
                transaction.UpdatedAt = DateTime.UtcNow;
            }
        }

        await _context.SaveChangesAsync();

        var cat = await _context.ExpenseCategories.FindAsync(expense.CategoryId);
        return new ApiResponse<ExpenseResponseDto>(true, "Expense updated", new ExpenseResponseDto(
            expense.Id, expense.Code, expense.CategoryId, cat?.Name ?? "Unknown", expense.Description,
            expense.VendorPayee, expense.Amount, expense.Currency, expense.PaymentMethod, 
            expense.PaymentAccountType.ToString(), expense.Reference, expense.ExpenseDate, expense.CreatedAt));
    }

    /// <summary>
    /// FIXED: Delete expense using proper accounting reversal
    /// Creates a reversal transaction instead of just restoring balance
    /// </summary>
    public Task<ApiResponse<bool>> DeleteAsync(Guid companyId, Guid id, Guid userId, string? reason = null)
        => ConflictRetry.RunAsync(_context, () => DeleteOnceAsync(companyId, id, userId, reason));

    private async Task<ApiResponse<bool>> DeleteOnceAsync(Guid companyId, Guid id, Guid userId, string? reason)
    {
        using var dbTransaction = await _context.Database.BeginTransactionAsync();
        
        try
        {
            var expense = await _context.Expenses
                .FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == companyId && !e.IsDeleted);

            if (expense == null)
                return new ApiResponse<bool>(false, "Expense not found", false);

            // The account first, then the expense again: a second delete that waited here must see the first.
            await LockPayingAccountAsync(companyId, expense.PaymentAccountType, expense.PaymentAccountId, expense.Currency);
            await _context.Entry(expense).ReloadAsync();
            if (expense.IsDeleted)
                return new ApiResponse<bool>(false, "Expense not found", false);

            // Get current balance of payment account
            decimal currentBalance = 0;
            Guid paymentAccountId = expense.PaymentAccountId;

            switch (expense.PaymentAccountType)
            {
                case AccountType.Cash:
                    var cash = await _context.CashAccounts.FirstOrDefaultAsync(c =>
                        c.CompanyId == companyId && c.Currency == expense.Currency && !c.IsDeleted);
                    if (cash != null)
                    {
                        currentBalance = cash.Balance;
                        paymentAccountId = cash.Id;
                        cash.Balance += expense.Amount; // Reverse: add back
                    }
                    break;

                case AccountType.Bank:
                    var bank = await _context.BankAccounts.FirstOrDefaultAsync(b =>
                        b.Id == expense.PaymentAccountId && b.CompanyId == companyId && !b.IsDeleted);
                    if (bank != null)
                    {
                        currentBalance = bank.Balance;
                        bank.Balance += expense.Amount; // Reverse: add back
                    }
                    break;

                case AccountType.Mpesa:
                    var mpesa = await _context.MpesaAgents.FirstOrDefaultAsync(m =>
                        m.Id == expense.PaymentAccountId && m.CompanyId == companyId && !m.IsDeleted);
                    if (mpesa != null)
                    {
                        currentBalance = mpesa.Balance;
                        mpesa.Balance += expense.Amount; // Reverse: add back
                    }
                    break;
            }

            decimal newBalance = currentBalance + expense.Amount;

            // Create reversal transaction
            var reversalCode = await CodeGenerator.GenerateTransactionCodeAsync(_context, companyId);
            var category = await _context.ExpenseCategories.FindAsync(expense.CategoryId);

            var reversalTransaction = new Transaction
            {
                CompanyId = companyId,
                Code = reversalCode,
                Reference = $"REV-EXP-{expense.Code}",
                // FIXED: Reversal is the mirror of original.
                // Original: Source=Bank, Type=Credit (money OUT)
                // Reversal: Source=Bank, Type=Debit (money BACK IN)
                TransactionType = TransactionType.Debit,
                TransactionDate = DateTime.UtcNow,
                Description = ValidationHelper.Fit($"REVERSAL: Expense {category?.Name ?? "Unknown"} - {expense.Description}", 500),
                Notes = string.IsNullOrWhiteSpace(reason) ? $"Reversal of expense {expense.Code}" : ValidationHelper.Fit($"Reversal of expense {expense.Code}. Reason: {reason.Trim()}", 2000),
                Currency = expense.Currency,
                Amount = expense.Amount,
                SourceAccountType = expense.PaymentAccountType,
                SourceAccountId = paymentAccountId,
                SourceBalanceBefore = currentBalance,
                SourceBalanceAfter = newBalance,
                DestAccountType = AccountType.Expense,
                DestAccountId = expense.CategoryId,
                DestBalanceBefore = 0,
                DestBalanceAfter = 0,
                CreatedByUserId = userId,
                ReconciliationStatus = ReconciliationStatus.Matched
            };

            _context.Transactions.Add(reversalTransaction);

            // Soft delete the expense record (this is fine — expenses have their own list)
            expense.IsDeleted = true;
            expense.UpdatedAt = DateTime.UtcNow;

            // Mark original transaction as REVERSED — but keep it visible in statements
            // (same approach as TransactionService.DeleteAsync — Fix T)
            if (expense.TransactionId.HasValue)
            {
                var originalTransaction = await _context.Transactions.FindAsync(expense.TransactionId.Value);
                if (originalTransaction != null)
                {
                    // Do NOT set IsDeleted = true — that hides it from statements
                    originalTransaction.DeletedByUserId = userId;
                    originalTransaction.DeletedAt = DateTime.UtcNow;
                    originalTransaction.DeleteReason = string.IsNullOrWhiteSpace(reason) ? "Expense deleted" : ValidationHelper.Fit($"Expense deleted: {reason.Trim()}", 500);
                    // The posting and its reversal cancel out: neither waits to be matched. Left
                    // Pending, the bank or till's expected balance in reconciliation was off by the
                    // whole amount (audit, 16 Dec 2026). TransactionService.DeleteAsync does the same.
                    if (originalTransaction.ReconciliationStatus == ReconciliationStatus.Pending)
                    {
                        originalTransaction.ReconciliationStatus = ReconciliationStatus.Matched;
                        originalTransaction.ActualAmount = ReconciliationService.TillLeg(originalTransaction).Amount;
                        originalTransaction.Variance = 0;
                        originalTransaction.ReconciledAt = DateTime.UtcNow;
                        originalTransaction.ReconciledByUserId = userId;
                        originalTransaction.ReconciliationNotes = $"Reversed by {reversalCode}";
                    }
                    reversalTransaction.ActualAmount = originalTransaction.ActualAmount;
                    reversalTransaction.Variance = originalTransaction.Variance;
                    reversalTransaction.ReconciledAt = DateTime.UtcNow;
                    reversalTransaction.ReconciledByUserId = userId;
                    originalTransaction.Description = ValidationHelper.Fit($"[REVERSED] {originalTransaction.Description}", 500);
                    originalTransaction.Notes = (originalTransaction.Notes ?? "") + $" [Reversed by: {reversalCode}]";
                    originalTransaction.UpdatedAt = DateTime.UtcNow;
                }
            }

            await _context.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            await _systemLog.LogInfoAsync("ExpenseService", 
                $"Expense {expense.Code} deleted and reversed. Reversal: {reversalCode}", companyId, userId);

            return new ApiResponse<bool>(true, $"Expense deleted and reversed. Reversal code: {reversalCode}", true);
        }
        catch (Exception ex)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            if (ex is DbUpdateConcurrencyException || await CodeGenerator.HealAsync(_context, companyId, ex))
                return new ApiResponse<bool>(false, ConflictRetry.Message, false);
            await _systemLog.LogExpenseErrorAsync(companyId, $"Failed to delete expense: {ex.Message}", userId);
            return new ApiResponse<bool>(false, "Failed to delete expense. Please try again.", false);
        }
    }
}
