-- V106: Persist last seen release note id and security setup prompt dismissal on identity."Users".

ALTER TABLE identity."Users"
    ADD COLUMN IF NOT EXISTS "LastSeenReleaseId" INTEGER NULL,
    ADD COLUMN IF NOT EXISTS "SecurityPromptDismissed" BOOLEAN NOT NULL DEFAULT FALSE;
