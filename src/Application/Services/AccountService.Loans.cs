using Application.Common.Helpers;
using Application.Common.Models;
using Application.Contracts;
using Application.DTOs.Accounts;
using Domain.Entities;
using Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Application.Services;

/// <summary>Loan payments, due-date handling and amortisation.</summary>
public partial class AccountService
{
    public async Task<Result<LoanPaymentResultDto>> MakeLoanPaymentAsync(string userId, MakeLoanPaymentDto dto)
    {
        if (dto.LoanAccountId == dto.PayingAccountId)
            return Result.Failure<LoanPaymentResultDto>(new Error("LoanPayment.SameAccount", "The loan and the paying account can't be the same account."));

        if (dto.Amount <= 0)
            return Result.Failure<LoanPaymentResultDto>(new Error("LoanPayment.InvalidAmount", "Payment amount must be greater than zero."));

        var loanAccount = await _context.Accounts
            .Include(a => a.AccountCategory)
            .Include(a => a.LoanDetails)
            .FirstOrDefaultAsync(a => a.Id == dto.LoanAccountId);

        if (loanAccount == null || loanAccount.UserId != userId)
            return Result.Failure<LoanPaymentResultDto>(new Error("Account.NotFound", "Loan account not found."));

        if (loanAccount.AccountCategory?.AccountType != AccountType.Loan || loanAccount.LoanDetails == null)
            return Result.Failure<LoanPaymentResultDto>(new Error("LoanPayment.NotALoan", "This account isn't set up as a loan — check its category's account type."));

        var payingAccount = await _context.Accounts
            .Include(a => a.AccountCategory)
            .FirstOrDefaultAsync(a => a.Id == dto.PayingAccountId);

        if (payingAccount == null || payingAccount.UserId != userId)
            return Result.Failure<LoanPaymentResultDto>(new Error("Account.NotFound", "Paying account not found."));

        // The negative-balance guard, same reasoning as everywhere else
        // it's applied — a payment shouldn't be allowed to push a
        // non-liability paying account negative.
        bool payingAccountIsLiability = payingAccount.AccountCategory?.IsLiability ?? false;
        if (!payingAccountIsLiability && payingAccount.Balance < dto.Amount)
        {
            return Result.Failure<LoanPaymentResultDto>(new Error(
                "LoanPayment.InsufficientFunds",
                $"Insufficient balance. Available: {payingAccount.Balance:F2}, Requested: {dto.Amount:F2}."));
        }

        // Double-click / retry guard: another payment toward this loan from this account in the last 3 s.
        var recentSince = DateTime.UtcNow.AddSeconds(-3);
        var recentLoanTxName = $"Loan principal payment — {loanAccount.Name}";
        var recentInterestName = $"Interest — {loanAccount.Name}";
        if (((Microsoft.EntityFrameworkCore.DbContext)_context).Database.CurrentTransaction == null &&
            await _context.Transactions.AnyAsync(t => t.UserId == userId && !t.IsDeleted &&
                t.AccountId == dto.PayingAccountId && t.CreatedAt >= recentSince &&
                (t.Description == recentLoanTxName || t.Description == recentInterestName)))
            return Result.Failure<LoanPaymentResultDto>(new Error("LoanPayment.DuplicateSubmit",
                "A payment to this loan was just recorded. Refresh before paying again."));

        // Loan balances are stored negative (debt) — same convention as
        // every liability account in this app.
        var outstandingBalance = Math.Abs(loanAccount.Balance);

        // Compute what a full payoff would actually cost (remaining
        // principal + this period's interest) BEFORE splitting the
        // requested amount — needed to validate against, not to use in
        // the split itself.
        var monthlyRate = (loanAccount.LoanDetails.InterestRate ?? 0) / 100m / 12m;
        var thisMonthsInterest = Math.Round(outstandingBalance * monthlyRate, 2);
        var maxValidPayment = outstandingBalance + thisMonthsInterest;

        if (dto.Amount > maxValidPayment)
        {
            return Result.Failure<LoanPaymentResultDto>(new Error(
                "LoanPayment.ExceedsPayoff",
                $"This payment (₹{dto.Amount:F2}) is more than what's needed to fully pay off this loan " +
                $"(₹{maxValidPayment:F2} — ₹{outstandingBalance:F2} principal + ₹{thisMonthsInterest:F2} interest). " +
                "Enter the exact payoff amount if you're closing this loan out, or a smaller amount for a regular payment."));
        }

        var (interestPortion, principalPortion) = LoanAmortization.CalculateSplit(
            outstandingBalance, loanAccount.LoanDetails.InterestRate ?? 0, dto.Amount);

        var paymentGroupId = Guid.NewGuid();

        // ── Interest portion: a real expense, full stop ──────────────────────
        if (interestPortion > 0)
        {
            var interestTransaction = new Transaction
            {
                Description = $"Interest — {loanAccount.Name}",
                Amount = interestPortion,
                Date = dto.Date,
                Type = TransactionType.Expense,
                AccountId = dto.PayingAccountId,
                UserId = userId,
                Kind = TransactionKind.LoanInterest,
                PaymentGroupId = paymentGroupId
                // Deliberately not TransferGroupId-linked — this portion
                // genuinely IS an expense, the whole point of this method
                // is making sure only THIS part counts as one.
            };
            _context.Transactions.Add(interestTransaction);
            payingAccount.Balance -= interestPortion;
        }

        // ── Principal portion: debt repayment, not spending — same
        // TransferGroupId pattern CreateTransferAsync already uses ─────────
        if (principalPortion > 0)
        {
            var transferGroupId = Guid.NewGuid();

            var principalExpenseLeg = new Transaction
            {
                Description = $"Loan principal payment — {loanAccount.Name}",
                Amount = principalPortion,
                Date = dto.Date,
                Type = TransactionType.Expense,
                AccountId = dto.PayingAccountId,
                UserId = userId,
                TransferGroupId = transferGroupId,
                PaymentGroupId = paymentGroupId,
                Kind = TransactionKind.LoanPrincipal
            };
            payingAccount.Balance -= principalPortion;

            var principalIncomeLeg = new Transaction
            {
                Description = $"Principal payment from {payingAccount.Name}",
                Amount = principalPortion,
                Date = dto.Date,
                Type = TransactionType.Income,
                AccountId = dto.LoanAccountId,
                UserId = userId,
                TransferGroupId = transferGroupId,
                PaymentGroupId = paymentGroupId,
                Kind = TransactionKind.LoanPrincipal
            };
            // Balance is negative (debt); an "Income" leg here correctly
            // moves it toward zero — exactly how a credit card payment
            // already works via CreateTransferAsync.
            loanAccount.Balance += principalPortion;

            _context.Transactions.Add(principalExpenseLeg);
            _context.Transactions.Add(principalIncomeLeg);
        }

        // Advance the next due date by one month — a simple, reasonable
        // default. Doesn't attempt to reconcile against a specific
        // scheduled date if payments happen off-cycle; that's a refinement
        // for later, not required for this to be correct today.
        if (loanAccount.LoanDetails.NextEmiDueDate.HasValue)
        {
            loanAccount.LoanDetails.NextEmiDueDate = loanAccount.LoanDetails.NextEmiDueDate.Value.AddMonths(1);
        }

        _context.Accounts.Update(payingAccount);
        _context.Accounts.Update(loanAccount);

        var saveResult = await ConcurrencySafeSave.TrySaveChangesAsync(_context);
        if (saveResult.IsFailure)
            return Result.Failure<LoanPaymentResultDto>(saveResult.Error);

        await _cache.InvalidateDashboardAsync(userId);

        return Result.Success(new LoanPaymentResultDto
        {
            InterestPortion = interestPortion,
            PrincipalPortion = principalPortion,
            RemainingBalance = outstandingBalance - principalPortion
        });
    }

    public async Task<Result<DateTime>> AdvanceLoanDueDateAsync(string userId, int loanAccountId, int months)
    {
        if (months < 1 || months > 24)
            return Result.Failure<DateTime>(new Error("Loan.InvalidMonths", "Choose between 1 and 24 months."));

        var loanAccount = await _context.Accounts
            .Include(a => a.AccountCategory)
            .Include(a => a.LoanDetails)
            .FirstOrDefaultAsync(a => a.Id == loanAccountId);

        if (loanAccount == null || loanAccount.UserId != userId)
            return Result.Failure<DateTime>(new Error("Account.NotFound", "Loan account not found."));

        if (loanAccount.AccountCategory?.AccountType != AccountType.Loan || loanAccount.LoanDetails?.NextEmiDueDate == null)
            return Result.Failure<DateTime>(new Error("Loan.NoDueDate", "This loan has no next EMI due date to move."));

        var next = loanAccount.LoanDetails.NextEmiDueDate.Value.AddMonths(months);
        loanAccount.LoanDetails.NextEmiDueDate = next;

        await _context.SaveChangesAsync(default);
        // LoanDetails has no UserId, so the SaveChanges hook can't see this change. Free in
        // memory-only mode (default), so it is always safe to call.
        await _cache.InvalidateDashboardAsync(userId);

        return Result.Success(next);
    }

    public async Task<Result<AmortizationScheduleDto>> GetAmortizationScheduleAsync(string userId, int loanAccountId)
    {
        var loanAccount = await _context.Accounts
            .Include(a => a.AccountCategory)
            .Include(a => a.LoanDetails)
            .FirstOrDefaultAsync(a => a.Id == loanAccountId);

        if (loanAccount == null || loanAccount.UserId != userId)
            return Result.Failure<AmortizationScheduleDto>(new Error("Account.NotFound", "Loan account not found."));

        if (loanAccount.AccountCategory?.AccountType != AccountType.Loan || loanAccount.LoanDetails == null)
            return Result.Failure<AmortizationScheduleDto>(new Error("LoanPayment.NotALoan", "This account isn't set up as a loan."));

        var details = loanAccount.LoanDetails;
        if (!details.EmiAmount.HasValue || !details.InterestRate.HasValue)
        {
            return Result.Failure<AmortizationScheduleDto>(new Error(
                "LoanPayment.IncompleteDetails",
                "EMI amount and interest rate both need to be set on this loan before a schedule can be projected."));
        }

        // Projects FORWARD from the loan's REAL current outstanding
        // balance, not the original PrincipalAmount — once any real
        // payments have been made via MakeLoanPaymentAsync, the original
        // principal no longer reflects where the loan actually stands.
        var currentOutstanding = Math.Abs(loanAccount.Balance);

        var schedule = LoanAmortization.GenerateSchedule(
            currentOutstanding,
            details.InterestRate.Value,
            details.EmiAmount.Value,
            maxMonths: details.TenureMonths ?? 360, // generous fallback cap if tenure isn't set
            startDate: DateTime.UtcNow);

        return Result.Success(new AmortizationScheduleDto
        {
            Schedule = schedule,
            CurrentOutstandingBalance = currentOutstanding,
            EstimatedMonthsRemaining = schedule.Count,
            TotalInterestRemaining = schedule.Sum(s => s.InterestComponent)
        });
    }

    public async Task<Result<LoanHistoryDto>> GetLoanHistoryAsync(string userId, int loanAccountId, int page = 1, int pageSize = 12)
    {
        var loanAccount = await _context.Accounts.AsNoTracking()
            .Include(a => a.AccountCategory)
            .FirstOrDefaultAsync(a => a.Id == loanAccountId);

        if (loanAccount == null || loanAccount.UserId != userId)
            return Result.Failure<LoanHistoryDto>(new Error("Account.NotFound", "Loan account not found."));

        pageSize = Math.Clamp(pageSize, 1, 50);

        var linkedRecurringIds = await _context.RecurringTransactions.AsNoTracking()
            .Where(r => r.UserId == userId && !r.IsDeleted && r.LinkedLoanAccountId == loanAccountId)
            .Select(r => r.Id)
            .ToListAsync();

        // Direct transactions on the loan account (e.g. LoanPrincipal income leg, manual entries)
        var loanTxs = await _context.Transactions.AsNoTracking()
            .Where(t => t.UserId == userId && !t.IsDeleted && t.AccountId == loanAccountId)
            .ToListAsync();

        // Any PaymentGroupId entries from MakeLoanPaymentAsync (includes paying-account interest leg)
        var paymentGroupIds = loanTxs
            .Where(t => t.PaymentGroupId.HasValue)
            .Select(t => t.PaymentGroupId!.Value)
            .Distinct()
            .ToList();

        var groupTxs = paymentGroupIds.Count > 0
            ? await _context.Transactions.AsNoTracking()
                .Where(t => t.UserId == userId && !t.IsDeleted && t.PaymentGroupId.HasValue && paymentGroupIds.Contains(t.PaymentGroupId.Value) && t.AccountId != loanAccountId)
                .ToListAsync()
            : new List<Transaction>();

        // Bank-side recurring EMI deductions linked to this loan
        var recurringTxs = linkedRecurringIds.Count > 0
            ? await _context.Transactions.AsNoTracking()
                .Where(t => t.UserId == userId && !t.IsDeleted && t.RecurringTransactionId.HasValue && linkedRecurringIds.Contains(t.RecurringTransactionId.Value) && t.AccountId != loanAccountId)
                .ToListAsync()
            : new List<Transaction>();

        var payingAccountIds = groupTxs.Select(t => t.AccountId)
            .Concat(recurringTxs.Select(t => t.AccountId))
            .Distinct()
            .ToList();

        var accountNames = payingAccountIds.Count > 0
            ? await _context.Accounts.AsNoTracking()
                .Where(a => payingAccountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name)
            : new Dictionary<int, string>();

        var items = new List<LoanPaymentHistoryItemDto>();
        var coveredTransferGroups = new HashSet<Guid>();

        foreach (var g in loanTxs.Where(t => t.PaymentGroupId.HasValue).GroupBy(t => t.PaymentGroupId!.Value))
        {
            var principal = g.Sum(t => t.Amount);
            var peers = groupTxs.Where(t => t.PaymentGroupId == g.Key).ToList();
            var interest = peers.Where(t => t.Kind == TransactionKind.LoanInterest).Sum(t => t.Amount);
            var payingTx = peers.FirstOrDefault();
            foreach (var t in g.Concat(peers))
            {
                if (t.TransferGroupId.HasValue) coveredTransferGroups.Add(t.TransferGroupId.Value);
            }
            var first = g.First();
            items.Add(new LoanPaymentHistoryItemDto
            {
                Id = first.Id,
                Date = first.Date,
                Description = first.Description,
                TotalAmount = principal + interest,
                PrincipalPortion = principal,
                InterestPortion = interest,
                PayingAccountName = payingTx != null ? accountNames.GetValueOrDefault(payingTx.AccountId) : null,
                Source = "Loan Payment"
            });
        }

        foreach (var t in loanTxs.Where(t => !t.PaymentGroupId.HasValue))
        {
            if (t.TransferGroupId.HasValue) coveredTransferGroups.Add(t.TransferGroupId.Value);
            items.Add(new LoanPaymentHistoryItemDto
            {
                Id = t.Id,
                Date = t.Date,
                Description = t.Description,
                TotalAmount = t.Amount,
                PrincipalPortion = t.Type == TransactionType.Income ? t.Amount : 0m,
                InterestPortion = 0m,
                PayingAccountName = null,
                Source = t.RecurringTransactionId.HasValue ? "Recurring EMI" : "Direct Entry"
            });
        }

        var coveredPaymentGroups = paymentGroupIds.ToHashSet();
        foreach (var t in recurringTxs)
        {
            if (t.PaymentGroupId.HasValue && coveredPaymentGroups.Contains(t.PaymentGroupId.Value)) continue;
            if (t.TransferGroupId.HasValue && coveredTransferGroups.Contains(t.TransferGroupId.Value)) continue;
            items.Add(new LoanPaymentHistoryItemDto
            {
                Id = t.Id,
                Date = t.Date,
                Description = t.Description,
                TotalAmount = t.Amount,
                PrincipalPortion = 0m,
                InterestPortion = 0m,
                PayingAccountName = accountNames.GetValueOrDefault(t.AccountId),
                Source = "Recurring EMI"
            });
        }

        var ordered = items.OrderByDescending(i => i.Date).ThenByDescending(i => i.Id).ToList();
        var totalCount = ordered.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        return Result.Success(new LoanHistoryDto
        {
            Items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        });
    }
}
