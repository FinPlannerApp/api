-- Release notes for app 7.11.0.
INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.11.0', DATE '2026-12-06', 'See a summary for each account type and track the three contributions on your EPF passbook.', 'finplanner-app-7-11-release-account-summaries-and-epf')
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.11.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Track employee EPF, employer EPF, and pension EPS contributions on an EPF holding.'),
        (2, 'new', 'Bank has its own Overview tab for bank balances and low-balance alerts.'),
        (3, 'improved', 'Account summaries show figures for the selected account type and exclude money held for someone else from personal totals.'),
        (4, 'improved', 'Debit Cards has its own tab in Cards, with expiry details and a shortcut to bank settings.'),
        (5, 'fixed', 'Manage Budgets displays period names such as Monthly and Yearly.'),
        (6, 'fixed', 'Recurring payments, transaction rules, insurance, attachments, and saved filters use in-app dialogs.')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.11.0';

INSERT INTO accounts."BlogPosts" ("Title", "Slug", "Excerpt", "ContentMarkdown", "IsPublished", "PublishedAt", "CreatedAt", "UpdatedAt", "IsDeleted")
VALUES (
    'FinPlanner 7.11: Account summaries and EPF',
    'finplanner-app-7-11-release-account-summaries-and-epf',
    'See a summary for each account type and track the three contributions on your EPF passbook.',
    $md$# FinPlanner 7.11: Account summaries and EPF

## Accounts

Open **Bank → Overview** to see balances and alerts for your bank accounts. The account list shows the figures that make sense for each section, such as bills remaining in Cards and outstanding principal in Loans. Bank shows money held for someone else separately from your own balance.

**Cards → Debit Cards** shows your linked bank debit cards and their expiry dates. Credit card limits and bills are under **Limits & Bills**.

## EPF

Under **Investments → Portfolio & SIPs**, select **EPF** when adding a holding or select **Update value** on an existing EPF holding. Enter the three passbook contribution totals and your EPF balance including interest. Pension EPS is shown separately from portfolio value.

## Budgets and dialogs

The **Period** column in **Manage Budgets** now displays names such as Monthly and Yearly. Stopping a recurring payment, naming a saved filter, and deleting supported records use the app's own dialogs.
$md$,
    TRUE, TIMESTAMPTZ '2026-12-06 00:00:00+00', NOW(), NOW(), FALSE)
ON CONFLICT ("Slug") DO UPDATE
    SET "Title" = EXCLUDED."Title", "Excerpt" = EXCLUDED."Excerpt", "ContentMarkdown" = EXCLUDED."ContentMarkdown",
        "IsPublished" = TRUE, "PublishedAt" = EXCLUDED."PublishedAt", "UpdatedAt" = NOW(), "IsDeleted" = FALSE;
