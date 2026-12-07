-- V97: Blog post + release notes for app 7.13.0 (Money Rituals, CC Rewards, Auto EMI, Investments).

DELETE FROM accounts."BlogPosts"
WHERE "Slug" = 'salary-rituals-cc-rewards-auto-emi-investments-7-11';

INSERT INTO accounts."BlogPosts" (
    "Title",
    "Slug",
    "Excerpt",
    "ContentMarkdown",
    "IsPublished",
    "PublishedAt",
    "CreatedAt"
)
VALUES (
    'Salary Day Rituals, Card-Level Rewards, Automatic Loan EMIs & Smarter Investments',
    'salary-rituals-cc-rewards-auto-emi-investments-7-11',
    'Automate your payday routine in one click with Money Rituals, track credit card points and cashback directly on each card, enable automatic loan EMI deductions, and manage EPF/NPS/APY numbers, documents, and bulk valuations.',
    '# Salary Day Rituals, Card-Level Rewards, Automatic Loan EMIs & Smarter Investments

This release brings together four practical upgrades designed to cut repetitive monthly clicks and keep every account accurate automatically.

---

## 1. Money Rituals (Salary Day Ritual)

### What It Does
Every payday, most people repeat the same routine: move money from the salary account into an investments/SIP account, fund an emergency savings bucket, cover upcoming loan EMIs, and set aside money for goals. **Money Rituals** turns that multi-step routine into a **single clickable button** right on your Dashboard.

### How to Set Up & Run a Ritual
1. **Open Rituals**: Go to **Planning & Wealth → Money Rituals** (`/app/rituals`) or click **Create Salary Ritual** on the Dashboard.
2. **Name & Source**: Give your ritual a name (e.g., *Salary Day Ritual*), select your default **Source Account** (your salary bank account), and optionally enter your **Default Trigger Amount** (your monthly salary).
3. **Add Steps or Use Smart Recommendations**:
   - Click **Smart Recommendations** to auto-suggest steps based on your active **MF SIPs**, **Loan EMIs**, **Savings Buckets** (such as *Emergency Fund*), and **Linked Goals**.
   - Or click **Add Step** to add custom **Transfers** (to any account) or **Savings Bucket** allocations as either a **Fixed ₹** amount or **% of Trigger**.
4. **Run in 1 Click from Dashboard**:
   - Click your ritual button in the **Money Rituals** strip on the Dashboard.
   - Review or tweak any step amount in the popup for this month, then click **Execute Ritual**.
   - All transfers and bucket allocations run atomically in one transaction and immediately refresh your balances.

---

## 2. Automatic Loan EMI Deductions

Previously, loans with a **Monthly EMI**, **Next EMI Due Date**, and **Designated Paying Account** appeared in Dashboard **Upcoming Obligations**, but only deducted automatically if you also created a separate Recurring Transaction.

### How to Use It
1. Open **Accounts → Loans** and click **Settings (⚙)** on your loan (or **Settings** inside the loan ledger).
2. Set **Monthly EMI**, **Next EMI Due Date**, and **Designated Paying Account**.
3. Keep **Auto-deduct EMI on due date from Designated Paying Account** checked and save.

On each due date, FinPlanner automatically splits Principal + Interest, debits your designated bank account, reduces the loan balance, and advances the next due date by one month.

---

## 3. Card-Level Credit Card Rewards & Cashback

Alongside bill-payment cashback wallets, each Credit Card ledger now includes a **Card Rewards & Cashback** section:
- Track **Reward Points** earned from card spend, welcome bonuses, or milestones with configurable **₹ per point** valuation and expiry alerts.
- Track **Card Cashback (₹)** separately from bill payments.
- **Redeem Points** with optional statement credit directly onto the card balance.

---

## 4. Investments: EPF, NPS, APY Numbers, Uploads & Bulk Update

- **APY Support**: Added **APY (Atal Pension Yojana)** alongside EPF, NPS, Mutual Funds, Stocks, FDs, and RDs.
- **Reference Numbers**: Store **UAN** (EPF), **PRAN** (NPS/APY), **Account / Receipt No.** (FD/RD), or **Folio No.** right on each holding.
- **Document Attachments**: Attach statements, certificates, or passbooks directly on any investment card — just like Insurance policies.
- **Update All**: Click **Update All** on the Investments page to update values, units, reference numbers, and notes for every holding in a single tabular dialog.',
    TRUE,
    CURRENT_TIMESTAMP,
    CURRENT_TIMESTAMP
);

INSERT INTO accounts."ReleaseNotes" ("Stream", "Version", "ReleasedOn", "Summary", "BlogSlug")
VALUES (
    'app',
    '7.13.0',
    DATE '2026-12-07',
    'Money Rituals (1-click Salary Day distribution), card-level Credit Card rewards & cashback, automatic Loan EMI deductions, and Investment reference numbers, uploads & bulk update.',
    'salary-rituals-cc-rewards-auto-emi-investments-7-11'
)
ON CONFLICT ("Stream", "Version") DO UPDATE
    SET "ReleasedOn" = EXCLUDED."ReleasedOn",
        "Summary" = EXCLUDED."Summary",
        "BlogSlug" = EXCLUDED."BlogSlug";

DELETE FROM accounts."ReleaseNoteItems"
WHERE "ReleaseNoteId" = (SELECT "Id" FROM accounts."ReleaseNotes" WHERE "Stream" = 'app' AND "Version" = '7.13.0');

INSERT INTO accounts."ReleaseNoteItems" ("ReleaseNoteId", "SortOrder", "Type", "Text")
SELECT r."Id", v.ord, v.kind, v.txt
FROM accounts."ReleaseNotes" r,
     (VALUES
        (1, 'new', 'Money Rituals (Salary Day Ritual): create custom payday distribution rituals with Smart Recommendations from your SIPs, obligations, buckets & goals, and run them in 1 click from the Dashboard'),
        (2, 'new', 'Card-level Credit Card Rewards & Cashback tracker: log points or cashback directly on a card, track expiry, and redeem points with optional statement credit'),
        (3, 'new', 'Automatic Loan EMI deductions: loans with a Designated Paying Account and Auto-deduct enabled now automatically split Principal + Interest and debit on due date'),
        (4, 'new', 'Investments now support APY (Atal Pension Yojana), UAN/PRAN/Folio reference numbers, document attachments, and a tabular Update All dialog'),
        (5, 'improved', 'Global circular button geometry and responsive layout polish across mobile, tablet, laptop, and desktop viewports')
     ) AS v(ord, kind, txt)
WHERE r."Stream" = 'app' AND r."Version" = '7.13.0';
