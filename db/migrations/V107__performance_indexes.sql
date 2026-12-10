-- V107: Partial hot-path indexes for live refresh token sessions and active transaction rules.

CREATE INDEX IF NOT EXISTS "IX_RefreshTokens_UserId_SessionId_Live"
    ON identity."RefreshTokens" ("UserId", "SessionId", "ExpiresUtc")
    WHERE "RevokedUtc" IS NULL;

CREATE INDEX IF NOT EXISTS "IX_TransactionRules_UserId_Priority_Active"
    ON transactions."TransactionRules" ("UserId", "Priority", "Id")
    WHERE "IsDeleted" = false AND "IsActive" = true;
