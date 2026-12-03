ALTER TABLE accounts."CreditCardDetails"
    ADD COLUMN IF NOT EXISTS "CardNetwork" varchar(32),
    ADD COLUMN IF NOT EXISTS "CardTier" varchar(64);

ALTER TABLE accounts."PaymentAppWalletLedgerEntries"
    ALTER COLUMN "CreditCardPaymentId" DROP NOT NULL;

CREATE INDEX IF NOT EXISTS "IX_WalletEntries_User_App_Date_Id"
    ON accounts."PaymentAppWalletLedgerEntries" ("UserId", "PaymentAppName", "Date" DESC, "Id" DESC)
    WHERE NOT "IsDeleted";
