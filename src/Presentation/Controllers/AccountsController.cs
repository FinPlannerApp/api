using Application;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs;
using Application.DTOs.Accounts;
using Application.Features.Integrity.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

[Route("api/[controller]")]
[Authorize]
public class AccountsController : BaseController
{
    private readonly IAccountService _accountService;
    private readonly IAuthService _authService;
    private readonly IMediator _mediator;

    public AccountsController(IAccountService accountService, IAuthService authService, IMediator mediator)
    {
        _accountService = accountService;
        _authService = authService;
        _mediator = mediator;
    }

    /// <summary>Read-only data-health report: balance drift, broken transfers, duplicates, card-bill problems.</summary>
    [HttpGet("integrity")]
    public async Task<IActionResult> GetIntegrity()
        => HandleResult(await _mediator.Send(new GetLedgerIntegrityQuery(UserId)));

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var result = await _accountService.GetAllAccountsAsync(UserId);
        return HandleResult(result);
    }

    [HttpPost("search")] // Paginated view
    public async Task<IActionResult> GetPaged([FromBody] QueryParameters queryParams)
    {
        var result = await _accountService.GetPagedAccountsAsync(UserId, queryParams);
        return HandleResult(result);
    }

    [HttpPost("upsert")] // Create and Update
    public async Task<IActionResult> Upsert([FromBody] UpsertAccountDto dto)
    {
        var result = await _accountService.UpsertAccountAsync(UserId, dto);
        return HandleResult(result);
    }

    [HttpPost("delete")]
    public async Task<IActionResult> Delete([FromBody] DeleteDto dto)
    {
        var stepUp = await _authService.ValidateStepUpTokenAsync(UserId, Request.Headers["X-Step-Up-Token"].FirstOrDefault());
        if (stepUp.IsFailure) return HandleResult(Result.Failure<bool>(stepUp.Error));

        var result = await _accountService.DeleteAccountAsync(UserId, dto.Id);
        return HandleResult(result);
    }

    [HttpPost("merge")]
    public async Task<IActionResult> Merge([FromBody] MergeAccountsDto dto)
    {
        var result = await _accountService.MergeAccountsAsync(UserId, dto);
        return HandleResult(result);
    }

    [HttpPost("{id}/archive")]
    public async Task<IActionResult> Archive(int id)
    {
        var result = await _accountService.SetArchivedStatusAsync(UserId, id, true);
        return HandleResult(result);
    }

    [HttpPost("{id}/unarchive")]
    public async Task<IActionResult> Unarchive(int id)
    {
        var result = await _accountService.SetArchivedStatusAsync(UserId, id, false);
        return HandleResult(result);
    }

    [HttpGet("investments-overview")]
    public async Task<IActionResult> GetInvestmentsOverview()
        => HandleResult(await _accountService.GetInvestmentOverviewAsync(UserId));

    [HttpGet("{id}/account-number")]
    public async Task<IActionResult> GetSensitiveAccountNumber(int id)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var stepUp = await _authService.ValidateStepUpTokenAsync(UserId, Request.Headers["X-Step-Up-Token"].FirstOrDefault());
        if (stepUp.IsFailure) return HandleResult(Result.Failure<string?>(stepUp.Error));
        return HandleResult(await _accountService.GetSensitiveAccountNumberAsync(UserId, id));
    }

    [HttpPost("investment-create")]
    public async Task<IActionResult> CreateInvestment([FromBody] CreateInvestmentDto dto)
        => HandleResult(await _accountService.CreateInvestmentAsync(UserId, dto));

    [HttpPost("investments-refresh")]
    public async Task<IActionResult> RefreshInvestmentPrices()
        => HandleResult(await _accountService.RefreshInvestmentPricesAsync(UserId));

    [HttpPost("investment-valuation")]
    public async Task<IActionResult> SetInvestmentValuation([FromBody] SetInvestmentValuationDto dto)
        => HandleResult(await _accountService.SetInvestmentValuationAsync(UserId, dto));

    [HttpPost("investments-bulk-valuation")]
    public async Task<IActionResult> BulkSetInvestmentValuation([FromBody] BulkSetInvestmentValuationDto dto)
        => HandleResult(await _accountService.BulkSetInvestmentValuationAsync(UserId, dto));

    /// <summary>Savings interest that has accrued for finished periods but is not yet recorded, plus interest earned/paid totals.</summary>
    [HttpGet("interest-overview")]
    public async Task<IActionResult> GetInterestOverview()
        => HandleResult(await _accountService.GetInterestOverviewAsync(UserId));

    /// <summary>Records the interest the bank credited for one period (amount may be edited to match the bank).</summary>
    [HttpPost("interest-post")]
    public async Task<IActionResult> PostInterest([FromBody] PostInterestDto dto)
        => HandleResult(await _accountService.PostInterestAsync(UserId, dto));

    [HttpPost("loan-payment")]
    public async Task<IActionResult> MakeLoanPayment([FromBody] MakeLoanPaymentDto dto)
    {
        var result = await _accountService.MakeLoanPaymentAsync(UserId, dto);
        return HandleResult(result);
    }

    /// <summary>Marks missed EMIs as already paid elsewhere: moves the due date only, no money moves.</summary>
    [HttpPost("{loanAccountId}/advance-due-date")]
    public async Task<IActionResult> AdvanceLoanDueDate(int loanAccountId, [FromBody] AdvanceLoanDueDateDto dto)
    {
        var result = await _accountService.AdvanceLoanDueDateAsync(UserId, loanAccountId, dto.Months);
        return HandleResult(result);
    }

    [HttpGet("{loanAccountId}/amortization-schedule")]
    public async Task<IActionResult> GetAmortizationSchedule(int loanAccountId)
    {
        var result = await _accountService.GetAmortizationScheduleAsync(UserId, loanAccountId);
        return HandleResult(result);
    }

    /// <summary>Past loan payments and linked recurring EMI deductions, paginated.</summary>
    [HttpGet("{loanAccountId}/loan-history")]
    public async Task<IActionResult> GetLoanHistory(int loanAccountId, [FromQuery] int page = 1, [FromQuery] int pageSize = 12)
        => HandleResult(await _accountService.GetLoanHistoryAsync(UserId, loanAccountId, page, pageSize));

    [HttpGet("{accountId}/credit-card-breakdown")]
    public async Task<IActionResult> GetCreditCardBreakdown(int accountId)
    {
        var result = await _accountService.GetCreditCardBreakdownAsync(UserId, accountId);
        return HandleResult(result);
    }

    /// <summary>Lightweight statement dates for the cycle picker without loading payment details.</summary>
    [HttpGet("{accountId}/statement-cycles")]
    public async Task<IActionResult> GetStatementCycles(int accountId)
        => HandleResult(await _accountService.GetStatementCyclesAsync(UserId, accountId));

    /// <summary>Every statement (paid or not) with its payments, payment apps, cashback and wallet use.</summary>
    [HttpGet("{accountId}/credit-card-history")]
    public async Task<IActionResult> GetCreditCardHistory(int accountId, [FromQuery] int statementPage = 1, [FromQuery] int paymentPage = 1)
        => HandleResult(await _accountService.GetCreditCardHistoryAsync(UserId, accountId, statementPage, paymentPage));

    [HttpGet("{accountId}/card-rewards")]
    public async Task<IActionResult> GetCardRewards(int accountId)
        => HandleResult(await _accountService.GetCardRewardsAsync(UserId, accountId));

    [HttpPost("{accountId}/card-rewards/record")]
    public async Task<IActionResult> RecordCardReward(int accountId, [FromBody] RecordCardRewardDto dto)
        => HandleResult(await _accountService.RecordCardRewardAsync(UserId, accountId, dto));

    [HttpPost("{accountId}/card-rewards/redeem")]
    public async Task<IActionResult> RedeemCardRewards(int accountId, [FromBody] RedeemCardRewardDto dto)
        => HandleResult(await _accountService.RedeemCardRewardsAsync(UserId, accountId, dto));

    [HttpPost("{accountId}/card-rewards/delete")]
    public async Task<IActionResult> DeleteCardReward(int accountId, [FromBody] Application.DTOs.DeleteDto dto)
        => HandleResult(await _accountService.DeleteCardRewardAsync(UserId, accountId, dto.Id));

    [HttpGet("{accountId}/outstanding-bills")]
    public async Task<IActionResult> GetOutstandingBills(int accountId)
    {
        var result = await _accountService.GetOutstandingBillsAsync(UserId, accountId);
        return HandleResult(result);
    }

    [HttpPost("credit-card-bills/{billId}/mark-paid")]
    public async Task<IActionResult> MarkCreditCardBillPaid(int billId)
        => HandleResult(await _accountService.MarkCreditCardBillPaidAsync(UserId, billId));

    [HttpPost("adjust-balance")]
    public async Task<IActionResult> AdjustBalance([FromBody] AdjustBalanceDto dto)
    {
        var result = await _accountService.AdjustBalanceAsync(UserId, dto);
        return HandleResult(result);
    }

    [HttpPost("record-credit-card-bill")]
    public async Task<IActionResult> RecordCreditCardBill([FromBody] RecordCreditCardBillDto dto)
    {
        var result = await _accountService.RecordCreditCardBillAsync(UserId, dto);
        return HandleResult(result);
    }

    [HttpPost("make-credit-card-payment-batch")]
    public async Task<IActionResult> MakeCreditCardPaymentBatch([FromBody] MakeCreditCardPaymentBatchDto dto)
    {
        var result = await _accountService.MakeCreditCardPaymentBatchAsync(UserId, dto);
        return HandleResult(result);
    }

    [HttpGet("cashback-insights")]
    public async Task<IActionResult> GetCashbackInsights(
        [FromQuery] int? accountId,
        [FromQuery] int? month,
        [FromQuery] int? year)
        => HandleResult(await _accountService.GetCashbackInsightsAsync(UserId, accountId, month, year));

    [HttpGet("{creditCardAccountId}/payment-suggestions")]
    public async Task<IActionResult> GetPaymentSuggestions(int creditCardAccountId, [FromQuery] decimal amount)
        => HandleResult(await _accountService.GetPaymentSuggestionsAsync(UserId, creditCardAccountId, amount));

    [HttpGet("payment-app-names")]
    public async Task<IActionResult> GetKnownPaymentAppNames()
    {
        var result = await _accountService.GetKnownPaymentAppNamesAsync(UserId);
        return HandleResult(result);
    }

    [HttpGet("payment-app-wallets")]
    public async Task<IActionResult> GetPaymentAppWallets([FromQuery] bool includeRecent = true)
    {
        var result = await _accountService.GetPaymentAppWalletsAsync(UserId, includeRecent);
        return HandleResult(result);
    }

    [HttpGet("payment-app-wallets/history")]
    public async Task<IActionResult> GetPaymentAppWalletHistory([FromQuery] string app, [FromQuery] int page = 1)
        => HandleResult(await _accountService.GetPaymentAppWalletHistoryAsync(UserId, app, page));

    [HttpPost("payment-app-wallets/adjust")]
    public async Task<IActionResult> AdjustPaymentAppWallet([FromBody] AdjustPaymentAppWalletDto dto)
        => HandleResult(await _accountService.AdjustPaymentAppWalletAsync(UserId, dto));

    [HttpPost("payment-app-wallets/upsert")]
    public async Task<IActionResult> UpsertCashbackWalletProfile([FromBody] UpsertCashbackWalletProfileDto dto)
        => HandleResult(await _accountService.UpsertCashbackWalletProfileAsync(UserId, dto));

    [HttpPost("payment-app-wallets/transaction")]
    public async Task<IActionResult> RecordWalletTransaction([FromBody] RecordWalletTransactionDto dto)
        => HandleResult(await _accountService.RecordWalletTransactionAsync(UserId, dto));

    [HttpPost("payment-app-wallets/recommend")]
    public async Task<IActionResult> RecommendWallets([FromBody] WalletRecommendationRequestDto dto)
        => HandleResult(await _accountService.RecommendWalletsAsync(UserId, dto));

    [HttpPost("backfill-opening-balances")]
    public async Task<IActionResult> BackfillOpeningBalances()
    {
        var result = await _accountService.BackfillOpeningBalancesAsync(UserId);
        return HandleResult(result);
    }
}
