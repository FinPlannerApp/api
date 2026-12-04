namespace Domain.Entities;

public enum PaymentAppWalletEntryType
{
    Earned = 0,     // cashback/points credited
    Applied = 1,    // balance used as discount on a payment
    Expired = 2,    // auto-expired or marked expired
    Reversal = 3,   // revoked cashback
    Refund = 4      // restored cashback from failed payment
}

public enum CashbackWalletType
{
    Cash = 0,
    Points = 1,
    Promotional = 2
}

public enum CashbackExpiryMode
{
    Lifetime = 0,
    FixedDays = 1,
    FixedMonths = 2,
    FixedYears = 3,
    Unknown = 4
}

public enum CashbackWalletStatus
{
    Active = 0,
    Inactive = 1,
    Archived = 2
}

/// <summary>
/// Configurable profile, conversion ratio, expiry policy, and redemption rules
/// for a platform cashback/points wallet (e.g. CRED, Innopay, Amazon Pay).
/// </summary>
public class CashbackWalletProfile : BaseEntity
{
    public required string UserId { get; set; }
    public required string PaymentAppName { get; set; }

    public CashbackWalletType WalletType { get; set; } = CashbackWalletType.Cash;
    public decimal PointsToRupeeRatio { get; set; } = 1.0m;

    public CashbackExpiryMode ExpiryMode { get; set; } = CashbackExpiryMode.Lifetime;
    public int? ExpiryDuration { get; set; }

    public CashbackWalletStatus Status { get; set; } = CashbackWalletStatus.Active;

    // Redemption rules & restrictions
    public decimal? MinBillAmount { get; set; }
    public decimal? MaxRedemptionAmount { get; set; }
    public decimal? MaxRedemptionPercent { get; set; }
    public decimal? ConvenienceFee { get; set; }
    public decimal? ExpectedNewCashbackPercent { get; set; }
    public string? EligibleCategories { get; set; }
    public string? Notes { get; set; }
    public DateTime? LastVerifiedAt { get; set; }
}

/// <summary>
/// One event affecting a payment app's wallet balance. Manual corrections
/// have no payment link.
/// </summary>
public class PaymentAppWalletLedgerEntry : BaseEntity
{
    public required string UserId { get; set; }
    public required string PaymentAppName { get; set; }

    public decimal Amount { get; set; }
    public PaymentAppWalletEntryType Type { get; set; }

    public int? CreditCardPaymentId { get; set; }
    public CreditCardPayment? CreditCardPayment { get; set; }

    public DateTime Date { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string? Source { get; set; }
    public string? Notes { get; set; }
    public bool IsExpiredProcessed { get; set; }
}
