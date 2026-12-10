-- V108: Release notes for app 7.18.0 (Smart Description-to-Category Auto-Mapping, Stronger Merchant Matching, Security Setup Prompt, DB-Synced Changelog & API Performance Caching).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary")
VALUES (
    'app',
    '7.18.0',
    DATE '2026-12-10',
    'Automatic Description → Category suggestions across Single, Bulk & Quick Add; stronger Merchant matching; guided Passcode & Authenticator (TOTP) setup popup; cross-device DB-synced What''s New state; and faster API responses.'
)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn",
        "Summary" = EXCLUDED."Summary";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.18.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Smart Description → Category auto-mapping across Single, Bulk (including Excel import), and Quick Add forms — learns from your Rules, past history, and starter keywords while preserving any manual category you pick'),
        (2, 'new', 'Guided Security Setup popup on login when Passcode or Authenticator (TOTP) is not yet configured, with QR + manual key setup and "Remind me later" / "Don''t ask again" options'),
        (3, 'improved', 'Stronger Merchant matching that ranks exact, prefix, and alias specificity and falls back to your most frequent merchant for that description'),
        (4, 'improved', 'What''s New release-note progress is now synced to your account in the database so dismissed updates stay dismissed across all devices and browsers'),
        (5, 'improved', 'Faster API responses via configurable in-memory session & read caching, ETag (304 Not Modified) support, request deduplication, and new partial database indexes')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.18.0';
