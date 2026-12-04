using Application.Common.Helpers;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Accounts;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Application.Services;

/// <summary>Cashback, payment-app wallets, expiry engine and smart optimiser.</summary>
public partial class AccountService
{
    public async Task<Result<CashbackInsightsDto>> GetCashbackInsightsAsync(
        string userId, int? accountId = null, int? month = null, int? year = null)
    {
        var query = _context.CreditCardPayments
            .Where(p => p.UserId == userId);

        if (accountId.HasValue)
            query = query.Where(p => p.CreditCardAccountId == accountId.Value);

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
        var fromPayments = await _context.CreditCardPayments
            .Where(p => p.UserId == userId && p.PaymentAppName != null)
            .Select(p => p.PaymentAppName!)
            .Distinct()
            .ToListAsync();

        var fromProfiles = await _context.CashbackWalletProfiles
            .Where(p => p.UserId == userId && !p.IsDeleted && p.Status != CashbackWalletStatus.Archived)
            .Select(p => p.PaymentAppName)
            .ToListAsync();

        var names = fromPayments.Concat(fromProfiles).Distinct().OrderBy(n => n).ToList();
        return Result.Success(names);
    }

    private static DateTime? ComputeExpiresAt(CashbackWalletProfile? profile, DateTime date)
    {
        if (profile == null || !profile.ExpiryDuration.HasValue || profile.ExpiryDuration.Value <= 0)
            return null;

        return profile.ExpiryMode switch
        {
            CashbackExpiryMode.FixedDays => date.AddDays(profile.ExpiryDuration.Value),
            CashbackExpiryMode.FixedMonths => date.AddMonths(profile.ExpiryDuration.Value),
            CashbackExpiryMode.FixedYears => date.AddYears(profile.ExpiryDuration.Value),
            _ => null
        };
    }

    private static bool IsCreditEntry(PaymentAppWalletEntryType t) =>
        t == PaymentAppWalletEntryType.Earned || t == PaymentAppWalletEntryType.Refund;

    private async Task ProcessAutoExpiryAsync(string userId, List<PaymentAppWalletLedgerEntry> entries)
    {
        var now = DateTime.UtcNow;
        var added = false;

        foreach (var group in entries.GroupBy(e => e.PaymentAppName))
        {
            var consumed = group.Where(e => !IsCreditEntry(e.Type)).Sum(e => e.Amount);
            var credits = group.Where(e => IsCreditEntry(e.Type))
                .OrderBy(e => e.Date).ThenBy(e => e.Id).ToList();

            foreach (var c in credits)
            {
                var usedFromThis = Math.Min(c.Amount, consumed);
                consumed = Math.Max(0, consumed - usedFromThis);
                var unspent = c.Amount - usedFromThis;

                if (c.ExpiresAt.HasValue && c.ExpiresAt.Value <= now && !c.IsExpiredProcessed)
                {
                    c.IsExpiredProcessed = true;
                    added = true;
                    if (unspent > 0)
                    {
                        var expEntry = new PaymentAppWalletLedgerEntry
                        {
                            UserId = userId,
                            PaymentAppName = group.Key,
                            Amount = unspent,
                            Type = PaymentAppWalletEntryType.Expired,
                            Date = c.ExpiresAt.Value,
                            Source = "Auto-Expiry",
                            Notes = $"Batch from {c.Date:dd MMM yyyy} expired",
                            IsExpiredProcessed = true
                        };
                        _context.PaymentAppWalletLedgerEntries.Add(expEntry);
                        entries.Add(expEntry);
                    }
                }
            }
        }

        if (added)
            await _context.SaveChangesAsync();
    }

    private static PaymentAppWalletDto BuildWalletDto(
        string appName,
        CashbackWalletProfile? profile,
        List<PaymentAppWalletLedgerEntry> entries)
    {
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var in7 = now.AddDays(7);
        var in30 = now.AddDays(30);

        var totalEarned = entries.Where(e => e.Type == PaymentAppWalletEntryType.Earned || e.Type == PaymentAppWalletEntryType.Refund).Sum(e => e.Amount);
        var totalApplied = entries.Where(e => e.Type == PaymentAppWalletEntryType.Applied).Sum(e => e.Amount);
        var totalExpired = entries.Where(e => e.Type == PaymentAppWalletEntryType.Expired).Sum(e => e.Amount);
        var totalReversal = entries.Where(e => e.Type == PaymentAppWalletEntryType.Reversal).Sum(e => e.Amount);
        var currentBalance = Math.Max(0, totalEarned - totalApplied - totalExpired - totalReversal);

        var earnedThisMonth = entries.Where(e => (e.Type == PaymentAppWalletEntryType.Earned || e.Type == PaymentAppWalletEntryType.Refund) && e.Date >= monthStart).Sum(e => e.Amount);
        var usedThisMonth = entries.Where(e => e.Type == PaymentAppWalletEntryType.Applied && e.Date >= monthStart).Sum(e => e.Amount);

        // FIFO unspent batches to calculate expiring in 7/30 days and next expiry date
        var consumed = totalApplied + totalExpired + totalReversal;
        decimal expiring30 = 0, expiring7 = 0;
        DateTime? nextExpiry = null;

        foreach (var c in entries.Where(e => IsCreditEntry(e.Type)).OrderBy(e => e.Date).ThenBy(e => e.Id))
        {
            var used = Math.Min(c.Amount, consumed);
            consumed = Math.Max(0, consumed - used);
            var unspent = c.Amount - used;
            if (unspent > 0 && c.ExpiresAt.HasValue && c.ExpiresAt.Value > now)
            {
                if (!nextExpiry.HasValue || c.ExpiresAt.Value < nextExpiry.Value)
                    nextExpiry = c.ExpiresAt.Value;
                if (c.ExpiresAt.Value <= in30) expiring30 += unspent;
                if (c.ExpiresAt.Value <= in7) expiring7 += unspent;
            }
        }

        var walletType = profile?.WalletType ?? CashbackWalletType.Cash;
        var ratio = profile?.PointsToRupeeRatio > 0 ? profile.PointsToRupeeRatio : 1.0m;
        var rupeeValue = walletType == CashbackWalletType.Points
            ? Math.Round(currentBalance * ratio, 2)
            : currentBalance;

        return new PaymentAppWalletDto
        {
            PaymentAppName = appName,
            CurrentBalance = currentBalance,
            RupeeValue = rupeeValue,
            WalletType = walletType,
            PointsToRupeeRatio = ratio,
            ExpiryMode = profile?.ExpiryMode ?? CashbackExpiryMode.Lifetime,
            ExpiryDuration = profile?.ExpiryDuration,
            Status = profile?.Status ?? CashbackWalletStatus.Active,
            ExpiringIn30Days = expiring30,
            ExpiringIn7Days = expiring7,
            NextExpiryDate = nextExpiry,
            TotalEarned = totalEarned,
            TotalApplied = totalApplied,
            TotalExpired = totalExpired,
            EarnedThisMonth = earnedThisMonth,
            UsedThisMonth = usedThisMonth,
            MinBillAmount = profile?.MinBillAmount,
            MaxRedemptionAmount = profile?.MaxRedemptionAmount,
            MaxRedemptionPercent = profile?.MaxRedemptionPercent,
            ConvenienceFee = profile?.ConvenienceFee,
            ExpectedNewCashbackPercent = profile?.ExpectedNewCashbackPercent,
            EligibleCategories = profile?.EligibleCategories,
            Notes = profile?.Notes,
            LastVerifiedAt = profile?.LastVerifiedAt
        };
    }

    public async Task<Result<List<PaymentAppWalletDto>>> GetPaymentAppWalletsAsync(string userId, bool includeRecent = true)
    {
        var profiles = await _context.CashbackWalletProfiles
            .Where(p => p.UserId == userId && !p.IsDeleted)
            .ToListAsync();

        var entries = await _context.PaymentAppWalletLedgerEntries
            .Where(e => e.UserId == userId && !e.IsDeleted)
            .ToListAsync();

        await ProcessAutoExpiryAsync(userId, entries);

        var profileMap = profiles.ToDictionary(p => p.PaymentAppName, StringComparer.OrdinalIgnoreCase);
        var entryGroups = entries.GroupBy(e => e.PaymentAppName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var allApps = profileMap.Keys.Union(entryGroups.Keys, StringComparer.OrdinalIgnoreCase);
        var wallets = allApps
            .Select(app =>
            {
                profileMap.TryGetValue(app, out var prof);
                entryGroups.TryGetValue(app, out var list);
                var dto = BuildWalletDto(prof?.PaymentAppName ?? app, prof, list ?? new List<PaymentAppWalletLedgerEntry>());
                if (includeRecent && list != null)
                {
                    dto.RecentEntries = list.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
                        .Take(10)
                        .Select(e => new PaymentAppWalletLedgerEntryDto
                        {
                            Id = e.Id,
                            Amount = e.Amount,
                            Date = e.Date,
                            ExpiresAt = e.ExpiresAt,
                            Source = e.Source,
                            Notes = e.Notes,
                            Type = e.Type.ToString(),
                            CreditCardPaymentId = e.CreditCardPaymentId
                        }).ToList();
                }
                return dto;
            })
            .OrderBy(w => w.Status == CashbackWalletStatus.Archived ? 1 : 0)
            .ThenByDescending(w => w.RupeeValue)
            .ThenBy(w => w.PaymentAppName)
            .ToList();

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
                Id = e.Id,
                Amount = e.Amount,
                Date = e.Date,
                ExpiresAt = e.ExpiresAt,
                Source = e.Source,
                Notes = e.Notes,
                Type = e.Type.ToString(),
                CreditCardPaymentId = e.CreditCardPaymentId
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

        var entries = await WalletEntries(userId, app).ToListAsync();
        var profile = await _context.CashbackWalletProfiles
            .FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDeleted && p.PaymentAppName == app);

        if (entries.Count == 0 && profile == null)
            return Result.Failure<decimal>(new Error("Wallet.NotFound", "This wallet no longer exists."));

        var current = entries.Sum(e => IsCreditEntry(e.Type) ? e.Amount : -e.Amount);
        if (current != dto.ExpectedBalance)
            return Result.Failure<decimal>(new Error("Wallet.BalanceChanged", "The wallet balance changed. Reload it and try again."));

        var difference = dto.Balance - current;
        if (difference != 0)
        {
            var now = DateTime.UtcNow;
            _context.PaymentAppWalletLedgerEntries.Add(new PaymentAppWalletLedgerEntry
            {
                UserId = userId,
                PaymentAppName = app,
                Date = now,
                Amount = Math.Abs(difference),
                Type = difference > 0 ? PaymentAppWalletEntryType.Earned : PaymentAppWalletEntryType.Applied,
                ExpiresAt = difference > 0 ? ComputeExpiresAt(profile, now) : null,
                Source = "Balance Adjustment",
                Notes = "Manual balance reconciliation"
            });
        }

        if (profile != null)
            profile.LastVerifiedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        if (transaction != null) await transaction.CommitAsync();
        return Result.Success(dto.Balance);
    }

    public async Task<Result<PaymentAppWalletDto>> UpsertCashbackWalletProfileAsync(string userId, UpsertCashbackWalletProfileDto dto)
    {
        var name = dto.PaymentAppName?.Trim();
        if (string.IsNullOrEmpty(name))
            return Result.Failure<PaymentAppWalletDto>(new Error("Wallet.InvalidName", "Wallet name is required."));

        if (dto.PointsToRupeeRatio <= 0)
            return Result.Failure<PaymentAppWalletDto>(new Error("Wallet.InvalidRatio", "Conversion ratio must be greater than zero."));

        var lookupName = string.IsNullOrWhiteSpace(dto.OriginalPaymentAppName) ? name : dto.OriginalPaymentAppName.Trim();
        var profile = await _context.CashbackWalletProfiles
            .FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDeleted && p.PaymentAppName == lookupName);

        var isNew = profile == null;
        if (profile == null)
        {
            profile = new CashbackWalletProfile
            {
                UserId = userId,
                PaymentAppName = name
            };
            _context.CashbackWalletProfiles.Add(profile);
        }
        else if (!string.Equals(profile.PaymentAppName, name, StringComparison.Ordinal))
        {
            // Rename existing ledger entries to match updated app name
            var oldEntries = await WalletEntries(userId, profile.PaymentAppName).ToListAsync();
            foreach (var e in oldEntries) e.PaymentAppName = name;
            profile.PaymentAppName = name;
        }

        profile.WalletType = dto.WalletType;
        profile.PointsToRupeeRatio = dto.WalletType == CashbackWalletType.Points ? dto.PointsToRupeeRatio : 1.0m;
        profile.ExpiryMode = dto.ExpiryMode;
        profile.ExpiryDuration = (dto.ExpiryMode is CashbackExpiryMode.FixedDays or CashbackExpiryMode.FixedMonths or CashbackExpiryMode.FixedYears)
            ? dto.ExpiryDuration
            : null;
        profile.Status = dto.Status;
        profile.MinBillAmount = dto.MinBillAmount;
        profile.MaxRedemptionAmount = dto.MaxRedemptionAmount;
        profile.MaxRedemptionPercent = dto.MaxRedemptionPercent;
        profile.ConvenienceFee = dto.ConvenienceFee;
        profile.ExpectedNewCashbackPercent = dto.ExpectedNewCashbackPercent;
        profile.EligibleCategories = string.IsNullOrWhiteSpace(dto.EligibleCategories) ? null : dto.EligibleCategories.Trim();
        profile.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();
        profile.LastVerifiedAt = DateTime.UtcNow;

        if (isNew && dto.InitialBalance is > 0)
        {
            var hasEntries = await WalletEntries(userId, name).AnyAsync();
            if (!hasEntries)
            {
                var now = DateTime.UtcNow;
                _context.PaymentAppWalletLedgerEntries.Add(new PaymentAppWalletLedgerEntry
                {
                    UserId = userId,
                    PaymentAppName = name,
                    Amount = dto.InitialBalance.Value,
                    Type = PaymentAppWalletEntryType.Earned,
                    Date = now,
                    ExpiresAt = ComputeExpiresAt(profile, now),
                    Source = "Opening Balance",
                    Notes = "Initial wallet balance"
                });
            }
        }

        await _context.SaveChangesAsync();

        var entries = await WalletEntries(userId, name).ToListAsync();
        return Result.Success(BuildWalletDto(name, profile, entries));
    }

    public async Task<Result<PaymentAppWalletLedgerEntryDto>> RecordWalletTransactionAsync(string userId, RecordWalletTransactionDto dto)
    {
        var app = dto.PaymentAppName?.Trim();
        if (string.IsNullOrEmpty(app) || dto.Amount <= 0)
            return Result.Failure<PaymentAppWalletLedgerEntryDto>(new Error("Wallet.InvalidTransaction", "Wallet name and a positive amount are required."));

        var profile = await _context.CashbackWalletProfiles
            .FirstOrDefaultAsync(p => p.UserId == userId && !p.IsDeleted && p.PaymentAppName == app);

        if (profile == null)
        {
            profile = new CashbackWalletProfile { UserId = userId, PaymentAppName = app };
            _context.CashbackWalletProfiles.Add(profile);
        }

        var entries = await WalletEntries(userId, app).ToListAsync();
        var current = Math.Max(0, entries.Sum(e => IsCreditEntry(e.Type) ? e.Amount : -e.Amount));
        if (!IsCreditEntry(dto.Type) && dto.Amount > current)
            return Result.Failure<PaymentAppWalletLedgerEntryDto>(new Error("Wallet.InsufficientBalance", $"Insufficient wallet balance ({current:F2} available)."));

        var date = dto.Date ?? DateTime.UtcNow;
        var expiresAt = dto.Type == PaymentAppWalletEntryType.Earned
            ? (dto.ExpiresAt ?? ComputeExpiresAt(profile, date))
            : null;

        var entry = new PaymentAppWalletLedgerEntry
        {
            UserId = userId,
            PaymentAppName = app,
            Amount = dto.Amount,
            Type = dto.Type,
            Date = date,
            ExpiresAt = expiresAt,
            Source = string.IsNullOrWhiteSpace(dto.Source) ? null : dto.Source.Trim(),
            Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim()
        };

        _context.PaymentAppWalletLedgerEntries.Add(entry);
        profile.LastVerifiedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return Result.Success(new PaymentAppWalletLedgerEntryDto
        {
            Id = entry.Id,
            Amount = entry.Amount,
            Type = entry.Type.ToString(),
            Date = entry.Date,
            ExpiresAt = entry.ExpiresAt,
            Source = entry.Source,
            Notes = entry.Notes,
            CreditCardPaymentId = entry.CreditCardPaymentId
        });
    }

    public async Task<Result<List<WalletRecommendationDto>>> RecommendWalletsAsync(string userId, WalletRecommendationRequestDto dto)
    {
        if (dto.BillAmount <= 0)
            return Result.Success(new List<WalletRecommendationDto>());

        var walletsRes = await GetPaymentAppWalletsAsync(userId, includeRecent: false);
        if (walletsRes.IsFailure)
            return Result.Failure<List<WalletRecommendationDto>>(walletsRes.Error);

        var now = DateTime.UtcNow;
        var categoryFilter = dto.Category?.Trim();
        var recs = new List<WalletRecommendationDto>();

        foreach (var w in walletsRes.Value.Where(x => x.Status == CashbackWalletStatus.Active && x.RupeeValue > 0))
        {
            var eligible = true;
            string? note = null;

            if (w.MinBillAmount.HasValue && dto.BillAmount < w.MinBillAmount.Value)
            {
                eligible = false;
                note = $"Min bill ₹{w.MinBillAmount.Value:N0} required";
            }
            else if (!string.IsNullOrWhiteSpace(categoryFilter) && !string.IsNullOrWhiteSpace(w.EligibleCategories))
            {
                var cats = w.EligibleCategories.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (cats.Length > 0 && !cats.Any(c => c.Equals(categoryFilter, StringComparison.OrdinalIgnoreCase) || c.Equals("All", StringComparison.OrdinalIgnoreCase)))
                {
                    eligible = false;
                    note = $"Only eligible for: {w.EligibleCategories}";
                }
            }

            decimal usable = 0;
            if (eligible)
            {
                usable = Math.Min(w.RupeeValue, dto.BillAmount);
                if (w.MaxRedemptionAmount.HasValue)
                    usable = Math.Min(usable, w.MaxRedemptionAmount.Value);
                if (w.MaxRedemptionPercent.HasValue)
                    usable = Math.Min(usable, Math.Round(dto.BillAmount * w.MaxRedemptionPercent.Value / 100m, 2));
                usable = Math.Max(0, Math.Round(usable, 2));
            }

            var fee = w.ConvenienceFee ?? 0m;
            var payFromPocket = Math.Max(0, dto.BillAmount - usable + fee);
            var expectedNew = eligible && w.ExpectedNewCashbackPercent.HasValue
                ? Math.Round(Math.Max(0, dto.BillAmount - usable) * w.ExpectedNewCashbackPercent.Value / 100m, 2)
                : 0m;
            var netBenefit = usable + expectedNew - fee;
            int? daysLeft = w.NextExpiryDate.HasValue
                ? Math.Max(0, (int)Math.Ceiling((w.NextExpiryDate.Value - now).TotalDays))
                : null;

            recs.Add(new WalletRecommendationDto
            {
                PaymentAppName = w.PaymentAppName,
                WalletType = w.WalletType,
                AvailableRupeeValue = w.RupeeValue,
                CashbackUsable = usable,
                ExpectedNewCashback = expectedNew,
                ConvenienceFee = fee,
                PayFromPocket = payFromPocket,
                NetBenefit = netBenefit,
                NextExpiryDate = w.NextExpiryDate,
                DaysUntilExpiry = daysLeft,
                EligibilityNote = note,
                IsEligible = eligible && usable > 0
            });
        }

        var ordered = dto.Mode switch
        {
            "EarliestExpiry" => recs
                .OrderByDescending(r => r.IsEligible)
                .ThenBy(r => r.DaysUntilExpiry ?? int.MaxValue)
                .ThenByDescending(r => r.NetBenefit)
                .ToList(),
            "MinOutOfPocket" => recs
                .OrderByDescending(r => r.IsEligible)
                .ThenBy(r => r.PayFromPocket)
                .ThenByDescending(r => r.NetBenefit)
                .ToList(),
            _ => recs
                .OrderByDescending(r => r.IsEligible)
                .ThenByDescending(r => r.NetBenefit)
                .ThenBy(r => r.DaysUntilExpiry ?? int.MaxValue)
                .ToList()
        };

        return Result.Success(ordered);
    }
}
