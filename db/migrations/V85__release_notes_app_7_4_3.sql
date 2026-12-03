-- V85: Release notes for app 7.4.3 (patch: notes only).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.4.3', DATE '2026-12-03', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.4.3');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'improved', 'Accounts uses a compact balance summary and simpler cards with full account names'),
        (2, 'improved', 'Transaction Categories has expandable subcategories and Tips opens one topic at a time'),
        (3, 'improved', 'Credit card settings suggest tiers and products for the selected card network'),
        (4, 'improved', 'Accounts, Transaction Categories, and Tips have consistent search fields with a clear button'),
        (5, 'improved', 'Credit card accounts show network, tier, and a compact summary of credit used and available'),
        (6, 'improved', 'Transaction Categories and Tips use the available page width'),
        (7, 'improved', 'Credit card tiles keep statement amounts, due dates, and settlement actions in a shorter billing section')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.4.3';
