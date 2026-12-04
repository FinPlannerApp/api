-- V86: Release notes for app 7.5.0.

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.5.0', DATE '2026-12-04', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.5.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'added', 'Quick add now supports transfers between accounts, either via the Transfer button or by picking a transfer category'),
        (2, 'added', 'Accounts sidebar category now includes dedicated Bank, Card, Loan, Wallet, and Investments views'),
        (3, 'added', 'Cashback wallets appear under Accounts and Wallets as purpose-scoped accounts for credit card bills without affecting Net Worth or Spendable Cash'),
        (4, 'improved', 'Searchable filter bar added to all account, category, loan, card, and member dropdowns across the app'),
        (5, 'improved', 'Sidebar navigation reorganized into clearer, granular categories'),
        (6, 'fixed', 'Accounts cards now align cleanly to uniform row heights with single-line titles and pinned settings icons on mobile'),
        (7, 'fixed', 'Dashboard mobile padding and sticky header layering fixed so content has clean breathing room on phones'),
        (8, 'fixed', 'Obligation tags (Must-pay, Optional, Insurance) now wrap cleanly without clipping or broken borders')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.5.0';
