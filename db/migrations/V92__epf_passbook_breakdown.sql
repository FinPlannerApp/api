ALTER TABLE accounts."InvestmentDetails"
    ADD COLUMN IF NOT EXISTS "EmployeeEpf" numeric(18,2) NULL,
    ADD COLUMN IF NOT EXISTS "EmployerEpf" numeric(18,2) NULL,
    ADD COLUMN IF NOT EXISTS "PensionEps" numeric(18,2) NULL;
