# 02 — Target Architecture

Builds on [01-current-state.md](01-current-state.md). Decisions confirmed by the owner (2026-12-04): Dalenii Digital is a real tenant; the royalty platform is built as **new projects inside the existing `PublishingTracker.Api.sln`**, sharing the Catalogue and tenancy model directly with the existing Agent/MCP/RAG track, which continues as its own independent initiative in the same repo.

---

## 1. System context (C4 — Level 1)

```mermaid
C4Context
title Publishing Tracker — System Context (target state)

Person(admin, "Publisher Admin/Staff", "Dalenii Digital and other small presses")
Person(holder, "Rights Holder", "Author/translator — read-only portal (Phase 4)")

System(platform, "PublishingTracker Royalty Platform", "Imports statements, applies agreements, allocates & pays royalties")
System_Ext(kdp, "Amazon KDP", "Statement exports")
System_Ext(d2d, "Draft2Digital", "Statement exports")
System_Ext(otherChannels, "Apple/Kobo/Google/Ingram/Direct", "Later sources")
System_Ext(entra, "Microsoft Entra External ID", "Identity / future Marketplace SaaS")
System_Ext(email, "Email provider", "Statement-ready / import notifications")

Rel(admin, platform, "Uploads statements, manages agreements, closes periods, reviews statements")
Rel(holder, platform, "Views own statements (read-only)")
Rel(platform, kdp, "Statement files, manually uploaded")
Rel(platform, d2d, "Statement files, manually uploaded")
Rel(platform, otherChannels, "Future sources")
Rel(platform, entra, "OIDC authentication")
Rel(platform, email, "Notifications")
```

No direct API integration with KDP/D2D exists or is planned for MVP — statements are manually exported by the publisher and uploaded. This matches the current import UX and avoids building against unstable scraping/unofficial APIs.

---

## 2. Containers (C4 — Level 2)

```mermaid
C4Container
title Publishing Tracker — Containers (target state)

Person(admin, "Publisher Admin/Staff")

Container_Boundary(sln, "PublishingTracker.Api.sln (one .NET solution)") {
  Container(api, "PublishingTracker.Api", "ASP.NET Core", "HTTP API: Catalogue, Ingestion, Agreements, Statements endpoints. Hosts existing /mcp endpoint.")
  Container(worker, "PublishingTracker.Royalty.Worker", "Azure Container Apps Job (.NET worker)", "Runs import processing and period-close royalty runs; generates PDF/CSV statements")
  Container(agent, "PublishingTracker.Agent", "ASP.NET Core + Microsoft.Extensions.AI", "Existing AI-agent/MCP/RAG track — independent initiative, unchanged by this work")
  Container(domain, "Domain / Application / Infrastructure", ".NET class libraries", "Shared Catalogue + new Ledger, Agreements, Statements modules")
}

ContainerDb(db, "PostgreSQL (Neon)", "Managed Postgres + pgvector", "Catalogue, Ledger, Agreements, Statements, RAG tables — one database, schema-separated")
Container(blob, "Blob Storage", "Azure Storage / S3-compatible", "Raw statement files (new), generated PDFs")
Container(kv, "Key Vault", "Azure Key Vault", "Secrets, managed-identity-scoped")

Rel(admin, api, "HTTPS / JWT")
Rel(api, domain, "in-process")
Rel(api, db, "EF Core")
Rel(api, worker, "enqueues import + period-run jobs")
Rel(worker, db, "EF Core")
Rel(worker, blob, "reads raw files, writes PDFs")
Rel(api, blob, "reads/writes raw files on upload")
Rel(agent, db, "EF Core (Catalogue read + RAG tables only)")
Rel(api, kv, "managed identity")
Rel(worker, kv, "managed identity")
```

**Why one database, schema-separated, rather than a second Postgres instance:** the brief prioritizes low cost for an SME product and the existing Neon instance already has spare capacity at this scale. Schema separation (`catalogue`, `ledger`, `agreements`, `statements`, `rag`) gives logical isolation and lets the Agent track keep reading `catalogue`/`rag` without any coupling to royalty internals, without paying for a second managed Postgres instance. See [ADR: Database](adr/0002-database.md).

**Why a separate worker container, not more code in `PublishingTracker.Api`:** period-close royalty runs and PDF generation must not share fate, memory, or restart cycles with the web process serving live HTTP traffic, and must be independently retryable/auditable. See [ADR: Background Processing](adr/0003-background-processing.md).

---

## 3. Module boundaries and responsibilities

| Module | Owns | Responsibilities | Vocabulary |
|---|---|---|---|
| **Catalogue** | Work (renamed from Book — see note below), Edition, Contributor, Series, Identifiers | Works/editions/contributors, series grouping, identifiers (ISBN/ASIN/platform IDs) | Vertical-specific: ISBN, ASIN, KENP, format names |
| **Ingestion** | RawStatementFile, StatementParser registry, Staged RevenueEvent, MatchReviewQueue | Upload, versioned parsing per source/format, raw-file retention, idempotent import, catalogue matching + review queue | Vertical-specific at the edges (KDP/D2D column shapes); normalizes to neutral RevenueEvent before handing to Ledger |
| **Agreements** | RightsHolder, Agreement, AgreementVersion, RateRule, Split, Advance | Versioned effective-dated agreements, rate rules by format/channel/territory, escalators, advances/recoupment, splits, thresholds | Neutral: rights holder, agreement, rate rule |
| **Ledger / Royalty Engine** | LedgerEntry, Period, CalculationTrace | Period-scoped deterministic allocation, append-only ledger, period close/immutability, adjusting entries, FX handling, rounding policy | Strictly neutral: asset, channel, revenue event, agreement, rights holder — **no ISBN/KDP/KENP references anywhere in this module** |
| **Statements** | Statement, StatementLine, Payment | Per-rights-holder-per-period statements (PDF/CSV), payment-marked tracking | Neutral |
| **Identity/Tenancy** | Tenant, TenantUser (extends existing User/UserExternalLogin) | Multi-tenant isolation, roles, SSO (reuses Phase 7 as-is) | N/A |

**Note on "Work" vs "Book":** the existing `Book` entity is kept, not renamed, for this phase — renaming is pure churn with no architectural benefit and the brief's neutral-vocabulary rule applies to the *Ledger/Agreements/Statements* modules, not retroactively to Catalogue. Catalogue is explicitly allowed to keep publishing vocabulary. `Book` gains a `Contributors` collection (new, for §4.1's role requirement) and a `TenantId`.

Module dependency direction: `Ingestion → Catalogue` (matching), `Ledger → Ingestion` (consumes staged RevenueEvents, never raw files directly), `Ledger → Agreements` (reads active agreement version at run time), `Statements → Ledger` (reads closed-period ledger entries only, never computes). No reverse dependencies. `Agent`/`Rag` modules depend only on `Catalogue` (read) — never on `Ledger`/`Agreements`/`Statements`. **Resolved (Addendum 1.C.1):** the Agent track's Catalogue reads are tenant-scoped using the same `TenantId` filter as every other module — this was an open question in the original draft, now a required, tested change (see ADR 0004 and [04-migration-plan.md](04-migration-plan.md) Phase 4.1).

---

## 4. Core domain model

> **Revised by Addendum 1** following the Phase 0a statement mock-up (`docs/mockups/statement/`), which found five gaps in the diagram below as originally drafted — `RightsHolderPeriodBalance`, `Advance`, the `LedgerEntry` self-reference for adjustments, explicit `CalculationTrace` fields, and `AmountType`/returns fields on `RevenueEvent`. See `docs/mockups/statement/gap-note.md` for the full before/after. **`LEDGER_ENTRY`'s grain also changed**: it is now one row per (RightsHolder-or-Publisher, Book, Format, Channel, Period) — a statement line — not one row per `RevenueEvent` (ADR 0007 revised).

```mermaid
erDiagram
    TENANT ||--o{ BOOK : owns
    TENANT ||--o{ RIGHTS_HOLDER : has
    TENANT ||--o{ TENANT_USER : has

    BOOK ||--o{ EDITION : has
    BOOK ||--o{ BOOK_CONTRIBUTOR : has
    CONTRIBUTOR ||--o{ BOOK_CONTRIBUTOR : "credited via"
    EDITION ||--o{ PLATFORM_EDITION_METADATA : has
    EDITION ||--o{ REVENUE_EVENT : "sold via"
    PLATFORM ||--o{ PLATFORM_EDITION_METADATA : links
    PLATFORM ||--o{ REVENUE_EVENT : channel

    RAW_STATEMENT_FILE ||--o{ IMPORT_JOB : "parsed by"
    IMPORT_JOB ||--o{ REVENUE_EVENT : produces
    REVENUE_EVENT }o--|| MATCH_REVIEW_QUEUE : "unmatched goes to"
    REVENUE_EVENT }o--|| LEDGER_ENTRY : "contributes to (many:one)"

    RIGHTS_HOLDER ||--o{ AGREEMENT : party_to
    BOOK ||--o{ AGREEMENT : covers
    AGREEMENT ||--o{ AGREEMENT_VERSION : "versioned as"
    AGREEMENT_VERSION ||--o{ RATE_RULE : contains
    AGREEMENT_VERSION ||--o{ SPLIT : contains
    RIGHTS_HOLDER ||--o{ ADVANCE : "owes/is owed"
    BOOK ||--o{ ADVANCE : "recoupable against"
    ADVANCE ||--o{ LEDGER_ENTRY : "recouped by (EntryType=AdvanceRecoupment)"

    PERIOD ||--o{ LEDGER_ENTRY : contains
    AGREEMENT_VERSION ||--o{ LEDGER_ENTRY : "rule applied from"
    RIGHTS_HOLDER ||--o{ LEDGER_ENTRY : "credited to (null = publisher)"
    LEDGER_ENTRY ||--|| CALCULATION_TRACE : explains
    LEDGER_ENTRY }o--o| LEDGER_ENTRY : "adjusts (self-ref, nullable)"

    RIGHTS_HOLDER ||--o{ RIGHTS_HOLDER_PERIOD_BALANCE : has
    PERIOD ||--o{ RIGHTS_HOLDER_PERIOD_BALANCE : "opening/closing balance for"

    PERIOD ||--o{ STATEMENT : closes_into
    RIGHTS_HOLDER ||--o{ STATEMENT : receives
    STATEMENT ||--o{ STATEMENT_LINE : contains
    STATEMENT_LINE }o--|| LEDGER_ENTRY : summarizes
    STATEMENT ||--o{ PAYMENT : "tracked by"

    BOOK {
        int Id
        int TenantId
        string Title
        string SeriesName
    }
    REVENUE_EVENT {
        int Id
        int EditionId
        int PlatformId
        date OccurredOn
        string Territory
        decimal UnitsSold
        decimal UnitsReturned
        decimal UnitsFree
        decimal NetReceiptsOriginalCurrency
        string Currency
        decimal FxRateApplied
        string FxSource "ActualBankReceipt | ECBProvisional"
        string AmountType "Gross | Net"
        int SourceImportJobId
    }
    AGREEMENT_VERSION {
        int Id
        int AgreementId
        date EffectiveFrom
        date EffectiveTo
        string RoyaltyBasis
    }
    ADVANCE {
        int Id
        int RightsHolderId
        int BookId "nullable: null = recoupable against ALL of this rights holder's books (cross-collateralized), not just one"
        decimal OriginalAmount
        decimal RecoupmentRate
        decimal OutstandingBalance "carried forward period to period"
    }
    LEDGER_ENTRY {
        int Id
        int PeriodId
        int RightsHolderId "nullable: null = publisher's share"
        int AgreementVersionId
        int BookId
        string Format
        string Channel
        decimal Amount
        string Currency
        string AmountType "Gross | Net"
        string EntryType "Allocation | PublisherShare | AdvanceRecoupment | Adjustment"
        int AdjustsLedgerEntryId "nullable, self-ref"
    }
    RIGHTS_HOLDER_PERIOD_BALANCE {
        int Id
        int RightsHolderId
        int PeriodId
        decimal OpeningBalance "= previous period's ClosingBalance"
        decimal ClosingBalance
    }
    PERIOD {
        int Id
        int TenantId
        int PreviousPeriodId
        date StartDate
        date EndDate
        string Status
    }
    CALCULATION_TRACE {
        int Id
        int LedgerEntryId
        string ContributingRevenueEventIds "one calc trace can span many RevenueEvents"
        decimal PreRoundingAmount
        decimal PostRoundingAmount
        bool RoundingAdjustedForPublisherFloor
    }
    STATEMENT {
        int Id
        int PeriodId
        int RightsHolderId
        string Status "Draft | Approved | Issued"
    }
    STATEMENT_LINE {
        int Id
        int StatementId
        int LedgerEntryId
    }
    PAYMENT {
        int Id
        int StatementId
        string Status "Earned | HeldBelowThreshold | ApprovedForPayout | Paid"
        decimal Amount
        date PaidOn "nullable until Status=Paid"
        string PaymentReference "nullable until Status=Paid"
    }
```

**`Advance.BookId` is nullable (added this round, not yet exercised by Dalenii's fixture).** The brief's own principle — the model must not prevent the rest of the design — ruled out leaving `BookId` mandatory: a real advance is frequently paid against a multi-book deal or an author's whole backlist, not one title, and a single-`BookId` column would make that case unrepresentable later without a migration. `null` means "recoupable against this rights holder's earnings across all books," matching how `RightsHolderPeriodBalance` already aggregates at the rights-holder level rather than per book. This is a schema allowance, not a fully worked Phase 2 feature — no fixture yet exercises a cross-collateralized advance. **Recoupment order decided 2026-12-06: pro rata** — when `BookId` is null and several books are earning in the same period, total earnings across those books are applied to the advance, attributed to each book in proportion to its share of those earnings (see `05-risks-and-open-questions.md` decision 18).

**`Statement`/`Payment` now carry an explicit status** instead of an implicit paid/unpaid flag, reflecting a payout life cycle raised during Phase 0a review: a line is `Earned` as soon as the ledger run produces it, then either `HeldBelowThreshold` (this period's payment threshold not met — see the carried-forward-balance mechanics above) or moves toward `ApprovedForPayout` and finally `Paid` (with a reference and date). `AdvanceRecoupment` lines never reach `Paid` in the ordinary sense — they're earned but retained, which is already visible as a `LedgerEntry.EntryType`, so the new `Payment.Status` is about the cash-movement side, not a duplicate of that distinction. This replaces a boolean that the design never actually had concretely defined before this round.

`REVENUE_EVENT` replaces the current `Sale` only at the Ledger boundary — the existing `Sale` table remains for the current dashboard/reporting UI **only until Phase 3**, which retires it in favor of reporting directly off `RevenueEvent`/`LedgerEntry` (Addendum 1.B.4 — see [03-keep-refactor-replace.md](03-keep-refactor-replace.md) and [04-migration-plan.md](04-migration-plan.md)); keeping two live, independently-written "a sale happened" records indefinitely would let the dashboard and statements silently disagree.

---

## 5. Royalty-run sequence (import → period close)

> **Revised by Addendum 1.B.2:** periods are not self-contained. A period-close run starts by reading the previous closed period's `RightsHolderPeriodBalance` and `Advance.OutstandingBalance` as its starting point, and ends by writing this period's own closing balances for the next period to read — shown explicitly below.

```mermaid
sequenceDiagram
    actor Staff as Publisher Staff
    participant Api as PublishingTracker.Api
    participant Blob as Blob Storage
    participant Worker as Royalty.Worker
    participant DB as PostgreSQL

    Staff->>Api: Upload statement file (KDP export)
    Api->>Blob: Store raw file unchanged
    Api->>DB: Create ImportJob (Queued), link RawStatementFile
    Api->>Worker: Enqueue import job
    Worker->>Blob: Read raw file
    Worker->>Worker: Select versioned parser for source+format
    Worker->>DB: Idempotency check (file hash + period overlap)
    Worker->>DB: Match rows to Catalogue; unmatched → MatchReviewQueue
    Worker->>DB: Write staged RevenueEvent rows
    Worker->>DB: Mark ImportJob Completed

    Staff->>Api: Resolve any MatchReviewQueue items
    Staff->>Api: Trigger period close for Period P
    Api->>Worker: Enqueue period-run job (tenant, period)

    Worker->>DB: Load Period P-1's RightsHolderPeriodBalance.ClosingBalance and each Advance.OutstandingBalance (starting point, not zero)
    Worker->>DB: Load RevenueEvents for Period P, group by (RightsHolder, Book, Format, Channel) = statement line
    loop each statement line
        Worker->>DB: Resolve active AgreementVersion as of event dates
        Worker->>Worker: Sum contributing RevenueEvents at full precision; apply RateRule(s)/splits; round ONCE for the line (ADR 0007)
        Worker->>Worker: Compute publisher share as residual (round(net) - Σ rounded holder shares), floor at 0.00
        Worker->>Worker: Apply advance recoupment against Advance.OutstandingBalance; apply reserves
        Worker->>DB: Write LedgerEntry (+ AdvanceRecoupment entry if applicable) + CalculationTrace
    end
    Worker->>Worker: Verify invariant: per line, Σ rounded allocations + publisher share = round(net receipts), exactly
    Worker->>DB: Write this Period's RightsHolderPeriodBalance.ClosingBalance and updated Advance.OutstandingBalance (next period's starting point)
    Worker->>DB: Mark Period Closed (immutable)
    Worker->>DB: Generate Statement + StatementLine per RightsHolder
    Worker->>Blob: Write Statement PDF/CSV
    Worker->>Staff: Notify statements ready (email)

    Note over Worker,DB: Any correction after close is a new AdjustingEntry in a later open Period, affecting that LATER period's balances — never an edit to a closed Period's LedgerEntry or its balances.
```

---

## 6. Azure deployment view

```mermaid
C4Deployment
title Azure deployment (target)

Deployment_Node(rg, "Resource Group (per env)") {
  Deployment_Node(asp, "App Service Plan (B1)") {
    Container(api, "PublishingTracker.Api")
    Container(agent, "PublishingTracker.Agent")
  }
  Deployment_Node(cae, "Container Apps Environment (consumption)") {
    Container(job, "Royalty.Worker (Job)")
  }
  Container(kv, "Key Vault")
  Container(log, "Log Analytics + App Insights")
  Container(storage, "Storage Account (Blob)")
}
Deployment_Node(neon, "Neon (external)") {
  ContainerDb(db, "PostgreSQL + pgvector")
}

Rel(api, db, "TLS")
Rel(job, db, "TLS")
Rel(api, kv, "managed identity")
Rel(job, kv, "managed identity")
Rel(api, storage, "managed identity")
Rel(job, storage, "managed identity")
```

Changes versus today's Bicep: add a Storage Account (Blob, private, versioning on for the raw-statement container) and a Container Apps Environment + Job definition for `Royalty.Worker`. Everything else (App Service Plan, Key Vault, monitoring, RBAC pattern) is reused unchanged.

### Rough monthly cost estimate (West Europe, dev environment ≈ prod at this scale)

| Resource | SKU | Est. monthly (EUR) |
|---|---|---|
| App Service Plan B1 (shared by Api + Agent) | Basic | ~€13 |
| Container Apps Environment + Job | Consumption, low usage (periodic runs, not always-on) | ~€3–10 |
| Storage Account (Blob) | Standard LRS, low GB + transactions | ~€1–3 |
| Key Vault | Standard, RBAC | ~€1 + per-operation (negligible) |
| Log Analytics + App Insights | PerGB2018, 30-day retention, low volume | ~€5–10 |
| Neon PostgreSQL | External, Free or Launch tier at this scale | **~$0–19** (external billing, not Azure) |
| **Total (Azure-billed)** | | **~€25–40/month** |
| **Total incl. Neon** | | **~€25–60/month** |

This is a rough order-of-magnitude estimate for one small-tenant deployment, not a quote — re-estimate once real statement volumes (rows/month, PDF count) are known.

---

## 7. Non-functional notes carried from the brief

- **Auditability**: `ImportJob`, `AgreementVersion` effective-dating, and `CalculationTrace` together give who/what/when for imports, agreement changes, and period runs. Add a lightweight `AuditLog` table for agreement edits and period close/reopen actions specifically (not covered by the above) — see [05-risks-and-open-questions.md](05-risks-and-open-questions.md).
- **GDPR / data residency**: `RightsHolder` holds personal data (name, address for statements) but **no bank details** per the brief — enforce this as a schema-level omission (no column exists), not just a policy. **Confirmed (Addendum 1.D): Neon's existing instance is hosted in an EU region.** Any new Azure resources added for this platform (Storage Account for raw files/PDFs, Container Apps Environment) must also be provisioned in an EU region (West Europe, already the Bicep default — no change needed, just now an explicit requirement rather than an accident). Retention/deletion policy is provisional pending the owner's review of real KDP/D2D export contents (§9 of 01-current-state.md, open question 3 in [05-risks-and-open-questions.md](05-risks-and-open-questions.md)) — assume in the meantime that statements are mainly sales data and that personal data is concentrated in `RightsHolder`/`Agreement`/payee records, not in `RevenueEvent` rows.
- **Gross/Net labeling (Addendum 1.C.5):** every monetary amount on `RevenueEvent`, `LedgerEntry`, and statement records carries an explicit `AmountType` (`Gross` \| `Net`) field — not just a convention. MVP's royalty basis is net-receipts-only, so this is `Net` everywhere today, but the field exists so a future list-price (`Gross`) basis rule doesn't require a schema change. See ADR 0007 (revised).
- **Observability**: extend the existing OpenTelemetry setup (already used by `PublishingTracker.Agent`) to `Royalty.Worker`, correlating by `ImportJobId`/`PeriodId`.
- **Testability**: golden-file tests use the owner-supplied anonymised samples under `samples/statements/<source>/` (none exist yet — blocking real parser work, not blocking this architecture) plus the Phase 0a statement mock-up's `fixture.json`, which is structured to drop into Phase 2's golden-file suite directly. Property-based tests for the allocation invariant can reuse the existing test culture's patterns (deterministic doubles, `FluentAssertions`) already proven in `Agent.Tests`.
- **Deployment for the Dalenii pilot (Addendum 1.D):** manual deployment is accepted for the pilot, given this is financial-record software — but only with a written, repeatable runbook and a per-deployment release checklist (see Phase 0 in [04-migration-plan.md](04-migration-plan.md)). The CI/CD deploy gap noted in [01-current-state.md §5](01-current-state.md) is **not** required to be closed before the Dalenii pilot, but **is** a hard requirement before any second tenant is onboarded, scheduled no later than Phase 4.
