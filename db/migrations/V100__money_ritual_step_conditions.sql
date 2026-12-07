-- V100: Add conditional rule columns to accounts."MoneyRitualSteps" so rituals can dynamically
-- top up minimum balances, cover monthly SIP/EMI shortfalls, pay CC dues, sweep surpluses, or cap at targets.

ALTER TABLE accounts."MoneyRitualSteps"
    ADD COLUMN IF NOT EXISTS "ConditionType" INTEGER NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS "ConditionThreshold" NUMERIC(18, 2) NULL;
