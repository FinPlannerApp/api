-- V103: Store structured Itemised Bill JSON on accounts."SplitExpenses" so it can be viewed and re-edited later.

ALTER TABLE accounts."SplitExpenses"
    ADD COLUMN IF NOT EXISTS "ItemizedBillJson" TEXT NULL;
