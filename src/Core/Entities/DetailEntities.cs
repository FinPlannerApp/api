namespace Domain.Entities;

/// <summary>
/// At most one of these exists per Account — enforced by a unique index on
/// AccountId at the DB level (see migration). Standard BaseEntity shape
/// (own Id, not a shared-PK 1:1 pattern) to stay consistent with every
/// other entity in this codebase.
/// </summary>
public class CreditCardDetails : BaseEntity
{
    public string? CardNetwork { get; set; }
    public string? CardTier { get; set; }
    public string? Last4 { get; set; }
    public int? ExpiryMonth { get; set; }
    public int? ExpiryYear { get; set; }
    public decimal RewardPointValueRupees { get; set; } = 0.25m;
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;

    public decimal? CreditLimit { get; set; }
    public decimal? MinimumDueAmount { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? StatementClosingDate { get; set; } // "Bill Date" in the UI — same concept, clearer label there

    /// <summary>Annual/membership fee, if any.</summary>
    public decimal? AnnualFee { get; set; }

    /// <summary>
    /// Next date this fee is charged. Null alongside a set AnnualFee
    /// would mean "there's a fee but no known date" — genuinely
    /// possible if someone knows the amount but not yet when it's
    /// charged; the obligation display should simply skip cards in
    /// that state rather than guess. Advances by one year each time
    /// it's processed, same pattern as LoanDetails.NextEmiDueDate.
    /// Null AnnualFee entirely means lifetime-free — no charge to
    /// track at all.
    /// </summary>
    public DateTime? NextAnnualFeeDate { get; set; }

    /// <summary>APR on unpaid balances.</summary>
    public decimal? InterestRate { get; set; }
}

public class LoanDetails : BaseEntity
{
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;

    public decimal? PrincipalAmount { get; set; }
    public decimal? InterestRate { get; set; }
    public decimal? EmiAmount { get; set; }
    public int? TenureMonths { get; set; }
    public DateTime? NextEmiDueDate { get; set; }
    public DateTime? StartDate { get; set; }
    public Domain.Enums.LoanInterestType InterestType { get; set; } = Domain.Enums.LoanInterestType.ReducingBalance;
    public decimal? PrepaymentChargePercent { get; set; }
    public decimal? ForeclosureChargePercent { get; set; }

    /// <summary>
    /// Which account you plan to pay this loan's EMI from — optional,
    /// used only for the shortfall warning in Upcoming Obligations. Not
    /// required for the loan to function; a loan with this unset simply
    /// never shows a shortfall warning, since there's nothing to check
    /// the balance against.
    /// </summary>
    public int? DesignatedPayingAccountId { get; set; }
    public bool AutoDeduct { get; set; } = true;
    public string? AccountNumber { get; set; }
}

public class InvestmentDetails : BaseEntity
{
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;

    public Domain.Enums.InvestmentKind Kind { get; set; } = Domain.Enums.InvestmentKind.MutualFund;
    /// <summary>What the holding is worth now, entered by the user (manual valuation).</summary>
    public decimal? CurrentValue { get; set; }
    public DateTime? ValuedOn { get; set; }
    /// <summary>Optional scheme code / ticker, reserved for automatic valuation later.</summary>
    public string? Symbol { get; set; }
    public string? AccountNumber { get; set; }
    public string? Notes { get; set; }

    /// <summary>Units (mutual fund) or shares held. Needed for automatic valuation: value = units × latest price.</summary>
    public decimal? Units { get; set; }
    /// <summary>When true, the background job keeps CurrentValue up to date (Mutual fund via AMFI NAV, Stock/ETF via market price).</summary>
    public bool AutoValuation { get; set; }
    public decimal? LastPrice { get; set; }
    public DateTime? LastPriceDate { get; set; }
    public string? LastPriceError { get; set; }

    public decimal? EmployeeEpf { get; set; }
    public decimal? EmployerEpf { get; set; }
    public decimal? PensionEps { get; set; }
}

public class BankAccountDetails : BaseEntity
{
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;

    public decimal? InterestRate { get; set; }
    public Domain.Enums.InterestFrequency? InterestFrequency { get; set; }

    /// <summary>Day of month (1-31, clamped to the month's length) the bank credits interest. Null = last day of the period.</summary>
    public int? InterestCreditDay { get; set; }
    /// <summary>When true, a daily job records the ESTIMATED interest on the credit date (editable afterwards).</summary>
    public bool AutoPostInterest { get; set; }

    /// <summary>Minimum balance the bank requires — informational, no
    /// automatic penalty tracking, just surfaced so it's visible.</summary>
    public decimal? MinimumBalance { get; set; }

    /// <summary>
    /// Periodic account/debit-card charge — e.g. a quarterly debit
    /// card fee. Reuses InterestFrequency as the recurrence type since
    /// the actual set of intervals needed (Quarterly/HalfYearly/
    /// Yearly) is identical; the field name here makes clear it's a
    /// charge, not interest, despite sharing the enum type.
    /// </summary>
    public decimal? PeriodicChargeAmount { get; set; }
    public Domain.Enums.InterestFrequency? PeriodicChargeFrequency { get; set; }
    public DateTime? NextPeriodicChargeDate { get; set; }
}

/// <summary>Non-sensitive debit card metadata linked to a Bank account (many cards to one account).</summary>
public class DebitCard : BaseEntity
{
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;

    public string? Label { get; set; }
    public string? CardNetwork { get; set; }
    public string? CardTier { get; set; }
    public string? Last4 { get; set; }
    public int? ExpiryMonth { get; set; }
    public int? ExpiryYear { get; set; }
}
