using Domain.Enums;

namespace Domain.Entities;

public enum RitualStepType
{
    Transfer = 0,
    SavingsBucket = 1
}

public enum RitualAllocationMode
{
    FixedAmount = 0,
    PercentOfTrigger = 1
}

public enum RitualStepCondition
{
    Always = 0,
    TopUpToMinBalance = 1,
    CoverMonthlyShortfall = 2,
    PayCreditCardDue = 3,
    CapAtTarget = 4,
    SweepSourceAboveFloor = 5,
    SourceMinBalanceGuard = 6,
    RemainderOfTrigger = 7
}

public class MoneyRitual : BaseEntity
{
    public required string UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Icon { get; set; } = "pi-bolt";
    public int? SourceAccountId { get; set; }
    public Account? SourceAccount { get; set; }
    public decimal? DefaultAmount { get; set; }
    public bool IsArchived { get; set; }
    public DateTime? LastRunAt { get; set; }

    public ICollection<MoneyRitualStep> Steps { get; set; } = new List<MoneyRitualStep>();
}

public class MoneyRitualStep : BaseEntity
{
    public int RitualId { get; set; }
    public MoneyRitual Ritual { get; set; } = null!;
    public int SortOrder { get; set; }
    public RitualStepType StepType { get; set; } = RitualStepType.Transfer;
    public int? SourceAccountId { get; set; }
    public Account? SourceAccount { get; set; }
    public int? TargetAccountId { get; set; }
    public Account? TargetAccount { get; set; }
    public int? TargetBucketId { get; set; }
    public SavingsBucket? TargetBucket { get; set; }
    public RitualAllocationMode AllocationMode { get; set; } = RitualAllocationMode.FixedAmount;
    public decimal AmountOrPercent { get; set; }
    public RitualStepCondition ConditionType { get; set; } = RitualStepCondition.Always;
    public decimal? ConditionThreshold { get; set; }
    public string? Description { get; set; }
}
