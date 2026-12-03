-- V83: Release notes for server 6.3.2 (patch: notes only).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('server', '6.3.2', DATE '2026-12-03', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'server' AND "Version" = '6.3.2');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'fixed', 'Cashback applied as a statement credit now reduces the amount still due on the credit card bill'),
        (2, 'fixed', 'Credit card payments validate the remaining amount on the selected statement'),
        (3, 'new', 'Credit card network and tier can be saved with card details'),
        (4, 'improved', 'Statement and wallet history are paginated, and wallet balance corrections are recorded in the ledger')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'server' AND r."Version" = '6.3.2';
