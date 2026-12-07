-- V101: Release notes for app 7.15.0 (Conditional Money Rituals & Itemise Bill Discount).

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary")
VALUES (
    'app',
    '7.15.0',
    DATE '2026-12-07',
    'Conditional Money Rituals (auto top-up minimum balances, cover SIP/EMI shortfalls, clear CC dues, sweep surpluses, cap goals, and sequential balance preview) plus proportional Discount in Splits Itemise Bill.'
)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn",
        "Summary" = EXCLUDED."Summary";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.15.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Conditional Money Ritual steps: set rules per step — Top up to Min Balance, Cover Monthly SIP & EMI Shortfall, Pay Credit Card Full Due, Cap at Goal/Target, Sweep Source Above Floor, Only if Source ≥ Floor, or Remainder of Trigger'),
        (2, 'new', 'Sequential Ritual Preview & safety guards: Run Ritual simulates chained balances in step order, explains why each step is auto-filled or skipped, warns on insufficient source balance, and flags if the ritual was already run this month'),
        (3, 'new', 'Splits Itemise Bill now supports Discount (% or fixed Amount) allocated proportionally to each member''s item subtotal alongside Tax and Tip')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.15.0';
