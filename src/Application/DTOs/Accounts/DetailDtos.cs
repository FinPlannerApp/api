using Domain.Enums;

namespace Application.DTOs.Accounts;

public class CreditCardDetailsDto
{
    [System.ComponentModel.DataAnnotations.StringLength(32)]
    public string? CardNetwork { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(64)]
    public string? CardTier { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(4)]
    public string? Last4 { get; set; }
    public int? ExpiryMonth { get; set; }
    public int? ExpiryYear { get; set; }
    public decimal RewardPointValueRupees { get; set; } = 0.25m;
    public decimal? CreditLimit { get; set; }
    public decimal? MinimumDueAmount { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? StatementClosingDate { get; set; }
    public decimal? AnnualFee { get; set; }
    public decimal? InterestRate { get; set; }

    // Bill Cycle & Settlement Status
    public decimal? LatestBillAmount { get; set; }
    public bool LatestBillIsPaid { get; set; }
    public bool HasOlderUnpaidBills { get; set; }
    public decimal? RemainingBillAmount { get; set; }
    public decimal? TotalPaidForCycle { get; set; }
    public bool IsPaid { get; set; }
    public DateTime? LastStatementDate { get; set; }
}

public class LoanDetailsDto
{
    public decimal? PrincipalAmount { get; set; }
    public decimal? InterestRate { get; set; }
    public decimal? EmiAmount { get; set; }
    public int? TenureMonths { get; set; }
    public DateTime? NextEmiDueDate { get; set; }
    public DateTime? StartDate { get; set; }
    public int? DesignatedPayingAccountId { get; set; }
    public bool AutoDeduct { get; set; } = true;
    public LoanInterestType InterestType { get; set; } = LoanInterestType.ReducingBalance;
    public decimal? PrepaymentChargePercent { get; set; }
    public decimal? ForeclosureChargePercent { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(80)]
    public string? AccountNumber { get; set; }
    public string? MaskedAccountNumber { get; set; }
    public bool HasAccountNumber { get; set; }
}

public class InvestmentDetailsDto
{
    public InvestmentKind Kind { get; set; } = InvestmentKind.MutualFund;
    [System.ComponentModel.DataAnnotations.StringLength(64)]
    public string? Symbol { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(80)]
    public string? AccountNumber { get; set; }
    public string? MaskedAccountNumber { get; set; }
    public bool HasAccountNumber { get; set; }
}

public class BankAccountDetailsDto
{
    public decimal? InterestRate { get; set; }
    public InterestFrequency? InterestFrequency { get; set; }
    public decimal? MinimumBalance { get; set; }
    public int? InterestCreditDay { get; set; }
    public bool AutoPostInterest { get; set; }
}

public class DebitCardDto
{
    public int? Id { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(64)]
    public string? Label { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(32)]
    public string? CardNetwork { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(64)]
    public string? CardTier { get; set; }
    [System.ComponentModel.DataAnnotations.StringLength(4)]
    public string? Last4 { get; set; }
    public int? ExpiryMonth { get; set; }
    public int? ExpiryYear { get; set; }
}
