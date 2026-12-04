-- V90: Release notes for app 7.8.0.

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.8.0', DATE '2026-12-04', NULL, NULL)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.8.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Credit Cards now support optional Last 4 Digits and Expiry (MM/YYYY) with expiring-soon and expired alerts'),
        (2, 'new', 'Redesigned Cashback Wallet Manager with Cash, Reward Points (with ₹ conversion), and Promo Credit wallet types'),
        (3, 'new', 'Configurable wallet expiry policies (Lifetime, X Days/Months/Years, Unknown) with automatic FIFO batch expiry'),
        (4, 'new', 'Wallet activity ledger (Earned, Utilised, Refund, Reversal, Expired) and redemption rules (min bill, max cap, fee, eligible categories)'),
        (5, 'new', 'Smart Bill Payment Calculator recommending the best wallet for Maximum Savings, Earliest Expiry, or Minimum Out-of-Pocket'),
        (6, 'improved', 'Accounts → Wallet now shows all cash, UPI, prepaid, and cashback wallets with in-place balance adjustment')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.8.0';
