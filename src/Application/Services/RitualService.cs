using Application.Common.Helpers;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Accounts;
using Application.DTOs.SavingsBuckets;
using Application.DTOs.Transactions;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Application.Services;

public class RitualService : IRitualService
{
    private readonly IApplicationDbContext _context;
    private readonly ITransactionService _transactions;
    private readonly ISavingsBucketService _buckets;
    private readonly ICacheService _cache;

    public RitualService(
        IApplicationDbContext context,
        ITransactionService transactions,
        ISavingsBucketService buckets,
        ICacheService cache)
    {
        _context = context;
        _transactions = transactions;
        _buckets = buckets;
        _cache = cache;
    }

    public async Task<Result<List<MoneyRitualDto>>> GetRitualsAsync(string userId, bool includeArchived = false)
    {
        var query = _context.MoneyRituals.AsNoTracking()
            .Include(r => r.SourceAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted))
                .ThenInclude(s => s.TargetAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted))
                .ThenInclude(s => s.TargetBucket)
            .Where(r => r.UserId == userId && !r.IsDeleted);

        if (!includeArchived)
            query = query.Where(r => !r.IsArchived);

        var list = await query
            .OrderByDescending(r => r.LastRunAt ?? r.CreatedAt)
            .ThenBy(r => r.Name)
            .ToListAsync();

        return Result.Success(list.Select(MapDto).ToList());
    }

    public async Task<Result<MoneyRitualDto>> UpsertRitualAsync(string userId, UpsertMoneyRitualDto dto)
    {
        var name = (dto.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return Result.Failure<MoneyRitualDto>(new Error("Ritual.NameRequired", "Give the ritual a name."));

        MoneyRitual ritual;
        if (dto.Id.HasValue && dto.Id.Value > 0)
        {
            ritual = await _context.MoneyRituals
                .Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == dto.Id.Value && r.UserId == userId && !r.IsDeleted)
                ?? null!;
            if (ritual == null)
                return Result.Failure<MoneyRitualDto>(new Error("Ritual.NotFound", "Ritual not found."));

            foreach (var old in ritual.Steps.Where(s => !s.IsDeleted))
            {
                old.IsDeleted = true;
                old.DeletedAt = DateTime.UtcNow;
            }
        }
        else
        {
            ritual = new MoneyRitual { UserId = userId };
            _context.MoneyRituals.Add(ritual);
        }

        ritual.Name = name;
        ritual.Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description.Trim();
        ritual.Icon = string.IsNullOrWhiteSpace(dto.Icon) ? "pi-bolt" : dto.Icon.Trim();
        ritual.SourceAccountId = dto.SourceAccountId;
        ritual.DefaultAmount = dto.DefaultAmount is > 0 ? Math.Round(dto.DefaultAmount.Value, 2) : null;
        ritual.IsArchived = dto.IsArchived;

        int order = 0;
        foreach (var s in dto.Steps)
        {
            if (s.AmountOrPercent <= 0) continue;
            ritual.Steps.Add(new MoneyRitualStep
            {
                SortOrder = order++,
                StepType = s.StepType,
                TargetAccountId = s.StepType == RitualStepType.Transfer ? s.TargetAccountId : null,
                TargetBucketId = s.StepType == RitualStepType.SavingsBucket ? s.TargetBucketId : null,
                AllocationMode = s.AllocationMode,
                AmountOrPercent = Math.Round(s.AmountOrPercent, 2),
                Description = string.IsNullOrWhiteSpace(s.Description) ? null : s.Description.Trim()
            });
        }

        await _context.SaveChangesAsync(default);

        var reloaded = await _context.MoneyRituals.AsNoTracking()
            .Include(r => r.SourceAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.TargetAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.TargetBucket)
            .FirstAsync(r => r.Id == ritual.Id);

        return Result.Success(MapDto(reloaded));
    }

    public async Task<Result<bool>> DeleteRitualAsync(string userId, int id)
    {
        var ritual = await _context.MoneyRituals
            .FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId && !r.IsDeleted);
        if (ritual == null)
            return Result.Failure<bool>(new Error("Ritual.NotFound", "Ritual not found."));

        ritual.IsDeleted = true;
        ritual.DeletedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(default);
        return Result.Success(true);
    }

    public async Task<Result<List<RitualRecommendationStepDto>>> GetRecommendationsAsync(string userId, int? sourceAccountId = null)
    {
        var recommendations = new List<RitualRecommendationStepDto>();

        var accounts = await _context.Accounts.AsNoTracking()
            .Include(a => a.AccountCategory)
            .Include(a => a.LoanDetails)
            .Where(a => a.UserId == userId && !a.IsDeleted && !a.IsArchived)
            .ToListAsync();

        var accountMap = accounts.ToDictionary(a => a.Id);

        // 1. Active SIPs / Investment recurring transfers
        var recurring = await _context.RecurringTransactions.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsDeleted && r.IsActive && r.Type == TransactionType.Expense)
            .ToListAsync();

        foreach (var sip in recurring.Where(r => r.LinkedInvestmentAccountId.HasValue))
        {
            if (!accountMap.TryGetValue(sip.LinkedInvestmentAccountId!.Value, out var invAcc)) continue;
            if (sourceAccountId.HasValue && invAcc.Id == sourceAccountId.Value) continue;
            recommendations.Add(new RitualRecommendationStepDto
            {
                Category = "MF / SIP",
                StepType = RitualStepType.Transfer,
                TargetAccountId = invAcc.Id,
                TargetAccountName = invAcc.Name,
                SuggestedAmount = sip.Amount,
                Reason = $"SIP: {sip.Description}"
            });
        }

        // 2. Loan EMIs with a designated paying account different from source
        foreach (var loan in accounts.Where(a => a.AccountCategory?.AccountType == AccountType.Loan && a.LoanDetails?.EmiAmount is > 0))
        {
            var payingId = loan.LoanDetails!.DesignatedPayingAccountId;
            if (payingId.HasValue && payingId.Value != sourceAccountId && accountMap.TryGetValue(payingId.Value, out var payAcc))
            {
                recommendations.Add(new RitualRecommendationStepDto
                {
                    Category = "Obligation",
                    StepType = RitualStepType.Transfer,
                    TargetAccountId = payAcc.Id,
                    TargetAccountName = payAcc.Name,
                    SuggestedAmount = loan.LoanDetails.EmiAmount!.Value,
                    Reason = $"Cover EMI for {loan.Name}"
                });
            }
        }

        // 3. Savings Buckets (e.g. Emergency Fund) on source or bank accounts
        var buckets = await _context.SavingsBuckets.AsNoTracking()
            .Include(b => b.Account)
            .Where(b => b.UserId == userId && !b.IsDeleted && !b.Account.IsDeleted)
            .OrderBy(b => b.Name)
            .ToListAsync();

        foreach (var bucket in buckets.Take(3))
        {
            var suggested = bucket.TargetAmount.HasValue && bucket.TargetAmount.Value > bucket.AllocatedAmount
                ? Math.Min(10000m, Math.Round((bucket.TargetAmount.Value - bucket.AllocatedAmount) / 6m, 0))
                : 5000m;
            if (suggested <= 0) suggested = 2000m;
            recommendations.Add(new RitualRecommendationStepDto
            {
                Category = "Emergency / Bucket",
                StepType = RitualStepType.SavingsBucket,
                TargetBucketId = bucket.Id,
                TargetBucketName = $"{bucket.Name} ({bucket.Account.Name})",
                SuggestedAmount = suggested,
                Reason = bucket.TargetAmount.HasValue
                    ? $"Target {bucket.TargetAmount.Value:N0} (saved {bucket.AllocatedAmount:N0})"
                    : $"Set aside into {bucket.Name}"
            });
        }

        // 4. Goals linked to an account
        var goals = await _context.Goals.AsNoTracking()
            .Where(g => g.UserId == userId && !g.IsDeleted && g.LinkedAccountId.HasValue)
            .ToListAsync();

        foreach (var g in goals.Take(3))
        {
            if (!accountMap.TryGetValue(g.LinkedAccountId!.Value, out var targetAcc)) continue;
            if (sourceAccountId.HasValue && targetAcc.Id == sourceAccountId.Value) continue;
            if (recommendations.Any(r => r.TargetAccountId == targetAcc.Id)) continue;
            var remaining = Math.Max(0, g.TargetAmount - Math.Max(0, targetAcc.Balance));
            if (remaining <= 0) continue;
            recommendations.Add(new RitualRecommendationStepDto
            {
                Category = "Goal",
                StepType = RitualStepType.Transfer,
                TargetAccountId = targetAcc.Id,
                TargetAccountName = targetAcc.Name,
                SuggestedAmount = Math.Min(remaining, Math.Max(1000m, Math.Round(remaining / 12m, 0))),
                Reason = $"Goal: {g.Name}"
            });
        }

        return Result.Success(recommendations);
    }

    public async Task<Result<ExecuteMoneyRitualResultDto>> ExecuteRitualAsync(string userId, int ritualId, ExecuteMoneyRitualDto dto)
    {
        var ritual = await _context.MoneyRituals
            .Include(r => r.Steps.Where(s => !s.IsDeleted))
                .ThenInclude(s => s.TargetAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted))
                .ThenInclude(s => s.TargetBucket)
            .FirstOrDefaultAsync(r => r.Id == ritualId && r.UserId == userId && !r.IsDeleted);

        if (ritual == null)
            return Result.Failure<ExecuteMoneyRitualResultDto>(new Error("Ritual.NotFound", "Ritual not found."));

        var sourceId = dto.SourceAccountId ?? ritual.SourceAccountId;
        var triggerAmt = dto.TriggerAmount ?? ritual.DefaultAmount ?? 0m;
        var date = (dto.Date ?? DateTime.UtcNow).EnsureUtc();
        var overrides = dto.StepOverrides?.ToDictionary(o => o.StepId, o => o.Amount) ?? new Dictionary<int, decimal>();

        var result = new ExecuteMoneyRitualResultDto
        {
            RitualId = ritual.Id,
            RitualName = ritual.Name
        };

        var db = (DbContext)_context;
        await using var tx = await db.Database.BeginTransactionAsync();

        foreach (var step in ritual.Steps.Where(s => !s.IsDeleted).OrderBy(s => s.SortOrder))
        {
            decimal amount = overrides.TryGetValue(step.Id, out var ov)
                ? ov
                : step.AllocationMode == RitualAllocationMode.PercentOfTrigger
                    ? Math.Round(triggerAmt * (step.AmountOrPercent / 100m), 2)
                    : step.AmountOrPercent;

            if (amount <= 0) continue;

            if (step.StepType == RitualStepType.Transfer)
            {
                if (!sourceId.HasValue || !step.TargetAccountId.HasValue)
                    return Result.Failure<ExecuteMoneyRitualResultDto>(new Error("Ritual.MissingAccount", "Select both a source and destination account for transfer steps."));

                var transferRes = await _transactions.CreateTransferAsync(userId, sourceId.Value, new CreateTransferDto
                {
                    DestinationAccountId = step.TargetAccountId.Value,
                    Amount = amount,
                    Date = date,
                    Description = string.IsNullOrWhiteSpace(step.Description)
                        ? $"{ritual.Name} → {step.TargetAccount?.Name ?? "Account"}"
                        : step.Description!
                });

                if (transferRes.IsFailure)
                {
                    await tx.RollbackAsync();
                    return Result.Failure<ExecuteMoneyRitualResultDto>(transferRes.Error);
                }

                result.SummaryLines.Add($"Transferred ₹{amount:N2} to {step.TargetAccount?.Name ?? "Account"}");
            }
            else if (step.StepType == RitualStepType.SavingsBucket)
            {
                if (!step.TargetBucketId.HasValue)
                    return Result.Failure<ExecuteMoneyRitualResultDto>(new Error("Ritual.MissingBucket", "Select a savings bucket for allocation steps."));

                var bucketRes = await _buckets.AddFundsAsync(userId, new AddFundsToBucketDto { Id = step.TargetBucketId.Value, Amount = amount });
                if (bucketRes.IsFailure)
                {
                    await tx.RollbackAsync();
                    return Result.Failure<ExecuteMoneyRitualResultDto>(bucketRes.Error);
                }

                result.SummaryLines.Add($"Allocated ₹{amount:N2} to bucket {step.TargetBucket?.Name ?? "Bucket"}");
            }

            result.ExecutedSteps++;
            result.TotalMoved += amount;
        }

        ritual.LastRunAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(default);
        await tx.CommitAsync();
        await _cache.InvalidateDashboardAsync(userId);

        return Result.Success(result);
    }

    private static MoneyRitualDto MapDto(MoneyRitual r) => new()
    {
        Id = r.Id,
        Name = r.Name,
        Description = r.Description,
        Icon = r.Icon,
        SourceAccountId = r.SourceAccountId,
        SourceAccountName = r.SourceAccount?.Name,
        DefaultAmount = r.DefaultAmount,
        IsArchived = r.IsArchived,
        LastRunAt = r.LastRunAt,
        Steps = r.Steps
            .Where(s => !s.IsDeleted)
            .OrderBy(s => s.SortOrder)
            .Select(s => new MoneyRitualStepDto
            {
                Id = s.Id,
                SortOrder = s.SortOrder,
                StepType = s.StepType,
                TargetAccountId = s.TargetAccountId,
                TargetAccountName = s.TargetAccount?.Name,
                TargetBucketId = s.TargetBucketId,
                TargetBucketName = s.TargetBucket?.Name,
                AllocationMode = s.AllocationMode,
                AmountOrPercent = s.AmountOrPercent,
                Description = s.Description
            })
            .ToList()
    };
}
