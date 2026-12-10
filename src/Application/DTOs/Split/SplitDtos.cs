using Domain.Entities.Split;

namespace Application.DTOs.Split;

public class CreateGroupDto
{
    public required string Name { get; set; }
    public required string CreatorName { get; set; } // the creator's own display name within the group
}

public class GroupDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CreatedByUserId { get; set; } = string.Empty;
    public string Currency { get; set; } = "INR";
    public bool SimplifyDebts { get; set; } = true;
    public bool IsDirect { get; set; }
    public bool AutoRemind { get; set; }
    public bool IncludeLeftMembersInBalances { get; set; }
    public bool PublicLinkEnabled { get; set; }
    public DateTime? PublicLinkExpiresAt { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public SplitGroupStatus Status { get; set; }
    public string ShareToken { get; set; } = string.Empty;
    public List<MemberDto> Members { get; set; } = new();
    public decimal TotalSpend { get; set; }
}

public class MemberDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? LinkedUserId { get; set; }
    public string? UpiId { get; set; }
    /// <summary>Set when the member has left / been removed (hidden from pickers and balances).</summary>
    public DateTime? LeftAt { get; set; }

    /// <summary>Co-admin promoted by the creator (the creator is always an admin).</summary>
    public bool IsAdmin { get; set; }

    /// <summary>View-only member (set by an admin).</summary>
    public bool IsGuest { get; set; }
}

public class AddMemberDto
{
    public int GroupId { get; set; }
    public required string Name { get; set; }
    public string? UpiId { get; set; }
}

public class UpdateMemberUpiDto
{
    public int MemberId { get; set; }
    public required string UpiId { get; set; }
}

public class UpdateGroupDto
{
    public int GroupId { get; set; }
    public required string Name { get; set; }
}

/// <summary>Group-wide settings (creator only). Every field is sent each time.</summary>
public class SetPublicLinkDto
{
    public bool Enabled { get; set; }
}

public class UpdateGroupSettingsDto
{
    public int GroupId { get; set; }
    /// <summary>ISO currency code, e.g. INR, USD, EUR. A display label — amounts are not converted.</summary>
    public required string Currency { get; set; }
    public bool SimplifyDebts { get; set; } = true;
    /// <summary>Email a weekly reminder to members who still owe money.</summary>
    public bool AutoRemind { get; set; }
    /// <summary>Admin only: keep members who left in the balances so late adjustments can be settled.</summary>
    public bool IncludeLeftMembersInBalances { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

public class RenameMemberDto
{
    public int MemberId { get; set; }
    public required string Name { get; set; }
}

public class ExpenseParticipantDto
{
    public int MemberId { get; set; }
    public decimal? ExactAmount { get; set; }
    public decimal? Percentage { get; set; }
    public decimal? Shares { get; set; }
}

public class ExpensePayerDto
{
    public int MemberId { get; set; }
    public decimal AmountPaid { get; set; }
}

public class CreateExpenseDto
{
    public int GroupId { get; set; }
    public required string Description { get; set; }
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }
    public string? Category { get; set; }
    public SplitType SplitType { get; set; }
    public string? Notes { get; set; }
    public string? ItemizedBillJson { get; set; }
    public List<ExpensePayerDto> Payers { get; set; } = new();
    public List<ExpenseParticipantDto> Participants { get; set; } = new();
}

public class ExpenseDto
{
    public int Id { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }
    public string? Category { get; set; }
    public SplitType SplitType { get; set; }
    public string? Notes { get; set; }
    public string? ItemizedBillJson { get; set; }
    /// <summary>Relative URL of the receipt photo (prefix with the API origin), or null.</summary>
    public string? ReceiptUrl { get; set; }
    /// <summary>Only set in the "recently deleted" list.</summary>
    public DateTime? DeletedAt { get; set; }
    public List<PayerLineDto> Payers { get; set; } = new();
    public List<ParticipantLineDto> Participants { get; set; } = new();
}

public class PayerLineDto
{
    public int MemberId { get; set; }
    public string MemberName { get; set; } = string.Empty;
    public decimal AmountPaid { get; set; }
}

public class ParticipantLineDto
{
    public int MemberId { get; set; }
    public string MemberName { get; set; } = string.Empty;
    public decimal ShareAmount { get; set; }
    /// <summary>Raw input behind the share (exact / percentage / share count). Null for Equal.</summary>
    public decimal? SplitValue { get; set; }
}

public class GroupBalancesDto
{
    public List<MemberBalanceDto> Balances { get; set; } = new();
    public List<SimplifiedDebtDto> SimplifiedPlan { get; set; } = new();
    public List<CategorySpendDto> CategoryBreakdown { get; set; } = new();
    public int ExpenseCount { get; set; }
    /// <summary>Members who left but still carry a non-zero balance (hidden unless the admin toggle is on).</summary>
    public int LeftMembersWithBalance { get; set; }
    public decimal LeftMembersBalanceTotal { get; set; }
    public bool IncludesLeftMembers { get; set; }
}

public class CategorySpendDto
{
    public string Category { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public int Count { get; set; }
}

public class MemberBalanceDto
{
    public int MemberId { get; set; }
    public string MemberName { get; set; } = string.Empty;
    public decimal TotalPaid { get; set; }
    public decimal TotalShare { get; set; }
    public decimal SettledPaid { get; set; }
    public decimal SettledReceived { get; set; }
    public decimal InTransit { get; set; }
    /// <summary>TotalPaid - TotalShare + SettledPaid - SettledReceived</summary>
    public decimal NetBalance { get; set; }
    /// <summary>True for someone who has left the group (shown only when the admin toggle is on).</summary>
    public bool HasLeft { get; set; }
}

public class SimplifiedDebtDto
{
    public int FromMemberId { get; set; }
    public string FromMemberName { get; set; } = string.Empty;
    public int ToMemberId { get; set; }
    public string ToMemberName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

public class CreateSettlementDto
{
    public int GroupId { get; set; }
    public int FromMemberId { get; set; }
    public int ToMemberId { get; set; }
    public decimal Amount { get; set; }
    public SettlementMethod Method { get; set; }

    /// <summary>
    /// True = "this money has already changed hands" (e.g. a cash payment).
    /// Recorded by the receiver (or the admin on someone's behalf) it is completed
    /// straight away; recorded by the payer it waits for the receiver to confirm.
    /// False = a payment request that is still to be made.
    /// </summary>
    public bool AlreadyPaid { get; set; }
}

public class UpdateSettlementDto
{
    public decimal Amount { get; set; }
    public SettlementMethod Method { get; set; }
}

public class SettlementDto
{
    public int Id { get; set; }
    public int FromMemberId { get; set; }
    public string FromMemberName { get; set; } = string.Empty;
    public int ToMemberId { get; set; }
    public string ToMemberName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public SettlementMethod Method { get; set; }
    public SettlementStatus Status { get; set; }
    public string PaymentReference { get; set; } = string.Empty;
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// The response for "generate a payment request" — every field here is
/// derived server-side from the settlement record and the recipient's
/// current membership data. Nothing in this DTO is ever built from
/// client-supplied amount/recipient values.
/// </summary>
public class PaymentRequestDto
{
    public string UpiDeepLink { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string PaymentReference { get; set; } = string.Empty;
}

/// <summary>
/// The public, read-only, no-login view for the shareable link. Includes
/// everything a trip participant needs to see (balances, expenses) but
/// nothing that would let them modify the group or see anything about
/// the group creator's actual FinPlanner account/personal finances.
/// </summary>
public class PublicGroupViewDto
{
    public string GroupName { get; set; } = string.Empty;
    public string Currency { get; set; } = "INR";
    public List<MemberDto> Members { get; set; } = new();
    public List<ExpenseDto> Expenses { get; set; } = new(); // first page only
    public string? NextCursor { get; set; }
    public int TotalExpenseCount { get; set; }
    public GroupBalancesDto Balances { get; set; } = new();
}
public class ExpensePageDto
{
    public List<ExpenseDto> Items { get; set; } = new();
    public string? NextCursor { get; set; }
    public int TotalCount { get; set; }
}

public class GroupFullDetailsDto
{
    public GroupDto Group { get; set; } = new();
    public List<ExpenseDto> Expenses { get; set; } = new(); // first page only
    public string? NextCursor { get; set; }
    public int TotalExpenseCount { get; set; }
    public GroupBalancesDto Balances { get; set; } = new();
}

public class GroupExportDto
{
    public string GroupName { get; set; } = string.Empty;
    public string Currency { get; set; } = "INR";
    public DateTime ExportedAtUtc { get; set; }
    public List<MemberDto> Members { get; set; } = new();
    public List<ExpenseDto> Expenses { get; set; } = new();
    public List<SettlementDto> Settlements { get; set; } = new();
    public GroupBalancesDto Balances { get; set; } = new();
}

public class ExpenseListQuery
{
    public string? Cursor { get; set; }
    public int? Limit { get; set; }
    public string? Search { get; set; }
    public string? Category { get; set; }
    public int? PayerId { get; set; }
    public int? ParticipantId { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public decimal? MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public string? Sort { get; set; }
}

public class ActivityDto
{
    public int Id { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public int? ExpenseId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ActivityPageDto
{
    public List<ActivityDto> Items { get; set; } = new();
    public string? NextCursor { get; set; }
}

public class ReceiptChangeDto
{
    public string? PreviousPath { get; set; }
    public string? CurrentPath { get; set; }
}

public class GlobalExpenseHitDto
{
    public int ExpenseId { get; set; }
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }
    public string? Category { get; set; }
    public string PaidBy { get; set; } = string.Empty;
    public string Currency { get; set; } = "INR";
}