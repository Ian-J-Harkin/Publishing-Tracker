# R-Phase 0: Royalty Tracker — Architecture Spec

**Track:** Royalty platform (per `CLAUDE.md` rule 2, this is the **R-Phase** track — independent of the AI-agent/MCP/RAG **A-Phase** track documented in `Phase-0` through `Phase-7` in this same folder). No royalty-platform work touches `_bmad-output/` or the A-Phase projects.

**Status:** R-Phase 0a (statement mock-up) complete and signed off by the owner, 2026-12-05. R-Phase 0 (safety net) open; Epic 0.1's `Sale.Create` characterization tests landed on `feature/phase0-royalty-safety-net` (commit `38b672a`) and are approved by the owner, 2026-12-06. Epic 0.1's remaining story — tests for `GetSalesSummaryQuery`/`GetBookPerformanceQuery`/`GetDashboardDataQueryHandler` — is outstanding. R-Phase 1+ not started.

**Purpose:** condensed, self-contained summary of the architecture decided for pivoting the existing PublishingTracker solution into a royalty/revenue-share platform, with Dalenii Digital (an Irish fiction imprint) as the first real tenant. Full supporting detail lives alongside this file under [`architecture/`](architecture/) (six numbered docs + seven ADRs) and [`mockups/statement/`](mockups/statement/) (the R-Phase 0a mock-up deliverables).

**Provenance:** originally produced as a design-brief exploration (no production code), verified by direct repo inspection plus parallel sub-agent investigation, branch `feature/phase7-sso-federated-login`, 2026-12-04, with a same-day Addendum 1 revising several decisions after the owner reviewed the hand-built statement mock-up.

---

## 0. Decisions confirmed by the owner (all rounds)

1. Dalenii Digital is a real/intended tenant.
2. The Agent/MCP/RAG job-search portfolio track (A-Phase 0–7, SSO now complete) stays independent; the royalty platform is a separate initiative, **but shares the same solution**: new projects inside the existing `PublishingTracker.Api.sln`, sharing Catalogue + tenancy directly.
3. **Agent/MCP/RAG Catalogue reads are tenant-scoped**, same filter as everywhere else, with a dedicated cross-tenant isolation test.
4. **No formal author agreements exist for Dalenii today** — R-Phase 2 is the first structured capture of terms (via a form matching the Agreement/RateRule/Split/Advance model); the resulting written contracts still need separate legal review.
5. **FX policy:** prefer the amount actually received at the publisher's bank; fall back to the ECB reference rate only for not-yet-paid lines; record the source per sales line; true up provisional figures via a later adjusting entry.
6. **No tax/VAT schema placeholder** for now (stays genuinely undecided); every monetary amount is labelled Gross/Net regardless.
7. **`apps/ui-angular` frozen** — no new royalty screens there; all new UI in `apps/ui-react`.
8. **`Docs_gemini/`** (old portfolio docs, including a fictional "Dalenii Digital" backstory invented for job-interview talking points, unrelated to the real Dalenii relationship now in play) **archived** to `_archive/Docs_gemini/` via `git mv`.
9. **Neon's Postgres instance is EU-region** — confirmed; new Azure resources for this platform must be EU-region too.
10. **Manual deployment accepted for the Dalenii pilot**, conditional on a written runbook + per-deployment release checklist; the pre-existing CI/CD-deploy gap (nothing in CI ships app code to Azure today) must close no later than R-Phase 4, as a hard gate before any second tenant onboards.
11. **Rounding policy** (see §4 below): round once per *statement line*, not per sales line. The original per-sales-line approach was shown to cause real cumulative drift.
12. **Ledger entries carry cross-period balances** — periods are not self-contained; each period's close reads the prior period's balances and writes its own for the next.
13. **R-Phase 0a (statement mock-up)** preceded R-Phase 0, as an owner sign-off gate for detailed R-Phase 2 design. Complete and signed off.
14. **Cross-collateralized advance recoupment is pro rata (decided 2026-12-06):** when `Advance.BookId` is null and a rights holder earns from several books in the same period, total earnings across those books are applied to the advance, and the recoupment is attributed to each book in proportion to its share of those earnings. No longer an open question (see §3).
15. **`SaleTests.cs` (commit `38b672a`) approved by the owner, 2026-12-06.**
16. **This spec stays in the top-level `docs/` folder (confirmed 2026-12-06)** — not moved to a subfolder, despite sitting alongside the A-Phase docs; the `R-Phase` prefix is the agreed mitigation for track separation, not a folder split.

---

## 1. Current-state findings (condensed — full detail in [`architecture/01-current-state.md`](architecture/01-current-state.md))

.NET 10, Postgres (Npgsql, production on external Neon, EU-region), CQRS/MediatR Application layer, DDD-style Domain entities with real invariants. **Biggest gap found: no ledger/immutability concept anywhere** — `Sale` rows are plain mutable EF entities. Import pipeline is one generic CSV mapper with no real KDP/D2D parsers, no raw-file retention, weak dedup, no review queue. Azure Bicep provisions Key Vault + App Services with managed identities, but **no CI workflow deploys application code anywhere** (pre-existing gap, not introduced by this work). Real coverage gap: the royalty/revenue math in `Sale.Create` had essentially no dedicated unit tests (now being closed under R-Phase 0, Epic 0.1). Two frontends exist (React primary, Angular alternative — now frozen per decision 7).

## 2. Target architecture (condensed — full detail in [`architecture/02-target-architecture.md`](architecture/02-target-architecture.md))

**Containers**, all inside `PublishingTracker.Api.sln`: `PublishingTracker.Api` (HTTP endpoints), `PublishingTracker.Royalty.Worker` (new — Azure Container Apps Job, for import processing and period-close/statement-PDF generation, isolated from the live web process), `PublishingTracker.Agent` (existing, unchanged, now tenant-scoped on Catalogue reads). One Postgres DB (Neon), schema-separated (`catalogue`/`ledger`/`agreements`/`statements`/`rag`). New Blob Storage for raw statement files + generated PDFs, EU-region.

**Modules:** Catalogue (existing, extended with Contributor/TenantId) → Ingestion (new: RawStatementFile, versioned parser registry, staged RevenueEvent, MatchReviewQueue) → Agreements (new: RightsHolder, Agreement, AgreementVersion, RateRule, Split, Advance) → Ledger/Royalty Engine (new: LedgerEntry, Period, CalculationTrace, RightsHolderPeriodBalance — **strictly neutral vocabulary, no ISBN/KDP/KENP**) → Statements (new: Statement, StatementLine, Payment). `Sale` (existing) stays live for the current dashboard **only through R-Phase 3**, which retires its write path in favor of reporting off `RevenueEvent`/`LedgerEntry`.

## 3. Core domain model additions (condensed — full detail in [`architecture/02-target-architecture.md`](architecture/02-target-architecture.md))

Entities found necessary by the R-Phase 0a mock-up, beyond the existing Catalogue:
- **`RightsHolderPeriodBalance`** (RightsHolder × Period: OpeningBalance, ClosingBalance) — needed to express a payment-threshold carry-forward.
- **`Advance`** (RightsHolder × Book, `BookId` **nullable** — null means recoupable across all of that rights holder's books, i.e. cross-collateralized: OriginalAmount, RecoupmentRate, OutstandingBalance carried period-to-period). **Recoupment order when `BookId` is null is pro rata** (decided 2026-12-06): total earnings across the rights holder's books are applied to the advance, attributed to each book in proportion to its share of those earnings.
- **`LedgerEntry.AdjustsLedgerEntryId`** — nullable self-reference, so an adjusting entry can point at what it corrects.
- **`LedgerEntry` grain**: one row per (RightsHolder-or-Publisher, Book, Format, Channel, Period) — a real statement line. Many `RevenueEvent`s feed one `LedgerEntry` via `CalculationTrace`.
- **`RevenueEvent`**: explicit `UnitsSold`/`UnitsReturned`/`UnitsFree`, `FxSource` (`ActualBankReceipt`|`ECBProvisional`), and `AmountType` (`Gross`|`Net`) fields.
- **`CalculationTrace`**: explicit field list — contributing RevenueEvent ids, FX rate + source per event, rate rule, split %, pre-/post-rounding amounts, and a flag for whether the publisher-residual-floor rule fired.
- **`Statement.Status`** (`Draft`|`Approved`|`Issued`) and **`Payment.Status`** (`Earned`|`HeldBelowThreshold`|`ApprovedForPayout`|`Paid`, with `PaidOn`/`PaymentReference`) — an explicit payout life cycle, replacing an implicit paid/unpaid flag.

## 4. Rounding policy (full detail in [`architecture/adr/0007-rounding-policy.md`](architecture/adr/0007-rounding-policy.md))

Sum all contributing `RevenueEvent`s for one statement line (RightsHolder-or-Publisher × Book × Format × Channel × Period) **at full precision first**, then round **exactly once** for that line. The publisher's amount for that line is the residual: `round(line's net receipts) − Σ(already-rounded rights-holder amounts)` — never computed independently.

**Why:** rounding each sales line separately and summing causes cumulative drift once many lines feed one statement total (e.g. hundreds of KDP territory-level rows rolling up into one book/format/channel figure). The R-Phase 0a mock-up demonstrated this concretely: one book's combined US+UK KDP ebook royalty came out €278.11 under a per-line rounding policy, €278.10 under the current policy — a real, provable one-cent difference.

**Reconciliation invariant:** for every statement line, `Σ(rounded rights-holder amounts) + publisher residual = round(net receipts)`, **exactly**, by construction — no tolerance needed.

**Publisher-residual-floor rule:** the publisher's amount must never be negative. If the residual formula would produce a negative value (can happen when combined rights-holder rates approach 100%), the rounding of the last rights-holder's allocation (deterministic ordering) absorbs the one-minor-unit difference instead, flagged in that holder's `CalculationTrace`.

**FX rate source is per sales line, not per statement line**: prefer `ActualBankReceipt`; fall back to `ECBProvisional` only for not-yet-paid lines; true up later via an adjusting entry (never edit the original).

## 5. Cross-period balances

A period-close run starts by reading the *previous* closed period's `RightsHolderPeriodBalance.ClosingBalance` and each relevant `Advance.OutstandingBalance` — not by assuming zero. It ends by writing its own closing balances for the next period to read. An adjusting entry posted in period N correcting period M affects period N's balances, never M's (M stays immutable). Periods must close strictly in order per tenant.

## 6. Keep / Refactor / Replace

Full table in [`architecture/03-keep-refactor-replace.md`](architecture/03-keep-refactor-replace.md). Highlights: Catalogue entities (`Book`/`Edition`/`Platform`) kept and extended; `Sale` kept temporarily, write path retired by R-Phase 3; `User`/`UserExternalLogin` kept and extended with `TenantId`/`TenantRole` (SSO itself — A-Phase 7 — needs no change, it's already solid and well-tested); import pipeline refactored onto the new Ingestion module; unmatched-row auto-create replaced with a review queue; `FluentValidation`/`CurrencySettings`/orphaned Bicep modules replaced; `apps/ui-angular` frozen; Agreements/Ledger/Statements/the new worker are new builds with no existing equivalent.

## 7. Migration plan — R-Phase breakdown

Full epic/story breakdown in [`architecture/04-migration-plan.md`](architecture/04-migration-plan.md). Top level:

| Phase | Goal | Status |
|---|---|---|
| R-Phase 0a | Statement mock-up — prove the domain model produces a real statement before any schema/engine code | **Done, signed off 2026-12-05** |
| R-Phase 0 | Safety net — characterization tests, raw-file retention, deployment runbook, dead-code cleanup | **Open** — Epic 0.1: `Sale.Create` characterization tests done and approved (`38b672a`); tests for `GetSalesSummaryQuery`/`GetBookPerformanceQuery`/`GetDashboardDataQueryHandler` still outstanding. Epics 0.2–0.4 not started. |
| R-Phase 1 | Catalogue + versioned KDP/D2D ingestion on the new tenancy model | Not started — only the KDP/D2D parser/golden-file stories (Epic 1.3) are blocked on owner-supplied sample statements; tenancy foundation, catalogue extensions, raw-file retention, the parser registry shell and the review queue are not |
| R-Phase 2 | Agreements module + royalty engine + ledger + period-close worker | Not started |
| R-Phase 3 | Statements (PDF/CSV) + payment tracking; dashboard migrated off `Sale`, `Sale` write path retired | Not started |
| R-Phase 4 | Multi-tenancy hardening (incl. the Agent track's cross-tenant isolation test) + CI/CD deploy-pipeline hard gate + rights-holder portal | Not started |

## 8. Open questions remaining

Full list in [`architecture/05-risks-and-open-questions.md`](architecture/05-risks-and-open-questions.md). Headline items:
1. Do real KDP/D2D statements for Dalenii contain personal data (whose)? — owner is checking real exports; provisional GDPR policy in place meanwhile.
2. Is a tax/VAT schema placeholder ever wanted, or deferred indefinitely? — left open.
3. Operationally, how does "amount actually received at the bank" get recorded — a reconciliation feed, or manual entry?
4. Should lifetime cumulative counters (for a future escalator) be built now as unused infrastructure, or deferred entirely?
5. Does the statement-line grouping (by channel, not territory) hold for tenants larger than Dalenii, or will some need territory-level lines?

## Key risks

- Tenant-isolation bugs during the `UserId`→`TenantId` rescoping, including the newly-tenant-scoped Agent reads — mitigated by required cross-tenant integration tests for both.
- Rounding/invariant bugs in the royalty engine — mitigated by required property-based + regression tests, including the publisher-residual-floor edge case specifically.
- Sequential period-close dependency means an early mistake is recovered going forward (adjusting entries) only, never by reopening a closed period — needs a specific test of that recovery path.
- Manual-deployment discipline (runbook/checklist) slipping under time pressure, given this is financial-record software.
- **Unresolved** — `Platform.CommissionRate` may be assumed-but-unused in the current codebase; still unconfirmed whether any current Dalenii reporting depends on it, and no mitigation is planned yet (flagged in `05-risks-and-open-questions.md`, "not addressed by Addendum 1").

---

## A note on phase naming in the linked detail docs

The supporting docs under [`architecture/`](architecture/) (in particular `04-migration-plan.md` and `00-handoff-summary.md`) were written before this file existed and refer to the sub-phases above as bare `Phase 0a`/`Phase 0`/`Phase 1`/etc., without the `R-Phase` prefix `CLAUDE.md` now requires for every phase reference. This file uses the `R-Phase` prefix throughout; the linked docs have **not** been retroactively edited to match, since that is a separate, larger change not yet approved. Treat this file's naming as authoritative when the two disagree, and ask before bulk-renaming the detail docs.
