
using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

public partial class TransactionService
{
    /// <summary>Most a two-currency posting may differ from the bureau's own mid rates (a typo guard, as for exchanges).</summary>
    public const decimal CrossRateLimitPercent = 10m;
    /// <summary>A cashier's limit while the manager has locked the rate (N2).</summary>
    public const decimal CashierLockedRateLimitPercent = 2m;

    public Task<ApiResponse<TransactionResponseDto>> CreateAsync(Guid companyId, Guid userId, CreateTransactionDto dto, bool ledgerAccounts = false, bool mayExceedCreditLimit = false)
        => ConflictRetry.RunAsync(_context, () => CreateAsyncOnceAsync(companyId, userId, dto, ledgerAccounts, mayExceedCreditLimit));   // S7: retried on a clash

    private static bool HoldsMoney(AccountType t) => t is AccountType.Cash or AccountType.Bank or AccountType.Mpesa or AccountType.Client;

    private async Task<ApiResponse<TransactionResponseDto>> CreateAsyncOnceAsync(Guid companyId, Guid userId, CreateTransactionDto dto, bool ledgerAccounts = false, bool mayExceedCreditLimit = false)
    {
        if (await DayLock.RefusalAsync(_context, companyId, dto.TransactionDate) is { } dayClosed) return new ApiResponse<TransactionResponseDto>(false, dayClosed, null);
        // Input validation
        var amountCheck = ValidationHelper.ValidateAmount(dto.Amount, dto.Currency, "Transaction amount");
        // S7 (23 Dec 2026): a balance that got cents before UGX was kept in whole shillings could never be
        // paid out in full or closed. Cents are let through only when they empty an account (checked
        // below, once the balances are read).
        var onlyToEmpty = !amountCheck.IsValid && !dto.CounterAmount.HasValue && ValidationHelper.OldCents(dto.Amount, dto.Currency);
        if (!amountCheck.IsValid && !onlyToEmpty)
            return new ApiResponse<TransactionResponseDto>(false, amountCheck.Error!, null);
        
        if (dto.CounterAmount.HasValue)
        {
            var counterCheck = ValidationHelper.ValidateAmount(dto.CounterAmount.Value, dto.CounterCurrency ?? dto.Currency, "Counter amount");
            if (!counterCheck.IsValid)
                return new ApiResponse<TransactionResponseDto>(false, counterCheck.Error!, null);
        }

        if (dto.ExchangeRate.HasValue)
        {
            var rateCheck = ValidationHelper.ValidateRate(dto.ExchangeRate.Value, "Exchange rate");
            if (!rateCheck.IsValid)
                return new ApiResponse<TransactionResponseDto>(false, rateCheck.Error!, null);
        }

        var descCheck = ValidationHelper.ValidateText(dto.Description, "Description", 500);
        if (!descCheck.IsValid)
            return new ApiResponse<TransactionResponseDto>(false, descCheck.Error!, null);
        var notesCheck = ValidationHelper.ValidateText(dto.Notes, "Notes", 2000);
        if (!notesCheck.IsValid)
            return new ApiResponse<TransactionResponseDto>(false, notesCheck.Error!, null);

        // The type arrives as a number: anything but Debit or Credit was treated as a Credit.
        if (!Enum.IsDefined(typeof(TransactionType), dto.TransactionType))
            return new ApiResponse<TransactionResponseDto>(false, "Unknown transaction type", null);

        // Two currencies need both amounts; one currency moves one amount.
        // (Without the first check USD 100 → KES posted as KES 100. Without the second, a
        // "counter amount" in the same currency moved 100 on one side and 90 on the other.)
        var twoCurrencies = dto.CounterCurrency.HasValue && dto.CounterCurrency != dto.Currency;
        if (twoCurrencies && !dto.CounterAmount.HasValue)
            return new ApiResponse<TransactionResponseDto>(false,
                $"This posting is in two currencies ({dto.Currency} and {dto.CounterCurrency}): enter the amount on the other side too.", null);
        if (!twoCurrencies && dto.CounterAmount.HasValue && dto.CounterAmount.Value != dto.Amount)
            return new ApiResponse<TransactionResponseDto>(false,
                "Both sides of a posting in one currency move the same amount. Choose the second currency, or leave the counter amount out.", null);

        // Back-dating is the manager's book-keeping; a date after today or before 2000 is refused (F1).
        if (await EntryDate.RefusalAsync(_context, companyId, userId, dto.TransactionDate) is { } badDate)
            return new ApiResponse<TransactionResponseDto>(false, badDate, null);
        if (dto.TransactionDate is { } when)
        {
            if (when < new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                return new ApiResponse<TransactionResponseDto>(false, "That transaction date is too far in the past", null);
        }

        if (dto.SourceAccountId == dto.DestAccountId && dto.SourceAccountType == dto.DestAccountType)
            return new ApiResponse<TransactionResponseDto>(false, "Source and destination accounts cannot be the same", null);

        // Expense and income accounts are posted to by their own pages only. Through the general
        // posting screen a till could gain money "from" an expense category (audit, 16 Dec 2026).
        if (!ledgerAccounts && (IsLedgerAccount(dto.SourceAccountType) || IsLedgerAccount(dto.DestAccountType)))
            return new ApiResponse<TransactionResponseDto>(false,
                "Record expenses on the Expenses page and other income on the Income page, not as a general posting.", null);

        // A two-currency posting is a conversion: its rate must be near the bureau's own. Any rate
        // used to be accepted (USD 100 against KES 50,000 at a 128/132 board).
        if (twoCurrencies)
        {
            var gap = await RateGapPercentAsync(_context, companyId, dto.Amount, dto.Currency, dto.CounterAmount!.Value, dto.CounterCurrency!.Value);
            // N1 (fix list, 18 Dec 2026): with no rate for a currency the check was skipped and any
            // amounts went through. Now there must be a rate to check against.
            if (gap is null)
                return new ApiResponse<TransactionResponseDto>(false,
                    $"Set today's rate for {await MissingRateAsync(companyId, dto.Currency, dto.CounterCurrency!.Value)} first: a posting in two currencies is checked against today's rates.", null);
            // N2: while the manager has locked the rate, a cashier's conversion may be only as far
            // from it as a rate change that alerts the manager (2%); otherwise the 10% typo guard.
            var limit = await CashierUnderRateLockAsync(companyId, userId) ? CashierLockedRateLimitPercent : CrossRateLimitPercent;
            if (gap > limit)
                return new ApiResponse<TransactionResponseDto>(false,
                    $"{dto.Currency} {dto.Amount:N2} against {dto.CounterCurrency} {dto.CounterAmount:N2} is {gap:0.#}% away from today's rates (at most {limit:0}%"
                    + (limit == CashierLockedRateLimitPercent ? " while the manager has locked the rate" : "") + "). Check the amounts, or update today's rate.", null);
        }

        // FIX #3: If called from ExchangeRateService (which already opened a dbTransaction),
        // don't open a nested one. PostgreSQL doesn't support nested transactions.
        var existingTransaction = _context.Database.CurrentTransaction;
        var dbTransaction = existingTransaction == null 
            ? await _context.Database.BeginTransactionAsync() 
            : null;
        
        try
        {
            // ==================== FOREX HANDLING ====================
            var primaryAmount = dto.Amount;
            var primaryCurrency = dto.Currency;
            var counterAmount = dto.CounterAmount ?? dto.Amount;
            var counterCurrency = dto.CounterCurrency ?? dto.Currency;
            var isForex = dto.CounterCurrency.HasValue && dto.CounterCurrency != dto.Currency;
            // =========================================================

            // Lock both accounts before reading their balances (see BalanceLock).
            await BalanceLock.LockAsync(_context, (dto.SourceAccountType, dto.SourceAccountId), (dto.DestAccountType, dto.DestAccountId));

            // Validate accounts exist and belong to company
            var sourceBalance = await GetAccountBalanceAsync(companyId, dto.SourceAccountType, dto.SourceAccountId, primaryCurrency);
            var destBalance = await GetAccountBalanceAsync(companyId, dto.DestAccountType, dto.DestAccountId, counterCurrency);

            if (sourceBalance == null)
                return new ApiResponse<TransactionResponseDto>(false, $"Source account not found, or it doesn't hold {primaryCurrency}", null);
            if (destBalance == null)
                return new ApiResponse<TransactionResponseDto>(false, $"Destination account not found, or it doesn't hold {counterCurrency}", null);
            // A switched-off bank account or wallet, or an archived client, takes no NEW postings
            // (reversals of old ones still work). The web hid them; the API and the mobile app did not.
            if (await AccountActivity.SwitchedOffAsync(_context, companyId, dto.SourceAccountType, dto.SourceAccountId) is { } srcOff)
                return new ApiResponse<TransactionResponseDto>(false, srcOff, null);
            if (await AccountActivity.SwitchedOffAsync(_context, companyId, dto.DestAccountType, dto.DestAccountId) is { } dstOff)
                return new ApiResponse<TransactionResponseDto>(false, dstOff, null);

            // Country rule: a currency the bureau's country doesn't use (UGX in Kenya)
            // can only be SETTLED — moved out of an account that already holds it —
            // never started fresh.
            var homeCur = await _context.BaseCurrencyAsync(companyId);
            if (!CurrencyInfo.IsAllowed(homeCur, primaryCurrency) && sourceBalance.Value == 0)
                return new ApiResponse<TransactionResponseDto>(false, CurrencyInfo.NotAllowedMessage(homeCur, primaryCurrency), null);
            if (!CurrencyInfo.IsAllowed(homeCur, counterCurrency) && destBalance.Value == 0)
                return new ApiResponse<TransactionResponseDto>(false, CurrencyInfo.NotAllowedMessage(homeCur, counterCurrency), null);

            // Generate reference and code
            var reference = await GenerateReferenceAsync(companyId);
            var code = await CodeGenerator.GenerateTransactionCodeAsync(_context, companyId);

            // ============================================================
            // TRADITIONAL ACCOUNTING BALANCE CALCULATION
            // ============================================================
            decimal newSourceBalance = CalculateNewBalance(
                dto.SourceAccountType, 
                sourceBalance.Value, 
                primaryAmount, 
                dto.TransactionType
            );

            // Destination gets the OPPOSITE transaction type effect
            var destTransactionType = dto.TransactionType == TransactionType.Debit 
                ? TransactionType.Credit 
                : TransactionType.Debit;

            decimal newDestBalance = CalculateNewBalance(
                dto.DestAccountType,
                destBalance.Value,
                counterAmount,
                destTransactionType
            );

            if (onlyToEmpty
                && !(HoldsMoney(dto.SourceAccountType) && sourceBalance.Value != 0 && newSourceBalance == 0)
                && !(HoldsMoney(dto.DestAccountType) && destBalance.Value != 0 && newDestBalance == 0))
                return new ApiResponse<TransactionResponseDto>(false, amountCheck.Error!, null);

            // ==================== NEGATIVE BALANCE GUARD ====================
            // Asset accounts (Cash, Bank, Mpesa) must NOT go negative.
            // Example: Client withdraws KES 10,000 but cash only has KES 9,000.
            if (IsAssetAccount(dto.SourceAccountType) && newSourceBalance < 0)
                return new ApiResponse<TransactionResponseDto>(false,
                    $"Insufficient {dto.SourceAccountType} balance. Available: {dto.Currency} {sourceBalance.Value:N2}, Required: {primaryAmount:N2}", null);

            if (IsAssetAccount(dto.DestAccountType) && newDestBalance < 0)
                return new ApiResponse<TransactionResponseDto>(false,
                    $"Insufficient {dto.DestAccountType} balance. Available: {(dto.CounterCurrency ?? dto.Currency)} {destBalance.Value:N2}, Required: {counterAmount:N2}", null);

            // L9: a back-dated posting must not leave the account below zero at any point since its date.
            if (dto.TransactionDate is { } dated)
            {
                if (await BackdatedBalance.ShortfallAsync(_context, companyId, dto.SourceAccountType, dto.SourceAccountId, primaryCurrency,
                        sourceBalance.Value, newSourceBalance - sourceBalance.Value, dated) is { } srcPast)
                    return new ApiResponse<TransactionResponseDto>(false, srcPast, null);
                if (await BackdatedBalance.ShortfallAsync(_context, companyId, dto.DestAccountType, dto.DestAccountId, counterCurrency,
                        destBalance.Value, newDestBalance - destBalance.Value, dated) is { } dstPast)
                    return new ApiResponse<TransactionResponseDto>(false, dstPast, null);
            }

            // A client may owe the bureau up to their credit limit; past it only the manager (owner, 18 Dec 2026).
            if (await ClientCreditRefusalAsync(companyId, dto.SourceAccountType, dto.SourceAccountId, primaryCurrency, sourceBalance.Value, newSourceBalance, mayExceedCreditLimit) is { } srcCredit)
                return new ApiResponse<TransactionResponseDto>(false, srcCredit, null);
            if (await ClientCreditRefusalAsync(companyId, dto.DestAccountType, dto.DestAccountId, counterCurrency, destBalance.Value, newDestBalance, mayExceedCreditLimit) is { } dstCredit)
                return new ApiResponse<TransactionResponseDto>(false, dstCredit, null);
            // ================================================================

            // ==================== RECONCILIATION STATUS ====================
            var needsReconciliation = 
                dto.SourceAccountType == AccountType.Cash ||
                dto.SourceAccountType == AccountType.Bank ||
                dto.SourceAccountType == AccountType.Mpesa ||
                dto.DestAccountType == AccountType.Cash ||
                dto.DestAccountType == AccountType.Bank ||
                dto.DestAccountType == AccountType.Mpesa;

            var reconciliationStatus = needsReconciliation 
                ? ReconciliationStatus.Pending 
                : ReconciliationStatus.Matched;
            // ================================================================

            // Create transaction record
            var transaction = new Transaction
            {
                CompanyId = companyId,
                Code = code,
                Reference = reference,
                TransactionDate = dto.TransactionDate ?? DateTime.UtcNow,
                TransactionType = dto.TransactionType,
                
                // Primary account amount
                Amount = primaryAmount,
                Currency = primaryCurrency,
                
                // Counter account amount (for forex)
                CounterAmount = isForex ? counterAmount : null,
                CounterCurrency = isForex ? counterCurrency : null,
                
                Description = dto.Description,
                Notes = dto.Notes,
                ExchangeRate = dto.ExchangeRate,
                
                // Source (Primary) account
                SourceAccountType = dto.SourceAccountType,
                SourceAccountId = dto.SourceAccountId,
                SourceBalanceBefore = sourceBalance.Value,
                SourceBalanceAfter = newSourceBalance,
                
                // Dest (Counter) account
                DestAccountType = dto.DestAccountType,
                DestAccountId = dto.DestAccountId,
                DestBalanceBefore = destBalance.Value,
                DestBalanceAfter = newDestBalance,
                
                // Reconciliation fields
                ReconciliationStatus = reconciliationStatus,
                ActualAmount = null,
                Variance = null,
                ReconciledAt = null,
                ReconciledByUserId = null,
                ReconciliationNotes = null,
                CreatedByUserId = userId
            };

            _context.Transactions.Add(transaction);

            // Update account balances
            await UpdateAccountBalanceAsync(companyId, dto.SourceAccountType, dto.SourceAccountId, primaryCurrency, sourceBalance.Value, newSourceBalance);
            await UpdateAccountBalanceAsync(companyId, dto.DestAccountType, dto.DestAccountId, counterCurrency, destBalance.Value, newDestBalance);

            await _context.SaveChangesAsync();
            
            // FIX #3: Only commit if we own the transaction (not nested from ExchangeRateService)
            if (dbTransaction != null)
                await dbTransaction.CommitAsync();

            // ============================================================
            // SEND NOTIFICATIONS AND CREATE ALERTS FOR CLIENTS
            // The money has moved. A failing SMS/alert/log must not report this as
            // "failed": the catch below would try to roll back a committed transaction,
            // return an error, release the idempotency key, and a retry would post twice.
            // ============================================================
            try
            {
            if (dto.SourceAccountType == AccountType.Client)
            {
                var response = await MapToResponseAsync(transaction);
                await _notificationService.SendTransactionNotificationAsync(companyId, dto.SourceAccountId, response);
                
                // Credit to a client account = money in for the client.
                await _alertHelper.CreateTransactionAlertAsync(
                    transaction,
                    dto.SourceAccountId,
                    companyId,
                    isIncoming: dto.TransactionType == TransactionType.Credit,
                    amount: primaryAmount,
                    currency: primaryCurrency
                );
                
                await CheckAndCreateLowBalanceAlertAsync(companyId, dto.SourceAccountId, newSourceBalance, primaryCurrency);
            }
            
            if (dto.DestAccountType == AccountType.Client)
            {
                var response = await MapToResponseAsync(transaction);
                await _notificationService.SendTransactionNotificationAsync(companyId, dto.DestAccountId, response);
                
                await _alertHelper.CreateTransactionAlertAsync(
                    transaction,
                    dto.DestAccountId,
                    companyId,
                    isIncoming: destTransactionType == TransactionType.Credit,
                    amount: counterAmount,
                    currency: counterCurrency
                );

                await CheckAndCreateLowBalanceAlertAsync(companyId, dto.DestAccountId, newDestBalance, counterCurrency);
            }
            
            await _systemLog.LogTransactionSuccessAsync(companyId, transaction.Code, 
                transaction.Amount, transaction.Currency.ToString(), transaction.TransactionType.ToString());
            
            // ============================================================
            // CHECK BALANCE ALERT RULES (notify office users)
            // ============================================================
            if (dto.SourceAccountType == AccountType.Client)
            {
                var client = await _context.Users.FindAsync(dto.SourceAccountId);
                if (client != null)
                    await _balanceAlertService.CheckAndNotifyAsync(companyId, client.Id, client.FullName, client.BalanceKES, client.BalanceUSD);
            }
            if (dto.DestAccountType == AccountType.Client)
            {
                var client = await _context.Users.FindAsync(dto.DestAccountId);
                if (client != null)
                    await _balanceAlertService.CheckAndNotifyAsync(companyId, client.Id, client.FullName, client.BalanceKES, client.BalanceUSD);
            }
            }
            catch (Exception sideEffect)
            {
                await SafeWarnAsync(companyId, userId, $"Transaction {transaction.Code} saved, but a follow-up (notification/alert) failed: {sideEffect.Message}");
            }
            
            return new ApiResponse<TransactionResponseDto>(true, "Transaction created successfully", await MapToResponseAsync(transaction));
        }
        catch (DbUpdateConcurrencyException)
        {
            // FIX #18: Optimistic concurrency — another request modified the same balance
            if (dbTransaction != null)
            {
                await dbTransaction.RollbackAsync();
                _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            }
            return new ApiResponse<TransactionResponseDto>(false,
                "Balance was modified by another operation. Please retry.", null);
        }
        catch (Exception ex)
        {
            // FIX #3: Only rollback if we own the transaction
            if (dbTransaction != null)
            {
                await dbTransaction.RollbackAsync();
                _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            }
            // F13: the code was taken (the counter fell behind). Nothing was saved: bring the counter
            // up to the codes in use and let ConflictRetry try once more with a fresh code.
            if (dbTransaction != null && await CodeGenerator.HealAsync(_context, companyId, ex))
                return new ApiResponse<TransactionResponseDto>(false, ConflictRetry.Message, null);
            await _systemLog.LogErrorAsync("TransactionService", $"Failed to create transaction: {ex.Message}", ex.StackTrace, companyId, userId);
            return new ApiResponse<TransactionResponseDto>(false, "Failed to create transaction. Please try again.", null);
        }
        finally
        {
            // FIX #3: Dispose our transaction if we created it
            if (dbTransaction != null)
                await dbTransaction.DisposeAsync();
        }
    }

    /// <summary>
    /// Checks if client balance is below threshold and creates a warning alert
    /// </summary>
    private async Task CheckAndCreateLowBalanceAlertAsync(Guid companyId, Guid clientId, decimal newBalance, Currency currency)
    {
        var threshold = CurrencyInfo.LowBalanceThreshold(currency);
        
        if (newBalance < threshold && newBalance >= 0)
        {
            await _alertHelper.CreateLowBalanceAlertAsync(companyId, clientId, newBalance, currency);
        }
    }

    /// <summary>
    /// Calculates new balance based on traditional accounting rules
    /// FIX #17: Removed unused isSourceAccount parameter
    /// </summary>
    private decimal CalculateNewBalance(
        AccountType accountType, 
        decimal currentBalance, 
        decimal amount, 
        TransactionType transactionType)
    {
        bool isAssetAccount = IsAssetAccount(accountType);

        if (transactionType == TransactionType.Debit)
        {
            return isAssetAccount 
                ? currentBalance + amount
                : currentBalance - amount;
        }
        else
        {
            return isAssetAccount 
                ? currentBalance - amount
                : currentBalance + amount;
        }
    }

    /// <summary>
    /// Determines if an account type is an Asset account
    /// </summary>
    private bool IsAssetAccount(AccountType accountType)
    {
        return accountType switch
        {
            AccountType.Cash => true,
            AccountType.Bank => true,
            AccountType.Mpesa => true,
            AccountType.Client => false,
            AccountType.Expense => false, // Expense accounts are not asset accounts
            // Income and withholding tax keep no stored balance, so there is nothing to guard.
            AccountType.Income => false,
            _ => true
        };
    }
}
