# R-Phase 1 — Tenancy Foundation

Royalty-platform companion spec to [R-Phase-0-Royalty-Tracker.md](R-Phase-0-Royalty-Tracker.md). This covers the first R-Phase 1 slice: the data-model and isolation-boundary groundwork, done ahead of any feature work that needs it (import parsers, royalty reconciliation, etc.).

## Goal

Replace the single-user (`UserId`) isolation boundary with a `Tenant` boundary, without changing behavior for any existing account today (every user still has exactly one tenant, 1:1). This is schema- and enforcement-ready for a future where multiple users share one tenant (e.g. a team); no invite/membership UI exists yet, and building one is explicitly out of scope here.

## What changed

- **New `Tenant` entity** (`Id`, `Name`, `CreatedAt`). A personal tenant (`"{email}'s Workspace"`) is created automatically for every new registration — password (`RegisterUserCommand`) and SSO signup (`FederatedLoginCommand`) alike.
- **`TenantId` added to `User`, `Book`, `ImportJob`**, each with a required FK to `Tenants` and an index. `AssignTenant(Tenant)` / `AssignTenant(int)` on each entity sets it once, right after construction; a second call throws (`InvalidDomainStateException`).
- **The 5 EF global query filters rescoped from `UserId` to `TenantId`**: `Book`, `Edition` (via `Book`), `PlatformEditionMetadata` (via `Edition.Book`), `ImportJob`, `Sale` (via `Book`). `RagDocumentChunk`'s separate `OwnerUserId`-based shared/private filter is untouched — it's a different sharing model, not part of this scope.
- **JWT gains a `tenant_id` claim** (`TokenService.CreateToken`), read back via `ICurrentUserService.TenantId` (`CurrentUserService`, from the claim). This is the one change outside the originally-scoped "no JWT changes" constraint from the A-Phase 7 SSO fix — that constraint was specific to that task, not a standing rule, and R-Phase 1 is a separately approved phase.
- **Migration `AddTenancyFoundation`**: creates `Tenants`; adds `TenantId` nullable first, backfills one personal tenant per existing user (and propagates it to that user's `Book`/`ImportJob` rows via their existing `UserId`), then tightens to `NOT NULL` and adds the FKs/indexes. Verified against a disposable Postgres container seeded with pre-existing rows (not just an empty database) before being treated as done — see the migration's own comments for the backfill mechanics (a temporary, model-invisible `_SeedUserId` column on `Tenants` correlates each new tenant back to the user it was created for, since `Tenant` has no natural join key).

## Known, explicitly out-of-scope gaps

A few production code paths filter by `UserId` manually (not solely through the EF global filter) and were left as-is, since today `UserId` and `TenantId` are equivalent (1 user = 1 tenant) and fixing them is a distinct, later piece of work (true multi-user-per-tenant sharing), not foundation:

- `BookRepository.GetAllAsync` filters by `b.UserId == userId` directly (used by `GetBooksQueryHandler`).
- `ImportCsvCommand` (the background CSV-import worker) filters pre-fetched books by `b.UserId == request.UserId`; it runs outside any HTTP request scope, so the global filter doesn't apply there anyway (`CurrentTenantId` is null in a background context — same bypass rule as before).

Until those are revisited, tenant isolation is fully enforced for direct EF queries (anything going through the global filter, including the new `TenantIsolationTests` integration test) but not yet for every manually-filtered repository method if a tenant ever has more than one user.

## Verification

- `PublishingTracker.Api.Tests`: 171/171 passed, including the new `TenancyIsolationTests.TwoFreshRegistrations_GetSeparateTenants_AndCannotSeeEachOthersBooks` — registers two fresh accounts over the real HTTP API, has each create a book, and asserts neither tenant's book list or direct by-id lookup can see the other's book (`404`, not `403` — the global filter hides the row entirely).
- `PublishingTracker.Agent.Tests`: 83/83 passed, unchanged.
- Migration backfill verified against a disposable `pgvector/pgvector:pg17` container seeded with two pre-existing users, each with their own books/import job, confirming the backfill assigns the correct tenant to each.
