# 01 — Current-State Assessment

**Scope:** `Publishing-Tracker/apps/api/` (.NET solution) plus `apps/ui-react/`, `apps/ui-angular/`, `infra/`, and repo-root docs.
**Method:** direct inspection by the lead agent plus four parallel sub-agent investigations (domain/data, ingestion, hosting/CI/secrets, test run). Facts below are what was verified in the repo as of 2026-12-04, on branch `feature/phase7-sso-federated-login`. Anything not directly verified is marked **(inference)** or listed under Open Questions.

---

## 0. Important context this assessment surfaced

Before the component-by-component facts: this repo is not simply "a sales tracker for an independent publisher" in steady-state production use. Two things changed the frame of this assessment, and the owner has confirmed both (2026-12-04):

1. **"Dalenii Digital" was originally a fictional backstory.** `Docs_gemini/PROJECT_SUMMARY.md` (Aug 2025) shows the app was built as a job-search portfolio piece, and "Dalenii Digital" was an interview talking-point device ("I built this after working with Dalenii Digital…"), not a real customer. **Owner has confirmed Dalenii Digital is now a real/intended relationship** — so for this and later architecture documents, treat Dalenii's requirements as real, not illustrative.
2. **The repo is mid-pivot into a second, unrelated project.** `MCP-Agent-Project-Plan.md` and `docs/Phase-0..7-*.md` describe deliberately repurposing this same catalogue (Book/Edition/Sale) as the data behind an **AI-agent / MCP / RAG skills demo** for job applications — currently on Phase 7 (SSO federated login). This is a live, actively-tested body of work (`PublishingTracker.Agent`, `PublishingTracker.Mcp`, `PublishingTracker.Rag` projects; 219 passing tests), not legacy cruft.
3. **Owner's decision: keep both as separate tracks.** The AI-agent/MCP/RAG portfolio work continues as its own initiative; the royalty platform is a distinct initiative that may reuse the catalogue (Book/Edition/Platform) but should not assume it inherits the Agent/MCP/RAG modules, their test infrastructure, or their phase roadmap. The keep/refactor/replace and target-architecture documents (deliverables 2–3) need to draw this boundary explicitly — e.g. whether Ledger/Royalty Engine code lives in this solution alongside the Agent, or in a separate solution/repo that only references the Catalogue.

---

## 1. Solution and project structure

```
Publishing-Tracker/
├── apps/
│   ├── api/                          .NET solution (PublishingTracker.Api.sln)
│   │   ├── src/
│   │   │   ├── PublishingTracker.Domain          entities, invariants
│   │   │   ├── PublishingTracker.Application     MediatR CQRS handlers
│   │   │   ├── PublishingTracker.Infrastructure  EF Core, CSV import, Postgres
│   │   │   ├── PublishingTracker.Api             ASP.NET Core host, /mcp endpoint
│   │   │   ├── PublishingTracker.Agent           AI agent host (Microsoft.Extensions.AI)
│   │   │   ├── PublishingTracker.Mcp             MCP tool definitions
│   │   │   └── PublishingTracker.Rag             RAG retrieval (pgvector)
│   │   └── tests/
│   │       ├── PublishingTracker.Api.Tests       xUnit (219 tests across all 3 projects)
│   │       ├── PublishingTracker.Agent.Tests     xUnit, scripted agent-loop doubles
│   │       └── PublishingTracker.Evals           3-layer AI eval harness (not plain xUnit)
│   ├── ui-react/      publishing-tracker-ui/      React + Vite (primary UI per README)
│   └── ui-angular/    publishing-tracker-ui-angular/  Angular (alternative UI)
├── infra/bicep/       Azure Bicep (App Service x2, Key Vault, monitoring — no Azure DB)
├── .github/workflows/ 5 CI workflows (build/test only — no deploy step)
└── docs/              Phase-0..7 specs for the Agent/MCP/RAG track + ops guides
```

Also present at repo root but outside this assessment's main scope: `_bmad/`, `_bmad-output/` (the owner's BMAD tooling — relevant as the *delivery method* for this very architecture phase), `Docs_gemini/` (superseded portfolio-era docs), `tools/PublishingTracker.HealthProbe` (a minimal console probe used by Docker healthchecks).

**Target framework:** all projects target **`net10.0`**, centrally via `Directory.Build.props`; package versions centrally pinned via `Directory.Packages.props`. `global.json` pins SDK `10.0.100` with `rollForward: latestFeature`. **The root `README.md` is stale** — it still says ".NET 9 Web API" and "Database: SQL Server / Azure SQL"; both are out of date (now net10.0 / PostgreSQL).

**Key NuGet dependencies by project:**

| Project | Notable packages |
|---|---|
| Domain | `Microsoft.EntityFrameworkCore` (only — EF Core attribute awareness leaks into Domain) |
| Application | `MediatR` 14.2.0, `FluentValidation` 12.1.1 (**referenced but zero `AbstractValidator` classes found — likely dead weight**), `BCrypt.Net-Next` |
| Infrastructure | `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.0, `CsvHelper` 33.1.0, `System.IdentityModel.Tokens.Jwt` 8.16.0 |
| Api | `Microsoft.AspNetCore.Authentication.JwtBearer` + `.OpenIdConnect` (SSO), `ModelContextProtocol.AspNetCore` 1.3.0, `Swashbuckle.AspNetCore` 10.2.3, `EntityFrameworkCore.InMemory` (dev/test fallback) |
| Agent | `Microsoft.Extensions.AI` + `.AI.OpenAI`, `ModelContextProtocol`, `OpenTelemetry.Exporter.OpenTelemetryProtocol` |
| Mcp / Rag | Thin — `ModelContextProtocol`, `Microsoft.Extensions.AI` respectively |
| Tests | `xunit` 2.9.2, `Moq` 4.20.72, `FluentAssertions` 8.6.0 (Api.Tests only), `AutoFixture.Xunit2`, `Microsoft.AspNetCore.Mvc.Testing` |

---

## 2. Domain model as implemented

Style: rich-ish domain entities — private setters, static factory methods (`Entity.Create(...)`) or guarded constructors, invariants enforced via `ArgumentException` (creation) and a custom `InvalidDomainStateException` (illegal state transitions). The Application layer is a thin CQRS orchestration layer (MediatR, one handler per file, 38 handlers total) that loads entities, calls their methods, and persists — **business rules live in the entities, not in handlers**, with two notable exceptions (below).

| Entity | Key fields | Relationships | Business rules enforced in-entity |
|---|---|---|---|
| **Book** | Title, Author, Series, Genre | 1→* Edition, 1→* Sale, belongs to User | Non-empty Title/Author; `VerifyOwnership(userId)`; `AddEdition(...)` factory (Book/Edition modeled as one aggregate) |
| **Edition** | Format enum, ISBN, BasePrice, PageCount, Narrator/Duration (audio) | belongs to Book; 1→* PlatformEditionMetadata, 1→* Sale | `UpdatePricing` rejects negative price; UTC-normalization helper duplicated verbatim from PlatformEditionMetadata (no shared value object) |
| **Sale** | Quantity, UnitPrice, Royalty, Revenue, Currency, ExchangeRate, BaseCurrencyRevenue/Royalty, OrderId | belongs to Book, optional Edition, Platform | **Only a `Create()` factory.** Validates Quantity>0, prices/rates ≥0, ExchangeRate>0, and *computes* Revenue (`royalty×qty`, falling back to `unitPrice×qty`) and both BaseCurrency fields inline — currency-conversion math lives in the domain factory, not a service |
| **Platform** | Name, CommissionRate, IsActive (default false) | 1→* Edition metadata, 1→* Sale | `Create` validates; `Approve()` guards against re-approval |
| **PlatformEditionMetadata** | PlatformProductId, MetadataJson (`jsonb`) | belongs to Edition + Platform | `Publish()`/`Unpublish()` toggles |
| **User** | Email, PasswordHash (nullable — SSO-only), Role | 1→* UserExternalLogin | `Promote()`/`Demote(totalAdminCount)` — "don't demote the last admin" invariant, **but the count is supplied by the caller**, so atomicity/race-safety is an Application-layer responsibility, not verified transactional |
| **UserExternalLogin** | Provider, Issuer, Subject (identity key — explicitly not email), EmailAtLink | belongs to User | unique on (Issuer, Subject) |
| **ImportJob** | Status (string: Queued→Processing→Completed/Cancelled/Failed), counters, ErrorLog | belongs to User | State-transition methods; **`MarkProcessing()` exists but is never called** — jobs go straight Queued→terminal in practice |

Two exceptions to "rules live in entities": `Books/Services/FormatCompletenessRules.cs` (static evaluator for "missing metadata" per format — arguably Domain logic, lives in Application) and `[Auditable]` timestamp-stamping (cross-cutting, lives in Infrastructure's `SaveChanges` override via reflection).

Dead/unused code worth flagging now (affects keep/refactor/replace later): `CurrencySettings` config class appears unused — the code uses the static `CurrencyConstants.DefaultCurrency = "USD"` fallback instead; no DI binding of the `Currency` config section was found feeding `ICurrencyConverterService`. `Platform.CommissionRate` is stored and copied onto `Sale.PlatformCommissionRate` but no test or code path was found that actually *applies* it to compute royalty — it may be vestigial.

---

## 3. Data storage

- **DbContext:** `PublishingTrackerDbContext` (Infrastructure), implements `IApplicationDbContext` and `IRagChunkStore`. Global EF query filters scope Book/Edition/PlatformEditionMetadata/ImportJob/Sale/RagDocumentChunk to `CurrentUserId` for tenant isolation — **noted by the project's own plan doc as defense-in-depth only**, since filters bypass when `CurrentUserId` is null (background services) and don't cover Edition/PlatformEditionMetadata by direct query.
- **Provider:** **PostgreSQL** (Npgsql), production target is external **Neon** managed Postgres (not an Azure-provisioned DB) — confirmed via Bicep's `NeonConnection` Key Vault secret and `appsettings.json` keys. Agent project falls back to `EntityFrameworkCore.InMemory` when no connection string is set. `pgvector` is used natively for RAG when on Postgres (`<=>` operator), with an in-memory cosine-distance fallback otherwise.
- **Migrations:** only 3, all Postgres-flavored — schema was squashed when the project migrated off SQL Server to Neon Postgres:
  1. `InitialPostgres` — Platforms, Users, Books, ImportJobs, Editions, PlatformEditionMetadata, Sales
  2. `AddRagDocumentChunks` — pgvector extension + `RagDocumentChunks`
  3. `AddUserExternalLogins` — nullable `PasswordHash`, `UserExternalLogins` (the Phase 7 SSO migration)
- **9 tables total.** No raw-file/blob/statement-archive table exists.
- **Import persistence has no raw-file retention at all.** Uploaded CSVs land in a local `temp_uploads/` folder, are streamed row-by-row directly into normalized `Book`/`Platform`/`Sale` rows (auto-creating missing Book/Platform rows), batch-saved every 100 rows, and the **source file is deleted after processing regardless of success or failure**. `ImportJob` persists only metadata/counters/error text — never file bytes or a blob reference. This is a direct conflict with the target brief's requirement to keep the raw uploaded file unchanged and linked to parsed results (§4.2) — treat as a hard gap, not a minor one.

---

## 4. Import and ingestion pipeline

**No platform-specific parsers exist.** There is no KDP, Amazon, or Draft2Digital-specific code anywhere in the solution. The entire pipeline is **one generic, user-column-mapped CSV importer**:

- `CsvReaderService` (Infrastructure) wraps **CsvHelper** permissively (`MissingFieldFound/HeaderValidated = null`) over columns the *user names at upload time* via `ColumnMappingDto` (BookTitle, Platform, SaleDate, Quantity, UnitPrice, Royalty, Revenue, Currency, OrderId, DefaultCurrency). "Platform" is a free-text column value, not a parser selector — there is no per-source/format versioning of any kind.
- The **preview step hand-rolls its own CSV split** (`line.Split(',', ...)`) rather than reusing CsvHelper, so quoted fields with embedded commas mis-parse at preview time even though the real import later handles them correctly — an inconsistency worth fixing regardless of the royalty-platform pivot.
- **No Excel/XLSX support** despite royalty statements commonly arriving as .xlsx.
- **Idempotency is weak:** dedup is an application-level `Sales.Where(OrderId == x && BookId == y)` check-then-insert with **no unique DB constraint** on `OrderId` — a race condition under concurrent imports, and **silently absent entirely** when a source's column mapping omits OrderId (re-importing then duplicates every row).
- **No review queue.** Unmatched book titles auto-create a new `Book` with placeholder author `"Unknown Author"`; unmatched platform names auto-create a `Platform` with 0% commission. There's no mechanism to flag-and-fix; a bad row is just counted in `ErrorLog`.
- Partial-success commits: rows save every 100 records with no transactional boundary around the whole job, so a mid-stream failure leaves partial `Sale` rows already committed.
- Dead plumbing: `ImportBackgroundService` raises `.NET` events (`ProgressChanged`/`ImportCompleted`) with **no subscribers registered anywhere** — real-time feedback is just a completion email plus client polling of `GET /api/import/status/{jobId}`.
- `test_data/challenging_sales_data.csv` is a 9-row synthetic fixture for the generic mapper (multi-currency, one quoted-comma title) — it does **not** resemble a real KDP/D2D statement export; no real sample statements exist in the repo yet (the target brief asks the owner to supply anonymised samples under `samples/statements/<source>/` — none exist today).

---

## 5. Hosting and deployment

- **Azure (Bicep, `infra/bicep/`):** Key Vault (RBAC mode, purge protection), Log Analytics + App Insights, App Service Plan (B1) with **two** Web Apps (`apiWebApp`, `agentWebApp`), each with a SystemAssigned managed identity granted **Key Vault Secrets User**, config wired via `@Microsoft.KeyVault(...)` references. One metric alert (API 5xx). `modules/identity.bicep` and `modules/rbac.bicep` exist but are **unreferenced/dead** in `main.bicep`. **The database is not an Azure resource** — it's external Neon Postgres, injected as a Key Vault secret. Dev vs. prod parameter files differ only in naming suffixes, not topology or SKU.
- **CI/CD (`.github/workflows/`):** 5 workflows — `api.yml` (build/test incl. an opt-in live-LLM-eval job), `infra.yml` (Bicep validate + what-if + manual environment-gated deploy of *infrastructure only*), `monorepo.yml`, `ui-react.yml`, `ui-angular.yml` (build/lint/test the two frontends). **No workflow deploys application code or container images to the provisioned App Services, and no workflow deploys either frontend anywhere** — CI builds and tests everything; nothing ships it. This is a real gap, not a documentation oversight (no out-of-band deploy script found either).
- **Containers:** Dockerfiles exist for `PublishingTracker.Api` and `PublishingTracker.Agent` only (multi-stage, non-root, chiseled runtime images) plus a `docker-compose.yml`/`docker-compose.secrets.yml` pair (Postgres+pgvector, api, agent, read-only root FS, custom healthcheck probe). **No Dockerfiles for either UI** — frontends have no containerization or hosting target configured anywhere.
- **Secrets — a real 3-tier pattern, mostly complete:** Tier 1 local dev via `dotnet user-secrets`; Tier 2 containers via a custom `AddContainerSecrets()` reading `/run/secrets/*`; Tier 3 Azure via managed identity + Key Vault references. **Gap, explicitly flagged in the project's own ops doc:** SSO provider client secrets (`Sso:Providers:*`) are wired for Tier 1 only — Tier 2 (compose secrets) and Tier 3 (Bicep Key Vault refs) are documented as not-yet-done.

---

## 6. Tests

Ran `dotnet test PublishingTracker.Api.sln --configuration Release` (SDK auto-resolved to 10.0.404 per `global.json`'s roll-forward policy). **Build succeeded, warnings only.**

| Project | Passed | Failed | Total |
|---|---|---|---|
| Agent.Tests | 83 | 0 | 83 |
| Api.Tests | 100 | 0 | 100 |
| Evals | 36 | 3 | 39 |
| **Total** | **219** | **3** | **222** |

The 3 failures are an **environment gap, not a code defect**: they require a live Postgres+pgvector instance (`TEST_POSTGRES_CONNECTION`) that wasn't running locally; the project's own eval-strategy doc designs this to hard-fail rather than silently skip. (Note: that same doc's header text, "39 passing out of 186 total," is stale against the 222 actually on disk — a minor doc-sync gap, not a test problem.)

**Style:** Moq for narrow collaborators; `WebApplicationFactory`-based integration tests (`TestWebAppFactory`) against EF Core InMemory by default, real Npgsql only when `TEST_POSTGRES_CONNECTION` is set; hand-rolled deterministic doubles (`ScriptedChatClient`, `StubToolProvider`) for the agent loop rather than mocks; tests organized partly by project phase (`Phase0…Phase7*Tests.cs`), matching the `docs/Phase-N-*.md` specs.

**Coverage, relevant to this review:**
- Strong: SSO/auth (`Phase7SsoTests.cs` — collision/linking, one-time code redemption, replay protection), import upload/process/poll flow incl. a path-traversal security test, agent orchestration/RAG (budget limits, structured errors, prompt-injection defenses), multi-tenant isolation.
- **Gap that matters directly for a royalty platform: no dedicated unit tests for `Sale.Create`'s actual money math.** The royalty-vs-unit-price revenue branch, currency conversion, and the negative-value guards are exercised by exactly one incidental assertion inside an import integration test (and only the "no royalty" branch). No `SaleTests.cs` exists.
- **Gap:** no tests at all for the sales/reporting query handlers (`GetSalesSummaryQuery`, `GetBookPerformanceQuery`, `GetDashboardDataQueryHandler`) — year-over-year growth math and revenue aggregation are entirely unverified.
- The most realistic integration coverage (Layer 2 pgvector/tenant evals) only runs with Postgres up — a plain `dotnet test` run (as done here) silently gets 219/222 green without that signal unless the reader also stands up the compose stack.

---

## 7. Strengths worth keeping

- **Domain-driven invariants in entities** (guard clauses, static factories, explicit state machines) — a solid foundation for the ledger/royalty engine's correctness requirements; this pattern should extend naturally.
- **Multi-tenant query-filter pattern already exists** and is explicitly documented by the team itself as defense-in-depth-only (not a false sense of security) — a mature, self-aware starting point for §4.6's tenancy requirement.
- **3-tier secrets handling** (User Secrets → container `/run/secrets` → Key Vault/managed identity) is a genuinely good, mostly-complete pattern to reuse as-is for the new platform's config.
- **CQRS/MediatR + thin Application layer** separates orchestration from domain logic cleanly, which maps well onto the brief's "modular monolith with clear module boundaries" preference.
- **Test culture is real**, not cosmetic — 219 passing tests, deterministic doubles for the hardest-to-test part (the AI agent loop), and a documented 3-layer eval strategy. The gaps found (Sale math, reporting handlers) are narrow and specific, not systemic.
- **SSO/federated login (Phase 7) is solid and could be reused as-is** for the royalty platform's identity story if the two tracks end up sharing a User model — a decision deliverable 2 should make explicitly rather than by default.

## 8. Technical debt / constraints that would block the target state

- **No raw-file retention anywhere in ingestion** — directly conflicts with §4.2's "keep the raw uploaded file unchanged, linked to parsed results." This is a from-scratch build, not a refactor.
- **No per-source/versioned parsers** — the generic CSV mapper is a reasonable MVP shim but doesn't satisfy "parsers must be versioned per source and format" (§4.2); real KDP/D2D parsing is unbuilt, and no real sample statements exist yet to build against.
- **Weak idempotency** (no unique constraint, optional OrderId) is a correctness risk that must be fixed before any real royalty money depends on import results.
- **No ledger/immutability concept exists at all** — `Sale` rows are directly mutable EF entities with no period-close, no append-only design, no adjustment-entry pattern. This is the biggest build, not a refactor, and the ADR on ledger design should be written before any schema work starts.
- **Agreements/contracts, escalators, advances, splits, reserves — none exist.** `Platform.CommissionRate` is the only contract-shaped concept in the current model, and it isn't even confirmed to be applied anywhere.
- **No deployment pipeline for application code** — infra provisioning and app deployment are two different unsolved problems; the royalty platform can't go live on Azure App Service via this repo's current CI as-is.
- **CI/CD, Bicep, and docs are coupled to the Agent/MCP/RAG track's own app names** (`apiWebApp`, `agentWebApp`) and its own GitHub Actions jobs (live-eval, pgvector service container). If the royalty platform is to share this repo's infra, deliverable 2 needs to decide how a third (or replacement) workload is added without entangling the two tracks' deploy/test gates.
- **Dead/vestigial code** (`FluentValidation` unused, `CurrencySettings` unused, `MarkProcessing()` unused, orphaned Bicep modules) — low risk individually, but worth cleaning up during the Phase 0 "safety net" rather than carrying it forward.

---

## 9. Open questions (to carry into `05-risks-and-open-questions.md`)

1. Does the royalty platform live **in this same solution** (new projects alongside Domain/Application/Infrastructure, sharing User/tenancy) or in a **separate solution/repo** that only reuses the Catalogue schema/concepts? The owner's "keep both as separate tracks" decision settles that the *Agent/MCP/RAG track* stays independent, but not yet where the *royalty* code physically lives.
2. Is the existing `User`/tenancy model (currently single-tenant-per-row via `UserId` FKs + query filters, built for the Agent/MCP demo's "one user owns their books" shape) adequate as the base for true multi-tenant publisher accounts, or does it need to become a first-class `Tenant`/`Publisher` entity above `User`? This is a target-architecture decision (deliverable 2), not answered here.
3. Should SSO (Phase 7) be shared between the two tracks, or does the royalty platform need its own identity boundary (e.g. for a future rights-holder portal with different trust requirements)?
4. No real KDP/Draft2Digital sample statements exist in the repo — needed before parser design, per the brief's own instruction to the owner (`samples/statements/<source>/`).
5. `Platform.CommissionRate`'s real intended use is unclear — confirm with the owner whether it was meant to drive royalty math already, or is genuinely unused/leftover.
