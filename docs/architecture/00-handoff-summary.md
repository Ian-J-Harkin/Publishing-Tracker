# PublishingTracker → Royalty Platform: Architecture Handoff

**Purpose:** condensed, self-contained summary for pasting into another LLM session. Full deliverables live under `docs/architecture/` (six docs + seven ADRs) and `docs/mockups/statement/` (the Phase 0a mock-up) in the repo `PublishingTracker`. This is v2, reflecting Addendum 1 — if you were given v1 earlier, discard it; the rounding policy and several decisions changed materially.

**Method:** design brief asking for exploration/documentation only (no production code) of pivoting an existing publishing-sales-tracker into a royalty/revenue-share platform, Dalenii Digital (Irish fiction imprint) as first real tenant. Verified by direct repo inspection + 4 parallel sub-agent investigations, branch `feature/phase7-sso-federated-login`, 2026-12-04. A follow-up addendum (same day) revised several decisions after the owner reviewed a hand-built statement mock-up — that mock-up found real gaps in the first draft, which is exactly what it was for.

---

## 0. Decisions confirmed by the owner (all rounds)

1. Dalenii Digital is a real/intended tenant.
2. The Agent/MCP/RAG job-search portfolio track (Phases 0–7, currently Phase 7 SSO) stays independent; royalty platform is a separate initiative, **but shares the same solution**: new projects inside the existing `PublishingTracker.Api.sln`, sharing Catalogue + tenancy directly.
3. **Agent/MCP/RAG Catalogue reads are tenant-scoped**, same filter as everywhere else, with a dedicated cross-tenant isolation test.
4. **No formal author agreements exist for Dalenii today** — Phase 2 is the first structured capture of terms (via a form matching the Agreement/RateRule/Split/Advance model); the resulting written contracts still need separate legal review.
5. **FX policy:** prefer the amount actually received at the publisher's bank; fall back to the ECB reference rate only for not-yet-paid lines; record the source per sales line; true up provisional figures via a later adjusting entry.
6. **No tax/VAT schema placeholder** for now (stays genuinely undecided); every monetary amount is labelled Gross/Net regardless.
7. **`apps/ui-angular` frozen** — no new royalty screens there; all new UI in `apps/ui-react`.
8. **`Docs_gemini/`** (old portfolio docs, including a fictional "Dalenii Digital" backstory invented for job-interview talking points, unrelated to the real Dalenii relationship now in play) **archived** to `_archive/Docs_gemini/` via `git mv` — done, staged, not committed.
9. **Neon's Postgres instance is EU-region** — confirmed; new Azure resources for this platform must be EU-region too.
10. **Manual deployment accepted for the Dalenii pilot**, conditional on a written runbook + per-deployment release checklist; the pre-existing CI/CD-deploy gap (nothing in CI ships app code to Azure today) must close no later than Phase 4, as a hard gate before any second tenant onboards.
11. **Rounding policy revised** (this is the big one — see §4): round once per *statement line*, not per sales line. The original per-sales-line approach was shown to cause real cumulative drift.
12. **Ledger entries carry cross-period balances** — periods are not self-contained; each period's close reads the prior period's balances and writes its own for the next.
13. **A new Phase 0a (statement mock-up) was inserted before Phase 0**, as an owner sign-off gate for detailed Phase 2 design. It's complete; **sign-off is still pending** as of this summary.

---

## 1. Current-state findings (unchanged by Addendum 1, condensed)

.NET 10, Postgres (Npgsql, production on external Neon, EU-region), CQRS/MediatR Application layer, DDD-style Domain entities with real invariants. **Biggest gap found: no ledger/immutability concept anywhere** — `Sale` rows are plain mutable EF entities. Import pipeline is one generic CSV mapper with no real KDP/D2D parsers, no raw-file retention, weak dedup, no review queue. Azure Bicep provisions Key Vault + 2 App Services with managed identities, but **no CI workflow deploys application code anywhere** (pre-existing gap, not introduced by this work). Tests: 219/222 passing (3 failures are an environment gap, not a code bug); real coverage gap is the royalty/revenue math in `Sale.Create` having essentially no dedicated unit tests. Two frontends exist (React primary, Angular alternative — now frozen per decision 7).

---

## 2. Target architecture (summary)

**Containers**, all inside `PublishingTracker.Api.sln`: `PublishingTracker.Api` (HTTP endpoints), `PublishingTracker.Royalty.Worker` (new — Azure Container Apps Job, for import processing and period-close/statement-PDF generation, isolated from the live web process), `PublishingTracker.Agent` (existing, unchanged, now tenant-scoped on Catalogue reads). One Postgres DB (Neon), schema-separated (`catalogue`/`ledger`/`agreements`/`statements`/`rag`). New Blob Storage for raw statement files + generated PDFs, EU-region.

**Modules:** Catalogue (existing, extended with Contributor/TenantId) → Ingestion (new: RawStatementFile, versioned parser registry, staged RevenueEvent, MatchReviewQueue) → Agreements (new: RightsHolder, Agreement, AgreementVersion, RateRule, Split, Advance) → Ledger/Royalty Engine (new: LedgerEntry, Period, CalculationTrace, RightsHolderPeriodBalance — **strictly neutral vocabulary, no ISBN/KDP/KENP**) → Statements (new: Statement, StatementLine, Payment). `Sale` (existing) stays live for the current dashboard **only through Phase 3**, which retires its write path in favor of reporting off `RevenueEvent`/`LedgerEntry` — this was an explicit decision after the owner flagged that two independently-written "a sale happened" records would eventually drift and disagree.

---

## 3. Core domain model additions (post-Addendum-1)

New/changed entities beyond the existing Catalogue, found necessary by the Phase 0a mock-up:
- **`RightsHolderPeriodBalance`** (RightsHolder × Period: OpeningBalance, ClosingBalance) — didn't exist in the first draft; needed to express a payment-threshold carry-forward.
- **`Advance`** (RightsHolder × Book: OriginalAmount, RecoupmentRate, OutstandingBalance carried period-to-period) — was named in the module table but missing from the actual diagram.
- **`LedgerEntry.AdjustsLedgerEntryId`** — nullable self-reference, so an adjusting entry can actually point at what it corrects.
- **`LedgerEntry` grain changed**: one row per (RightsHolder-or-Publisher, Book, Format, Channel, Period) — a real statement line — not one row per `RevenueEvent`. Many `RevenueEvent`s now feed one `LedgerEntry` via `CalculationTrace`.
- **`RevenueEvent`** gained explicit `UnitsSold`/`UnitsReturned`/`UnitsFree`, `FxSource` (`ActualBankReceipt`|`ECBProvisional`), and `AmountType` (`Gross`|`Net`) fields.
- **`CalculationTrace`** now has an explicit field list: contributing RevenueEvent ids, FX rate + source per event, rate rule, split %, pre-/post-rounding amounts, and a flag for whether the publisher-residual-floor rule fired.

---

## 4. Rounding policy (revised — read this carefully, it changed)

**Old (v1, wrong):** round at each `RevenueEvent` (sales line) independently, then sum.
**New (v2, current):** sum all contributing `RevenueEvent`s for one statement line (RightsHolder-or-Publisher × Book × Format × Channel × Period) **at full precision first**, then round **exactly once** for that line. The publisher's amount for that line is the residual: `round(line's net receipts) − Σ(already-rounded rights-holder amounts)` — never computed independently.

**Why this changed:** rounding each sales line separately and summing causes cumulative drift once you have many lines feeding one statement total (e.g. hundreds of KDP territory-level rows rolling up into one book/format/channel figure). The Phase 0a mock-up demonstrated this concretely: one book's combined US+UK KDP ebook royalty came out €278.11 under the old policy, €278.10 under the new one — a real, provable one-cent difference, not a rounding-error edge case.

**Reconciliation invariant** (replaces the old "within a tolerance band" language): for every statement line, `Σ(rounded rights-holder amounts) + publisher residual = round(net receipts)`, **exactly**, by construction — no tolerance needed.

**Publisher-residual-floor rule (new):** the publisher's amount must never be negative. If the residual formula would produce a negative value (can happen when combined rights-holder rates approach 100%), the rounding of the last rights-holder's allocation (deterministic ordering) absorbs the one-minor-unit difference instead, and this is flagged in that holder's `CalculationTrace`.

**FX rate source is per sales line, not per statement line**: prefer `ActualBankReceipt`; fall back to `ECBProvisional` only for not-yet-paid lines; true up later via an adjusting entry (never edit the original).

---

## 5. Cross-period balances (new — periods are not self-contained)

A period-close run now starts by reading the *previous* closed period's `RightsHolderPeriodBalance.ClosingBalance` and each relevant `Advance.OutstandingBalance` — not by assuming zero. It ends by writing its own closing balances for the next period to read. An adjusting entry posted in period N correcting period M affects period N's balances, never M's (M stays immutable). This also means periods must close strictly in order per tenant, and the "re-run a closed period, get identical results" regression test must now fix the prior period's closing balances as part of its given state, not assume they're always zero.

---

## 6. Keep / Refactor / Replace — items changed by Addendum 1

| Component | Decision now |
|---|---|
| `Sale` entity | Keep temporarily; **retire its write path by Phase 3** (was: indefinite parallel existence) |
| `apps/ui-angular` | **Frozen** (was: pending owner decision) |
| `Docs_gemini/` | **Archived**, actually moved via `git mv` (was: pending sign-off) |

Everything else in the original keep/refactor/replace table is unchanged — see `03-keep-refactor-replace.md` for the full table (Catalogue extended, Agreements/Ledger/Statements/worker all new builds, Agent/Mcp/Rag unchanged, FluentValidation/CurrencySettings/orphaned Bicep modules replaced).

---

## 7. Migration plan — what changed

A new **Phase 0a (statement mock-up)** now precedes Phase 0, as an owner sign-off gate — complete, awaiting sign-off. **Phase 0** gained a deployment-runbook-and-release-checklist epic (manual deployment accepted for the pilot, but must be repeatable and recorded, with a DB-backup-before-migration step). **Phase 2** gained an agreement-terms-capture-form story (since no formal agreements exist yet) and its royalty-engine acceptance criteria now reflect the statement-line rounding grain and cross-period balances. **Phase 3** gained an explicit epic to retire `Sale`'s write path and move the dashboard onto `RevenueEvent`/`LedgerEntry`. **Phase 4** now states the CI/CD deploy-pipeline gap as a hard gate before any second tenant, not just a recommendation, and makes the Agent-track tenant-scoping change concrete (decided, not a question).

---

## 8. Open questions remaining (post-Addendum-1)

1. Do real KDP/D2D statements for Dalenii contain personal data (whose)? — owner is checking real exports; provisional GDPR policy in place meanwhile.
2. Is a tax/VAT schema placeholder ever wanted, or deferred indefinitely? — left open.
3. Operationally, how does "amount actually received at the bank" get recorded — a reconciliation feed, or manual entry?
4. Should lifetime cumulative counters (for a future escalator) be built now as unused infrastructure, or deferred entirely?
5. Does the statement-line grouping (by channel, not territory) hold for tenants larger than Dalenii, or will some need territory-level lines?

## Key risks
- Tenant-isolation bugs during the UserId→TenantId rescoping, including the newly-tenant-scoped Agent reads — mitigated by required cross-tenant integration tests for both.
- Rounding/invariant bugs in the royalty engine — mitigated by required property-based + regression tests, now including the publisher-residual-floor edge case specifically.
- Sequential period-close dependency means an early mistake is recovered going forward (adjusting entries) only, never by reopening a closed period — needs a specific test of that recovery path.
- Manual-deployment discipline (runbook/checklist) slipping under time pressure, given this is financial-record software.
- `Platform.CommissionRate` may be assumed-but-unused in the current codebase — still unconfirmed whether any current Dalenii reporting depends on it.
