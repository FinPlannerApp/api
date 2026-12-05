-- Release notes for server 6.7.0.
INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('server', '6.7.0', DATE '2026-12-06', 'EPF holdings can store the three contribution totals shown in your passbook.', 'finplanner-server-6-7-release-epf-passbook')
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'server' AND "Version" = '6.7.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'EPF holdings track employee EPF, employer EPF, and pension EPS contributions separately.')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'server' AND r."Version" = '6.7.0';

INSERT INTO accounts."BlogPosts" ("Title", "Slug", "Excerpt", "ContentMarkdown", "IsPublished", "PublishedAt", "CreatedAt", "UpdatedAt", "IsDeleted")
VALUES (
    'FinPlanner Server 6.7: EPF passbook details',
    'finplanner-server-6-7-release-epf-passbook',
    'EPF holdings can store the three contribution totals shown in your passbook.',
    $md$# FinPlanner Server 6.7: EPF passbook details

## EPF contributions

When you add or update an EPF holding, you can record the employee EPF, employer EPF, and pension EPS contributions from your passbook. Use the EPF balance including interest as the holding value. The pension contribution is tracked alongside it and excluded from the portfolio value.
$md$,
    TRUE, TIMESTAMPTZ '2026-12-06 00:00:00+00', NOW(), NOW(), FALSE)
ON CONFLICT ("Slug") DO UPDATE
    SET "Title" = EXCLUDED."Title", "Excerpt" = EXCLUDED."Excerpt", "ContentMarkdown" = EXCLUDED."ContentMarkdown",
        "IsPublished" = TRUE, "PublishedAt" = EXCLUDED."PublishedAt", "UpdatedAt" = NOW(), "IsDeleted" = FALSE;
