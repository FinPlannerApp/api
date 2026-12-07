-- V92: Investment account numbers (EPF/NPS/APY), card-level CC rewards, Money Rituals, and Loan AutoDeduct.

ALTER TABLE accounts."InvestmentDetails"
    ADD COLUMN IF NOT EXISTS "AccountNumber" VARCHAR(80);

ALTER TABLE accounts."CreditCardDetails"
    ADD COLUMN IF NOT EXISTS "RewardPointValueRupees" NUMERIC(10,4) NOT NULL DEFAULT 0.25;

ALTER TABLE accounts."CreditCardRewardPoints"
    ALTER COLUMN "CreditCardBillId" DROP NOT NULL;

ALTER TABLE accounts."CreditCardRewardPoints"
    ADD COLUMN IF NOT EXISTS "CashbackAmount" NUMERIC(18,2) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS "RewardType" VARCHAR(30) NOT NULL DEFAULT 'Points',
    ADD COLUMN IF NOT EXISTS "SourceNote" VARCHAR(200);

ALTER TABLE accounts."LoanDetails"
    ADD COLUMN IF NOT EXISTS "AutoDeduct" BOOLEAN NOT NULL DEFAULT TRUE;

CREATE TABLE IF NOT EXISTS accounts."MoneyRituals" (
    "Id"              SERIAL PRIMARY KEY,
    "UserId"          TEXT NOT NULL,
    "Name"            VARCHAR(100) NOT NULL,
    "Description"     VARCHAR(300),
    "Icon"            VARCHAR(50) NOT NULL DEFAULT 'pi-bolt',
    "SourceAccountId" INTEGER REFERENCES accounts."Accounts"("Id") ON DELETE SET NULL,
    "DefaultAmount"   NUMERIC(18,2),
    "IsArchived"      BOOLEAN NOT NULL DEFAULT FALSE,
    "LastRunAt"       TIMESTAMPTZ,
    "CreatedAt"       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    "UpdatedAt"       TIMESTAMPTZ,
    "IsDeleted"       BOOLEAN NOT NULL DEFAULT FALSE,
    "DeletedAt"       TIMESTAMPTZ
);

CREATE INDEX IF NOT EXISTS "IX_MoneyRituals_UserId"
    ON accounts."MoneyRituals" ("UserId")
    WHERE NOT "IsDeleted";

CREATE TABLE IF NOT EXISTS accounts."MoneyRitualSteps" (
    "Id"              SERIAL PRIMARY KEY,
    "RitualId"        INTEGER NOT NULL REFERENCES accounts."MoneyRituals"("Id") ON DELETE CASCADE,
    "SortOrder"       INTEGER NOT NULL DEFAULT 0,
    "StepType"        INTEGER NOT NULL DEFAULT 0,
    "TargetAccountId" INTEGER REFERENCES accounts."Accounts"("Id") ON DELETE SET NULL,
    "TargetBucketId"  INTEGER REFERENCES accounts."SavingsBuckets"("Id") ON DELETE SET NULL,
    "AllocationMode"  INTEGER NOT NULL DEFAULT 0,
    "AmountOrPercent" NUMERIC(18,2) NOT NULL DEFAULT 0,
    "Description"     VARCHAR(200),
    "CreatedAt"       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    "UpdatedAt"       TIMESTAMPTZ,
    "IsDeleted"       BOOLEAN NOT NULL DEFAULT FALSE,
    "DeletedAt"       TIMESTAMPTZ
);

CREATE INDEX IF NOT EXISTS "IX_MoneyRitualSteps_RitualId"
    ON accounts."MoneyRitualSteps" ("RitualId")
    WHERE NOT "IsDeleted";
