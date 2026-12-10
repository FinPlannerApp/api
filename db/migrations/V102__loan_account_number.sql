-- V102: Add optional Loan Account Number column to accounts."LoanDetails" (returned masked in list views).

ALTER TABLE accounts."LoanDetails"
    ADD COLUMN IF NOT EXISTS "AccountNumber" VARCHAR(80) NULL;
