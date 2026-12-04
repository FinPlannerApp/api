-- V88: Release notes for app 7.7.0.

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.7.0', DATE '2026-12-04', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.7.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'added', 'Loans now track Interest Type (Reducing Balance vs Flat Rate), optional Prepayment & Foreclosure charges, and an Auto-EMI calculator'),
        (2, 'added', 'Loan cards display Principal Left, % paid off, Est. interest left, and Time left instead of raw balance'),
        (3, 'added', 'Bank accounts support privacy-safe Debit Card metadata (network, tier, last 4 digits, expiry) with expiring-soon and expired badges'),
        (4, 'improved', 'Dedicated All Cards sidebar view now lists both Credit Cards and linked Bank Debit Cards in one place')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.7.0';
