# 05 — Risks and Open Questions

## Decisions made by the owner (chronological)

**2026-12-04, initial round:**
1. Dalenii Digital is a real/intended tenant — treat its requirements as real, not illustrative.
2. The Agent/MCP/RAG job-search portfolio track (Phases 0–7) continues independently; the royalty platform is a separate initiative.
3. The royalty platform is built as new projects inside the existing `PublishingTracker.Api.sln`, sharing the Catalogue and tenancy model directly.

**2026-12-04, Addendum 1:**
4. Agent/MCP/RAG Catalogue reads are **tenant-scoped**, same filter as everywhere else, with a dedicated cross-tenant isolation test (ADR 0004 revised; [04-migration-plan.md](04-migration-plan.md) Phase 4.1).
5. **No formal agreements exist for Dalenii's authors today** — Phase 2 is the first structured capture of their terms, via a dedicated capture form/template; the written legal contracts still need legal review separately (this system records terms, it does not draft legal agreements).
6. **FX rate source:** use the amount actually received at the publisher's bank where available; fall back to the ECB euro reference rate only for lines not yet paid; record the source per `RevenueEvent` in `CalculationTrace`; true up a provisional figure via an adjusting entry once the actual receipt lands (ADR 0007 revised).
7. **No tax/VAT schema placeholder** — stays genuinely undecided. Separately, every monetary amount is labelled `Gross`/`Net` regardless.
8. **`apps/ui-angular` is frozen** — no new royalty screens there; all new UI in `apps/ui-react`.
9. **`Docs_gemini/` archived** — moved to `_archive/Docs_gemini/` via `git mv` (done, staged, not committed).
10. **Neon's existing instance is confirmed EU-region** — new Azure resources for this platform must also be EU-region (already true of the default `West Europe` in the existing Bicep).
11. **Manual deployment is accepted for the Dalenii pilot**, conditional on a written deployment runbook + per-deployment release checklist (Phase 0). The CI/CD deploy gap must close no later than Phase 4, as a hard gate before any second tenant is onboarded.
12. **Rounding policy revised:** round once per statement line (RightsHolder-or-Publisher × Book × Format × Channel × Period), not per sales line — fixes a demonstrated one-cent cumulative-drift problem (ADR 0007 revised, worked example in `docs/mockups/statement/gap-note.md`).
13. **Ledger entries carry cross-period balances**: `RightsHolderPeriodBalance` and `Advance.OutstandingBalance` carry forward from each closed period into the next; periods are not self-contained (ADR 0001 revised).
14. **Phase 0a (statement mock-up) inserted before Phase 0**, as a sign-off gate for detailed Phase 2 design. Deliverables complete in `docs/mockups/statement/`; **awaiting owner sign-off** — Phase 0 has not started.

**2026-12-05, Phase 0a mock-up review (second pass):**
15. **`Advance.BookId` made nullable** to allow a future advance to be recoupable across a rights holder's whole deal rather than one book only (cross-collateralization) — a schema allowance, not a worked feature; see open question 6 below for what's still undecided.
16. **`Statement`/`Payment` given explicit status fields** (`Earned` / `HeldBelowThreshold` / `ApprovedForPayout` / `Paid`) instead of an implicit paid/unpaid flag, so the payout life cycle is a real, queryable state rather than inferred from other tables (ADR scope note added to [02-target-architecture.md](02-target-architecture.md)).

**2026-12-05, Phase 0a sign-off:**
17. **Owner has reviewed and signed off Phase 0a** (`statement-payee.html`, `statement-ledger.html`, `gap-note.md`). Phase 0 is open — see [04-migration-plan.md](04-migration-plan.md).

**2026-12-06, reconciliation review:**
18. **Cross-collateralized advance recoupment order is pro rata** (resolves former open question 6): when `Advance.BookId` is null and a rights holder earns from several books in the same period, total earnings across those books are applied to the advance, and recoupment is attributed to each book in proportion to its share of those earnings.
19. **Epic 0.1's `Sale.Create` characterization tests (`SaleTests.cs`, commit `38b672a` on `feature/phase0-royalty-safety-net`) approved by the owner.**
20. **Epic 0.1 complete:** dashboard/reporting query-handler tests for `GetSalesSummaryQuery`/`GetBookPerformanceQuery`/`GetDashboardDataQueryHandler` added (`Phase0DashboardQueryHandlerTests.cs`, 12 tests covering tenant-scoping, zero-sales/zero-division edge cases, and aggregation correctness); `PublishingTracker.Api.Tests` now 159/159.

## Open questions still needing an owner decision

| # | Question | Blocks | Why it needs the owner specifically |
|---|---|---|---|
| 1 | Do real KDP/D2D statements for Dalenii contain any personal data (whose)? | GDPR retention policy for raw files, ADR 0006 | **Owner action in progress** (Addendum 1.C.3): owner will check real exports and report back. Provisional assumption in place meanwhile (personal data concentrated in `RightsHolder`/`Agreement`/payee records, not `RevenueEvent` rows) — the retention policy drafted on that basis is marked provisional until confirmed. |
| 2 | Is a tax/VAT/withholding schema placeholder ever wanted, or deferred indefinitely? | Future schema planning only — not blocking anything now | Explicitly left open by the owner (Addendum 1.C.5); professional tax/legal advice is likely needed before this can even be scoped, let alone decided. |
| 3 | How, operationally, does "the amount actually received at the bank" get recorded — a separate bank-statement reconciliation feed, or manually entered by publisher staff? | ADR 0007's FX policy, Phase 2 ingestion design | The brief's FX decision (Addendum 1.C.4) says *which* rate to prefer, not *how* the actual-receipt figure enters the system — a product/ops decision about what Dalenii's admin staff will realistically do each period. |
| 4 | Should lifetime cumulative counters (e.g. total units sold, for a future escalator rule) be designed now as unused infrastructure, or deferred entirely until an escalator is actually built? | Ledger schema scope for Phase 2 | Mirrors the tax-placeholder question in shape (build now for a known-future need vs. avoid speculative work) — the brief's own "don't build speculative abstractions" principle argues for deferring, but only the owner can confirm no near-term escalator deal is expected for Dalenii. |
| 5 | Does the "per work/format/channel" statement-line grouping need to split by territory for any tenant larger than Dalenii (e.g. if a future tenant's KDP sales are commonly reviewed per-territory, not just per-channel)? | Statement/Ledger design generality beyond Dalenii | The Phase 0a fixture combines US+UK within one KDP/Ebook line deliberately (that's what fixed the rounding drift) — confirming this grouping is also what future, larger tenants actually want to see on a statement is a product question, not just a math one. |

*(Former question 6, cross-collateralized advance recoupment order, resolved 2026-12-06 — see decision 18 above. Removed from this table.)*

## Risks

| Risk | Area | Mitigation already planned |
|---|---|---|
| Tenant-isolation bug during the `UserId`→`TenantId` filter rescoping, including the MCP Catalogue tools' reads | Phase 1.1, Phase 4.1 | Explicit cross-tenant integration tests required as acceptance criteria for both the main Catalogue filters and the MCP tools' reads specifically — not optional, not assumed safe by similarity to an existing pattern. **Closed (2026-12-07):** the main Catalogue-filter half shipped with `TenancyIsolationTests` (see [R-Phase-1-Tenancy-Foundation.md](../R-Phase-1-Tenancy-Foundation.md)). The MCP Catalogue tools (`CatalogueMcpTools`, hosted inside `PublishingTracker.Api`'s own `/mcp` endpoint, not a separate `PublishingTracker.Agent` data path) were found to have no query logic of their own — they delegate to `FindTitlesMissingMetadataQuery`/`GetTitleDetailsQuery`, the same handlers `/api/books/missing-metadata` and `/api/books/{id}/details` use. Those two handlers filtered manually on `UserId` instead of relying on the global `TenantId` filter; fixed to rely on the global filter only (Story D), matching the pattern already used for `BookRepository`/`ImportCsvCommand`. Verified via `PublishingTracker.Api.Tests` 174/174, including a regression-proof (temporarily disabling the `Book` global filter made `Phase1McpAndCatalogueTests`'s own cross-user isolation test fail, confirming it now depends on the filter, not the removed manual check). |
| Rounding/invariant bug in the royalty engine produces statements that don't reconcile to net receipts | Phase 2 | Property-based + regression tests required as explicit acceptance criteria (ADR 0001, 0007, both revised), including a case exercising the publisher-residual-floor edge case — not left as "should probably test this later." |
| Sequential period-close dependency (each period needs the prior period's closing balances) means a mistake in an early period's close is harder to recover from than if periods were independent | Phase 2 (ADR 0001 revised) | The append-only/adjusting-entry model (never edit a closed period) is the designed mitigation — a mistake is corrected going forward, not by reopening history. Needs a specific test: closing period N with wrong inputs, then correctly closing N+1 via an adjustment, produces the right final state. |
| No real KDP/D2D sample statements exist yet — parser work (Phase 1.3) and golden-file tests (brief §5) are blocked until the owner supplies anonymised samples | Phase 1 | Flagged as a blocking dependency at the top of Phase 1 in [04-migration-plan.md](04-migration-plan.md); nothing else in Phase 1 is blocked by it. The Phase 0a fixture (`docs/mockups/statement/fixture.json`) is a *design* proxy for this, not a substitute — it's hand-built, not a real export, and doesn't validate real-world statement parsing. |
| Manual deployment for the Dalenii pilot, if the runbook/checklist discipline (Phase 0, Epic 0.3) slips under time pressure, risks an undocumented or unrecoverable production change to financial records | Phase 0 | Explicit acceptance criteria: backup-before-migration step, rollback procedure, and a recorded checklist per deployment — not just "deploy carefully." |
| CI/CD deploy pipeline gap (pre-existing, [01-current-state.md §5](01-current-state.md)) is now explicitly scheduled, but if Phase 4 slips, a second tenant could be pressured to onboard before it's ready | Phase 4 | Recorded as a hard gate, not a recommendation — explicit in [04-migration-plan.md](04-migration-plan.md) Phase 4.1. |
| `Sale`/`RevenueEvent` dual-write period (now Phases 1–3, confirmed temporary) is longer than originally scoped, extending the window where the dashboard and statements could show different numbers for the same sales | Phases 1–3 | Addendum 1.B.4 fixed the end date (Phase 3, no later) rather than leaving it open-ended; flagged in [03-keep-refactor-replace.md](03-keep-refactor-replace.md). |
| `Platform.CommissionRate` may be assumed-but-not-actually-applied anywhere in the current codebase (found in [01-current-state.md §2](01-current-state.md)) — if Dalenii or another tenant is relying on it today for any existing reporting, the royalty engine replacing it needs to confirm equivalence, not just "better" behavior | Phase 2 | Recommend the owner confirm whether this field is load-bearing for any current Dalenii-facing report before Phase 2 removes reliance on it. **Still open** — not addressed by Addendum 1. |

## Needing professional advice (not an engineering decision)

- **Tax/VAT/withholding** (§4.5/§9 of the brief, reaffirmed open per Addendum 1.C.5): explicitly flagged by the brief itself as needing professional advice.
- **The written agreements Phase 2 produces for Dalenii's authors** (Addendum 1.C.2): the system captures terms structurally for calculation purposes; the resulting documents still need legal review before being treated as binding contracts — this is now explicit, not implicit.
- **GDPR retention/deletion policy specifics** for rights-holder personal data and raw statement files: provisional pending the owner's real-export review (open question 1 above); the actual retention *periods* and deletion *triggers* should be confirmed against Irish/EU GDPR obligations specifically — a legal question, not purely technical.
