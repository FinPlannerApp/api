-- V91: Release notes for app 7.9.0.

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.9.0', DATE '2026-12-04', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.9.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Scoped account tabs for Bank, Cards (with Limits, Bills & Debit Cards), Loans, Wallets, and Investments, plus a deduplicated sidebar'),
        (2, 'new', 'Dedicated Credit Card and Loan ledger overviews with quick actions, Settings shortcut, and inline Loan What-If & Foreclosure Calculator'),
        (3, 'new', 'Loan EMI & Linked Bank Payment History showing direct loan payments and linked recurring bank EMI deductions'),
        (4, 'improved', 'Credit Card Statements & payment history now loads lazily on expand, and opening any ledger or settings returns to your originating account scope'),
        (5, 'improved', 'Savings Buckets are scoped to Bank accounts only, and service worker caching is set to lazy for lighter resource usage'),
        (6, 'fixed', 'Credit Card ledger toolbar alignment so the statement cycle picker, category filter, and search bar sit level')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.9.0';
