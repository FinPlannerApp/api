-- Release notes and article for app 7.20.0.
INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.20.0', DATE '2026-12-11',
        'Hide balances on your dashboard, load blog comments in pages, and keep control of categories in Bulk Add.',
        'finplanner-app-7-20-release-dashboard-privacy')
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.20.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Hide balances on both dashboards using the Accounts preference and reveal them temporarily from the dashboard.'),
        (2, 'improved', 'Use Load more comments to read longer blog discussions in pages.'),
        (3, 'fixed', 'Bulk Add clears stale automatic category suggestions as you edit and keeps categories you pick yourself.')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.20.0';

INSERT INTO accounts."BlogPosts" ("Title", "Slug", "Excerpt", "ContentMarkdown", "IsPublished", "PublishedAt", "CreatedAt", "UpdatedAt", "IsDeleted")
VALUES (
    'FinPlanner 7.20: Dashboard privacy and smoother bulk entry',
    'finplanner-app-7-20-release-dashboard-privacy',
    'Keep dashboard balances out of view, read longer blog discussions, and edit bulk entries with more predictable category suggestions.',
    $md$# FinPlanner 7.20 — Dashboard privacy and smoother bulk entry

This update brings the Hide balances preference to the dashboard and makes it easier to review bulk transactions and blog discussions.

## Hide dashboard balances

Turn on **Hide balances** in Accounts settings to mask figures such as net worth and available cash in both Modern and Classic dashboards. Select **Show balances** on the dashboard for a temporary look.

## Review categories in Bulk Add

When you edit a row and its description no longer matches a suggestion, Bulk Add clears the old automatic category. If you pick a category yourself, Bulk Add keeps your choice as you continue editing.

## Read more of a blog discussion

Long discussions open with the first page of comments. Select **Load more comments** to see older threads and their replies.
$md$,
    TRUE, TIMESTAMPTZ '2026-12-11 00:00:00+00', NOW(), NOW(), FALSE)
ON CONFLICT ("Slug") DO UPDATE
    SET "Title" = EXCLUDED."Title", "Excerpt" = EXCLUDED."Excerpt", "ContentMarkdown" = EXCLUDED."ContentMarkdown",
        "IsPublished" = TRUE, "PublishedAt" = EXCLUDED."PublishedAt", "UpdatedAt" = NOW(), "IsDeleted" = FALSE;
