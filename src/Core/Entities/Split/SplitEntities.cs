namespace Domain.Entities.Split;

public enum SplitGroupStatus { Active = 0, Locked = 1, Settled = 2, Archived = 3 }
public enum SplitType { Equal = 0, Exact = 1, Percentage = 2, Shares = 3 }
public enum SettlementMethod { Upi = 0, Cash = 1, BankTransfer = 2, Other = 3 }
public enum SplitRecurrenceFrequency { Daily = 0, Weekly = 1, Monthly = 2 }
public enum SettlementStatus { Pending = 0, AwaitingConfirmation = 1, Completed = 2 }

public class SplitGroup : BaseEntity
{
    public required string Name { get; set; }
    public required string CreatedByUserId { get; set; } // plain string, same convention as everywhere else
    public string Currency { get; set; } = "INR";

    /// <summary>
    /// true  = "simplify debts": the fewest possible payments settle the group.
    /// false = each person pays back exactly the people they owe (pairwise).
    /// </summary>
    public bool SimplifyDebts { get; set; } = true;

    /// <summary>
    /// A hidden two-person ledger ("friend") for expenses outside any trip group. It reuses all the
    /// group machinery but never shows in the groups list.
    /// </summary>
    public bool IsDirect { get; set; }

    /// <summary>Email a weekly reminder to members who still owe money (they need a FinPlanner account).</summary>
    public bool AutoRemind { get; set; }
    public DateTime? LastAutoRemindAt { get; set; }

    /// <summary>
    /// When on, people who left the group still show in Balances (marked "left") and an admin can record
    /// payments for them, so late adjustments to old expenses can still be settled. Off by default.
    /// </summary>
    public bool IncludeLeftMembersInBalances { get; set; }

    /// <summary>The no-login public link only works while an admin has switched it on; it switches itself off after 30 days.</summary>
    public bool PublicLinkEnabled { get; set; }
    public DateTime? PublicLinkExpiresAt { get; set; }

    /// <summary>Optional trip dates (shown in the header; informational).</summary>
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }

    public SplitGroupStatus Status { get; set; } = SplitGroupStatus.Active;

    /// <summary>
    /// A cryptographically random, unguessable token for the public,
    /// read-only shareable link — deliberately NOT the group's own Id,
    /// so links can't be enumerated by guessing sequential IDs.
    /// </summary>
    public required string ShareToken { get; set; }

    public ICollection<SplitGroupMember> Members { get; set; } = new List<SplitGroupMember>();
    public ICollection<SplitExpense> Expenses { get; set; } = new List<SplitExpense>();
    public ICollection<SplitSettlement> Settlements { get; set; } = new List<SplitSettlement>();
}

public class SplitGroupMember : BaseEntity
{
    public int SplitGroupId { get; set; }
    public SplitGroup SplitGroup { get; set; } = null!;

    public required string Name { get; set; }

    /// <summary>
    /// Null for a member who's just a name (the common case for a trip
    /// with people who don't have FinPlanner accounts). Set to a real
    /// FinPlanner UserId if this member IS the creator, or later, an
    /// actual linked account — plain string, no FK, same as every UserId
    /// field elsewhere in this app.
    /// </summary>
    public string? LinkedUserId { get; set; }

    public string? UpiId { get; set; }

    /// <summary>A co-admin promoted by the creator (needs LinkedUserId). The creator is always an admin regardless.</summary>
    public bool IsAdmin { get; set; }

    /// <summary>View-only member: can see everything but not add expenses or record payments. Set by an admin.</summary>
    public bool IsGuest { get; set; }

    /// <summary>
    /// Set when the member left (or was removed from) the group. The row is
    /// kept so past expenses still show their name, but they no longer have
    /// access (LinkedUserId is cleared), can't be added to new expenses and
    /// are hidden from the balances list.
    /// </summary>
    public DateTime? LeftAt { get; set; }

    public ICollection<SplitExpensePayer> PaidExpenses { get; set; } = new List<SplitExpensePayer>();
    public ICollection<SplitExpenseParticipant> OwedExpenses { get; set; } = new List<SplitExpenseParticipant>();
}

public class SplitExpense : BaseEntity
{
    public int SplitGroupId { get; set; }
    public SplitGroup SplitGroup { get; set; } = null!;

    public required string Description { get; set; }
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }
    public string? Category { get; set; } // plain string, deliberately not a shared TransactionCategory FK — full isolation
    public SplitType SplitType { get; set; }

    /// <summary>Free-text note ("paid the guide in cash", "includes 10% tip" ...).</summary>
    public string? Notes { get; set; }

    /// <summary>Structured JSON from Itemise Bill (items, tax, tip, discount) so it can be viewed and re-edited.</summary>
    public string? ItemizedBillJson { get; set; }

    /// <summary>Who added it. Null for expenses created before this was recorded.</summary>
    public string? AddedByUserId { get; set; }

    /// <summary>Relative URL of an uploaded receipt photo, e.g. /uploads/split-receipts/12/abc.jpg.</summary>
    public string? ReceiptPath { get; set; }

    public ICollection<SplitExpensePayer> Payers { get; set; } = new List<SplitExpensePayer>();
    public ICollection<SplitExpenseParticipant> Participants { get; set; } = new List<SplitExpenseParticipant>();
}

/// <summary>
/// Who actually paid for an expense, and how much — separate from
/// Participants (who OWES a share), since the two are independent.
/// Supports multiple payers per expense (e.g. a hotel bill split across
/// two people's cards).
/// </summary>
public class SplitExpensePayer : BaseEntity
{
    public int SplitExpenseId { get; set; }
    public SplitExpense SplitExpense { get; set; } = null!;

    public int SplitGroupMemberId { get; set; }
    public SplitGroupMember SplitGroupMember { get; set; } = null!;

    public decimal AmountPaid { get; set; }
}

/// <summary>
/// Who owes a share of an expense, and how much. The actual "obligation"
/// record — Amount here is what THIS member's split works out to, after
/// whatever SplitType calculation (equal division, exact entry,
/// percentage, or shares) produced it.
/// </summary>
public class SplitExpenseParticipant : BaseEntity
{
    public int SplitExpenseId { get; set; }
    public SplitExpense SplitExpense { get; set; } = null!;

    public int SplitGroupMemberId { get; set; }
    public SplitGroupMember SplitGroupMember { get; set; } = null!;

    public decimal ShareAmount { get; set; }

    /// <summary>Raw value typed for Exact / Percentage / Shares splits (null for Equal). Lets an expense be edited without losing inputs.</summary>
    public decimal? SplitValue { get; set; }

    /// <summary>
    /// Set once this share has been imported as a real personal
    /// transaction — a plain int, no FK constraint into Transactions,
    /// same "soft reference" convention as every UserId field in this
    /// schema. Prevents importing the same share twice; doesn't create
    /// a hard database dependency in either direction.
    /// </summary>
    public int? ImportedTransactionId { get; set; }
}

public class SplitSettlement : BaseEntity
{
    public int SplitGroupId { get; set; }
    public SplitGroup SplitGroup { get; set; } = null!;

    public int FromMemberId { get; set; }
    public SplitGroupMember FromMember { get; set; } = null!;

    public int ToMemberId { get; set; }
    public SplitGroupMember ToMember { get; set; } = null!;

    public decimal Amount { get; set; }
    public SettlementMethod Method { get; set; }

    /// <summary>
    /// Snapshot of the UPI ID actually used at the time of this
    /// settlement — a member can change their UPI ID later, but
    /// historical settlements should keep showing what was actually
    /// used, not silently rewrite history to the current value.
    /// </summary>
    public string? UpiIdUsed { get; set; }

    public required string PaymentReference { get; set; }
    public SettlementStatus Status { get; set; } = SettlementStatus.Pending;
    public DateTime? CompletedAt { get; set; }
}

/// <summary>
/// One line of the group's history / audit trail ("Asha edited 'Dinner' — amount
/// ₹800 → ₹900"). Written whenever something in the group changes; never edited.
/// The expense id is a soft reference so the trail survives the expense itself.
/// </summary>
public class SplitActivity : BaseEntity
{
    public int SplitGroupId { get; set; }
    public SplitGroup SplitGroup { get; set; } = null!;

    public string? ActorUserId { get; set; }
    public required string ActorName { get; set; }

    /// <summary>ExpenseAdded, ExpenseEdited, ExpenseDeleted, ExpenseRestored, PaymentRecorded, MemberLeft ...</summary>
    public required string Type { get; set; }

    /// <summary>What happened, without the actor — shown as "{ActorName} {Message}".</summary>
    public required string Message { get; set; }

    public int? SplitExpenseId { get; set; }
}

/// <summary>
/// A repeating expense (rent, subscriptions, a weekly cook ...). The background worker adds a
/// normal expense on each due date using the stored payers and participants, then moves on.
/// </summary>
public class SplitRecurringExpense : BaseEntity
{
    public int SplitGroupId { get; set; }
    public SplitGroup SplitGroup { get; set; } = null!;

    /// <summary>Whose account the generated expenses are added as.</summary>
    public required string CreatedByUserId { get; set; }

    public required string Description { get; set; }
    public decimal Amount { get; set; }
    public string? Category { get; set; }
    public SplitType SplitType { get; set; }
    public string? Notes { get; set; }

    /// <summary>JSON list of { MemberId, AmountPaid }.</summary>
    public required string PayersJson { get; set; }

    /// <summary>JSON list of { MemberId, ExactAmount, Percentage, Shares }.</summary>
    public required string ParticipantsJson { get; set; }

    public SplitRecurrenceFrequency Frequency { get; set; }

    /// <summary>First occurrence. Later ones are Start + n periods, so a monthly expense on the 31st stays on month-ends.</summary>
    public DateTime StartDate { get; set; }

    /// <summary>The next date to add an expense (UTC date).</summary>
    public DateTime NextRunDate { get; set; }
    public DateTime? EndDate { get; set; }

    /// <summary>How many occurrences have been added so far.</summary>
    public int RunCount { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime? LastRunAt { get; set; }

    /// <summary>Why it was paused automatically, e.g. a member left the group.</summary>
    public string? LastError { get; set; }
}
