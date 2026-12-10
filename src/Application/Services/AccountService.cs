using Application.Common.Helpers;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Accounts;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Application.Services;

public partial class AccountService : IAccountService
{
    private readonly IApplicationDbContext _context;
    private readonly ICacheService _cache;
    private readonly IMarketPriceService _prices;

    public AccountService(IApplicationDbContext context, ICacheService cache, IMarketPriceService prices)
    {
        _context = context;
        _cache = cache;
        _prices = prices;
    }

    public async Task<Result<PaginatedResult<AccountDto>>> GetPagedAccountsAsync(string userId, QueryParameters queryParams)
    {
        var queryable = _context.Accounts
            .Where(a => a.UserId == userId && !a.IsDeleted)
            .Include(a => a.AccountCategory)
            .Include(a => a.CreditCardDetails)
            .Include(a => a.LoanDetails)
            .Include(a => a.BankAccountDetails)
            .Include(a => a.InvestmentDetails)
            .Include(a => a.DebitCards)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(queryParams.GlobalSearch))
        {
            var search = queryParams.GlobalSearch.Trim().ToLower();
            queryable = queryable.Where(a =>
                a.Name.ToLower().Contains(search) ||
                (a.AccountCategory != null && a.AccountCategory.Name.ToLower().Contains(search)));
        }

        if (queryParams.AccountCategoryId.HasValue)
        {
            queryable = queryable.Where(a => a.AccountCategoryId == queryParams.AccountCategoryId.Value);
        }

        // Default order (name A-Z) continues by cursor: no OFFSET, and no COUNT after the first page.
        if (queryParams.SortBy == null)
        {
            var seeking = KeysetPager.TryDecodeCursor<string>(queryParams.Cursor, out _, out _);
            var total = seeking ? -1 : await queryable.CountAsync();
            var page = await queryable.ToKeysetPageAsync(a => a.Name.ToLower(), a => a.Id, false, true, queryParams.Cursor, queryParams.PageSize,
                skip: (queryParams.PageNumber - 1) * queryParams.PageSize);
            var pageDtos = page.Items.Select(a => MapToDto(a, null)).ToList();
            await PopulateCreditCardBillingDetailsAsync(userId, pageDtos);
            return Result.Success(new PaginatedResult<AccountDto>(pageDtos, total, queryParams.PageNumber, queryParams.PageSize)
            { HasMore = page.HasMore, NextCursor = page.NextCursor });
        }

        var totalRecords = await queryable.CountAsync();

        queryable = queryParams.SortBy?.ToLower() switch
        {
            "name" => queryParams.SortOrder == "desc" ? queryable.OrderByDescending(a => a.Name.ToLower()).ThenByDescending(a => a.Id) : queryable.OrderBy(a => a.Name.ToLower()).ThenByDescending(a => a.Id),
            "balance" => queryParams.SortOrder == "desc" ? queryable.OrderByDescending(a => a.Balance).ThenByDescending(a => a.Id) : queryable.OrderBy(a => a.Balance).ThenByDescending(a => a.Id),
            "category" or "accountcategoryname" => queryParams.SortOrder == "desc" ? queryable.OrderByDescending(a => a.AccountCategory != null ? a.AccountCategory.Name.ToLower() : "").ThenByDescending(a => a.Id) : queryable.OrderBy(a => a.AccountCategory != null ? a.AccountCategory.Name.ToLower() : "").ThenByDescending(a => a.Id),
            _ => queryable.OrderBy(a => a.Name.ToLower()).ThenByDescending(a => a.Id)
        };

        var items = await queryable
            .Skip((queryParams.PageNumber - 1) * queryParams.PageSize)
            .Take(queryParams.PageSize)
            .ToListAsync();

        var dtos = items.Select(a => MapToDto(a, null)).ToList();
        await PopulateCreditCardBillingDetailsAsync(userId, dtos);

        var pagedDto = new PaginatedResult<AccountDto>(
            dtos,
            totalRecords,
            queryParams.PageNumber,
            queryParams.PageSize
        );
        return Result.Success(pagedDto);
    }

    public async Task<Result<List<AccountDto>>> GetAllAccountsAsync(string userId)
    {
        // FIX: was missing .Include(a => a.AccountCategory) entirely — every
        // account returned by this specific method had AccountCategoryName
        // silently coming back empty, regardless of what category was
        // actually set. Found while extending this method for the detail
        // records; fixed alongside since it's directly adjacent.
        var items = await _context.Accounts
            .Where(a => a.UserId == userId && !a.IsDeleted && !a.IsArchived)
            .Include(a => a.AccountCategory)
            .Include(a => a.CreditCardDetails)
            .Include(a => a.LoanDetails)
            .Include(a => a.BankAccountDetails)
            .Include(a => a.InvestmentDetails)
            .Include(a => a.DebitCards)
            .OrderBy(a => a.Name)
            .ToListAsync();

        var dtos = items.Select(a => MapToDto(a, null)).ToList();
        await PopulateCreditCardBillingDetailsAsync(userId, dtos);
        return Result.Success(dtos);
    }

    public async Task<Result<AccountDto>> UpsertAccountAsync(string userId, UpsertAccountDto dto)
    {
        dto.Name = ToTitleCase(dto.Name);
        Account? account = null;
        var normalizedName = dto.Name.Trim().ToLower();

        var exists = await _context.Accounts.AnyAsync(a =>
            a.UserId == userId &&
            a.Name.ToLower() == normalizedName &&
            (!dto.Id.HasValue || a.Id != dto.Id.Value));

        if (exists)
            return Result.Failure<AccountDto>(new Error("Account.Duplicate", $"An account with the name '{dto.Name}' already exists."));

        var category = await _context.AccountCategories.FindAsync(dto.AccountCategoryId);
        if (category == null || category.UserId != userId)
            return Result.Failure<AccountDto>(new Error("AccountCategory.NotFound", "Account category not found."));

        if (dto.Id.HasValue && dto.Id > 0)
        {
            // Edit Mode — load with details included so SyncAccountDetailsAsync
            // can see what's currently attached and decide what to add/update/remove.
            account = await _context.Accounts
                .Include(a => a.AccountCategory)
                .Include(a => a.CreditCardDetails)
                .Include(a => a.LoanDetails)
                .Include(a => a.BankAccountDetails)
                .Include(a => a.DebitCards)
                .FirstOrDefaultAsync(a => a.Id == dto.Id);

            if (account == null || account.UserId != userId)
                return Result.Failure<AccountDto>(new Error("Account.NotFound", "Account not found."));

            account.Name = dto.Name;
            // Balance is deliberately NOT touched here — it can only be
            // set at creation (the else-branch below) or corrected via
            // AdjustBalanceAsync, which creates a real, visible
            // transaction explaining the change. Silently accepting
            // dto.Balance on every edit would mean a direct API call
            // (bypassing whatever the frontend currently disables) could
            // still overwrite it with zero record of why.
            account.AccountCategoryId = dto.AccountCategoryId;
            account.Purpose = dto.Purpose;
            account.CashRole = dto.CashRole;
            _context.Accounts.Update(account);
        }
        else
        {
            // Create Mode
            account = new Account
            {
                Name = dto.Name,
                Balance = dto.Balance,
                AccountCategoryId = dto.AccountCategoryId,
                UserId = userId,
                Purpose = dto.Purpose,
                CashRole = dto.CashRole
            };
            _context.Accounts.Add(account);
            await _context.SaveChangesAsync(); // need account.Id before creating a detail record with an FK to it

            // Opening Balance transaction — makes the starting balance
            // auditable through transaction history instead of a number
            // that just appears with no record of where it came from.
            // This is also the actual fix for "Brought Forward" being
            // wrong: that calculation sums transaction history before a
            // period start, and now the starting balance is part of that
            // history instead of invisible to it. Skipped for a genuine
            // ₹0 starting balance — nothing meaningful to record.
            if (dto.Balance != 0)
            {
                _context.Transactions.Add(new Transaction
                {
                    Description = "Opening Balance",
                    Amount = Math.Abs(dto.Balance),
                    Date = DateTime.UtcNow,
                    Type = dto.Balance > 0 ? TransactionType.Income : TransactionType.Expense,
                    AccountId = account.Id,
                    UserId = userId,
                    IsOpeningBalance = true,
                    Kind = TransactionKind.OpeningBalance,
                    // Reuses the same TransferGroupId exclusion trick as
                    // Balance Adjustment — a singleton, unpaired GUID.
                    // Every place that already filters TransferGroupId
                    // == null (Monthly Income/Expense, Deep Insights)
                    // automatically excludes this too, for free.
                    // "Brought Forward" deliberately has NO
                    // TransferGroupId filter in its own query, so it
                    // correctly still counts this — that's the whole fix.
                    TransferGroupId = Guid.NewGuid()
                });
            }
        }

        await SyncAccountDetailsAsync(account, category.AccountType, dto);
        await _context.SaveChangesAsync();

        var resultDto = MapToDto(account, category);
        await PopulateCreditCardBillingDetailsAsync(userId, new List<AccountDto> { resultDto });
        await _cache.InvalidateDashboardAsync(userId); // Invalidate net worth
        return Result.Success(resultDto);
    }

    /// <summary>
    /// Creates/updates the ONE detail record matching categoryType, and
    /// removes the other two if they exist — handles both "user filled in
    /// details for the first time" and "user recategorized this account to
    /// a different AccountType, so the old detail record is now stale."
    /// </summary>
    private async Task SyncAccountDetailsAsync(Account account, AccountType categoryType, UpsertAccountDto dto)
    {
        // Credit Card
        if (categoryType == AccountType.CreditCard && dto.CreditCardDetails != null)
        {
            if (account.CreditCardDetails == null)
            {
                account.CreditCardDetails = new CreditCardDetails { AccountId = account.Id };
                _context.CreditCardDetails.Add(account.CreditCardDetails);
            }
            account.CreditCardDetails.CreditLimit = dto.CreditCardDetails.CreditLimit;
            account.CreditCardDetails.CardNetwork = dto.CreditCardDetails.CardNetwork?.Trim();
            account.CreditCardDetails.CardTier = dto.CreditCardDetails.CardTier?.Trim();
            var ccDigits = new string((dto.CreditCardDetails.Last4 ?? "").Where(char.IsDigit).ToArray());
            account.CreditCardDetails.Last4 = ccDigits.Length > 0 ? ccDigits[^Math.Min(4, ccDigits.Length)..] : null;
            account.CreditCardDetails.ExpiryMonth = dto.CreditCardDetails.ExpiryMonth is >= 1 and <= 12 ? dto.CreditCardDetails.ExpiryMonth : null;
            account.CreditCardDetails.ExpiryYear = dto.CreditCardDetails.ExpiryYear is >= 2000 and <= 2100 ? dto.CreditCardDetails.ExpiryYear : null;
            account.CreditCardDetails.RewardPointValueRupees = dto.CreditCardDetails.RewardPointValueRupees > 0 ? dto.CreditCardDetails.RewardPointValueRupees : 0.25m;
            account.CreditCardDetails.MinimumDueAmount = dto.CreditCardDetails.MinimumDueAmount;
            account.CreditCardDetails.DueDate = dto.CreditCardDetails.DueDate;
            account.CreditCardDetails.StatementClosingDate = dto.CreditCardDetails.StatementClosingDate;
            account.CreditCardDetails.AnnualFee = dto.CreditCardDetails.AnnualFee;
            account.CreditCardDetails.InterestRate = dto.CreditCardDetails.InterestRate;
        }
        else if (account.CreditCardDetails != null)
        {
            _context.CreditCardDetails.Remove(account.CreditCardDetails);
        }

        // Loan
        if (categoryType == AccountType.Loan && dto.LoanDetails != null)
        {
            if (account.LoanDetails == null)
            {
                account.LoanDetails = new LoanDetails { AccountId = account.Id };
                _context.LoanDetails.Add(account.LoanDetails);
            }
            account.LoanDetails.PrincipalAmount = dto.LoanDetails.PrincipalAmount;
            account.LoanDetails.InterestRate = dto.LoanDetails.InterestRate;
            account.LoanDetails.EmiAmount = dto.LoanDetails.EmiAmount;
            account.LoanDetails.TenureMonths = dto.LoanDetails.TenureMonths;
            account.LoanDetails.NextEmiDueDate = dto.LoanDetails.NextEmiDueDate;
            account.LoanDetails.StartDate = dto.LoanDetails.StartDate;
            account.LoanDetails.DesignatedPayingAccountId = dto.LoanDetails.DesignatedPayingAccountId;
            account.LoanDetails.AutoDeduct = dto.LoanDetails.AutoDeduct;
            account.LoanDetails.InterestType = dto.LoanDetails.InterestType;
            account.LoanDetails.PrepaymentChargePercent = dto.LoanDetails.PrepaymentChargePercent;
            account.LoanDetails.ForeclosureChargePercent = dto.LoanDetails.ForeclosureChargePercent;
            if (dto.LoanDetails.AccountNumber != null)
                account.LoanDetails.AccountNumber = dto.LoanDetails.AccountNumber.Trim().Length == 0 ? null : dto.LoanDetails.AccountNumber.Trim();
        }
        else if (account.LoanDetails != null)
        {
            _context.LoanDetails.Remove(account.LoanDetails);
        }

        // Bank
        if (categoryType == AccountType.Bank && dto.BankAccountDetails != null)
        {
            if (account.BankAccountDetails == null)
            {
                account.BankAccountDetails = new BankAccountDetails { AccountId = account.Id };
                _context.BankAccountDetails.Add(account.BankAccountDetails);
            }
            account.BankAccountDetails.InterestRate = dto.BankAccountDetails.InterestRate;
            account.BankAccountDetails.InterestFrequency = dto.BankAccountDetails.InterestFrequency;
            account.BankAccountDetails.MinimumBalance = dto.BankAccountDetails.MinimumBalance;
            account.BankAccountDetails.InterestCreditDay = dto.BankAccountDetails.InterestCreditDay is >= 1 and <= 31 ? dto.BankAccountDetails.InterestCreditDay : null;
            account.BankAccountDetails.AutoPostInterest = dto.BankAccountDetails.AutoPostInterest;
        }
        else if (account.BankAccountDetails != null)
        {
            _context.BankAccountDetails.Remove(account.BankAccountDetails);
        }

        // Investment
        if (categoryType == AccountType.Investment && dto.InvestmentDetails != null)
        {
            if (account.InvestmentDetails == null)
            {
                account.InvestmentDetails = new InvestmentDetails { AccountId = account.Id };
                _context.InvestmentDetails.Add(account.InvestmentDetails);
            }
            account.InvestmentDetails.Kind = dto.InvestmentDetails.Kind;
            if (dto.InvestmentDetails.Symbol != null)
                account.InvestmentDetails.Symbol = dto.InvestmentDetails.Symbol.Trim().Length == 0 ? null : dto.InvestmentDetails.Symbol.Trim();
            if (dto.InvestmentDetails.AccountNumber != null)
                account.InvestmentDetails.AccountNumber = dto.InvestmentDetails.AccountNumber.Trim().Length == 0 ? null : dto.InvestmentDetails.AccountNumber.Trim();
        }
        else if (categoryType != AccountType.Investment && account.InvestmentDetails != null)
        {
            _context.InvestmentDetails.Remove(account.InvestmentDetails);
        }

        // Debit Cards (many cards to one Bank account)
        if (categoryType == AccountType.Bank && dto.DebitCards != null)
        {
            _context.DebitCards.RemoveRange(account.DebitCards);
            account.DebitCards.Clear();
            foreach (var cardDto in dto.DebitCards)
            {
                var network = string.IsNullOrWhiteSpace(cardDto.CardNetwork) ? null : cardDto.CardNetwork.Trim();
                var tier = string.IsNullOrWhiteSpace(cardDto.CardTier) ? null : cardDto.CardTier.Trim();
                var label = string.IsNullOrWhiteSpace(cardDto.Label) ? null : cardDto.Label.Trim();
                var digits = new string((cardDto.Last4 ?? "").Where(char.IsDigit).ToArray());
                var last4 = digits.Length > 0 ? digits[^Math.Min(4, digits.Length)..] : null;
                var expMonth = cardDto.ExpiryMonth is >= 1 and <= 12 ? cardDto.ExpiryMonth : null;
                var expYear = cardDto.ExpiryYear is >= 2000 and <= 2100 ? cardDto.ExpiryYear : null;

                if (network == null && tier == null && label == null && last4 == null && expMonth == null && expYear == null)
                    continue;

                var entity = new DebitCard
                {
                    AccountId = account.Id,
                    Label = label,
                    CardNetwork = network,
                    CardTier = tier,
                    Last4 = last4,
                    ExpiryMonth = expMonth,
                    ExpiryYear = expYear
                };
                account.DebitCards.Add(entity);
                _context.DebitCards.Add(entity);
            }
        }
        else if (categoryType != AccountType.Bank && account.DebitCards.Count > 0)
        {
            _context.DebitCards.RemoveRange(account.DebitCards);
            account.DebitCards.Clear();
        }
    }

    public async Task<Result<bool>> DeleteAccountAsync(string userId, int accountId)
    {
        var account = await _context.Accounts.FindAsync(accountId);
        if (account == null || account.UserId != userId)
            return Result.Failure<bool>(new Error("Account.NotFound", "Account not found."));

        account.IsDeleted = true;
        account.DeletedAt = DateTime.UtcNow;
        _context.Accounts.Update(account);

        // Scheduled items pointing at a deleted account would fail every night forever: switch them off.
        var orphaned = await _context.RecurringTransactions
            .Where(r => r.UserId == userId && r.AccountId == accountId && r.IsActive)
            .ToListAsync();
        foreach (var r in orphaned) r.IsActive = false;

        await _context.SaveChangesAsync();

        await _cache.InvalidateDashboardAsync(userId); // Invalidate net worth
        return Result.Success(true);
    }

    public async Task<Result<bool>> MergeAccountsAsync(string userId, MergeAccountsDto dto)
    {
        if (dto.SourceAccountId == dto.TargetAccountId)
            return Result.Failure<bool>(new Error("Account.SameAccount", "Cannot merge an account into itself."));

        var source = await _context.Accounts.FindAsync(dto.SourceAccountId);
        var target = await _context.Accounts.FindAsync(dto.TargetAccountId);

        if (source == null || source.UserId != userId || target == null || target.UserId != userId)
            return Result.Failure<bool>(new Error("Account.NotFound", "One or both accounts could not be found."));

        // Move every transaction from source to target — this is the
        // actual merge. Nothing about individual transactions changes
        // except which account they belong to.
        var affectedTransactions = await _context.Transactions
            .Where(t => t.AccountId == dto.SourceAccountId)
            .ToListAsync();

        foreach (var transaction in affectedTransactions)
        {
            transaction.AccountId = dto.TargetAccountId;
        }
        _context.Transactions.UpdateRange(affectedTransactions);

        // Scheduled items follow their transactions to the surviving account.
        var movedRecurring = await _context.RecurringTransactions
            .Where(r => r.UserId == userId && r.AccountId == dto.SourceAccountId)
            .ToListAsync();
        foreach (var r in movedRecurring) r.AccountId = dto.TargetAccountId;

        // Sets the balance directly rather than deriving it — deliberately
        // NOT subject to the negative-balance guard from earlier. A merge
        // is a data-correction/consolidation action with the user seeing
        // both original balances before confirming, same reasoning as why
        // DeleteTransactionAsync is also exempt from that guard: forcing
        // extra hoops on a correction the user explicitly chose isn't
        // protection, it's friction.
        // The user may still choose the final balance, but any difference from "both balances added together"
        // is written to the ledger as a visible adjustment, so the balance always equals the sum of its transactions.
        var expected = source.Balance + target.Balance;
        var mergeDelta = dto.FinalBalance - expected;
        if (mergeDelta != 0)
        {
            _context.Transactions.Add(new Transaction
            {
                Description = "Balance Adjustment — account merge",
                Amount = Math.Abs(mergeDelta),
                Date = DateTime.UtcNow,
                Type = mergeDelta > 0 ? TransactionType.Income : TransactionType.Expense,
                AccountId = dto.TargetAccountId,
                UserId = userId,
                IsBalanceAdjustment = true,
                Kind = TransactionKind.BalanceAdjustment,
                TransferGroupId = Guid.NewGuid()
            });
        }

        target.Balance = dto.FinalBalance;
        _context.Accounts.Update(target);

        // Retire the source account
        source.IsDeleted = true;
        source.DeletedAt = DateTime.UtcNow;
        _context.Accounts.Update(source);

        var mergeSave = await ConcurrencySafeSave.TrySaveChangesAsync(_context);
        if (mergeSave.IsFailure)
            return Result.Failure<bool>(mergeSave.Error);
        await _cache.InvalidateDashboardAsync(userId);

        return Result.Success(true);
    }

    public async Task<Result<bool>> SetArchivedStatusAsync(string userId, int accountId, bool isArchived)
    {
        var account = await _context.Accounts.FindAsync(accountId);
        if (account == null || account.UserId != userId)
            return Result.Failure<bool>(new Error("Account.NotFound", "Account not found."));

        account.IsArchived = isArchived;
        _context.Accounts.Update(account);
        await _context.SaveChangesAsync();
        await _cache.InvalidateDashboardAsync(userId);

        return Result.Success(true);
    }

    public async Task<Result<AccountDto>> AdjustBalanceAsync(string userId, AdjustBalanceDto dto)
    {
        var account = await _context.Accounts
            .Include(a => a.AccountCategory)
            .FirstOrDefaultAsync(a => a.Id == dto.AccountId);

        if (account == null || account.UserId != userId)
            return Result.Failure<AccountDto>(new Error("Account.NotFound", "Account not found."));

        var delta = dto.NewBalance - account.Balance;

        if (delta == 0)
            return Result.Failure<AccountDto>(new Error("Adjustment.NoChange", "The new balance matches the current balance — nothing to adjust."));

        var reasonText = string.IsNullOrWhiteSpace(dto.Reason)
            ? "Balance Adjustment"
            : $"Balance Adjustment — {dto.Reason.Trim()}";

        var adjustmentTransaction = new Transaction
        {
            Description = reasonText,
            Amount = Math.Abs(delta),
            Date = DateTime.UtcNow,
            Type = delta > 0 ? TransactionType.Income : TransactionType.Expense,
            AccountId = dto.AccountId,
            UserId = userId,
            IsBalanceAdjustment = true,
            Kind = TransactionKind.BalanceAdjustment,

            // Reuses the existing transfer-exclusion mechanism rather
            // than adding a second, parallel filter to every one of the
            // ~10 places that already check TransferGroupId == null.
            TransferGroupId = Guid.NewGuid()
        };

        _context.Transactions.Add(adjustmentTransaction);

        // Set directly to the target rather than applying the delta —
        // avoids any possible floating-point drift between the two
        // approaches, and guarantees the result is exactly what was typed.
        account.Balance = dto.NewBalance;
        _context.Accounts.Update(account);

        var saveResult = await ConcurrencySafeSave.TrySaveChangesAsync(_context);
        if (saveResult.IsFailure)
            return Result.Failure<AccountDto>(saveResult.Error);

        await _cache.InvalidateDashboardAsync(userId);

        return Result.Success(MapToDto(account, account.AccountCategory));
    }

    public async Task<Result<int>> BackfillOpeningBalancesAsync(string userId)
    {
        var accounts = await _context.Accounts
            .Where(a => a.UserId == userId)
            .ToListAsync();

        int created = 0;
        foreach (var account in accounts)
        {
            var alreadyHasOne = await _context.Transactions
                .AnyAsync(t => t.AccountId == account.Id && t.IsOpeningBalance);
            if (alreadyHasOne) continue;

            var existingTransactionsNetEffect = await _context.Transactions
                .Where(t => t.AccountId == account.Id)
                .SumAsync(t => t.Type == TransactionType.Income ? t.Amount : -t.Amount);

            var impliedOpeningBalance = account.Balance - existingTransactionsNetEffect;

            if (impliedOpeningBalance == 0) continue;

            // Dated one day before this account's earliest transaction
            // (or its own creation date if it has none at all), so it
            // always correctly sorts as "before everything else" —
            // including in any date-ordered "Brought Forward" query.
            var earliestTransactionDate = await _context.Transactions
                .Where(t => t.AccountId == account.Id)
                .OrderBy(t => t.Date)
                .Select(t => (DateTime?)t.Date)
                .FirstOrDefaultAsync();

            var backfillDate = (earliestTransactionDate ?? account.CreatedAt).AddDays(-1);

            _context.Transactions.Add(new Transaction
            {
                Description = "Opening Balance (backfilled)",
                Amount = Math.Abs(impliedOpeningBalance),
                Date = backfillDate,
                Type = impliedOpeningBalance > 0 ? TransactionType.Income : TransactionType.Expense,
                AccountId = account.Id,
                UserId = userId,
                IsOpeningBalance = true,
                Kind = TransactionKind.OpeningBalance,
                TransferGroupId = Guid.NewGuid()
            });
            created++;
        }

        await _context.SaveChangesAsync();
        await _cache.InvalidateDashboardAsync(userId);
        return Result.Success(created);
    }

    internal static string? MaskNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        return trimmed.Length <= 4 ? "••••" : $"••••{trimmed[^4..]}";
    }

    public async Task<Result<string?>> GetSensitiveAccountNumberAsync(string userId, int accountId)
    {
        var account = await _context.Accounts.AsNoTracking()
            .Include(a => a.AccountCategory)
            .Include(a => a.LoanDetails)
            .Include(a => a.InvestmentDetails)
            .FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId && !a.IsDeleted);

        if (account == null)
            return Result.Failure<string?>(new Error("Account.NotFound", "Account not found."));

        var type = account.AccountCategory?.AccountType;
        var number = type == AccountType.Loan
            ? account.LoanDetails?.AccountNumber
            : type == AccountType.Investment
                ? account.InvestmentDetails?.AccountNumber
                : null;

        return Result.Success(number);
    }

    private AccountDto MapToDto(Account a, Domain.Entities.AccountCategory? categoryOverride = null)
    {
        var category = categoryOverride ?? a.AccountCategory;

        return new AccountDto
        {
            Id = a.Id,
            Name = a.Name,
            Balance = a.Balance,
            AccountCategoryName = category?.Name ?? "",
            AccountCategoryId = a.AccountCategoryId,
            IsArchived = a.IsArchived,
            Purpose = a.Purpose,
            CashRole = a.CashRole,
            IsLiability = category?.IsLiability ?? false,
            AccountType = category?.AccountType ?? AccountType.Other,
            CreditCardDetails = a.CreditCardDetails is null ? null : new CreditCardDetailsDto
            {
                CreditLimit = a.CreditCardDetails.CreditLimit,
                CardNetwork = a.CreditCardDetails.CardNetwork,
                CardTier = a.CreditCardDetails.CardTier,
                Last4 = a.CreditCardDetails.Last4,
                ExpiryMonth = a.CreditCardDetails.ExpiryMonth,
                ExpiryYear = a.CreditCardDetails.ExpiryYear,
                RewardPointValueRupees = a.CreditCardDetails.RewardPointValueRupees,
                MinimumDueAmount = a.CreditCardDetails.MinimumDueAmount,
                DueDate = a.CreditCardDetails.DueDate,
                StatementClosingDate = a.CreditCardDetails.StatementClosingDate,
                AnnualFee = a.CreditCardDetails.AnnualFee,
                InterestRate = a.CreditCardDetails.InterestRate
            },
            LoanDetails = a.LoanDetails is null ? null : new LoanDetailsDto
            {
                PrincipalAmount = a.LoanDetails.PrincipalAmount,
                InterestRate = a.LoanDetails.InterestRate,
                EmiAmount = a.LoanDetails.EmiAmount,
                TenureMonths = a.LoanDetails.TenureMonths,
                NextEmiDueDate = a.LoanDetails.NextEmiDueDate,
                StartDate = a.LoanDetails.StartDate,
                DesignatedPayingAccountId = a.LoanDetails.DesignatedPayingAccountId,
                AutoDeduct = a.LoanDetails.AutoDeduct,
                InterestType = a.LoanDetails.InterestType,
                PrepaymentChargePercent = a.LoanDetails.PrepaymentChargePercent,
                ForeclosureChargePercent = a.LoanDetails.ForeclosureChargePercent,
                MaskedAccountNumber = MaskNumber(a.LoanDetails.AccountNumber),
                HasAccountNumber = !string.IsNullOrWhiteSpace(a.LoanDetails.AccountNumber)
            },
            BankAccountDetails = a.BankAccountDetails is null ? null : new BankAccountDetailsDto
            {
                InterestRate = a.BankAccountDetails.InterestRate,
                InterestFrequency = a.BankAccountDetails.InterestFrequency,
                MinimumBalance = a.BankAccountDetails.MinimumBalance,
                InterestCreditDay = a.BankAccountDetails.InterestCreditDay,
                AutoPostInterest = a.BankAccountDetails.AutoPostInterest
            },
            InvestmentDetails = a.InvestmentDetails is null ? null : new InvestmentDetailsDto
            {
                Kind = a.InvestmentDetails.Kind,
                Symbol = a.InvestmentDetails.Symbol,
                MaskedAccountNumber = MaskNumber(a.InvestmentDetails.AccountNumber),
                HasAccountNumber = !string.IsNullOrWhiteSpace(a.InvestmentDetails.AccountNumber)
            },
            DebitCards = a.DebitCards.Select(c => new DebitCardDto
            {
                Id = c.Id,
                Label = c.Label,
                CardNetwork = c.CardNetwork,
                CardTier = c.CardTier,
                Last4 = c.Last4,
                ExpiryMonth = c.ExpiryMonth,
                ExpiryYear = c.ExpiryYear
            }).ToList()
        };
    }

    private string ToTitleCase(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return input;
        return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(input.ToLower());
    }
}
