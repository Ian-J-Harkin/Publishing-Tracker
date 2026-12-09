# 04 — Migration Plan

Structured for BMAD-style epic/story breakdown. Per the brief's definition of done, Phase 0 and Phase 1 are detailed enough to start story breakdown directly; Phases 2–4 are scoped at epic level, to be broken down once Phase 1 is delivered and real data/feedback exists.

Each phase delivers something a human (the owner, or Dalenii Digital staff) can actually use or verify — no phase is purely internal plumbing with nothing to show.

---

## Phase 0a — Statement mock-up (gate, added by Addendum 1)

**Goal:** prove the target domain model can actually produce a real royalty statement, and surface any design gaps, *before* any schema or engine code is written. **Signed off by the owner, 2026-12-05 — Phase 0 is now open.**

### Epic 0a.1 — Statement mock-up
- **Deliverables** (in `docs/mockups/statement/`): `fixture.json` (hand-built, fully-worked fixture — one fictional Dalenii author, H1 2026, 3 books, KDP+D2D, EUR/USD/GBP, a co-authored split, a partly-recouped advance, a return, a prior-period adjustment, a threshold carry-forward); `statement-payee.html` (clean, author-facing, print-ready) and `statement-ledger.html` (internal reconciliation view, with a calculation-trace appendix for two lines) — split from a single draft after review found it leaked internal jargon to the payee audience; `statement.csv`; `gap-note.md` (every statement figure mapped to its target-architecture entity/field, gaps listed).
- **Outcome:** found and fixed 6 real gaps in `02-target-architecture.md` (missing `RightsHolderPeriodBalance`, missing `Advance` in the ER diagram, no self-referential link for adjustments, under-specified `CalculationTrace`, no gross/net or returns fields on `RevenueEvent`, and a payee/internal dual-audience document-design gap) — see `gap-note.md` for the full list. Also surfaced the rounding-drift issue resolved in ADR 0007 (revised).
- *AC:* owner has reviewed `statement-payee.html`, `statement-ledger.html` and `gap-note.md` and signed off. **Satisfied, 2026-12-05.**
- **Data migration:** none (mock-up only, no code).
- **Rollback:** N/A.

---

## Phase 0 — Safety net

**Goal:** make the existing behavior change-safe before building on top of it, and close the lowest-effort gaps identified in [03-keep-refactor-replace.md](03-keep-refactor-replace.md).

### Epic 0.1 — Characterization tests for existing import/catalogue behavior
- **Story:** As a developer, I need unit tests covering `Sale.Create`'s revenue/currency-conversion branches (both the royalty-based and unit-price-based paths, and all four negative-value guards), so refactors in Phase 1–2 can't silently break existing money math.
  - *AC:* `SaleTests.cs` exists; covers both revenue-calculation branches, all guard clauses, and `BaseCurrencyRevenue`/`BaseCurrencyRoyalty` computation.
- **Story:** As a developer, I need tests for the currently-untested sales/reporting query handlers (`GetSalesSummaryQuery`, `GetBookPerformanceQuery`, `GetDashboardDataQueryHandler`), so the existing dashboard doesn't regress silently while the Ledger is built alongside it.
  - *AC:* each handler has at least one test asserting correct aggregation/grouping against seeded data.
- **Data migration:** none.
- **Rollback:** N/A (test-only change).

### Epic 0.2 — Raw file retention foundation
- **Story:** As a publisher admin, when I upload a statement file, the original file is retained unchanged so it can be re-inspected or replayed later, even if the import fails.
  - *AC:* `RawStatementFile` table + Blob Storage container added; every upload (success or failure) results in a retained blob + DB row with content hash; existing CSV import path writes to this table *before* attempting to parse.
- **Data migration:** new table/container only — no backfill needed (no historical raw files exist to retroactively retain).
- **Rollback:** feature-flag the retention write; if it causes issues, disable the flag and fall back to the current delete-after-processing behavior without schema rollback (additive table, safe to leave unused).

> **Delivered 2026-12-07** on `feature/phase1-tenancy-foundation`: `RawStatementFile` table added (new `AddRawStatementFiles` migration, additive-only, no backfill). `CreateImportJobCommand` now retains the uploaded file — via `IRawFileStore` — before enqueueing it for parsing, computing a SHA-256 content hash and byte size. **One narrowing from the plan:** the retained bytes go to a local-disk store (`LocalRawFileStore`, mirroring the existing `temp_uploads` pattern), not a real Azure Blob Storage container — there was no Blob Storage SDK/abstraction anywhere in this codebase yet, and adding one was judged a materially bigger task than the rest of this epic. `IRawFileStore` is the seam: swap the implementation, not the call sites, when real cloud storage is actually provisioned. The rollback flag (`ImportRetention:Enabled` = `false`) is implemented and tested — disabling it skips the retention write entirely and falls back to the prior behavior, no schema rollback needed. Verified: `PublishingTracker.Api.Tests` 178/178, including tests proving retention happens before the background worker runs at all, survives a row that fails to parse, keeps two tenants' same-named uploads separate, and is correctly skipped when the flag is off.

> **Still blocking Epic 1.3's parser stories specifically:** the owner has now supplied one KDP and one D2D sample file (`test_data/`), but each contains only a single real sale line for one title/format and is not yet anonymised — see the Epic 1.3 section below for the anonymisation/richness plan before these can be committed as the project's golden-file fixtures.

### Epic 0.3 — Deployment runbook and release checklist (Addendum 1.D)
- **Context:** manual deployment is accepted for the Dalenii pilot — the CI/CD deploy gap in [01-current-state.md §5](01-current-state.md) does not block the pilot. But because this is financial-record software, manual deployment must be *repeatable and recorded*, not ad hoc.
- **Story:** As the owner, I have a written, step-by-step deployment runbook (build, run migrations, deploy, smoke test, rollback) that anyone following it gets the same result.
  - *AC:* runbook includes an explicit **database backup step before running any migration**, and a documented rollback procedure for a failed deploy.
- **Story:** As the owner, every deployment to the Dalenii pilot environment is recorded on a release checklist (version/commit, who deployed, when, smoke-test result).
  - *AC:* a checklist template exists and the first real deployment using it is recorded, not just the template.
- **Data migration:** none.
- **Rollback:** N/A (process, not code).

> **Delivered 2026-12-09 (runbook + template only):** [deployment-runbook.md](deployment-runbook.md) covers build, the explicit pre-migration Neon-branch backup step, running the migration (confirmed `Database:MigrateOnStartup` defaults false in `Production` and isn't set by `appservice.bicep`, so this is a real explicit step, not a formality), `az webapp deploy`, a smoke test using the existing `PublishingTracker.HealthProbe` tool against `/health/ready`, and rollback (redeploy the previous commit's zip - this App Service Plan tier (B1 Basic) has no deployment slot to swap back to; a bad migration's rollback is explicitly a deliberate decision, not automatic). [release-checklist-template.md](release-checklist-template.md) is the recording template. **Not yet satisfied: the AC's second half** - "the first real deployment using it is recorded, not just the template." No deployment to any environment has happened yet (there is no production database today - see [01-current-state.md](01-current-state.md)); the checklist's history section says so plainly rather than being backfilled with a placeholder entry. This epic closes only once a real deployment happens and gets recorded.
>
> **First real-deployment attempt 2026-12-09 - blocked, found to be a first-time infra provision, not just a code deploy.** Owner confirmed the pilot's Azure infra (`rg-publishing-tracker-prod`, its App Service/Key Vault/Log Analytics) has never actually been provisioned. Checked what's available to proceed and found it insufficient:
> - **GitHub Actions:** `AZURE_CREDENTIALS` secret exists (dated 2025-09-13) - `infra.yml`'s `workflow_dispatch` deploy job can authenticate. But **no `NEON_CONNECTION_STRING_PROD` or `NEON_CONNECTION_STRING_DEV` secret exists** - the workflow's own preflight check hard-fails without it, and its absence is itself evidence this workflow has never been run for real. (Several older `AZUREAPPSERVICE_*` secrets and an `AZURE_SQL_CONNECTION_STRING` secret also exist, both leftovers from a pre-Neon, pre-this-infra deployment setup; not used by the current Bicep.)
> - **Local Azure CLI:** session token is stale - every real call (`az group list`, `az webapp list`) fails with `AADSTS9002313: Interactive authentication is needed`, so a local `az deployment sub create` isn't available as a fallback either, until a fresh interactive `az login` happens.
> - **Neon:** `appsettings.json`'s `NeonConnection` is blank locally; no evidence a Neon project/database for this app exists anywhere. Provisioning Neon itself is outside Azure and outside this repo's own tooling - `main.bicep` only *consumes* a connection string as a parameter, it does not create the Neon database.
>
> **Manual intervention needed from the owner before this can proceed (not actionable by Claude in this session):**
> 1. Confirm whether a Neon project/database for the Dalenii pilot (`prod`) already exists anywhere; if not, create it (via the Neon console, outside this repo) and obtain its connection string.
> 2. Either add that connection string as a `NEON_CONNECTION_STRING_PROD` GitHub Actions secret (so `infra.yml`'s `workflow_dispatch` path can run), or run a fresh interactive `az login` and hand the connection string over directly for a local `az deployment sub create` run instead.
> 3. Once either path is unblocked, re-approve proceeding - first-time infra provisioning is a real, billed, shared-resource action (App Service Plan, Key Vault, Log Analytics) and should not happen without an explicit go-ahead at that point, separate from this epic's original approval.


### Epic 0.4 — Dead-code and documentation cleanup
- **Story:** Remove or wire up `FluentValidation`, `CurrencySettings`, orphaned Bicep modules (`identity.bicep`, `rbac.bicep`); fix stale `README.md` claims (.NET 9 → .NET 10, SQL Server → PostgreSQL).
  - *AC:* no unused `AbstractValidator`-capable dependency without validators (either removed or first validators added); README accurate; `main.bicep` has no unreferenced modules.
- **Data migration:** none.
- **Rollback:** trivial revert (docs/config only).

> **Delivered 2026-12-07:** confirmed `FluentValidation` had zero `AbstractValidator`/`IValidator<T>` usages anywhere in the codebase — removed the package reference rather than adding a first validator, since nothing calls for one yet. Confirmed `CurrencySettings` was registered (`Configure<CurrencySettings>`) but never injected anywhere (no `IOptions<CurrencySettings>` consumer) — removed the class, its registration, and its `appsettings.Development.json` section. Confirmed `identity.bicep`/`rbac.bicep` are not referenced by `main.bicep` (which uses `keyvault-rbac.bicep` instead) or by any other `.bicep` file — deleted both. `README.md` corrected to .NET 10 / PostgreSQL (Npgsql), matching `Directory.Build.props` and the actual EF provider in use.

---

## Phase 1 — Catalogue + versioned KDP/D2D ingestion on the new model

**Goal:** a publisher can upload a real KDP or D2D statement and get correctly normalized, reviewable `RevenueEvent` rows — on the new tenancy model.

**Blocking dependency:** owner must supply anonymised real KDP and D2D sample statements under `samples/statements/kdp/` and `samples/statements/d2d/` before parser stories can be finished (golden-file tests need them). Everything else in this phase can proceed in parallel.

### Epic 1.1 — Tenancy foundation (ADR 0004)
- **Story:** As the system, every `Book`, `Edition`, `Platform`, `ImportJob` row belongs to exactly one `Tenant`, and a `User` belongs to exactly one `Tenant` with a role (admin/staff).
  - *AC:* `Tenant`, `TenantId` FKs added; EF global query filters rescoped from `UserId` to `TenantId`; filters extended to cover `Edition`/`PlatformEditionMetadata` directly (closing the existing gap); integration test proves a staff user at Tenant A cannot read Tenant B's books via any existing endpoint.
- **Data migration:** backfill — create one `Tenant` per existing distinct `UserId` that owns data today (1:1 bootstrap), set `TenantId` on all existing rows, set `User.TenantId` + role `admin` for that bootstrapped tenant's original owner.
- **Rollback:** migration is additive (new columns nullable until backfilled, then constrained); rollback = restore from pre-migration backup, since making `TenantId` NOT NULL is the point where this becomes hard to reverse cheaply — take a DB snapshot immediately before this migration runs.

> **Addendum — delivered 2026-12-06 (`feature/phase1-tenancy-foundation`), with narrower scope than planned above:** `Tenant`/`TenantId` FKs, the `UserId`→`TenantId` filter rescoping, the backfill migration, and the cross-tenant isolation test are all done — see [R-Phase-1-Tenancy-Foundation.md](../R-Phase-1-Tenancy-Foundation.md). Not done: no `role` field on `User` (every tenant is still 1:1 with one user, so admin/staff has nothing to distinguish yet); `Edition`/`Platform`/`PlatformEditionMetadata` were not given their own `TenantId` column, instead filtered via `Book.TenantId`; `BookRepository.GetAllAsync` and `ImportCsvCommand` still filter by `UserId` directly rather than solely through the global filter (harmless today under the 1-user-per-tenant assumption, revisit before true multi-user tenants exist). See [adr/0004-tenancy-model.md](adr/0004-tenancy-model.md) addendum for the same gaps against the ADR's decision.
>
> **Addendum 2 — delivered 2026-12-07:** the `role` field (`TenantRole`, `Admin`/`Staff`), direct `TenantId` columns on `Edition`/`PlatformEditionMetadata`, and both manually-`UserId`-filtered call sites are now closed (migration `CompleteTenancyFoundation`). `Platform` remains deliberately without `TenantId` — an open product question, not an oversight (see ADR 0004). Still not done: Agent/MCP track tenant-scoping, and a systematic (all-endpoints, read-and-write) cross-tenant isolation sweep.

### Epic 1.2 — Catalogue extensions for §4.1
- **Story:** As a publisher admin, I can attach contributors (author, co-author, translator, illustrator, narrator) to a work with roles.
  - *AC:* `Contributor`, `BookContributor` (role enum) added; existing `Book.Author` free-text field kept for backward compatibility with existing reporting, new structured contributors are additive.
- **Data migration:** optional backfill — create one `Contributor` + `BookContributor(role=Author)` per existing `Book.Author` string value (best-effort, since free text won't always map cleanly to a person).
- **Rollback:** additive tables; safe to leave unused if rolled back.

> **Delivered 2026-12-07:** `Contributor` (tenant-scoped, name-deduplicated per tenant) and `BookContributor` (many-to-many join carrying `ContributorRole`: Author/CoAuthor/Translator/Illustrator/Narrator) added, both with their own direct `TenantId` and global query filter, matching the rest of R-Phase 1's tenancy pattern. `Book.Author` is untouched. New `POST /api/books/{id}/contributors` endpoint (`AttachContributorCommand`) finds-or-creates the named contributor within the caller's tenant and attaches it with a role; rejects an unsupported role or a duplicate (same contributor + same role) attach. `GetTitleDetailsQuery`/`TitleDetailsDto` now also return the attached contributors. The optional backfill migration (`AddContributors`) ran as specified: validated against a disposable Postgres container seeded with pre-existing `Book` rows, including two books sharing one author — confirmed it created exactly one `Contributor` per distinct (tenant, author-name) pair, reused across books, not duplicated. Verified: `PublishingTracker.Api.Tests` 183/183, including a cross-tenant isolation test for the new endpoint, confirmed to have teeth the same way as Epic 1.1 Story C's sweep (temporarily disabling the `Book` global filter made it fail, reverting made it pass).

### Epic 1.3 — Versioned ingestion pipeline (ADR 0006)
- **Story:** As a publisher admin, when I upload a statement, the system parses it with the correct versioned parser for its source and format, rather than requiring me to map columns by hand.
  - *AC:* `IStatementParser` registry keyed on `(Source, FormatVersion)`; `KdpParserV1` and `D2DParserV1` built against real anonymised samples; a file that doesn't match any registered format fails loudly (goes to review, doesn't silently misparse).
- **Story:** As a publisher admin, re-uploading the same file does nothing (idempotent); uploading a different file covering an already-imported period is flagged before processing.
  - *AC:* content-hash check rejects exact duplicate files; period-overlap check warns/blocks on overlapping date ranges per tenant+source.
- **Story:** As a publisher admin, sales lines that don't match an existing catalogue item are queued for my review rather than silently creating placeholder books/platforms.
  - *AC:* `MatchReviewQueue` UI (ui-react) lists unmatched lines; admin can link to an existing Edition or create a new one; no `"Unknown Author"` auto-creation path remains.
- **Data migration:** none (new tables only); existing generic CSV mapper import path is kept running in parallel for non-KDP/D2D sources until a tenant needs another source.
- **Rollback:** new parsers/tables are additive; if `KdpParserV1` has a defect, disable it via the registry (reject that format version) without affecting the generic mapper path still in use.

> **1.3a scaffolding delivered 2026-12-08:** the pipeline's shape, with no real parser logic yet and nothing wired into the existing upload flow (`CreateImportJobCommand`/`ImportCsvCommand` are untouched). `RevenueEvent` (tenant-scoped staging entity: `Source`, raw title/author/identifier, platform name, format, period start/end, units sold/refunded, currency, amount, linked to its `ImportJobId`) added with its own global query filter, matching the rest of R-Phase 1's tenancy pattern. `IStatementParser`/`IStatementParserRegistry` added in `Application`/`Infrastructure` (mirroring the existing `ICsvReader`/`CsvReaderService` pattern); the registry resolves case-insensitively on `(Source, FormatVersion)` and returns `null` — not a guess — when nothing is registered for a pair, with zero parsers registered today. `ImportJob` gained nullable `Source`/`FormatVersion` plus a `DeclareFormat` method, usable once per job; both stay null for jobs still going through the generic mapper. No Excel-reading library added yet (deferred to 1.3b, when `KdpParserV1`/`D2DParserV1` actually need to read `.xls`/`.xlsx` — NPOI is the planned choice, proven against both legacy and OOXML formats while anonymising the Epic 1.3 sample files). Migration verified against a disposable Postgres container, additive-only. `PublishingTracker.Api.Tests` 193/193.
>
> **1.3b parsers delivered 2026-12-08:** `KdpParserV1` and `D2DParserV1` built and tested against the committed anonymised samples. The Excel library ended up being **ExcelDataReader** (read-only, which is all parsing needs), not NPOI as originally planned — NPOI pulls in `SixLabors.ImageSharp` 2.1.8 transitively, which has several known CVEs; ExcelDataReader has no such issue and reads both `.xls`/`.xlsx` cleanly.
>
> `KdpParserV1` reads only the workbook's **"Total Earnings"** tab, not the per-format tabs (eBook Royalty, KENP, Paperback Royalty, Hardcover Royalty): Total Earnings is the one tab with a single consistent column layout across every format for the period, and the per-format tabs are empty in the only real sample available, making them infeasible to build and verify against for v1. Parsing both would also double-count the same sale. `D2DParserV1` reads only the **monthly tabs** (sheet names matching `yyyy-MM`), not the `Summary`/annual roll-up tabs, and within each row unpivots every non-`Total` per-retailer `(Units, USD)` column pair into its own `RevenueEvent` (so retailer/channel identity survives for Phase 2's channel-level `RateRule`s) — the row's own `Total` column pair is skipped for the same double-counting reason. Both parsers throw `StatementParseException` (new, in `Domain.Exceptions`) on a structural mismatch — missing tab, missing expected column, unparseable period — rather than guessing or returning a partial result, per the epic's "fails loudly" AC. Still not wired into the live upload path (that's a later story); both parsers are registered in DI and resolvable via `IStatementParserRegistry` today. `PublishingTracker.Api.Tests` 198/198 (5 new, run against both real sample files).
>
> **1.3c idempotency delivered 2026-12-08:** `IImportIdempotencyChecker` (new, in `Application`/`Infrastructure.Services.Statements`) with two independent, tenant+source-scoped checks: `IsDuplicateContentAsync` (joins `RawStatementFile` to its `ImportJob` and compares `ContentHash` for the same tenant+source — reuses the index already on `RawStatementFile.ContentHash` from Epic 0.2, no new migration needed) and `HasOverlappingPeriodAsync` (compares `[PeriodStart, PeriodEnd]` against existing `RevenueEvent` rows for the same tenant+source — reuses the `(TenantId, Source, PeriodStart, PeriodEnd)` composite index already added alongside `RevenueEvent` in 1.3a, also no new migration). Both checks are case-insensitive on `Source` and return a plain `bool`; two new exception types (`DuplicateStatementException`, `OverlappingStatementPeriodException`, both in `Domain.Exceptions`) exist for a future caller to throw on a positive check, but nothing throws them yet. Like the parsers in 1.3a/1.3b, the checker is registered in DI (`AddScoped`, since it depends on `IApplicationDbContext`) and unit-tested directly — it is not yet called from `CreateImportJobCommand` or anywhere else in the upload path; wiring it in (plus deciding whether an overlap warns or blocks) is a further story. `PublishingTracker.Api.Tests` 207/207 (9 new).
>
> **1.3d MatchReviewQueueItem entity delivered 2026-12-08:** `MatchReviewQueueItem` (new, tenant-scoped entity with its own global query filter, same tenancy pattern as `RevenueEvent`) — one row per `RevenueEvent` that couldn't be matched to an existing catalogue `Edition`, the deliberate alternative to the "Unknown Author" auto-creation path this AC retires. `Status` is one of `Pending`/`Resolved`/`Dismissed`; `ResolveToEdition(editionId, resolvedByUserId)` links it to a catalogue Edition (whether pre-existing or newly created elsewhere in that same admin flow — this entity only records the outcome, it doesn't create Editions itself), `Dismiss(resolvedByUserId)` closes it out with no match; both throw `InvalidDomainStateException` if the item isn't still `Pending`. A unique index on `RevenueEventId` stops the same line from being queued twice. This is the entity only, scoped the same way 1.3a scoped `RevenueEvent` first before 1.3b's parsers used it: nothing yet creates a queue item from an actual import (that requires a matching step against `Book`/`Edition` that doesn't exist yet), and the `MatchReviewQueue` admin UI (ui-react) named in this epic's AC remains a separate, not-yet-started story. Migration verified against a disposable Postgres container, additive-only. `PublishingTracker.Api.Tests` 213/213 (6 new).
>
> **1.3e/1.3f/1.3g wired into the upload path, delivered 2026-12-08:** the 1.3a-d pieces are now reachable end to end. **1.3e** adds `CreateStatementImportJobCommand` (`POST /api/import/statements/process`), the KDP/D2D counterpart to `CreateImportJobCommand`: takes `Source`/`FormatVersion` instead of a `ColumnMappingDto`, rejects an unregistered source/format before creating a job, and rejects an exact duplicate file (1.3c's `IsDuplicateContentAsync`, checked *before* this upload's own `RawStatementFile` row is written, so it can't match itself) by marking the job `Failed` without ever enqueuing it. The file-path/traversal validation duplicated across import commands was pulled out into `UploadedFilePathResolver` so both commands share one copy of that security-sensitive check. **1.3f** adds `ProcessStatementImportCommand`, the statement counterpart to `ImportCsvCommand`, run by a second queue/channel on `ImportBackgroundService` (now `IImportQueue` *and* `IStatementImportQueue`, two independent reader loops): resolves the job's parser, parses the file, and - per the owner's decision - checks every distinct period among the parsed rows against 1.3c's `HasOverlappingPeriodAsync` and **fails the whole job, staging nothing,** on any overlap (an `ImportJob.ErrorLog` explaining which period and source) rather than importing with a warning. A missing parser or a `StatementParseException` also fails the job with the real reason, never a partial import. **1.3g** adds the catalogue-matching step that runs immediately after staging: per the owner's decision, each `RevenueEvent` is matched by `RawIdentifier` against `Edition.ISBN` first (tenant-scoped, exact match); if that misses, it falls back to a title match against `Book.Title`, but *only* when exactly one `Book` has that title and that `Book` has exactly one `Edition` - anything less certain (no match, or an ambiguous one) gets a `MatchReviewQueueItem` instead of a guess. A matched event's outcome is recorded on a new nullable `RevenueEvent.MatchedEditionId` column (new migration, additive). The `MatchReviewQueue` admin API/UI remains its own not-yet-started story - this only gets rows into the queue table. Migration verified against a disposable Postgres container. `PublishingTracker.Api.Tests` 223/223 (10 new).
>
> **1.3h MatchReviewQueue admin API delivered 2026-12-08:** `GET /api/match-review/queue` (paginated, `Admin`-or-any-tenant-user readable) lists `Pending` items joined with their `RevenueEvent`'s raw title/author/identifier/platform/period/amount - an admin resolving a line needs to see what it says. `POST /api/match-review/queue/{id}/resolve` (`{ editionId }`, Admin-gated) calls `MatchReviewQueueItem.ResolveToEdition` and stamps the linked `RevenueEvent.MatchedEditionId` in the same handler, so a manually-resolved line looks the same to any later reader as one 1.3g matched automatically; `POST /api/match-review/queue/{id}/dismiss` (Admin-gated) closes it with no match. Both turn the domain layer's `InvalidDomainStateException` (already-resolved/dismissed) into a clean `Result` failure rather than an unhandled exception. Per the owner's decision, this slice also adds `POST /api/books/{id}/editions` (`AddEditionToBookCommand`) - previously there was no way to add an Edition to an *existing* Book (`CreateBookCommand` only ever adds one to a brand-new Book), which left the epic's "create a new one" AC only half-supported; the admin flow is now: create a new Book via `/api/books`, or a new Edition on an existing Book via this endpoint, then resolve the queue item with the resulting `editionId`. No schema change - this slice is new commands/queries/endpoints on tables 1.3a-g already created. `PublishingTracker.Api.Tests` 235/235 (12 new).
>
> **1.3i RevenueEvent schema backfill delivered 2026-12-09:** closes the gap flagged in [phase1-review-checklist.md §2](phase1-review-checklist.md) against [02-target-architecture.md §4](02-target-architecture.md) - `RevenueEvent.UnitsRefunded`/`Amount` renamed to `UnitsReturned`/`NetReceiptsOriginalCurrency`; `UnitsFree`, `FxRateApplied`, `FxSource`, `AmountType` added (migration `BackfillRevenueEventFxAndUnitsFields`, renames + additive columns with defaults, verified against a disposable Postgres container including its `Down()`). `KdpParserV1`/`D2DParserV1` both take a new `ICurrencyConverterService` constructor dependency and stamp `FxRateApplied` via `GetExchangeRate` at ingestion, `FxSource` always `ECBProvisional` (per the owner's decision - only Phase 3's payment-matching can ever promote an event to `ActualBankReceipt`), `AmountType` always `Net` (ADR 0007's already-decided net-only MVP basis, not re-asked). `KdpParserV1`/`D2DParserV1`/`StatementParserRegistry` DI registrations changed `AddSingleton`→`AddScoped` to match their new scoped dependency (the background service already resolves them through a per-job `IServiceScopeFactory` scope, so this is safe). `GetMatchReviewQueueQuery`'s DTO updated to the renamed field. No change to matching (1.3g) or the admin API's (1.3h) behavior - field-level only. `PublishingTracker.Api.Tests` 235/235 (no new tests - existing ones updated for the rename).

---

## Phase 2 — Agreements + royalty engine + period close for Dalenii

**Goal:** Dalenii Digital's real agreements are modeled, a real period can be closed, and the ledger invariant holds for real data.

### Epic 2.1 — Agreements module
- Stories: versioned, effective-dated `Agreement`/`AgreementVersion`; `RateRule` by format/channel/territory; co-author `Split`; `Advance` + recoupment tracking; minimum-payment-threshold-with-carry-forward.
- *AC (representative):* an `AgreementVersion` effective 2026-01-01 to 2026-06-30 with a 25% net-receipts ebook rate and a 50/50 split between two rights holders correctly produces two `LedgerEntry` rows (one per rights holder, at the statement-line grain — ADR 0007 revised) summing to 25% of the line's net receipts, each exactly half, with any rounding residual on the publisher's entry.
- **New story (Addendum 1.C.2):** As a publisher admin, I can enter a rights holder's agreement terms using a structured capture form/template that matches the `Agreement`/`AgreementVersion`/`RateRule`/`Split`/`Advance` model field-for-field — because **no formal written agreements exist for Dalenii's authors today**; this is the first time their terms are captured in any structured form. The written contracts that result still need legal review (flagged in [05-risks-and-open-questions.md](05-risks-and-open-questions.md)) — this system records terms for royalty calculation, it does not draft or substitute for a legal agreement.
- **Data migration:** none — new domain, no legacy agreement data exists to migrate (confirmed: Dalenii's agreements are entered for the first time in Phase 2, not migrated from an existing source).
- **Rollback:** additive; a period can be left un-closed if an agreement is found wrong before close (see Epic 2.2).

### Epic 2.2 — Royalty engine + ledger (ADR 0001, 0007 — both revised by Addendum 1)
- Stories: deterministic per-period allocation run that groups `RevenueEvent`s into statement lines (RightsHolder × Book × Format × Channel) *before* rounding, not per sales line; `CalculationTrace` per `LedgerEntry` covering every contributing `RevenueEvent`; period close reads the *previous* period's `RightsHolderPeriodBalance`/`Advance.OutstandingBalance` as its starting point and writes its own at close (periods are not self-contained — ADR 0001 revised); adjusting entries in later periods feed that later period's balances, never the original closed period's; the reconciliation invariant (Σ rounded holder allocations + publisher residual = round(line's net receipts), **exact**, no tolerance band) enforced and tested at close time; publisher-residual floor-at-zero edge case (ADR 0007) implemented and tested.
- **Property-based test (explicit acceptance criterion, per brief §5):** for randomized groupings of `RevenueEvent`s into statement lines, under randomized `AgreementVersion`/split combinations, the reconciliation invariant holds exactly, across at least EUR/USD/GBP/JPY, including a case where the publisher-residual-floor rule fires.
- **Regression test (explicit acceptance criterion, per brief §5):** re-running a closed period's calculation, *given the same prior-period closing balances as input* (ADR 0001 revised), produces byte-identical `LedgerEntry` values.
- **Golden-file test:** `docs/mockups/statement/fixture.json` (Phase 0a) ported in directly as the first golden-file case.
- **Data migration:** none.
- **Rollback:** a period is only "live" once explicitly closed; an open period's draft allocations can be discarded and rerun freely. Once closed, rollback is "post an adjusting entry in the next period," per ADR 0001 — never a destructive rollback of closed data.

### Epic 2.3 — Period-close worker (ADR 0003)
- Story: `PublishingTracker.Royalty.Worker` deployed as an Azure Container Apps Job, triggered on-demand by an admin closing a period.
- *AC:* a period-close request from `PublishingTracker.Api` reliably reaches the worker, runs to completion or fails loudly with a retryable job record, and never leaves a period half-closed.
- **Data migration:** none (new deployable).
- **Rollback:** disable the trigger path; no destructive infra change.

---

## Phase 3 — Statements (PDF/CSV) + payment tracking

**Goal:** Dalenii's rights holders can receive a real, trustworthy statement.

### Epic 3.1 — Statement generation
- Stories: per-rights-holder-per-period statement (opening balance, earnings by work/format/channel, advance recoupment, reserves, adjustments, closing balance, payable amount); PDF + CSV export; statement references its `CalculationTrace` entries so every figure is explainable.
- **Data migration:** none.
- **Rollback:** statements are generated from already-closed, immutable ledger data — regenerating a statement is always safe and idempotent; no rollback concept needed beyond "regenerate."

### Epic 3.2 — Payment tracking
- Story: admin marks a statement as paid with a reference (no in-app money movement, per brief §4.5).
- *AC:* `Payment` record linked to `Statement`; audit log entry for who marked it paid and when.
- **Data migration:** none.
- **Rollback:** trivial (status field update).

### Epic 3.3 — Retire `Sale`'s write path; move dashboard reporting to `RevenueEvent`/`LedgerEntry` (Addendum 1.B.4)
- **Story:** As a publisher admin, the existing dashboard (`GetSalesSummaryQuery`, `GetBookPerformanceQuery`, `GetDashboardDataQueryHandler`) reads from `RevenueEvent`/`LedgerEntry` instead of `Sale`, so it can never disagree with a published statement again.
  - *AC:* dashboard figures for a closed period match the corresponding statement totals exactly; the existing dashboard-handler tests (added in Phase 0's Epic 0.1) are ported to assert against the new data source and still pass.
- **Story:** As the system, new imports stop writing to `Sale` once the dashboard no longer reads it.
  - *AC:* `Sale`'s write path (`ImportCsvCommandHandler`) is removed or disabled; historical `Sale` rows are left in place for audit, not deleted.
- **Data migration:** none required going forward (new imports go to `RevenueEvent` only, already true since Phase 1); no backfill of historical `Sale` rows into `RevenueEvent` planned — the two stay as separate historical records for data created before this phase, only new data is unified.
- **Rollback:** if the dashboard rewrite has a defect, the old `Sale`-reading queries can be restored temporarily while `Sale`'s write path is paused but not yet removed — sequence the write-path removal *after* the dashboard rewrite is verified in production, not simultaneously.

---

## Phase 4 — Multi-tenancy hardening + rights-holder portal

**Goal:** the platform is safe to onboard a second real tenant beyond Dalenii, and rights holders can self-serve their own statements.

### Epic 4.1 — Multi-tenancy hardening
- Stories: tenant-isolation property-based tests across every endpoint (extending the Phase 1.1 integration test to a systematic sweep); per-tenant rate limiting/quota if needed; **apply the `TenantId` filter to the Agent/MCP/RAG track's own Catalogue read paths and add a dedicated cross-tenant isolation test for them (decided, Addendum 1.C.1 — no longer an open question)**.
- **Gate (Addendum 1.D):** the CI/CD deploy pipeline gap noted in [01-current-state.md §5](01-current-state.md) **must** be closed in this phase, no later — manual deployment was accepted for the Dalenii pilot only; onboarding any second tenant requires a working automated deploy pipeline first.
- **Data migration:** none, assuming Phase 1.1's `TenantId` backfill was done correctly.
- **Rollback:** N/A (hardening/tests).

### Epic 4.2 — Rights-holder portal
- Stories: optional `User` account linkage for a `RightsHolder` (new, separate from tenant staff accounts per ADR 0004); read-only statement view scoped to that rights holder only.
- **Data migration:** none — additive linkage.
- **Rollback:** feature-flaggable; portal access can be disabled without affecting the core platform.

---

## Cross-cutting, not tied to one phase

- **Microsoft Entra External ID** is added only when Marketplace listing becomes a real near-term goal (ADR 0005) — not scheduled into a phase above; revisit when that decision is made.
- **Tax/VAT/withholding**: explicitly out of scope per brief §4.5/§9. **Decided (Addendum 1.C.5): no schema placeholder is added — this stays genuinely undecided, not pre-committed to a shape.** Separately and unconditionally, every monetary amount in the model is labelled `Gross` or `Net` via `AmountType` (ADR 0007 revised) — this was decided regardless of the tax question, not as a substitute for it.
