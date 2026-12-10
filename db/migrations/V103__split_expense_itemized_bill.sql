-- V103: Store structured Itemised Bill JSON on split."SplitExpenses" so it can be viewed and re-edited later.

ALTER TABLE split."SplitExpenses"
    ADD COLUMN IF NOT EXISTS "ItemizedBillJson" TEXT NULL;
