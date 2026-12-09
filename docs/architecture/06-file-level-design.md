# Royalty Platform — File-Level Design (R-Phase 0 through R-Phase 3)

Maps the target architecture (`docs/architecture/02-target-architecture.md`) onto exact file paths, following this repo's existing conventions (CQRS/MediatR feature folders in `Application`, DDD entities in `Domain`, EF configs/migrations in `Infrastructure`, minimal-API endpoint files in `Api`). No code in this document — file paths and what each one is for, only.

All paths are relative to `Publishing-Tracker/apps/api/` unless marked otherwise.

---

## R-Phase 0 — Safety net (existing code only; no new royalty entities)

**Modify:**
- `tests/PublishingTracker.Api.Tests/SaleTests.cs` — already exists (unmerged, on `feature/phase0-royalty-safety-net`).

**New:**
- `tests/PublishingTracker.Api.Tests/SalesSummaryQueryTests.cs` — tests `GetSalesSummaryQuery` handler.
- `tests/PublishingTracker.Api.Tests/BookPerformanceQueryTests.cs` — tests `GetBookPerformanceQuery` handler.
- `tests/PublishingTracker.Api.Tests/DashboardDataQueryTests.cs` — tests `GetDashboardDataQueryHandler`.
- `src/PublishingTracker.Domain/Entities/RawStatementFile.cs` — new entity: raw uploaded file metadata + content hash.
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/RawStatementFileConfiguration.cs`
- `src/PublishingTracker.Infrastructure/Services/BlobStorageService.cs` + `src/PublishingTracker.Application/Common/Interfaces/IBlobStorageService.cs` — raw-file retention (Epic 0.2).
- `src/PublishingTracker.Infrastructure/Migrations/<timestamp>_AddRawStatementFile.cs` (+ `.Designer.cs`)
- `docs/Deployment-Runbook.md` and `docs/Release-Checklist-Template.md` (Epic 0.3) — not code, but named deliverables.

**Modify (wiring):**
- `src/PublishingTracker.Application/Common/Interfaces/IApplicationDbContext.cs` — add `DbSet<RawStatementFile> RawStatementFiles`.
- `src/PublishingTracker.Infrastructure/Persistence/PublishingTrackerDbContext.cs` — add the `DbSet`.
- `src/PublishingTracker.Infrastructure/DependencyInjection.cs` — register `IBlobStorageService`.
- `src/PublishingTracker.Application/Import/Commands/*` (existing CSV import command) — call retention write before parse.

---

## R-Phase 1 — Tenancy + Catalogue extension + versioned ingestion

> **Addendum — actual files delivered (2026-12-06, `feature/phase1-tenancy-foundation`):** the tenancy sub-section below is the plan; what actually shipped was narrower — see [R-Phase-1-Tenancy-Foundation.md](../R-Phase-1-Tenancy-Foundation.md). Differences: `Edition.cs`/`Platform.cs`/`PlatformEditionMetadata.cs` were **not** modified to add `TenantId` (filtering goes via `Book.TenantId` instead); `ImportJob.cs` gained `TenantId` instead (not listed below); `User.cs` got `TenantId` only, no role; the test file is `TenancyIsolationTests.cs`, not `TenantIsolationTests.cs`; `CatalogueMcpTools.cs` and `CatalogueTenantScopingTests.cs` were **not touched** — the Agent/MCP track's Catalogue reads remain `UserId`-scoped, not yet tenant-scoped.
>
> **Addendum 2 (2026-12-07):** `Edition.cs` and `PlatformEditionMetadata.cs` now do have their own `TenantId` (migration `CompleteTenancyFoundation`) — closing that part of the gap above, though stamped automatically at construction rather than via a separate call. `User.cs` now also has `TenantRole`. `Platform.cs` remains untouched, deliberately (open product question, see ADR 0004). `CatalogueMcpTools.cs`/`CatalogueTenantScopingTests.cs` are still untouched.

### Tenancy (ADR 0004)

**New:**
- `src/PublishingTracker.Domain/Entities/Tenant.cs`

**Modify:**
- `src/PublishingTracker.Domain/Entities/Book.cs` — add `TenantId`.
- `src/PublishingTracker.Domain/Entities/Edition.cs`, `Platform.cs`, `PlatformEditionMetadata.cs`, `User.cs` — add `TenantId`.
- `src/PublishingTracker.Infrastructure/Persistence/PublishingTrackerDbContext.cs` — add `DbSet<Tenant>`; rescope every global query filter from `UserId` to `TenantId`, including `Edition`/`PlatformEditionMetadata` (the existing gap noted in `01-current-state.md`).
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/BookConfiguration.cs`, `EditionConfiguration.cs`, `PlatformEditionMetadataConfiguration.cs` — add `TenantId` FK/index.
- `src/PublishingTracker.Infrastructure/Migrations/<timestamp>_AddTenancy.cs` — backfill migration (one `Tenant` per existing distinct `UserId`).
- `src/PublishingTracker.Mcp/Tools/CatalogueMcpTools.cs` — tenant-scope the Agent track's reads (decision #3).

**New (tests):**
- `tests/PublishingTracker.Api.Tests/TenantIsolationTests.cs` — the required cross-tenant isolation test.
- `tests/PublishingTracker.Agent.Tests/CatalogueTenantScopingTests.cs` — same, for the Agent track's reads.

### Catalogue extension (Contributors)

**New:**
- `src/PublishingTracker.Domain/Entities/Contributor.cs`
- `src/PublishingTracker.Domain/Entities/BookContributor.cs` (role enum: Author/CoAuthor/Translator/Illustrator/Narrator)
- `src/PublishingTracker.Application/Contributors/Commands/AddContributorCommand.cs`
- `src/PublishingTracker.Application/Contributors/Queries/GetContributorsForBookQuery.cs`
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/ContributorConfiguration.cs`, `BookContributorConfiguration.cs`
- `src/PublishingTracker.Api/Endpoints/ContributorEndpoints.cs`

**Modify:**
- `src/PublishingTracker.Domain/Entities/Book.cs` — keep existing `Author` free-text field; add navigation to `BookContributor`.
- `src/PublishingTracker.Infrastructure/Persistence/PublishingTrackerDbContext.cs` — add `DbSet<Contributor>`, `DbSet<BookContributor>`.
- `src/PublishingTracker.Api/Program.cs` — map `ContributorEndpoints`.

### Versioned ingestion pipeline (ADR 0006)

> **Addendum (2026-12-08):** delivered (Epics 1.3a-h) at different paths than sketched below, and with a narrower `RevenueEvent` than planned — see [04-migration-plan.md](04-migration-plan.md) Epic 1.3 addenda and [05-risks-and-open-questions.md](05-risks-and-open-questions.md) for the schema gap. Actual paths: `Domain/Entities/RevenueEvent.cs` and `MatchReviewQueueItem.cs` (not `MatchReviewQueue.cs`); parsers at `Infrastructure/Services/Statements/` (not `.../StatementParsing/`); commands/queries at `Application/Import/Commands/` (`CreateStatementImportJobCommand`, `ProcessStatementImportCommand`) and `Application/MatchReview/` (`ResolveMatchReviewQueueItemCommand`, `DismissMatchReviewQueueItemCommand`, `GetMatchReviewQueueQuery`) rather than a single `Application/Ingestion/` folder; endpoints added to the existing `ImportEndpoints.cs`/`BookEndpoints.cs` plus a new `MatchReviewEndpoints.cs`, not one `IngestionEndpoints.cs`. The `apps/ui-react` `MatchReviewQueuePage` listed below is **not built** - the API exists, the page doesn't.

**New (as originally planned; see addendum above for what actually shipped):**
- `src/PublishingTracker.Domain/Entities/RevenueEvent.cs` — fields per `02-target-architecture.md` §4 (UnitsSold/Returned/Free, FxRateApplied, FxSource, AmountType, SourceImportJobId).
- `src/PublishingTracker.Domain/Entities/MatchReviewQueue.cs`
- `src/PublishingTracker.Application/Common/Interfaces/IStatementParser.cs` — parser contract.
- `src/PublishingTracker.Infrastructure/Services/StatementParsing/StatementParserRegistry.cs` — keyed on `(Source, FormatVersion)`.
- `src/PublishingTracker.Infrastructure/Services/StatementParsing/KdpParserV1.cs`
- `src/PublishingTracker.Infrastructure/Services/StatementParsing/D2DParserV1.cs`
- `src/PublishingTracker.Application/Ingestion/Commands/ImportStatementFileCommand.cs` (replaces/extends the current generic CSV import path for KDP/D2D specifically; existing generic mapper at `src/PublishingTracker.Application/Import/Commands/*` stays for other sources per decision)
- `src/PublishingTracker.Application/Ingestion/Commands/ResolveMatchReviewItemCommand.cs`
- `src/PublishingTracker.Application/Ingestion/Queries/GetMatchReviewQueueQuery.cs`
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/RevenueEventConfiguration.cs`, `MatchReviewQueueConfiguration.cs`
- `src/PublishingTracker.Infrastructure/Migrations/<timestamp>_AddIngestionTables.cs`
- `src/PublishingTracker.Api/Endpoints/IngestionEndpoints.cs` (upload, match-review list/resolve)
- `apps/ui-react/publishing-tracker-ui/src/pages/MatchReviewQueuePage.tsx` (+ `.css`, `__tests__/MatchReviewQueuePage.test.tsx`) — per decision 7, `ui-angular` is frozen; this is React-only.

**Modify:**
- `src/PublishingTracker.Infrastructure/Persistence/PublishingTrackerDbContext.cs` — add `DbSet<RevenueEvent>`, `DbSet<MatchReviewQueue>`.
- `src/PublishingTracker.Infrastructure/DependencyInjection.cs` — register `StatementParserRegistry`, `KdpParserV1`, `D2DParserV1`.
- `src/PublishingTracker.Api/Program.cs` — map `IngestionEndpoints`.
- `apps/ui-react/publishing-tracker-ui/src/App.tsx` — add route for the match-review page.

**New (tests):**
- `tests/PublishingTracker.Api.Tests/KdpParserV1Tests.cs`, `D2DParserV1Tests.cs` — golden-file tests against `samples/statements/kdp/` and `samples/statements/d2d/` (owner-supplied, blocking dependency per the migration plan).
- `tests/PublishingTracker.Api.Tests/IngestionIdempotencyTests.cs` — duplicate-file and overlapping-period cases.

**New (folder, not code):**
- `samples/statements/kdp/` and `samples/statements/d2d/` — anonymised real sample statements (owner-supplied input, not generated).

---

## R-Phase 2 — Agreements + royalty engine + period close

### Agreements module

**New:**
- `src/PublishingTracker.Domain/Entities/RightsHolder.cs`
- `src/PublishingTracker.Domain/Entities/Agreement.cs`
- `src/PublishingTracker.Domain/Entities/AgreementVersion.cs`
- `src/PublishingTracker.Domain/Entities/RateRule.cs`
- `src/PublishingTracker.Domain/Entities/Split.cs`
- `src/PublishingTracker.Domain/Entities/Advance.cs` — `BookId` nullable (decision #14, cross-collateralization).
- `src/PublishingTracker.Application/Agreements/Commands/CreateAgreementCommand.cs`, `CreateAgreementVersionCommand.cs`, `CreateAdvanceCommand.cs`
- `src/PublishingTracker.Application/Agreements/Queries/GetAgreementForRightsHolderQuery.cs`
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/RightsHolderConfiguration.cs`, `AgreementConfiguration.cs`, `AgreementVersionConfiguration.cs`, `RateRuleConfiguration.cs`, `SplitConfiguration.cs`, `AdvanceConfiguration.cs`
- `src/PublishingTracker.Infrastructure/Migrations/<timestamp>_AddAgreements.cs`
- `src/PublishingTracker.Api/Endpoints/AgreementEndpoints.cs`
- `apps/ui-react/publishing-tracker-ui/src/pages/AgreementTermsCapturePage.tsx` (+ `.css`, test) — the agreement-terms-capture form (no formal agreements exist yet — decision #4).

### Ledger / Royalty Engine module

**New:**
- `src/PublishingTracker.Domain/Entities/LedgerEntry.cs` — grain: one row per (RightsHolder-or-Publisher, Book, Format, Channel, Period); `AdjustsLedgerEntryId` nullable self-ref.
- `src/PublishingTracker.Domain/Entities/Period.cs`
- `src/PublishingTracker.Domain/Entities/RightsHolderPeriodBalance.cs`
- `src/PublishingTracker.Domain/Entities/CalculationTrace.cs`
- `src/PublishingTracker.Application/Ledger/RoyaltyEngine.cs` — the rounding/allocation logic itself (round-once-per-statement-line, publisher-residual-floor rule, ADR 0007).
- `src/PublishingTracker.Application/Ledger/Commands/ClosePeriodCommand.cs` — reads prior period's balances, writes new ones (ADR 0001).
- `src/PublishingTracker.Application/Ledger/Commands/PostAdjustmentCommand.cs`
- `src/PublishingTracker.Application/Ledger/Queries/GetLedgerEntriesForPeriodQuery.cs`
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/LedgerEntryConfiguration.cs`, `PeriodConfiguration.cs`, `RightsHolderPeriodBalanceConfiguration.cs`, `CalculationTraceConfiguration.cs`
- `src/PublishingTracker.Infrastructure/Migrations/<timestamp>_AddLedger.cs`
- `src/PublishingTracker.Api/Endpoints/LedgerEndpoints.cs` (period-close trigger, ledger query)

**New (tests — the ones the ADRs require explicitly):**
- `tests/PublishingTracker.Api.Tests/RoyaltyEngineRoundingTests.cs` — property-based + the publisher-residual-floor edge case specifically.
- `tests/PublishingTracker.Api.Tests/PeriodCloseSequentialDependencyTests.cs` — "close N wrong, correct via adjustment in N+1" recovery path.
- `tests/PublishingTracker.Api.Tests/RoyaltyEngineGoldenFileTests.cs` — ports `docs/mockups/statement/fixture.json` as the first golden-file case (per the mock-up's own design intent).

### Royalty.Worker (new project — Azure Container Apps Job)

**New project:**
- `src/PublishingTracker.Royalty.Worker/PublishingTracker.Royalty.Worker.csproj`
- `src/PublishingTracker.Royalty.Worker/Program.cs`
- `src/PublishingTracker.Royalty.Worker/PeriodCloseJob.cs`
- `src/PublishingTracker.Royalty.Worker/StatementPdfGenerator.cs`
- `tests/PublishingTracker.Royalty.Worker.Tests/PublishingTracker.Royalty.Worker.Tests.csproj`
- `tests/PublishingTracker.Royalty.Worker.Tests/PeriodCloseJobTests.cs`

**Modify:**
- `apps/api/PublishingTracker.Api.sln` — add both new projects (same pattern as `PublishingTracker.Agent`/`PublishingTracker.Agent.Tests`).
- `apps/api/Directory.Packages.props` — any new package versions the worker needs (PDF generation library, etc.).

### Statements module

**New:**
- `src/PublishingTracker.Domain/Entities/Statement.cs` — `Status` (`Draft`|`Approved`|`Issued`, decision #15).
- `src/PublishingTracker.Domain/Entities/StatementLine.cs`
- `src/PublishingTracker.Domain/Entities/Payment.cs` — `Status` (`Earned`|`HeldBelowThreshold`|`ApprovedForPayout`|`Paid`), `PaidOn`, `PaymentReference`.
- `src/PublishingTracker.Application/Statements/Commands/GenerateStatementCommand.cs`, `ApproveStatementCommand.cs`, `RecordPaymentCommand.cs`
- `src/PublishingTracker.Application/Statements/Queries/GetStatementForRightsHolderQuery.cs`
- `src/PublishingTracker.Infrastructure/Persistence/Configurations/StatementConfiguration.cs`, `StatementLineConfiguration.cs`, `PaymentConfiguration.cs`
- `src/PublishingTracker.Infrastructure/Migrations/<timestamp>_AddStatements.cs`
- `src/PublishingTracker.Api/Endpoints/StatementEndpoints.cs`
- `apps/ui-react/publishing-tracker-ui/src/pages/StatementPage.tsx` (+ `.css`, test) — payee-facing statement view, modeled on `docs/mockups/statement/statement-payee.html`.
- `apps/ui-react/publishing-tracker-ui/src/pages/LedgerReconciliationPage.tsx` (+ `.css`, test) — internal view, modeled on `statement-ledger.html`; admin/staff role only.

**Modify (wiring, applies to the whole of R-Phase 2):**
- `src/PublishingTracker.Application/Common/Interfaces/IApplicationDbContext.cs` — add every new `DbSet<T>` above.
- `src/PublishingTracker.Infrastructure/Persistence/PublishingTrackerDbContext.cs` — same, plus schema separation (`agreements`/`ledger`/`statements` per the target architecture's schema-separated Postgres design).
- `src/PublishingTracker.Infrastructure/DependencyInjection.cs` — register `RoyaltyEngine`.
- `src/PublishingTracker.Api/Program.cs` — map `AgreementEndpoints`, `LedgerEndpoints`, `StatementEndpoints`.
- `apps/ui-react/publishing-tracker-ui/src/App.tsx` — routes for the four new pages.
- `apps/ui-react/publishing-tracker-ui/src/ports/index.ts`, `src/types/*.ts` — new DTOs/ports for Agreements/Ledger/Statements.

### Infra (Bicep)

**New:**
- `Publishing-Tracker/infra/bicep/modules/containerappsjob.bicep` — the Royalty.Worker job.
- `Publishing-Tracker/infra/bicep/modules/blobstorage.bicep` — raw statement files + generated PDFs (EU-region, decision #9).

**Modify:**
- `Publishing-Tracker/infra/bicep/main.bicep` — wire in the two new modules.

---

## R-Phase 3 — Retire `Sale`'s write path

**Modify:**
- `src/PublishingTracker.Application/Sales/Commands/*` — stop writing new `Sale` rows; existing rows remain readable.
- `src/PublishingTracker.Application/Dashboard/Queries/*`, `src/PublishingTracker.Application/Sales/Queries/*` — repoint reads from `Sale` to `RevenueEvent`/`LedgerEntry`.
- `tests/PublishingTracker.Api.Tests/SaleTests.cs` — becomes a pure regression guard on the now-frozen entity, not a spec for active code.

**New:**
- `tests/PublishingTracker.Api.Tests/DashboardOnLedgerParityTests.cs` — proves the dashboard's new `RevenueEvent`/`LedgerEntry`-backed figures match what the old `Sale`-backed figures would have shown, for the cutover window.

---

## Not proposed as new files (explicitly out of scope, per existing decisions)

- No tax/VAT entity or field (decision #6, stays undecided).
- No changes under `apps/ui-angular/` (decision #7, frozen).
- No `PublishingTracker.Agent`/`Mcp`/`Rag` project changes beyond the one tenant-scoping edit already listed under R-Phase 1 — those are a separate track (A-Phase), not touched by this design.
- No change to `Sale.cs` itself in R-Phase 1–2 — only its write path, in R-Phase 3.
