# Phase 1 Review Checklist

For whoever reviews (or whoever builds) the Phase 1 work described in [04-migration-plan.md](04-migration-plan.md) §"Phase 1 — Catalogue + versioned KDP/D2D ingestion on the new model". Check each item against the actual code, not against the plan's intent — the plan says what should be true; this checklist is how to verify it actually is.

## 1. Tenancy (Epic 1.1)

> **Addendum (2026-12-06):** delivered on `feature/phase1-tenancy-foundation`, see [R-Phase-1-Tenancy-Foundation.md](../R-Phase-1-Tenancy-Foundation.md). Status against the items below: item 1 is **true via `Book`-navigation filters, not a direct `TenantId` column on `Edition`/`PlatformEditionMetadata`** (a narrower implementation than the plan called for — see the ADR 0004 addendum); item 2 is true (`TenancyIsolationTests` asserts `404 NotFound` on cross-tenant by-id access, not just a row-count difference); item 3 is **not done** — the Agent/MCP/RAG track's Catalogue reads are still `UserId`-scoped; item 4 did not apply in the form written — there was no production data to snapshot (the only production database was itself archived/deleted before this phase), so the migration was instead validated against a disposable container seeded with representative pre-existing rows. A real pre-migration snapshot is still required before this migration (or its backfill pattern) is run against any database that does hold real data.
>
> **Addendum 2 (2026-12-07):** item 1's narrowing is closed — `CompleteTenancyFoundation` added direct `TenantId` columns to `Edition` and `PlatformEditionMetadata`, backfilled from their parent `Book`/`Edition` and verified the same way (disposable container, pre-existing rows). `TenantRole` (`Admin`/`Staff`) also added to `User`, bootstrapped to `Admin`. The two manually-`UserId`-filtered call sites noted elsewhere in this doc's companion files (`BookRepository.GetAllAsync`, `ImportCsvCommand`) are also closed. Item 2 is now closed more thoroughly: `TenancyIsolationTests` was extended to sweep every read endpoint plus cross-tenant writes (update, delete, add-edition, create-sale), not just `/api/books` by-id — both new tests were verified to actually fail when the `Book` filter was temporarily disabled, not just pass by construction. See [R-Phase-1-Tenancy-Foundation.md](../R-Phase-1-Tenancy-Foundation.md). Item 3 (Agent/MCP track) remains open.
>
> **Addendum 3 (2026-12-07):** item 3 is now closed, and its own framing was wrong — there is no "Agent/MCP track" Catalogue-reads gap: `PublishingTracker.Agent` has no direct Catalogue data path, and the MCP tools delegate to the same shared handlers the Api REST endpoints use (`FindTitlesMissingMetadataQuery`, `GetTitleDetailsQuery`). Those two handlers filtered manually on `UserId`; fixed to rely on the global `TenantId` filter instead, same pattern as item 1's companion fixes. Verified via existing `Phase1McpAndCatalogueTests` isolation tests, re-proven to depend on the global filter (not the removed check) the same way as Addendum 2's new tests. `PublishingTracker.Agent.Tests` stayed at 83/83 unchanged, confirming no change was needed there.

- [ ] Every table that previously filtered on `UserId` now filters on `TenantId` — including `Edition` and `PlatformEditionMetadata` specifically (the plan calls these out because the current `UserId` filter gap was found in [01-current-state.md](01-current-state.md), not newly introduced).
- [ ] The cross-tenant isolation test actually asserts a **negative** (Tenant A's staff user gets zero rows / 403, not just "gets different rows") — a test that only checks row *count* can pass while still leaking one tenant's row into another's result set.
- [ ] The Agent/MCP/RAG track's own Catalogue reads are included in that same tenant-scoping and test, not just the Api project (Addendum 1.C.1 decision, [05-risks-and-open-questions.md](05-risks-and-open-questions.md) #4).
- [ ] The bootstrap migration (one `Tenant` per existing `UserId`) runs against a DB snapshot taken immediately before, per the plan's own rollback note — confirm the snapshot step actually happened, not just that it's documented.

## 2. RevenueEvent schema (feeds Epic 1.3, but defined in [02-target-architecture.md](02-target-architecture.md))

- [ ] `RevenueEvent` has `UnitsSold`, `UnitsReturned`, `UnitsFree` as separate fields — not a single `Units` column — even though Phase 1 only ingests, and Phase 2 is where returns-handling logic gets exercised. If these fields are deferred to Phase 2, every Phase 1 parser will need a second pass to backfill them.
- [ ] `RevenueEvent.FxRateApplied` and `FxSource` (`ActualBankReceipt` | `ECBProvisional`) are populated at ingestion time, not left null until Phase 2 — the FX policy (ADR 0007) depends on knowing the source per event from the moment it's created, not reconstructed later.
- [ ] `RevenueEvent.AmountType` (`Gross` | `Net`) is set per row, and the parser doesn't assume one value silently — KDP and D2D statements don't necessarily report the same way.
- [ ] Raw `NetReceiptsOriginalCurrency` + `Currency` are stored alongside the converted figure — never store only the converted EUR amount, or the FX true-up adjustment mechanism (ADR 0001) has nothing to recompute from later.

## 3. Ingestion pipeline (Epic 1.3)

- [ ] `KdpParserV1` and `D2DParserV1` are tested against the **real** anonymised sample statements the owner supplies, not only against synthetic/hand-built fixtures — confirm `samples/statements/kdp/` and `samples/statements/d2d/` actually exist and are used by the golden-file tests, not just referenced in a comment.
- [ ] A file that doesn't match any registered `(Source, FormatVersion)` fails loudly and goes to review — confirm there's a test for the unrecognized-format path, not just the happy path.
- [ ] Re-uploading an identical file is a no-op (content-hash check), and re-uploading an overlapping-but-different file is flagged before any `RevenueEvent` rows are written — confirm both are tested, including the "overlapping period, different content" case specifically (the two checks are easy to conflate into one test that only covers exact duplicates).
- [ ] Unmatched sales lines go to `MatchReviewQueue`, and there is no code path left that auto-creates a placeholder `Book`/`Platform`/"Unknown Author" record — grep for any remaining auto-vivification logic from the old generic CSV mapper before declaring this done.
- [ ] The original raw file is retained (Epic 0.2) *before* parsing is attempted, so a parse failure doesn't lose the input — confirm this ordering specifically (retain-then-parse, not parse-then-retain-on-success).

## 4. Scope discipline — what Phase 1 must *not* do

- [ ] No royalty-calculation or rounding logic appears in Phase 1 code. That's Phase 2 (ADR 0007); Phase 1 only produces correctly-shaped `RevenueEvent` rows.
- [ ] `apps/ui-angular` gets no new screens for any of this ([05-risks-and-open-questions.md](05-risks-and-open-questions.md) #8 — frozen). All new UI (e.g. `MatchReviewQueue`) is in `apps/ui-react`.
- [ ] The existing `Sale` write path is untouched and still running in parallel — it is not retired until Phase 3 (Addendum 1.B.4). Phase 1 should not quietly stop writing `Sale` rows as a side effect of the tenancy rescoping.
- [ ] The existing generic CSV mapper import path for non-KDP/D2D sources still works unchanged — it's kept running in parallel, not replaced.

## 5. Data-migration and rollback discipline

- [ ] Every new/changed column follows the plan's stated migration path exactly (e.g. `TenantId` additive-then-constrained, not added as `NOT NULL` in one step) — a one-step `NOT NULL` migration on a live table is exactly the kind of thing the rollback note is trying to prevent.
- [ ] Each epic's stated rollback mechanism (feature flag, disable-in-registry, restore-from-snapshot) is actually wired up, not just described in prose — e.g. confirm `KdpParserV1` really can be disabled via the registry without touching the generic mapper path.

## 6. Tests as acceptance criteria, not as an afterthought

- [ ] `Sale.Create`'s money-math branches and guard clauses (Epic 0.1) are covered *before* the tenancy rescoping lands on top of them — otherwise a tenancy bug and a pre-existing untested money-math bug become indistinguishable in a failing test.
- [ ] Every AC listed in [04-migration-plan.md](04-migration-plan.md) Phase 1 has a corresponding test name you can point to — if an AC has no test, it isn't done, regardless of whether the feature "works" manually.
