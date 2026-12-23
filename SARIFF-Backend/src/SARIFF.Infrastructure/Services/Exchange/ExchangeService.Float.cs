using Microsoft.EntityFrameworkCore;
using SARIFF.Core.DTOs;
using SARIFF.Core.Entities;
using SARIFF.Core.Enums;
using SARIFF.Core.Interfaces;
using SARIFF.Infrastructure.Data;

namespace SARIFF.Infrastructure.Services;

public partial class ExchangeService
{
    // ==================== FLOAT MANAGEMENT ====================

    public async Task<ApiResponse<ExchangeFloatDto>> GetFloatAsync(Guid companyId)
    {
        var float_ = await GetOrCreateFloatAsync(companyId);
        return new ApiResponse<ExchangeFloatDto>(true, "Success", await ToFloatDtoAsync(float_));
    }

    /// <summary>
    /// Fund the float from a cash/bank/M-Pesa account.
    /// KES funds KES. A foreign currency (USD, UGX, EUR) is funded either from an
    /// account in that same currency, or — when PurchaseRate is given — bought
    /// with KES from a KES account (Amount × PurchaseRate is deducted).
    /// </summary>
    public Task<ApiResponse<ExchangeFloatDto>> FundFloatAsync(Guid companyId, Guid userId, FundFloatDto dto)
        => ConflictRetry.RunAsync(_context, () => FundFloatAsyncOnceAsync(companyId, userId, dto));   // S7: retried on a clash

    private async Task<ApiResponse<ExchangeFloatDto>> FundFloatAsyncOnceAsync(Guid companyId, Guid userId, FundFloatDto dto)
    {
        if (await DayLock.RefusalAsync(_context, companyId) is { } dayClosed) return new ApiResponse<ExchangeFloatDto>(false, dayClosed, null);
        // Country rule: no NEW holdings in a currency the bureau's country doesn't use (UGX in Kenya).
        var currencyBlock = await _context.CurrencyNotAllowedAsync(companyId, dto.Currency);
        if (currencyBlock != null)
            return new ApiResponse<ExchangeFloatDto>(false, currencyBlock, null);

        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var amountCheck = ValidationHelper.ValidateAmount(dto.Amount, dto.Currency, "Fund amount");
        if (!amountCheck.IsValid)
            return new ApiResponse<ExchangeFloatDto>(false, amountCheck.Error!, null);

        if (!Enum.IsDefined(typeof(Currency), dto.Currency))
            return new ApiResponse<ExchangeFloatDto>(false, "Unsupported currency", null);

        var notesCheck = ValidationHelper.ValidateText(dto.Notes, "Notes", 2000);
        if (!notesCheck.IsValid)
            return new ApiResponse<ExchangeFloatDto>(false, notesCheck.Error!, null);

        if (dto.PurchaseRate.HasValue)
        {
            if (dto.Currency == baseCur)
                return new ApiResponse<ExchangeFloatDto>(false, "A purchase rate only applies when funding a foreign currency", null);
            var rateCheck = ValidationHelper.ValidateRate(dto.PurchaseRate.Value, "Purchase rate");
            if (!rateCheck.IsValid)
                return new ApiResponse<ExchangeFloatDto>(false, rateCheck.Error!, null);
        }

        // What actually leaves the source account, and in which currency.
        var sourceCurrency = dto.PurchaseRate.HasValue ? baseCur : dto.Currency;
        // Money leaves a till in whole cents: 1 × 129.535 is 129.54, not 129.535 (the till
        // kept the third decimal while the posting was rounded, a cent apart at a midpoint).
        var deductAmount = dto.PurchaseRate.HasValue
            ? CurrencyInfo.Round(dto.Amount * dto.PurchaseRate.Value, sourceCurrency)   // UGX: whole shillings (S6)
            : dto.Amount;

        var accountCurrency = await GetAccountCurrencyAsync(companyId, dto.SourceType, dto.SourceAccountId);
        if (accountCurrency == null)
            return new ApiResponse<ExchangeFloatDto>(false, "Source account not found", null);
        if (accountCurrency != sourceCurrency)
            return new ApiResponse<ExchangeFloatDto>(false,
                $"The source account holds {accountCurrency} but this funding takes {sourceCurrency} from it" +
                (dto.Currency != baseCur && !dto.PurchaseRate.HasValue
                    ? $". To buy {dto.Currency} with {baseCur}, enter a purchase rate." : "."), null);

        // Foreign currency moved in from a till of that currency is valued at today's buy
        // rate. With no rate set it used to enter at a cost of ZERO, so its whole sale price
        // was later booked as profit, which Settle Profit would pay out.
        decimal? valuationRate = null;
        if (dto.Currency != baseCur && !dto.PurchaseRate.HasValue)
        {
            valuationRate = (await ActiveRateAsync(companyId, dto.Currency))?.BuyRate;
            if (valuationRate is null or <= 0)
                return new ApiResponse<ExchangeFloatDto>(false,
                    $"Set today's {dto.Currency} rate first: the float values these {dto.Currency} at the buy rate.", null);
        }

        if (await AccountActivity.SwitchedOffAsync(_context, companyId, dto.SourceType, dto.SourceAccountId) is { } off)
            return new ApiResponse<ExchangeFloatDto>(false, off, null);

        using var dbTransaction = await _context.Database.BeginTransactionAsync();

        try
        {
            var float_ = await GetOrCreateFloatAsync(companyId);
            if (await LockFloatForTodayAsync(companyId, float_) is { } closedNow)
                return new ApiResponse<ExchangeFloatDto>(false, closedNow, null);
            var other = IsOtherCurrency(dto.Currency, baseCur) ? await GetOrCreateOtherFloatAsync(companyId, dto.Currency) : null;

            var sourceBalance = await GetAccountBalanceAsync(companyId, dto.SourceType, dto.SourceAccountId);
            if (sourceBalance < deductAmount)
            {
                await dbTransaction.RollbackAsync();
                return new ApiResponse<ExchangeFloatDto>(false,
                    $"Insufficient balance. Available: {sourceCurrency} {sourceBalance:N2}, Required: {sourceCurrency} {deductAmount:N2}", null);
            }

            var balanceBefore = FloatBalance(float_, other, dto.Currency, baseCur);

            await UpdateAccountBalanceAsync(companyId, dto.SourceType, dto.SourceAccountId, -deductAmount);

            if (dto.Currency == baseCur)
            {
                float_.KesBalance += dto.Amount;
            }
            else
            {
                // Cost basis in KES: the purchase rate if given, otherwise today's
                // buy rate for that currency (so average cost isn't dragged to zero).
                var cost = dto.PurchaseRate.HasValue ? deductAmount : dto.Amount * valuationRate!.Value;
                AddForeign(float_, other, dto.Currency, dto.Amount, cost);
            }
            float_.UpdatedAt = DateTime.UtcNow;

            var fundMove = new FloatMovement
            {
                CompanyId = companyId,
                ExchangeFloatId = float_.Id,
                MovementDate = DateTime.UtcNow,
                MovementType = FloatMovementType.Fund,
                Rate = dto.PurchaseRate,
                Currency = dto.Currency,
                Amount = dto.Amount,
                BalanceBefore = balanceBefore,
                BalanceAfter = FloatBalance(float_, other, dto.Currency, baseCur),
                RelatedAccountType = dto.SourceType,
                RelatedAccountId = dto.SourceAccountId,
                Notes = dto.Notes ?? $"Float funding from {dto.SourceType}",
                CreatedByUserId = userId
            };
            _context.FloatMovements.Add(fundMove);

            // The two sides name each other (audit TB2): the trial balance matches them by id.
            fundMove.TransactionId = (await CreateFloatTransactionAsync(companyId, userId, dto.SourceType, dto.SourceAccountId,
                TransactionType.Credit, deductAmount, sourceCurrency,
                sourceBalance, sourceBalance - deductAmount,
                $"Transfer to Exchange Float - {dto.Currency} {dto.Amount:N2}", dto.Notes)).Id;

            await _context.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            return new ApiResponse<ExchangeFloatDto>(true, "Float funded successfully", await ToFloatDtoAsync(float_));
        }
        catch (DbUpdateConcurrencyException)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            return new ApiResponse<ExchangeFloatDto>(false,
                "Balance was modified by another operation. Please retry.", null);
        }
        catch (Exception ex)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            if (await CodeGenerator.HealAsync(_context, companyId, ex)) return new ApiResponse<ExchangeFloatDto>(false, ConflictRetry.Message, null);   // S5: tried again with a free code
            await _systemLog.LogErrorAsync("ExchangeService", $"Failed to fund float: {ex.Message}", 
                ex.StackTrace, companyId, userId);
            return new ApiResponse<ExchangeFloatDto>(false, "Failed to fund float. Please try again.", null);
        }
    }

    /// <summary>
    /// Withdraw from the float to an account held in the same currency.
    /// </summary>
    public Task<ApiResponse<ExchangeFloatDto>> WithdrawFloatAsync(Guid companyId, Guid userId, WithdrawFloatDto dto)
        => ConflictRetry.RunAsync(_context, () => WithdrawFloatAsyncOnceAsync(companyId, userId, dto));   // S7: retried on a clash

    private async Task<ApiResponse<ExchangeFloatDto>> WithdrawFloatAsyncOnceAsync(Guid companyId, Guid userId, WithdrawFloatDto dto)
    {
        if (await DayLock.RefusalAsync(_context, companyId) is { } dayClosed) return new ApiResponse<ExchangeFloatDto>(false, dayClosed, null);
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var amountCheck = ValidationHelper.ValidateAmount(dto.Amount, dto.Currency, "Withdrawal amount");
        if (!amountCheck.IsValid)
            return new ApiResponse<ExchangeFloatDto>(false, amountCheck.Error!, null);

        if (!Enum.IsDefined(typeof(Currency), dto.Currency))
            return new ApiResponse<ExchangeFloatDto>(false, "Unsupported currency", null);
        var notesCheck = ValidationHelper.ValidateText(dto.Notes, "Notes", 2000);
        if (!notesCheck.IsValid)
            return new ApiResponse<ExchangeFloatDto>(false, notesCheck.Error!, null);

        var accountCurrency = await GetAccountCurrencyAsync(companyId, dto.DestinationType, dto.DestinationAccountId);
        if (accountCurrency == null)
            return new ApiResponse<ExchangeFloatDto>(false, "Destination account not found", null);
        if (accountCurrency != dto.Currency)
            return new ApiResponse<ExchangeFloatDto>(false,
                $"The destination account holds {accountCurrency}, not {dto.Currency}", null);

        if (await AccountActivity.SwitchedOffAsync(_context, companyId, dto.DestinationType, dto.DestinationAccountId) is { } off)
            return new ApiResponse<ExchangeFloatDto>(false, off, null);

        using var dbTransaction = await _context.Database.BeginTransactionAsync();

        try
        {
            var float_ = await GetOrCreateFloatAsync(companyId);
            if (await LockFloatForTodayAsync(companyId, float_) is { } closedNow)
                return new ApiResponse<ExchangeFloatDto>(false, closedNow, null);
            var other = IsOtherCurrency(dto.Currency, baseCur) ? await GetOrCreateOtherFloatAsync(companyId, dto.Currency) : null;

            var balanceBefore = FloatBalance(float_, other, dto.Currency, baseCur);
            if (dto.Amount > balanceBefore)
            {
                await dbTransaction.RollbackAsync();
                return new ApiResponse<ExchangeFloatDto>(false,
                    $"Insufficient float. Available: {dto.Currency} {balanceBefore:N2}", null);
            }

            if (dto.Currency == baseCur) float_.KesBalance -= dto.Amount;
            else RemoveForeign(float_, other, dto.Currency, dto.Amount);
            float_.UpdatedAt = DateTime.UtcNow;

            var destBalanceBefore = await GetAccountBalanceAsync(companyId, dto.DestinationType, dto.DestinationAccountId);
            await UpdateAccountBalanceAsync(companyId, dto.DestinationType, dto.DestinationAccountId, dto.Amount);

            var linkMove = new FloatMovement
            {
                CompanyId = companyId,
                ExchangeFloatId = float_.Id,
                MovementDate = DateTime.UtcNow,
                MovementType = FloatMovementType.Withdraw,
                Currency = dto.Currency,
                Amount = -dto.Amount,
                BalanceBefore = balanceBefore,
                BalanceAfter = FloatBalance(float_, other, dto.Currency, baseCur),
                RelatedAccountType = dto.DestinationType,
                RelatedAccountId = dto.DestinationAccountId,
                Notes = dto.Notes ?? $"Float withdrawal to {dto.DestinationType}",
                CreatedByUserId = userId
            };
            _context.FloatMovements.Add(linkMove);

            linkMove.TransactionId = (await CreateFloatTransactionAsync(companyId, userId, dto.DestinationType, dto.DestinationAccountId,
                TransactionType.Debit, dto.Amount, dto.Currency,
                destBalanceBefore, destBalanceBefore + dto.Amount,
                $"Transfer from Exchange Float - {dto.Currency} {dto.Amount:N2}", dto.Notes)).Id;

            await _context.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            return new ApiResponse<ExchangeFloatDto>(true, "Float withdrawn successfully", await ToFloatDtoAsync(float_));
        }
        catch (DbUpdateConcurrencyException)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            return new ApiResponse<ExchangeFloatDto>(false,
                "Balance was modified by another operation. Please retry.", null);
        }
        catch (Exception ex)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            if (await CodeGenerator.HealAsync(_context, companyId, ex)) return new ApiResponse<ExchangeFloatDto>(false, ConflictRetry.Message, null);   // S5: tried again with a free code
            await _systemLog.LogErrorAsync("ExchangeService", $"Failed to withdraw float: {ex.Message}",
                ex.StackTrace, companyId, userId);
            return new ApiResponse<ExchangeFloatDto>(false, "Failed to withdraw float. Please try again.", null);
        }
    }

    /// <summary>
    /// Settle accumulated profit — transfer profit from float to a bank/cash/mpesa account.
    /// This is the EVENING operation: move earned profit out of the float.
    /// </summary>
    public Task<ApiResponse<ExchangeFloatDto>> SettleProfitAsync(Guid companyId, Guid userId, SettleProfitDto dto)
        => ConflictRetry.RunAsync(_context, () => SettleProfitAsyncOnceAsync(companyId, userId, dto));   // S7: retried on a clash

    private async Task<ApiResponse<ExchangeFloatDto>> SettleProfitAsyncOnceAsync(Guid companyId, Guid userId, SettleProfitDto dto)
    {
        if (await DayLock.RefusalAsync(_context, companyId) is { } dayClosed) return new ApiResponse<ExchangeFloatDto>(false, dayClosed, null);
        var baseCur = await _context.BaseCurrencyAsync(companyId);
        var amountCheck = ValidationHelper.ValidateAmount(dto.Amount, dto.Currency, "Settlement amount");
        if (!amountCheck.IsValid)
            return new ApiResponse<ExchangeFloatDto>(false, amountCheck.Error!, null);

        var notesCheck = ValidationHelper.ValidateText(dto.Notes, "Notes", 2000);
        if (!notesCheck.IsValid)
            return new ApiResponse<ExchangeFloatDto>(false, notesCheck.Error!, null);

        // Exchange profit is booked in KES (older rows may hold USD profit).
        if (dto.Currency != baseCur && dto.Currency != Currency.USD)
            return new ApiResponse<ExchangeFloatDto>(false, $"Exchange profit is held in {baseCur} — settle it in {baseCur}", null);

        var destCurrency = await GetAccountCurrencyAsync(companyId, dto.DestinationType, dto.DestinationAccountId);
        if (destCurrency == null)
            return new ApiResponse<ExchangeFloatDto>(false, "Destination account not found", null);
        if (destCurrency != dto.Currency)
            return new ApiResponse<ExchangeFloatDto>(false,
                $"The destination account holds {destCurrency}, not {dto.Currency}", null);

        if (await AccountActivity.SwitchedOffAsync(_context, companyId, dto.DestinationType, dto.DestinationAccountId) is { } off)
            return new ApiResponse<ExchangeFloatDto>(false, off, null);

        using var dbTransaction = await _context.Database.BeginTransactionAsync();

        try
        {
            var float_ = await GetOrCreateFloatAsync(companyId);
            if (await LockFloatForTodayAsync(companyId, float_) is { } closedNow)
                return new ApiResponse<ExchangeFloatDto>(false, closedNow, null);

            // Validate profit is available
            var availableProfit = dto.Currency == baseCur ? float_.KesProfit : float_.UsdProfit;
            if (dto.Amount > availableProfit)
                return new ApiResponse<ExchangeFloatDto>(false,
                    $"Insufficient profit. Available: {dto.Currency} {availableProfit:N2}", null);

            // Also check float balance (profit is part of float balance)
            var floatBalance = dto.Currency == baseCur ? float_.KesBalance : float_.UsdBalance;
            if (dto.Amount > floatBalance)
                return new ApiResponse<ExchangeFloatDto>(false,
                    $"Insufficient float balance to settle. Float: {dto.Currency} {floatBalance:N2}", null);

            // Capture balances before
            var floatBalanceBefore = floatBalance;
            var destBalanceBefore = await GetAccountBalanceAsync(companyId, dto.DestinationType, dto.DestinationAccountId);

            // Deduct from float
            if (dto.Currency == baseCur)
            {
                float_.KesBalance -= dto.Amount;
                float_.KesProfit -= dto.Amount;
            }
            else
            {
                float_.UsdBalance -= dto.Amount;
                float_.UsdProfit -= dto.Amount;
            }
            float_.UpdatedAt = DateTime.UtcNow;

            // Credit destination account
            await UpdateAccountBalanceAsync(companyId, dto.DestinationType, dto.DestinationAccountId, dto.Amount);

            // Record float movement
            var linkMove = new FloatMovement
            {
                CompanyId = companyId,
                ExchangeFloatId = float_.Id,
                MovementDate = DateTime.UtcNow,
                MovementType = FloatMovementType.ProfitSettlement,
                Currency = dto.Currency,
                Amount = -dto.Amount,
                BalanceBefore = floatBalanceBefore,
                BalanceAfter = dto.Currency == baseCur ? float_.KesBalance : float_.UsdBalance,
                RelatedAccountType = dto.DestinationType,
                RelatedAccountId = dto.DestinationAccountId,
                Notes = dto.Notes ?? $"Profit settlement: {dto.Currency} {dto.Amount:N2}",
                CreatedByUserId = userId
            };
            _context.FloatMovements.Add(linkMove);

            // Create transaction record for destination account
            linkMove.TransactionId = (await CreateFloatTransactionAsync(companyId, userId, dto.DestinationType, dto.DestinationAccountId,
                TransactionType.Debit, dto.Amount, dto.Currency,
                destBalanceBefore, destBalanceBefore + dto.Amount,
                $"Exchange profit settlement - {dto.Currency} {dto.Amount:N2}", dto.Notes)).Id;

            await _context.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            return new ApiResponse<ExchangeFloatDto>(true,
                $"Profit settled: {dto.Currency} {dto.Amount:N2} transferred", await ToFloatDtoAsync(float_));
        }
        catch (DbUpdateConcurrencyException)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            return new ApiResponse<ExchangeFloatDto>(false,
                "Balance was modified by another operation. Please retry.", null);
        }
        catch (Exception ex)
        {
            await dbTransaction.RollbackAsync();
            _context.ChangeTracker.Clear();   // nothing half-done may be saved by a later SaveChanges (the error log's)
            if (await CodeGenerator.HealAsync(_context, companyId, ex)) return new ApiResponse<ExchangeFloatDto>(false, ConflictRetry.Message, null);   // S5: tried again with a free code
            await _systemLog.LogErrorAsync("ExchangeService", $"Failed to settle profit: {ex.Message}",
                ex.StackTrace, companyId, userId);
            return new ApiResponse<ExchangeFloatDto>(false, "Failed to settle profit. Please try again.", null);
        }
    }

    /// <summary>
    /// Get float movement history — all fund, withdraw, exchange, and settlement movements.
    /// </summary>
    public async Task<ApiResponse<List<FloatMovementDto>>> GetFloatMovementsAsync(Guid companyId, DateTime? from, DateTime? to, int page = 1, int pageSize = 100)
    {
        // Every trade adds two movements, so the history only grows: newest first, one page at a time.
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 500);
        var query = _context.FloatMovements
            .Where(m => m.CompanyId == companyId && !m.IsDeleted);

        var (fromUtc, toExclusive) = BureauClock.Range(from, to);
        if (fromUtc.HasValue) { var v = fromUtc.Value; query = query.Where(m => m.MovementDate >= v); }
        if (toExclusive.HasValue) { var v = toExclusive.Value; query = query.Where(m => m.MovementDate < v); }
        var movements = await query
            .OrderByDescending(m => m.MovementDate)
            .ThenByDescending(m => m.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var dtos = movements.Select(m => new FloatMovementDto(
            m.Id,
            m.MovementDate,
            m.MovementType.ToString(),
            m.Currency,
            m.Amount,
            m.BalanceBefore,
            m.BalanceAfter,
            m.RelatedAccountType?.ToString(),
            m.Notes
        )).ToList();

        return new ApiResponse<List<FloatMovementDto>>(true, "Success", dtos);
    }
}
