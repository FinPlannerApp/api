-- V105: Release notes for app 7.16.0 (Passcode & TOTP Step-Up Lock, Masked Numbers, Loan Docs, Split Itemised Bill Persistence, Privacy Hardening).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary")
VALUES (
    'app',
    '7.16.0',
    DATE '2026-12-10',
    'Passcode & Authenticator (TOTP) step-up protection for sensitive reveals, account deletion & new-device logins; masked Investment/Loan/Insurance numbers; Loan document uploads; persistent Split Itemised Bills; and UI/privacy polish.'
)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn",
        "Summary" = EXCLUDED."Summary";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.16.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Security Passcode (4–8 digits) & Authenticator App (TOTP) in Settings: protects revealing masked account/policy numbers, deleting accounts, and new-device logins without interrupting daily navigation or using extra email/Redis quota'),
        (2, 'new', 'Masked Investment, Loan & Insurance numbers across all list views and Update All (locked once set; Reveal / Edit inside Account Settings)'),
        (3, 'new', 'Loan Account Number & Loan Document Uploads (sanction letters, schedules, NOCs) right on the Loan ledger'),
        (4, 'new', 'Splits Itemised Bill now saves its structured items, tax, tip & discount breakdown so you can view and re-edit it anytime, and Split receipts use cloud Attachments only'),
        (5, 'improved', 'Fixed multi-device Edge session tracking, redesigned the Bulk-Save suspicious/duplicate rows confirmation dialog, fixed Undo toast close button alignment, and masked PII in auth logs')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.16.0';
