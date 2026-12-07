# R-Phase 1 — Tenancy Foundation

Royalty-platform companion spec to [R-Phase-0-Royalty-Tracker.md](R-Phase-0-Royalty-Tracker.md). This covers the first R-Phase 1 slice: the data-model and isolation-boundary groundwork, done ahead of any feature work that needs it (import parsers, royalty reconciliation, etc.).

> **Update (2026-12-07):** three of the gaps against this epic's own acceptance criteria (see `docs/architecture/adr/0004-tenancy-model.md`'s addendum) are now closed — `TenantRole`, direct `TenantId` columns on `Edition`/`PlatformEditionMetadata`, and the two manually-`UserId`-filtered call sites. Still open: the Agent/MCP track's Catalogue reads remain `UserId`-scoped, and the cross-tenant isolation test still doesn't sweep writes or every endpoint (tracked separately, Stories C and D).

## Goal

Replace the single-user (`UserId`) isolation boundary with a `Tenant` boundary, without changing behavior for any existing account today (every user still has exactly one tenant, 1:1). This is schema- and enforcement-ready for a future where multiple users share one tenant (e.g. a team); no invite/membership UI exists yet, and building one is explicitly out of scope here.

## What changed

- **New `Tenant` entity** (`Id`, `Name`, `CreatedAt`). A personal tenant (`"{email}'s Workspace"`) is created automatically for every new registration — password (`RegisterUserCommand`) and SSO signup (`FederatedLoginCommand`) alike.
- **`TenantId` added to `User`, `Book`, `Edition`, `PlatformEditionMetadata`, `ImportJob`**, each with a required FK to `Tenants` and an index. `AssignTenant(Tenant)` / `AssignTenant(int)` on each entity sets it once, right after construction; a second call throws (`InvalidDomainStateException`). `Edition`'s and `PlatformEditionMetadata`'s are stamped automatically — by `Book.AddEdition(...)` and at `PlatformEditionMetadata` construction — not by a separate call.
- **`TenantRole` added to `User`** (`Admin`/`Staff` enum). Every registration/SSO-signup path assigns `Admin` by default inside `User.AssignTenant(...)`, since the caller is always that tenant's sole founding member; there is still no invite/membership flow to assign `Staff`.
- **The 5 EF global query filters rescoped from `UserId` to `TenantId`, now via a direct `TenantId` column on every filtered entity** — not navigation: `Book`, `Edition`, `PlatformEditionMetadata`, `ImportJob`, `Sale` (via `Book`, which has no other stable scoping column of its own). `RagDocumentChunk`'s separate `OwnerUserId`-based shared/private filter is untouched — it's a different sharing model, not part of this scope.
- **JWT gains a `tenant_id` claim** (`TokenService.CreateToken`), read back via `ICurrentUserService.TenantId` (`CurrentUserService`, from the claim). This is the one change outside the originally-scoped "no JWT changes" constraint from the A-Phase 7 SSO fix — that constraint was specific to that task, not a standing rule, and R-Phase 1 is a separately approved phase.
- **Migration `AddTenancyFoundation`**: creates `Tenants`; adds `TenantId` nullable first, backfills one personal tenant per existing user (and propagates it to that user's `Book`/`ImportJob` rows via their existing `UserId`), then tightens to `NOT NULL` and adds the FKs/indexes. Verified against a disposable Postgres container seeded with pre-existing rows (not just an empty database) before being treated as done — see the migration's own comments for the backfill mechanics (a temporary, model-invisible `_SeedUserId` column on `Tenants` correlates each new tenant back to the user it was created for, since `Tenant` has no natural join key).
- **Migration `CompleteTenancyFoundation`** (2026-12-07): adds `TenantRole` to `User` (single constant default `Admin`, no cross-table backfill needed); adds `TenantId` to `Edition`/`PlatformEditionMetadata` nullable first, backfills from the parent `Book`/`Edition`, then tightens to `NOT NULL` and adds the FK/index — same additive-then-constrained pattern as the first migration, verified the same way against a disposable Postgres container seeded with a pre-existing book/edition/metadata row.
- **The two known manually-`UserId`-filtered call sites are closed**: `BookRepository.GetAllAsync` now relies entirely on the global `TenantId` filter (its manual `b.UserId == userId` clause is removed — it's a real HTTP-request code path, so the filter is always in effect). `ImportCsvCommand` now pre-fetches by `b.TenantId == job.TenantId` instead of `b.UserId == request.UserId` — it still can't rely on the global filter itself (it runs as a background job with no HTTP request context), but it no longer uses the wrong column to approximate that filter manually.

## Known, explicitly out-of-scope gaps

- **The Agent/MCP/RAG track's Catalogue reads are still `UserId`-scoped**, not tenant-scoped, despite ADR 0004 Addendum 1.C.1 requiring it. Sizing this (Story D) requires a scope-check read of `PublishingTracker.Agent`/`Mcp` first — not yet done.
- **The cross-tenant isolation test (`TenancyIsolationTests`) only covers reads on one endpoint** (`/api/books` list and by-id). A sweep across every read endpoint, plus cross-tenant writes (update, delete, adding an edition to another tenant's book), is planned as Story C but not yet built.

Everything else that was out-of-scope as of the first version of this doc is now closed (see above).

## Verification

- `PublishingTracker.Api.Tests`: 172/172 passed (171 + the new `ImportCsvCommand_TwoTenantsImportingTheSameBookTitle_EachGetsItsOwnTenantStampedBook`), including:
  - `TenancyIsolationTests.TwoFreshRegistrations_GetSeparateTenants_AndCannotSeeEachOthersBooks` — registers two fresh accounts over the real HTTP API, has each create a book, and asserts neither tenant's book list or direct by-id lookup can see the other's book (`404`, not `403` — the global filter hides the row entirely).
  - `ImportCsvCommand_TwoTenantsImportingTheSameBookTitle_EachGetsItsOwnTenantStampedBook` — two tenants each import a CSV creating a book with the *same* title over the real HTTP + background-worker pipeline; asserts the two resulting `Book` rows carry two distinct, non-zero `TenantId` values (not merged into one book, not left unstamped). Proves the write-side stamping; does not exercise the read-side `TenantId`-vs-`UserId` distinction specifically, since no multi-user-per-tenant flow exists yet to construct that scenario.
- `PublishingTracker.Agent.Tests`: 83/83 passed, unchanged.
- Both migrations' backfills verified against disposable `pgvector/pgvector:pg17` containers seeded with pre-existing rows (not just an empty database), confirming correct tenant assignment in each case.
