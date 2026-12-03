using Application.Common.Helpers;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Accounts;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Application.Services;

/// <summary>Cashback, payment-app wallets and payment suggestions.</summary>
public partial class AccountService
{
    public async Task<Result<CashbackInsightsDto>> GetCashbackInsightsAsync(
        string userId, int? accountId = null, int? month = null, int? year = null)
    {
        var query = _context.CreditCardPayments
            .Where(p => p.UserId == userId);

        if (accountId.HasValue)
        {
            query = query.Where(p => p.CreditCardAccountId == accountId.Value);
        }

        if (month.HasValue && year.HasValue)
        {
            var monthStart = new DateTime(year.Value, month.Value, 1, 0, 0, 0, DateTimeKind.Utc);
            var monthEnd = monthStart.AddMonths(1).AddTicks(-1);
            query = query.Where(p => p.Date >= monthStart && p.Date <= monthEnd);
        }

        var payments = await query.ToListAsync();

        var byApp = payments
            .Where(p => p.PaymentAppName != null)
            .GroupBy(p => p.PaymentAppName!)
            .Select(g =>
            {
                var totalPaid = g.Sum(p => p.Amount);
                var totalCashback = g.Sum(p => p.CashbackAmount ?? 0);
                return new PaymentAppCashbackDto
                {
                    PaymentAppName = g.Key,
                    TotalPaid = totalPaid,
                    TotalCashback = totalCashback,
                    EffectiveRatePercent = totalPaid > 0 ? Math.Round((totalCashback / totalPaid) * 100, 2) : 0,
                    PaymentCount = g.Count()
                };
            })
            .OrderByDescending(a => a.EffectiveRatePercent)
            .ToList();

        var unclaimedWalletCashback = payments
            .Where(p => p.CashbackType == CashbackType.Indirect)
            .Sum(p => p.CashbackAmount ?? 0);

        return Result.Success(new CashbackInsightsDto
        {
            ByApp = byApp,
            UnclaimedWalletCashback = unclaimedWalletCashback
        });
    }

    public async Task<Result<List<AccountPaymentSuggestionDto>>> GetPaymentSuggestionsAsync(
        string userId, int creditCardAccountId, decimal amount)
    {
        var ccAccount = await _context.Accounts
            .FirstOrDefaultAsync(a => a.Id == creditCardAccountId);

        if (ccAccount == null || ccAccount.UserId != userId)
            return Result.Failure<List<AccountPaymentSuggestionDto>>(new Error(
                "Account.NotFound", "Credit card account not found."));

        var candidateAccounts = await _context.Accounts
            .Include(a => a.AccountCategory)
            .Where(a => a.UserId == userId && a.Id != creditCardAccountId &&
                        a.AccountCategory.AccountType != AccountType.CreditCard)
            .ToListAsync();

        var suggestions = candidateAccounts
            .Select(a => new AccountPaymentSuggestionDto
            {
                AccountId = a.Id,
                AccountName = a.Name,
                Balance = a.Balance,
                HasSufficientBalance = a.Balance >= amount,
                Shortfall = Math.Max(0, amount - a.Balance)
            })
            .OrderByDescending(s => s.Balance)
            .ToList();

        return Result.Success(suggestions);
    }

    public async Task<Result<List<string>>> GetKnownPaymentAppNamesAsync(string userId)
    {
        var names = await _context.CreditCardPayments
            .Where(p => p.UserId == userId && p.PaymentAppName != null)
            .Select(p => p.PaymentAppName!)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync();

        return Result.Success(names);
    }

    public async Task<Result<List<PaymentAppWalletDto>>> GetPaymentAppWalletsAsync(string userId, bool includeRecent = true)
    {
        var wallets = await _context.PaymentAppWalletLedgerEntries
            .Where(e => e.UserId == userId && !e.IsDeleted)
            .GroupBy(e => e.PaymentAppName)
            .Select(g => new PaymentAppWalletDto
            {
                PaymentAppName = g.Key,
                CurrentBalance = g.Sum(e => e.Type == PaymentAppWalletEntryType.Earned ? e.Amount : -e.Amount)
            })
            .OrderByDescending(w => w.CurrentBalance)
            .ThenBy(w => w.PaymentAppName)
            .ToListAsync();

        if (includeRecent)
        {
            foreach (var wallet in wallets)
                wallet.RecentEntries = (await GetPaymentAppWalletHistoryAsync(userId, wallet.PaymentAppName, 1)).Value.Data;
        }
        return Result.Success(wallets);
    }

    private IQueryable<PaymentAppWalletLedgerEntry> WalletEntries(string userId, string app) =>
        _context.PaymentAppWalletLedgerEntries.Where(e => e.UserId == userId && !e.IsDeleted && e.PaymentAppName == app);

    public async Task<Result<PaginatedResult<PaymentAppWalletLedgerEntryDto>>> GetPaymentAppWalletHistoryAsync(
        string userId, string app, int page)
    {
        const int size = 20;
        var query = WalletEntries(userId, app).AsNoTracking();
        var count = await query.CountAsync();
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(count / (double)size)));
        var entries = await query.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync();
        return Result.Success(new PaginatedResult<PaymentAppWalletLedgerEntryDto>(
            entries.Select(e => new PaymentAppWalletLedgerEntryDto
            {
                Id = e.Id, Amount = e.Amount, Date = e.Date,
                Type = e.Type.ToString(), CreditCardPaymentId = e.CreditCardPaymentId
            }).ToList(), count, page, size));
    }

    public async Task<Result<decimal>> AdjustPaymentAppWalletAsync(string userId, AdjustPaymentAppWalletDto dto)
    {
        var app = dto.PaymentAppName?.Trim();
        if (string.IsNullOrEmpty(app) || dto.Balance < 0 || dto.Balance > 9999999999999999.99m
            || decimal.Round(dto.Balance, 2) != dto.Balance)
            return Result.Failure<decimal>(new Error("Wallet.InvalidBalance", "Enter a valid non-negative balance with up to two decimal places."));

        var db = (DbContext)_context;
        var isPostgres = db.Database.ProviderName?.Contains("Npgsql") == true;
        await using var transaction = isPostgres ? await db.Database.BeginTransactionAsync() : null;
        if (isPostgres)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({"cc-payment:" + userId}))");

        var entries = WalletEntries(userId, app);
        if (!await entries.AnyAsync())
            return Result.Failure<decimal>(new Error("Wallet.NotFound", "This wallet no longer exists."));

        var current = await entries.SumAsync(e => e.Type == PaymentAppWalletEntryType.Earned ? e.Amount : -e.Amount);
        if (current != dto.ExpectedBalance)
            return Result.Failure<decimal>(new Error("Wallet.BalanceChanged", "The wallet balance changed. Reload it and try again."));

        var difference = dto.Balance - current;
        if (difference != 0)
        {
            _context.PaymentAppWalletLedgerEntries.Add(new PaymentAppWalletLedgerEntry
            {
                UserId = userId, PaymentAppName = app, Date = DateTime.UtcNow,
                Amount = Math.Abs(difference),
                Type = difference > 0 ? PaymentAppWalletEntryType.Earned : PaymentAppWalletEntryType.Applied
            });
            await _context.SaveChangesAsync();
        }
        if (transaction != null) await transaction.CommitAsync();
        return Result.Success(dto.Balance);
    }
}
