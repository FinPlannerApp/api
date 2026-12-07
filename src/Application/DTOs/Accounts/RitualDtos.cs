using Domain.Entities;

namespace Application.DTOs.Accounts;

public class MoneyRitualStepDto
{
    public int Id { get; set; }
    public int SortOrder { get; set; }
    public RitualStepType StepType { get; set; }
    public int? SourceAccountId { get; set; }
    public string? SourceAccountName { get; set; }
    public int? TargetAccountId { get; set; }
    public string? TargetAccountName { get; set; }
    public int? TargetBucketId { get; set; }
    public string? TargetBucketName { get; set; }
    public RitualAllocationMode AllocationMode { get; set; }
    public decimal AmountOrPercent { get; set; }
    public RitualStepCondition ConditionType { get; set; }
    public decimal? ConditionThreshold { get; set; }
    public string? Description { get; set; }
}

public class MoneyRitualDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Icon { get; set; } = "pi-bolt";
    public int? SourceAccountId { get; set; }
    public string? SourceAccountName { get; set; }
    public decimal? DefaultAmount { get; set; }
    public bool IsArchived { get; set; }
    public DateTime? LastRunAt { get; set; }
    public List<MoneyRitualStepDto> Steps { get; set; } = new();
}

public class UpsertMoneyRitualStepDto
{
    public RitualStepType StepType { get; set; } = RitualStepType.Transfer;
    public int? SourceAccountId { get; set; }
    public int? TargetAccountId { get; set; }
    public int? TargetBucketId { get; set; }
    public RitualAllocationMode AllocationMode { get; set; } = RitualAllocationMode.FixedAmount;
    public decimal AmountOrPercent { get; set; }
    public RitualStepCondition ConditionType { get; set; } = RitualStepCondition.Always;
    public decimal? ConditionThreshold { get; set; }
    public string? Description { get; set; }
}

public class UpsertMoneyRitualDto
{
    public int? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Icon { get; set; } = "pi-bolt";
    public int? SourceAccountId { get; set; }
    public decimal? DefaultAmount { get; set; }
    public bool IsArchived { get; set; }
    public List<UpsertMoneyRitualStepDto> Steps { get; set; } = new();
}

public class ExecuteRitualStepOverrideDto
{
    public int StepId { get; set; }
    public int? SourceAccountId { get; set; }
    public decimal Amount { get; set; }
}

public class ExecuteMoneyRitualDto
{
    public int? SourceAccountId { get; set; }
    public decimal? TriggerAmount { get; set; }
    public DateTime? Date { get; set; }
    public List<ExecuteRitualStepOverrideDto>? StepOverrides { get; set; }
    public List<int>? StepIds { get; set; }
}

public class ExecuteMoneyRitualResultDto
{
    public int RitualId { get; set; }
    public string RitualName { get; set; } = string.Empty;
    public int ExecutedSteps { get; set; }
    public decimal TotalMoved { get; set; }
    public List<string> SummaryLines { get; set; } = new();
}

public class RitualRecommendationStepDto
{
    public string Category { get; set; } = string.Empty; // "Obligation" | "MF / SIP" | "Emergency / Bucket" | "Goal"
    public RitualStepType StepType { get; set; }
    public int? SourceAccountId { get; set; }
    public string? SourceAccountName { get; set; }
    public int? TargetAccountId { get; set; }
    public string? TargetAccountName { get; set; }
    public int? TargetBucketId { get; set; }
    public string? TargetBucketName { get; set; }
    public decimal SuggestedAmount { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class MonthlyFundingItemDto
{
    public string Kind { get; set; } = string.Empty; // "MF / SIP" | "Loan EMI" | "Recurring Bill"
    public string Name { get; set; } = string.Empty;
    public string FrequencyLabel { get; set; } = string.Empty;
    public decimal PerOccurrenceAmount { get; set; }
    public decimal MonthlyEquivalent { get; set; }
    public string? DestinationDetail { get; set; } // e.g. investment name or loan name
}

public class MonthlyAccountFundingDto
{
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public decimal CurrentBalance { get; set; }
    public decimal TotalMonthlyNeeded { get; set; }
    public decimal Shortfall { get; set; }
    public List<MonthlyFundingItemDto> Items { get; set; } = new();
}

public class PreviewRitualRequestDto
{
    public int? SourceAccountId { get; set; }
    public decimal? TriggerAmount { get; set; }
}

public class PreviewRitualStepDto
{
    public int StepId { get; set; }
    public int? SourceAccountId { get; set; }
    public decimal SuggestedAmount { get; set; }
    public bool IsSkipped { get; set; }
    public string Reason { get; set; } = string.Empty;
    public decimal SourceBalanceBefore { get; set; }
    public decimal SourceBalanceAfter { get; set; }
    public bool InsufficientSource { get; set; }
}

public class PreviewRitualResultDto
{
    public int RitualId { get; set; }
    public bool AlreadyRunThisMonth { get; set; }
    public DateTime? LastRunAt { get; set; }
    public List<PreviewRitualStepDto> Steps { get; set; } = new();
}
