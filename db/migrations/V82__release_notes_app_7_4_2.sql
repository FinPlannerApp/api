-- V82: Release notes for app 7.4.2 (patch: notes only).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.4.2', DATE '2026-12-03', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.4.2');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'fixed',    'Saving a split expense shows one confirmation'),
        (2, 'improved', 'Accounts shows the remaining amount due alongside the original credit card statement amount'),
        (3, 'fixed',    'Recurring transaction forms keep the Close button visible on short screens'),
        (4, 'improved', 'Recurring transactions use cards on phones and tablets, with sorting and actions kept within reach'),
        (5, 'fixed',    'Split bill itemisation keeps item names, prices, tax, and tip fields readable on narrow screens'),
        (6, 'new',      'Credit cards show limit used, available credit, and optional card network and tier'),
        (7, 'improved', 'Batch settlements show the balance after each payment and let you search funding accounts, payment apps, and cashback destinations'),
        (8, 'fixed',    'Selecting an older statement updates the amount due and available payment actions'),
        (9, 'new',      'Cashback wallets support balance corrections and paginated history'),
        (10, 'improved', 'Account filters, Tips, and Transaction Categories adapt to the available screen width'),
        (11, 'fixed',   'Recurring transactions show descriptive frequency labels')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.4.2';
