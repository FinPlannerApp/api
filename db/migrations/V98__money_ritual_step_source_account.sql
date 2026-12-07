-- V98: Allow per-step source account in MoneyRitualSteps for multi-hop ritual transfers.

ALTER TABLE accounts."MoneyRitualSteps"
    ADD COLUMN IF NOT EXISTS "SourceAccountId" INTEGER REFERENCES accounts."Accounts"("Id") ON DELETE SET NULL;
