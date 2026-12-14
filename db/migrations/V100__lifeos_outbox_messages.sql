CREATE TABLE IF NOT EXISTS "OutboxMessages" (
    "Id" uuid NOT NULL PRIMARY KEY,
    "EventType" character varying(100) NOT NULL,
    "PayloadJson" text NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "ProcessedAt" timestamp with time zone NULL,
    "Attempts" integer NOT NULL DEFAULT 0,
    "NextAttemptAt" timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "LastError" text NULL
);

CREATE INDEX IF NOT EXISTS "IX_OutboxMessages_Pending"
    ON "OutboxMessages" ("NextAttemptAt")
    WHERE "ProcessedAt" IS NULL;
