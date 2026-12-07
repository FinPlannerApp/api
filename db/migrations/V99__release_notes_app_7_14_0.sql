-- V99: Release notes for app 7.14.0 (Chained Money Rituals, Monthly SIP & Loan Funding Guide, Individual Step Execution).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary")
VALUES (
    'app',
    '7.14.0',
    DATE '2026-12-07',
    'Chained per-step source accounts, step labels (e.g. EPF), calendar-exact Daily/Custom SIP & Loan EMI Monthly Funding Guide, and individual or 1-click transfer execution in Money Rituals.'
)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn",
        "Summary" = EXCLUDED."Summary";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.14.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Money Rituals now support chained per-step source accounts (e.g., Source Bank → Bank 1, Bank 1 → Bank B, Bank 2 → Bank 4), step names like EPF or Loan EMI, and individual Send buttons alongside 1-click Execute Remaining'),
        (2, 'new', 'Monthly SIP & Obligation Funding Guide in the Run Ritual popup pre-calculates exact calendar-month totals for Daily, Weekly, and Custom weekday SIPs (deductible days × amount) and Loan EMIs per bank account, with 1-click Use Shortfall / Use Needed sync'),
        (3, 'improved', 'Streamlined Money Rituals to transfer-only steps and polished form input alignment across the Create/Edit and Run Ritual dialogs')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.14.0';
