using System.Numerics;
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

    private static RecurrenceDayOfWeek ToRecurrenceDay(DayOfWeek dow) => dow switch
    {
        DayOfWeek.Monday => RecurrenceDayOfWeek.Monday,
        DayOfWeek.Tuesday => RecurrenceDayOfWeek.Tuesday,
        DayOfWeek.Wednesday => RecurrenceDayOfWeek.Wednesday,
        DayOfWeek.Thursday => RecurrenceDayOfWeek.Thursday,
        DayOfWeek.Friday => RecurrenceDayOfWeek.Friday,
        DayOfWeek.Saturday => RecurrenceDayOfWeek.Saturday,
        DayOfWeek.Sunday => RecurrenceDayOfWeek.Sunday,
        _ => RecurrenceDayOfWeek.None
    };

    /// <summary>
    /// Pre-calculates the exact funding needed for the current calendar month for Daily/Weekly/Custom/Monthly
    /// schedules (respecting StartDate and EndDate), and monthly reserve equivalents for Quarterly/HalfYearly/Yearly.
    /// </summary>
    private static (decimal MonthlyTotal, int? ExactOccurrencesThisMonth) CalculateMonthlyFunding(RecurringTransaction rt, DateTime today)
    {
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        var start = rt.StartDate.Date > monthStart ? rt.StartDate.Date : monthStart;
        var end = rt.EndDate.HasValue && rt.EndDate.Value.Date < monthEnd ? rt.EndDate.Value.Date : monthEnd;

        if (end < start) return (0m, 0);

        switch (rt.Frequency)
        {
            case RecurrenceFrequency.Daily:
            {
                int days = (end - start).Days + 1;
                return (Math.Round(rt.Amount * days, 2), days);
            }
            case RecurrenceFrequency.Weekly:
            {
                int count = 0;
                for (var d = start; d <= end; d = d.AddDays(1))
                    if (d.DayOfWeek == rt.StartDate.DayOfWeek) count++;
                return (Math.Round(rt.Amount * count, 2), count);
            }
            case RecurrenceFrequency.Custom when rt.CustomDays.HasValue && rt.CustomDays.Value != RecurrenceDayOfWeek.None:
            {
                int count = 0;
                for (var d = start; d <= end; d = d.AddDays(1))
                    if ((rt.CustomDays.Value & ToRecurrenceDay(d.DayOfWeek)) != 0) count++;
                return (Math.Round(rt.Amount * count, 2), count);
            }
            case RecurrenceFrequency.Monthly:
                return (rt.Amount, 1);
            case RecurrenceFrequency.Quarterly:
                return (Math.Round(rt.Amount / 3m, 2), null);
            case RecurrenceFrequency.HalfYearly:
                return (Math.Round(rt.Amount / 6m, 2), null);
            case RecurrenceFrequency.Yearly:
                return (Math.Round(rt.Amount / 12m, 2), null);
            default:
                return (rt.Amount, 1);
        }
    }

    private static string FrequencyLabel(RecurrenceFrequency f, RecurrenceDayOfWeek? customDays, int? exactCount = null) => f switch
    {
        RecurrenceFrequency.Daily => exactCount.HasValue ? $"Daily ({exactCount}× this mo)" : "Daily",
        RecurrenceFrequency.Weekly => exactCount.HasValue ? $"Weekly ({exactCount}× this mo)" : "Weekly",
        RecurrenceFrequency.Monthly => "Monthly",
        RecurrenceFrequency.Quarterly => "Quarterly (÷3/mo)",
        RecurrenceFrequency.HalfYearly => "Half-yearly (÷6/mo)",
        RecurrenceFrequency.Yearly => "Yearly (÷12/mo)",
        RecurrenceFrequency.Custom when customDays.HasValue && customDays.Value != RecurrenceDayOfWeek.None =>
            exactCount.HasValue
                ? $"Custom {BitOperations.PopCount((uint)customDays.Value)}d/wk ({exactCount}× this mo)"
                : $"Custom ({BitOperations.PopCount((uint)customDays.Value)}d/wk)",
        _ => "Custom"
    };

    public async Task<Result<List<MoneyRitualDto>>> GetRitualsAsync(string userId, bool includeArchived = false)
    {
        var query = _context.MoneyRituals.AsNoTracking()
            .Include(r => r.SourceAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.SourceAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.TargetAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.TargetBucket)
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
            if (s.ConditionType == RitualStepCondition.Always && s.AmountOrPercent <= 0) continue;
            ritual.Steps.Add(new MoneyRitualStep
            {
                SortOrder = order++,
                StepType = s.StepType,
                SourceAccountId = s.StepType == RitualStepType.Transfer ? s.SourceAccountId : null,
                TargetAccountId = s.StepType == RitualStepType.Transfer ? s.TargetAccountId : null,
                TargetBucketId = s.StepType == RitualStepType.SavingsBucket ? s.TargetBucketId : null,
                AllocationMode = s.AllocationMode,
                AmountOrPercent = Math.Round(Math.Max(0, s.AmountOrPercent), 2),
                ConditionType = s.ConditionType,
                ConditionThreshold = s.ConditionThreshold.HasValue ? Math.Round(Math.Max(0, s.ConditionThreshold.Value), 2) : null,
                Description = string.IsNullOrWhiteSpace(s.Description) ? null : s.Description.Trim()
            });
        }

        await _context.SaveChangesAsync(default);

        var reloaded = await _context.MoneyRituals.AsNoTracking()
            .Include(r => r.SourceAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.SourceAccount)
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

    public async Task<Result<List<MonthlyAccountFundingDto>>> GetMonthlyFundingGuideAsync(string userId)
    {
        var accounts = await _context.Accounts.AsNoTracking()
            .Include(a => a.AccountCategory)
            .Include(a => a.LoanDetails)
            .Where(a => a.UserId == userId && !a.IsDeleted && !a.IsArchived)
            .ToListAsync();

        var accountMap = accounts.ToDictionary(a => a.Id);

        var recurring = await _context.RecurringTransactions.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsDeleted && r.IsActive
                        && (r.Type == TransactionType.Expense || r.LinkedInvestmentAccountId != null || r.LinkedLoanAccountId != null))
            .ToListAsync();

        var byAccount = new Dictionary<int, MonthlyAccountFundingDto>();
        MonthlyAccountFundingDto? GetGroup(int accountId)
        {
            if (!accountMap.TryGetValue(accountId, out var acc)) return null;
            if (!byAccount.TryGetValue(accountId, out var g))
            {
                g = new MonthlyAccountFundingDto
                {
                    AccountId = acc.Id,
                    AccountName = acc.Name,
                    CurrentBalance = acc.Balance
                };
                byAccount[accountId] = g;
            }
            return g;
        }

        var today = DateTime.UtcNow.Date;
        var coveredLoanIds = new HashSet<int>();
        foreach (var rt in recurring)
        {
            var (monthly, exactCount) = CalculateMonthlyFunding(rt, today);
            if (monthly <= 0) continue;

            var group = GetGroup(rt.AccountId);
            if (group == null) continue;

            if (rt.LinkedInvestmentAccountId.HasValue)
            {
                var invName = accountMap.GetValueOrDefault(rt.LinkedInvestmentAccountId.Value)?.Name ?? "Investment";
                group.Items.Add(new MonthlyFundingItemDto
                {
                    Kind = "MF / SIP",
                    Name = rt.Description,
                    FrequencyLabel = FrequencyLabel(rt.Frequency, rt.CustomDays, exactCount),
                    PerOccurrenceAmount = rt.Amount,
                    MonthlyEquivalent = monthly,
                    DestinationDetail = $"→ {invName}"
                });
            }
            else if (rt.LinkedLoanAccountId.HasValue)
            {
                coveredLoanIds.Add(rt.LinkedLoanAccountId.Value);
                var loanName = accountMap.GetValueOrDefault(rt.LinkedLoanAccountId.Value)?.Name ?? "Loan";
                group.Items.Add(new MonthlyFundingItemDto
                {
                    Kind = "Loan EMI",
                    Name = rt.Description,
                    FrequencyLabel = FrequencyLabel(rt.Frequency, rt.CustomDays, exactCount),
                    PerOccurrenceAmount = rt.Amount,
                    MonthlyEquivalent = monthly,
                    DestinationDetail = $"EMI for {loanName}"
                });
            }
            else if (rt.IsObligation)
            {
                group.Items.Add(new MonthlyFundingItemDto
                {
                    Kind = "Obligation",
                    Name = rt.Description,
                    FrequencyLabel = FrequencyLabel(rt.Frequency, rt.CustomDays, exactCount),
                    PerOccurrenceAmount = rt.Amount,
                    MonthlyEquivalent = monthly
                });
            }
        }

        // Unlinked loans with DesignatedPayingAccountId + EmiAmount
        foreach (var loan in accounts.Where(a => a.AccountCategory?.AccountType == AccountType.Loan
                                                 && a.Balance != 0
                                                 && !coveredLoanIds.Contains(a.Id)
                                                 && a.LoanDetails?.EmiAmount is > 0
                                                 && a.LoanDetails.DesignatedPayingAccountId.HasValue))
        {
            var payingId = loan.LoanDetails!.DesignatedPayingAccountId!.Value;
            var group = GetGroup(payingId);
            if (group == null) continue;

            var emi = loan.LoanDetails.EmiAmount!.Value;
            group.Items.Add(new MonthlyFundingItemDto
            {
                Kind = "Loan EMI",
                Name = loan.Name,
                FrequencyLabel = "Monthly",
                PerOccurrenceAmount = emi,
                MonthlyEquivalent = emi,
                DestinationDetail = $"Send to {group.AccountName} for {loan.Name}"
            });
        }

        var result = byAccount.Values.ToList();
        foreach (var g in result)
        {
            g.TotalMonthlyNeeded = Math.Round(g.Items.Sum(i => i.MonthlyEquivalent), 2);
            g.Shortfall = Math.Round(Math.Max(0, g.TotalMonthlyNeeded - g.CurrentBalance), 2);
        }

        return Result.Success(result.OrderByDescending(g => g.TotalMonthlyNeeded).ToList());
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

        var recurring = await _context.RecurringTransactions.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsDeleted && r.IsActive
                        && (r.Type == TransactionType.Expense || r.LinkedInvestmentAccountId != null || r.LinkedLoanAccountId != null))
            .ToListAsync();

        var today = DateTime.UtcNow.Date;
        // 1. Active SIPs (pre-calculated for the current calendar month)
        foreach (var sip in recurring.Where(r => r.LinkedInvestmentAccountId.HasValue))
        {
            if (!accountMap.TryGetValue(sip.LinkedInvestmentAccountId!.Value, out var invAcc)) continue;
            var (monthlyAmt, exactCount) = CalculateMonthlyFunding(sip, today);
            if (monthlyAmt <= 0) continue;

            // If SIP debits from a different bank account than sourceAccountId, fund that bank account; otherwise transfer to investment directly.
            var targetId = sip.AccountId != sourceAccountId && accountMap.ContainsKey(sip.AccountId)
                ? sip.AccountId
                : invAcc.Id;
            var targetName = accountMap[targetId].Name;

            recommendations.Add(new RitualRecommendationStepDto
            {
                Category = "MF / SIP",
                StepType = RitualStepType.Transfer,
                TargetAccountId = targetId,
                TargetAccountName = targetName,
                SuggestedAmount = monthlyAmt,
                Reason = $"{sip.Description} ({FrequencyLabel(sip.Frequency, sip.CustomDays, exactCount)} → {invAcc.Name})"
            });
        }

        // 2. Loan EMIs with DesignatedPayingAccountId
        foreach (var loan in accounts.Where(a => a.AccountCategory?.AccountType == AccountType.Loan && a.LoanDetails?.EmiAmount is > 0))
        {
            var payingId = loan.LoanDetails!.DesignatedPayingAccountId;
            if (payingId.HasValue && payingId.Value != sourceAccountId && accountMap.TryGetValue(payingId.Value, out var payAcc))
            {
                recommendations.Add(new RitualRecommendationStepDto
                {
                    Category = "Loan EMI",
                    StepType = RitualStepType.Transfer,
                    TargetAccountId = payAcc.Id,
                    TargetAccountName = payAcc.Name,
                    SuggestedAmount = loan.LoanDetails.EmiAmount!.Value,
                    Reason = $"Loan EMI for {loan.Name} → send to {payAcc.Name}"
                });
            }
        }

        // 3. Goals linked to an account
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

    private async Task<List<PreviewRitualStepDto>> EvaluateStepsAsync(
        string userId,
        MoneyRitual ritual,
        int? fallbackSourceId,
        decimal triggerAmt)
    {
        var accounts = await _context.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId && !a.IsDeleted && !a.IsArchived)
            .Select(a => new { a.Id, a.Balance })
            .ToListAsync();

        var virtualBalances = accounts.ToDictionary(a => a.Id, a => a.Balance);

        var needsMonthlyGuide = ritual.Steps.Any(s => !s.IsDeleted && s.ConditionType == RitualStepCondition.CoverMonthlyShortfall);
        Dictionary<int, decimal> monthlyNeededMap = new();
        if (needsMonthlyGuide)
        {
            var guide = await GetMonthlyFundingGuideAsync(userId);
            if (guide.IsSuccess && guide.Value != null)
                monthlyNeededMap = guide.Value.ToDictionary(x => x.AccountId, x => x.TotalMonthlyNeeded);
        }

        var previews = new List<PreviewRitualStepDto>();
        decimal movedSoFar = 0m;

        foreach (var step in ritual.Steps.Where(s => !s.IsDeleted).OrderBy(s => s.SortOrder))
        {
            var stepSourceId = step.SourceAccountId ?? fallbackSourceId;
            var sourceBalBefore = stepSourceId.HasValue && virtualBalances.TryGetValue(stepSourceId.Value, out var sb) ? sb : 0m;
            var targetBalBefore = step.TargetAccountId.HasValue && virtualBalances.TryGetValue(step.TargetAccountId.Value, out var tb) ? tb : 0m;
            var baseAmt = step.AllocationMode == RitualAllocationMode.PercentOfTrigger
                ? Math.Round(triggerAmt * (step.AmountOrPercent / 100m), 2)
                : step.AmountOrPercent;
            var threshold = step.ConditionThreshold ?? 0m;

            decimal amt;
            string reason;

            switch (step.ConditionType)
            {
                case RitualStepCondition.TopUpToMinBalance:
                {
                    var gap = Math.Max(0m, threshold - targetBalBefore);
                    amt = Math.Round(gap, 2);
                    reason = gap > 0
                        ? $"Target ₹{targetBalBefore:N0} < Min ₹{threshold:N0} → top up ₹{amt:N0}"
                        : $"Skipped (Target ₹{targetBalBefore:N0} ≥ Min ₹{threshold:N0})";
                    break;
                }
                case RitualStepCondition.CoverMonthlyShortfall:
                {
                    var needed = step.TargetAccountId.HasValue && monthlyNeededMap.TryGetValue(step.TargetAccountId.Value, out var mn) ? mn : 0m;
                    var gap = Math.Max(0m, needed - targetBalBefore);
                    amt = Math.Round(gap, 2);
                    reason = needed <= 0
                        ? "No active SIP/EMI/obligations on target"
                        : gap > 0
                            ? $"Monthly need ₹{needed:N0} (bal ₹{targetBalBefore:N0}) → top up ₹{amt:N0}"
                            : $"Skipped (Covered: bal ₹{targetBalBefore:N0} ≥ need ₹{needed:N0})";
                    break;
                }
                case RitualStepCondition.PayCreditCardDue:
                {
                    var due = targetBalBefore < 0 ? Math.Abs(targetBalBefore) : 0m;
                    amt = Math.Round(due, 2);
                    reason = due > 0 ? $"Card outstanding ₹{due:N0}" : "Skipped (₹0 due)";
                    break;
                }
                case RitualStepCondition.CapAtTarget:
                {
                    var gap = Math.Max(0m, threshold - targetBalBefore);
                    amt = Math.Round(Math.Min(baseAmt, gap), 2);
                    reason = gap > 0
                        ? $"Target ₹{threshold:N0} (gap ₹{gap:N0}) → ₹{amt:N0}"
                        : $"Skipped (Target ₹{threshold:N0} reached)";
                    break;
                }
                case RitualStepCondition.SweepSourceAboveFloor:
                {
                    var surplus = Math.Max(0m, sourceBalBefore - threshold);
                    amt = Math.Round(surplus, 2);
                    reason = surplus > 0
                        ? $"Sweep source above ₹{threshold:N0} (bal ₹{sourceBalBefore:N0})"
                        : $"Skipped (Source ₹{sourceBalBefore:N0} ≤ floor ₹{threshold:N0})";
                    break;
                }
                case RitualStepCondition.SourceMinBalanceGuard:
                {
                    amt = sourceBalBefore >= threshold ? baseAmt : 0m;
                    reason = sourceBalBefore >= threshold
                        ? $"Source ₹{sourceBalBefore:N0} ≥ ₹{threshold:N0}"
                        : $"Skipped (Source ₹{sourceBalBefore:N0} < ₹{threshold:N0})";
                    break;
                }
                case RitualStepCondition.RemainderOfTrigger:
                {
                    var rem = Math.Max(0m, triggerAmt - movedSoFar);
                    amt = Math.Round(rem, 2);
                    reason = rem > 0 ? $"Remainder of ₹{triggerAmt:N0} trigger" : "Skipped (₹0 remaining)";
                    break;
                }
                default:
                    amt = baseAmt;
                    reason = string.Empty;
                    break;
            }

            if (amt > 0)
            {
                if (stepSourceId.HasValue && virtualBalances.ContainsKey(stepSourceId.Value))
                    virtualBalances[stepSourceId.Value] -= amt;
                if (step.TargetAccountId.HasValue && virtualBalances.ContainsKey(step.TargetAccountId.Value))
                    virtualBalances[step.TargetAccountId.Value] += amt;
                movedSoFar += amt;
            }

            var sourceBalAfter = stepSourceId.HasValue && virtualBalances.TryGetValue(stepSourceId.Value, out var sa)
                ? sa
                : sourceBalBefore - amt;

            previews.Add(new PreviewRitualStepDto
            {
                StepId = step.Id,
                SourceAccountId = stepSourceId,
                SuggestedAmount = amt,
                IsSkipped = amt <= 0,
                Reason = reason,
                SourceBalanceBefore = sourceBalBefore,
                SourceBalanceAfter = sourceBalAfter,
                InsufficientSource = amt > 0 && stepSourceId.HasValue && sourceBalAfter < 0
            });
        }

        return previews;
    }

    public async Task<Result<PreviewRitualResultDto>> PreviewRitualAsync(string userId, int ritualId, PreviewRitualRequestDto dto)
    {
        var ritual = await _context.MoneyRituals.AsNoTracking()
            .Include(r => r.Steps.Where(s => !s.IsDeleted))
            .FirstOrDefaultAsync(r => r.Id == ritualId && r.UserId == userId && !r.IsDeleted);

        if (ritual == null)
            return Result.Failure<PreviewRitualResultDto>(new Error("Ritual.NotFound", "Ritual not found."));

        var fallbackSourceId = dto.SourceAccountId ?? ritual.SourceAccountId;
        var triggerAmt = dto.TriggerAmount ?? ritual.DefaultAmount ?? 0m;
        var steps = await EvaluateStepsAsync(userId, ritual, fallbackSourceId, triggerAmt);
        var now = DateTime.UtcNow;

        return Result.Success(new PreviewRitualResultDto
        {
            RitualId = ritual.Id,
            AlreadyRunThisMonth = ritual.LastRunAt.HasValue && ritual.LastRunAt.Value.Year == now.Year && ritual.LastRunAt.Value.Month == now.Month,
            LastRunAt = ritual.LastRunAt,
            Steps = steps
        });
    }

    public async Task<Result<ExecuteMoneyRitualResultDto>> ExecuteRitualAsync(string userId, int ritualId, ExecuteMoneyRitualDto dto)
    {
        var ritual = await _context.MoneyRituals
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.SourceAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.TargetAccount)
            .Include(r => r.Steps.Where(s => !s.IsDeleted)).ThenInclude(s => s.TargetBucket)
            .FirstOrDefaultAsync(r => r.Id == ritualId && r.UserId == userId && !r.IsDeleted);

        if (ritual == null)
            return Result.Failure<ExecuteMoneyRitualResultDto>(new Error("Ritual.NotFound", "Ritual not found."));

        var fallbackSourceId = dto.SourceAccountId ?? ritual.SourceAccountId;
        var triggerAmt = dto.TriggerAmount ?? ritual.DefaultAmount ?? 0m;
        var date = (dto.Date ?? DateTime.UtcNow).EnsureUtc();
        var overrides = dto.StepOverrides?.ToDictionary(o => o.StepId) ?? new Dictionary<int, ExecuteRitualStepOverrideDto>();
        var evaluated = (await EvaluateStepsAsync(userId, ritual, fallbackSourceId, triggerAmt)).ToDictionary(p => p.StepId);

        var result = new ExecuteMoneyRitualResultDto
        {
            RitualId = ritual.Id,
            RitualName = ritual.Name
        };

        var db = (DbContext)_context;
        await using var tx = await db.Database.BeginTransactionAsync();

        var stepFilter = dto.StepIds is { Count: > 0 } ? dto.StepIds.ToHashSet() : null;
        foreach (var step in ritual.Steps.Where(s => !s.IsDeleted && (stepFilter == null || stepFilter.Contains(s.Id))).OrderBy(s => s.SortOrder))
        {
            var ov = overrides.GetValueOrDefault(step.Id);
            decimal amount = ov != null
                ? ov.Amount
                : evaluated.TryGetValue(step.Id, out var prev)
                    ? prev.SuggestedAmount
                    : step.AllocationMode == RitualAllocationMode.PercentOfTrigger
                        ? Math.Round(triggerAmt * (step.AmountOrPercent / 100m), 2)
                        : step.AmountOrPercent;

            if (amount <= 0) continue;

            if (step.StepType == RitualStepType.Transfer)
            {
                var stepSourceId = ov?.SourceAccountId ?? step.SourceAccountId ?? fallbackSourceId;
                if (!stepSourceId.HasValue || !step.TargetAccountId.HasValue)
                    return Result.Failure<ExecuteMoneyRitualResultDto>(new Error("Ritual.MissingAccount", "Select both a source and destination account for transfer steps."));

                var transferRes = await _transactions.CreateTransferAsync(userId, stepSourceId.Value, new CreateTransferDto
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
                SourceAccountId = s.SourceAccountId,
                SourceAccountName = s.SourceAccount?.Name,
                TargetAccountId = s.TargetAccountId,
                TargetAccountName = s.TargetAccount?.Name,
                TargetBucketId = s.TargetBucketId,
                TargetBucketName = s.TargetBucket?.Name,
                AllocationMode = s.AllocationMode,
                AmountOrPercent = s.AmountOrPercent,
                ConditionType = s.ConditionType,
                ConditionThreshold = s.ConditionThreshold,
                Description = s.Description
            })
            .ToList()
    };
}
