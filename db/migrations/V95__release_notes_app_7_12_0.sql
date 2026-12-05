-- Release notes for app 7.12.0.
INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES ('app', '7.12.0', DATE '2026-12-06', 'Plan your insurance and savings goals, and find investment and cashback what-ifs in their own tabs.', 'finplanner-app-7-12-release-calculators')
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn", "Summary" = EXCLUDED."Summary", "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.12.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'The term insurance calculator estimates your cover gap using income, inflation, debts, savings and existing cover.'),
        (2, 'new', 'The health insurance calculator estimates insurer payment and out-of-pocket costs for a hospital bill.'),
        (3, 'new', 'Goal Calculator shows how much to save monthly and any shortfall after allowing for inflation and assumed returns.'),
        (4, 'improved', 'Investment growth and cashback wallet comparisons now have dedicated What-ifs tabs.'),
        (5, 'improved', 'Account Categories and Transaction Categories are grouped together in the sidebar.'),
        (6, 'fixed', 'Goals without a target date no longer show an incomplete monthly saving message.')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.12.0';

INSERT INTO accounts."BlogPosts" ("Title", "Slug", "Excerpt", "ContentMarkdown", "IsPublished", "PublishedAt", "CreatedAt", "UpdatedAt", "IsDeleted")
VALUES (
    'FinPlanner 7.12: Calculators for insurance and goals',
    'finplanner-app-7-12-release-calculators',
    'Plan your insurance and savings goals, and find investment and cashback what-ifs in their own tabs.',
    $md$# FinPlanner 7.12: Calculators for insurance and goals

## Insurance

The **Term calculator** estimates the cover gap from your household's income needs, years of support, inflation, after-tax return, debts and savings. You can use the term cover already recorded in FinPlanner.

The **Health calculator** projects a hospital bill using medical inflation. Enter your remaining cover, deductible, co-pay and relevant limits or exclusions to estimate what the insurer might pay and what you would pay yourself.

## Goals

Open **Goal Calculator** from Goals to estimate how much to save each month. Start with a saved goal or enter a target and current savings. Add a planned monthly contribution to see your projected savings and shortfall.

## Easier navigation

Investment growth and cashback wallet comparisons are now under **What-ifs** in their respective sections. Find **Account Categories** and **Transaction Categories** together in the **Categories** sidebar group.
$md$,
    TRUE, TIMESTAMPTZ '2026-12-06 00:00:00+00', NOW(), NOW(), FALSE)
ON CONFLICT ("Slug") DO UPDATE
    SET "Title" = EXCLUDED."Title", "Excerpt" = EXCLUDED."Excerpt", "ContentMarkdown" = EXCLUDED."ContentMarkdown",
        "IsPublished" = TRUE, "PublishedAt" = EXCLUDED."PublishedAt", "UpdatedAt" = NOW(), "IsDeleted" = FALSE;
