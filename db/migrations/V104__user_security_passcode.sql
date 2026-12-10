-- V104: Add optional 4-8 digit Security Passcode hash on identity."Users" for low-friction step-up reveals.

ALTER TABLE identity."Users"
    ADD COLUMN IF NOT EXISTS "SecurityPasscodeHash" TEXT NULL;
