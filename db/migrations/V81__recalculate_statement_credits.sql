-- Invalidate cached statement totals for cards with existing statement credits.
-- The application recalculates these totals from active payments on the next read.
UPDATE accounts."CreditCardBills" b
SET "PaidAmount" = NULL, "RemainingAmount" = NULL
WHERE EXISTS (
    SELECT 1
    FROM accounts."CreditCardPayments" p
    WHERE p."CreditCardAccountId" = b."AccountId"
      AND p."IsDeleted" = false
      AND p."CashbackType" = 2
      AND p."CashbackAmount" > 0
);
