using Application.Common.Models;
using Application.DTOs.Accounts;

namespace Application.Contracts;

public interface IAccountService
{
    Task<Result<PaginatedResult<AccountDto>>> GetPagedAccountsAsync(string userId, QueryParameters queryParams);
    Task<Result<List<AccountDto>>> GetAllAccountsAsync(string userId);
    Task<Result<AccountDto>> UpsertAccountAsync(string userId, UpsertAccountDto dto);
    Task<Result<string?>> GetSensitiveAccountNumberAsync(string userId, int accountId);
    Task<Result<bool>> DeleteAccountAsync(string userId, int accountId);
    Task<Result<bool>> MergeAccountsAsync(string userId, MergeAccountsDto dto);
    Task<Result<bool>> SetArchivedStatusAsync(string userId, int accountId, bool isArchived);
    Task<Result<LoanPaymentResultDto>> MakeLoanPaymentAsync(string userId, MakeLoanPaymentDto dto);
    Task<Result<InvestmentOverviewDto>> GetInvestmentOverviewAsync(string userId);
    Task<Result<string>> RefreshInvestmentPricesAsync(string userId);
    Task<Result<bool>> SetInvestmentValuationAsync(string userId, SetInvestmentValuationDto dto);
    Task<Result<int>> BulkSetInvestmentValuationAsync(string userId, BulkSetInvestmentValuationDto dto);
    Task<Result<int>> CreateInvestmentAsync(string userId, CreateInvestmentDto dto);
    Task<Result<InterestOverviewDto>> GetInterestOverviewAsync(string userId);
    Task<Result<bool>> PostInterestAsync(string userId, PostInterestDto dto);
    Task<Result<DateTime>> AdvanceLoanDueDateAsync(string userId, int loanAccountId, int months);
    Task<Result<AmortizationScheduleDto>> GetAmortizationScheduleAsync(string userId, int loanAccountId);
    Task<Result<LoanHistoryDto>> GetLoanHistoryAsync(string userId, int loanAccountId, int page = 1, int pageSize = 12);
    Task<Result<CreditCardBreakdownDto>> GetCreditCardBreakdownAsync(string userId, int accountId);
    Task<Result<List<OutstandingBillDto>>> GetOutstandingBillsAsync(string userId, int accountId);
    Task<Result<bool>> MarkCreditCardBillPaidAsync(string userId, int billId);
    Task<Result<List<StatementCycleDto>>> GetStatementCyclesAsync(string userId, int accountId);
    Task<Result<CardHistoryDto>> GetCreditCardHistoryAsync(string userId, int accountId, int statementPage = 1, int paymentPage = 1);
    Task<Result<CardRewardsOverviewDto>> GetCardRewardsAsync(string userId, int accountId);
    Task<Result<CardRewardEntryDto>> RecordCardRewardAsync(string userId, int accountId, RecordCardRewardDto dto);
    Task<Result<bool>> RedeemCardRewardsAsync(string userId, int accountId, RedeemCardRewardDto dto);
    Task<Result<bool>> DeleteCardRewardAsync(string userId, int accountId, int entryId);
    Task<Result<AccountDto>> AdjustBalanceAsync(string userId, AdjustBalanceDto dto);
    Task<Result<CreditCardBillResultDto>> RecordCreditCardBillAsync(string userId, RecordCreditCardBillDto dto);
    Task<Result<CreditCardPaymentBatchResultDto>> MakeCreditCardPaymentBatchAsync(string userId, MakeCreditCardPaymentBatchDto dto);
    Task<Result<CashbackInsightsDto>> GetCashbackInsightsAsync(string userId, int? accountId = null, int? month = null, int? year = null);
    Task<Result<List<AccountPaymentSuggestionDto>>> GetPaymentSuggestionsAsync(string userId, int creditCardAccountId, decimal amount);
    Task<Result<List<string>>> GetKnownPaymentAppNamesAsync(string userId);
    Task<Result<List<PaymentAppWalletDto>>> GetPaymentAppWalletsAsync(string userId, bool includeRecent = true);
    Task<Result<PaginatedResult<PaymentAppWalletLedgerEntryDto>>> GetPaymentAppWalletHistoryAsync(string userId, string app, int page);
    Task<Result<decimal>> AdjustPaymentAppWalletAsync(string userId, AdjustPaymentAppWalletDto dto);
    Task<Result<PaymentAppWalletDto>> UpsertCashbackWalletProfileAsync(string userId, UpsertCashbackWalletProfileDto dto);
    Task<Result<PaymentAppWalletLedgerEntryDto>> RecordWalletTransactionAsync(string userId, RecordWalletTransactionDto dto);
    Task<Result<List<WalletRecommendationDto>>> RecommendWalletsAsync(string userId, WalletRecommendationRequestDto dto);
    Task<Result<int>> BackfillOpeningBalancesAsync(string userId);
}
