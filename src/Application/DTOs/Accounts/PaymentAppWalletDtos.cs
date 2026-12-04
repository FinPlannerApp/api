using Domain.Entities;

namespace Application.DTOs.Accounts;

public class PaymentAppWalletDto
{
    public required string PaymentAppName { get; set; }
    public decimal CurrentBalance { get; set; }
    public decimal RupeeValue { get; set; }
    public CashbackWalletType WalletType { get; set; } = CashbackWalletType.Cash;
    public decimal PointsToRupeeRatio { get; set; } = 1.0m;
    public CashbackExpiryMode ExpiryMode { get; set; } = CashbackExpiryMode.Lifetime;
    public int? ExpiryDuration { get; set; }
    public CashbackWalletStatus Status { get; set; } = CashbackWalletStatus.Active;
    public decimal ExpiringIn30Days { get; set; }
    public decimal ExpiringIn7Days { get; set; }
    public DateTime? NextExpiryDate { get; set; }
    public decimal TotalEarned { get; set; }
    public decimal TotalApplied { get; set; }
    public decimal TotalExpired { get; set; }
    public decimal EarnedThisMonth { get; set; }
    public decimal UsedThisMonth { get; set; }
    public decimal? MinBillAmount { get; set; }
    public decimal? MaxRedemptionAmount { get; set; }
    public decimal? MaxRedemptionPercent { get; set; }
    public decimal? ConvenienceFee { get; set; }
    public decimal? ExpectedNewCashbackPercent { get; set; }
    public string? EligibleCategories { get; set; }
    public string? Notes { get; set; }
    public DateTime? LastVerifiedAt { get; set; }
    public List<PaymentAppWalletLedgerEntryDto> RecentEntries { get; set; } = new();
}

public class PaymentAppWalletLedgerEntryDto
{
    public decimal Amount { get; set; }
    public string Type { get; set; } = string.Empty; // "Earned", "Applied", "Expired", "Reversal", "Refund"
    public DateTime Date { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string? Source { get; set; }
    public string? Notes { get; set; }
    public int Id { get; set; }
    public int? CreditCardPaymentId { get; set; }
}

public sealed record AdjustPaymentAppWalletDto(string PaymentAppName, decimal Balance, decimal ExpectedBalance);

public class UpsertCashbackWalletProfileDto
{
    public required string PaymentAppName { get; set; }
    public string? OriginalPaymentAppName { get; set; }
    public CashbackWalletType WalletType { get; set; } = CashbackWalletType.Cash;
    public decimal PointsToRupeeRatio { get; set; } = 1.0m;
    public CashbackExpiryMode ExpiryMode { get; set; } = CashbackExpiryMode.Lifetime;
    public int? ExpiryDuration { get; set; }
    public CashbackWalletStatus Status { get; set; } = CashbackWalletStatus.Active;
    public decimal? MinBillAmount { get; set; }
    public decimal? MaxRedemptionAmount { get; set; }
    public decimal? MaxRedemptionPercent { get; set; }
    public decimal? ConvenienceFee { get; set; }
    public decimal? ExpectedNewCashbackPercent { get; set; }
    public string? EligibleCategories { get; set; }
    public string? Notes { get; set; }
    public decimal? InitialBalance { get; set; }
}

public class RecordWalletTransactionDto
{
    public required string PaymentAppName { get; set; }
    public PaymentAppWalletEntryType Type { get; set; }
    public decimal Amount { get; set; }
    public DateTime? Date { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string? Source { get; set; }
    public string? Notes { get; set; }
}

public class WalletRecommendationRequestDto
{
    public decimal BillAmount { get; set; }
    public string? Category { get; set; }
    public string Mode { get; set; } = "MaxSavings"; // MaxSavings | EarliestExpiry | MinOutOfPocket
}

public class WalletRecommendationDto
{
    public required string PaymentAppName { get; set; }
    public CashbackWalletType WalletType { get; set; }
    public decimal AvailableRupeeValue { get; set; }
    public decimal CashbackUsable { get; set; }
    public decimal ExpectedNewCashback { get; set; }
    public decimal ConvenienceFee { get; set; }
    public decimal PayFromPocket { get; set; }
    public decimal NetBenefit { get; set; }
    public DateTime? NextExpiryDate { get; set; }
    public int? DaysUntilExpiry { get; set; }
    public string? EligibilityNote { get; set; }
    public bool IsEligible { get; set; }
}
