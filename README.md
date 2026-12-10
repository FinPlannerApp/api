# 🖥️ Financial Planner — Backend

> ASP.NET Core (.NET 10) REST API for Financial Planner — built with Clean Architecture, Entity Framework Core, Redis, and ASP.NET Core Identity.

## Tech Stack

| Technology | Purpose |
|------------|---------|
| **.NET 10 / ASP.NET Core** | Web API framework |
| **Entity Framework Core** | ORM — PostgreSQL migrations, LINQ queries |
| **ASP.NET Core Identity** | User management, password hashing (Argon2id), roles |
| **Redis (StackExchange.Redis)** | OTP store, pending registration cache (with TTL) |
| **JWT Bearer** | Short-lived access token authentication |
| **Refresh Tokens** | Long-lived token rotation in PostgreSQL |
| **Clean Architecture** | Domain / Application / Infrastructure / Presentation separation |
| **SMTP / IEmailService** | Styled HTML transactional emails (OTP, password reset) |

## Project Structure

```
src/
├── Domain/           # Pure C# entities, no framework dependencies
├── Application/      # Business logic: services, DTOs, contracts, validators
├── Infrastructure/   # DbContext, EF migrations, email service, Redis
└── Presentation/     # ASP.NET Controllers — thin HTTP layer only
```

## Running Locally

```bash
# Configure appsettings.json with PostgreSQL connstring, Redis, JWT, SMTP
dotnet run --project src/Presentation/API.csproj
```

API will be available at `http://localhost:5000`.

## Auth Flow Summary

1. **Register:** `POST /api/auth/register` → stores in Redis + sends OTP email
2. **Verify OTP:** `POST /api/auth/verify-registration` → creates user in DB
3. **Login:** `POST /api/auth/login` → returns JWT + Refresh Token
4. **Refresh:** `POST /api/auth/refresh-token` → rotates refresh token
5. **Logout:** `POST /api/auth/logout` → revokes token, clears session
6. **Forgot PW:** `POST /api/auth/forgot-password` → sends OTP email
7. **Reset PW:** `POST /api/auth/reset-password` → validates OTP + updates pw

## Key Endpoints

| Endpoint | Description |
|----------|-------------|
| `GET /api/dashboard/summary` | Total income, expenses, net balance |
| `GET /api/dashboard/spending-by-category` | Spending grouped by category |
| `GET /api/dashboard/account-summary` | Accounts grouped by category with balances |
| `GET /api/dashboard/insights` | Deep insights (top/bottom amounts, timelines, extremes) |
| `GET /api/accounts` | All accounts for the authenticated user |
| `GET /api/accounts/{id}/transactions` | Transactions for a specific account |
| `POST /api/transactions/bulk` | Batch transaction create |
| `GET /health` | Health check endpoint |

## Recurring transactions

The API checks for due recurring transactions daily at 01:00 UTC (06:30 IST) and about 45 seconds after startup. If an active transaction fails to post, its due date stays pending for the next check. A successful retry uses the original scheduled date and advances the schedule from that occurrence.

## EPF passbook breakdown

EPF holdings accept optional employee EPF, employer EPF, and pension EPS totals on creation and valuation updates. The breakdown is stored separately from the holding valuation and ledger. Flyway migration `V92__epf_passbook_breakdown.sql` adds the fields.

## Caching & Performance Environment Variables

In-memory session validation and per-user read caches (`CacheSettings`) are configurable via environment variables (e.g. in Render):

| Variable | Default | Purpose |
|----------|---------|---------|
| `Cache__UseRedis` | `false` | Keep `false` to reserve Upstash Redis for OTP/verification codes only |
| `Cache__SessionValidationSlidingMinutes` | `5` | Sliding TTL for cached live session checks |
| `Cache__SessionValidationAbsoluteMinutes` | `15` | Max TTL before re-checking `RefreshTokens` in Postgres |
| `Cache__ReadSlidingMinutes` | `20` | Idle sliding TTL for per-user read caches (hints, merchants, security status) |
| `Cache__ReadMaxAbsoluteMinutes` | `240` | Max absolute TTL for per-user read caches |
| `Cache__ExpireReadAtUtcMidnight` | `true` | Auto-expire read caches at UTC midnight |

## Versions and release notes

> Step-by-step guide with templates for developers and AI agents: **[docs/RELEASE_NOTES.md](docs/RELEASE_NOTES.md)**.

**Version.** The backend has its own version number (`<VersionPrefix>` in `src/Presentation/API.csproj`), separate from the UI's, bumped automatically on every push to `main` by `.github/scripts/release-api.mjs` (after the tests, before the migrations and deploy). `feat` bumps the minor version, anything else the patch, `!` or `BREAKING CHANGE:` the major, so use Conventional Commits. `.github/release.json` records the last release; preview the next with `node .github/scripts/release-api.mjs dry`. `GET /api/version` shows what is deployed.

**Release notes.** What users read (the "What's new" window and the blog) lives in the database, in `accounts."ReleaseNotes"` and `accounts."ReleaseNoteItems"`, and is written as a Flyway migration: `db/migrations/V<n>__release_notes_<app|server>_<x_y_z>.sql` (copy `V44__release_notes_app_6_1_0.sql`). The same migration also covers UI ("app") releases, since this repo owns the database. `GET /api/Releases/recent` serves them.

- Every release gets short notes (`new` / `improved` / `fixed`), in plain language from the user's point of view.
- **Minor and major** releases also get a blog article (a `BlogPosts` row whose slug contains "release", linked by `BlogSlug`). **Patch** releases have notes only; they are appended automatically to the next minor/major article under "Also fixed and improved since ...".
- The version in the migration must match the one the pipeline assigns (see the `dry` commands above, and `npm run release:dry` in the UI repo).
- A commit that only adds a release-notes migration does not trigger a new backend release.
