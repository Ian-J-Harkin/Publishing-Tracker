# ADR 0001: Ledger design — append-only with adjusting entries, not full double-entry bookkeeping (REVISED by Addendum 1)

> **Revision history:** the original decision (append-only, `LedgerEntry` one row per `RevenueEvent` per rights holder) stands for the "no double-entry bookkeeping" choice, but the mock-up exercise in Phase 0a forced two real additions: (1) `LedgerEntry`'s grain changed — see ADR 0007 — to one row per statement line, not per sales line; (2) periods are **not self-contained**, which the original text didn't address at all. Both are folded in below.

## Context

The brief (§4.4) requires: deterministic, reproducible royalty allocation; a calculation trace per allocation; immutability once a period closes, with corrections only as later adjusting entries; and the invariant that allocations + publisher retained share = net receipts within a documented rounding tolerance (now exact — ADR 0007). Addendum 1.B.2 added a requirement the brief implied but didn't spell out: escalators normally work off lifetime cumulative units, and advance recoupment carries an outstanding balance from one period into the next — so a period's royalty run cannot be computed from that period's `RevenueEvent`s alone.

## Options considered (ledger style — unchanged from the original decision)

1. **Full double-entry bookkeeping.** Still rejected, for the same reason as originally stated: there is no chart-of-accounts/cash-ledger need yet, only royalty allocation.
2. **Append-only single-entry ledger with adjusting entries** (recommended, unchanged). Each `LedgerEntry` records one allocation — now understood as one statement line's allocation (ADR 0007), not one sales line's.
3. **Mutable entries with a bolted-on audit log.** Still rejected — contradicts the immutability requirement.

## Decision — ledger style (unchanged)

Option 2. Append-only ledger with adjusting entries, scoped per `Period`. Once `Period.Status = Closed`, no `LedgerEntry` in that period may be updated; a correction is posted as a new `LedgerEntry` with `EntryType = Adjustment` in the next open period, referencing the original entry via `AdjustsLedgerEntryId` (self-referential, nullable — added per the Phase 0a mock-up's gap note, which found the original ER diagram had no field to express this link).

## Decision — cross-period balances (new, Addendum 1.B.2)

Periods are not self-contained. Two kinds of state carry forward from one closed period to the next, and both are modeled explicitly rather than recomputed from scratch each run:

1. **`RightsHolderPeriodBalance`** — one row per (RightsHolder, Period), recording `OpeningBalance` (copied from the previous period's `ClosingBalance`) and `ClosingBalance` (computed at this period's close: opening balance + this period's net payable, less whatever was actually paid out — i.e., the carried-forward remainder when a payment threshold isn't met). This is the entity the Phase 0a mock-up found missing entirely (see `docs/mockups/statement/gap-note.md`) — the original ER diagram had no way to represent "€18.40 carried forward because it was below the €50 threshold."
2. **`Advance.OutstandingBalance`** — already named in the Agreements module's responsibilities but not drawn in the original ER diagram (also a mock-up finding). It is reduced by each period's `AdvanceRecoupment`-type `LedgerEntry` and the resulting balance is what the *next* period's royalty run reads as its starting point. Advances are tracked per (RightsHolder, Book), not pooled across a rights holder's whole catalogue, matching the brief's MVP scope and the mock-up's worked example (`ADV-001`).

**How adjusting entries feed into these counters:** an `Adjustment`-type `LedgerEntry` posted in period N, correcting a `RevenueEvent`/`LedgerEntry` from an earlier closed period M, affects period N's `RightsHolderPeriodBalance` and (if the corrected line was an advance-bearing book) period N's `Advance.OutstandingBalance` — **never** period M's, since period M is closed and immutable. The adjustment's cash effect lands in whichever period it's posted in, not the period it corrects. This is the mechanism demonstrated by the mock-up's `ADJ-001` (a H2-2025 correction posted and paid out in H1-2026).

**Lifetime cumulative counters for escalators** (e.g. "this rate increases after the title's lifetime unit sales pass 10,000") are a related but distinct concept — not needed for MVP (no escalators are being built yet, per the brief's own MVP scope) and not designed here. Flagged as an open question rather than built speculatively: see [05-risks-and-open-questions.md](../05-risks-and-open-questions.md).

## Royalty-run sequence implication

The sequence in [02-target-architecture.md §5](../02-target-architecture.md) is updated: a period-close run now starts by **reading** the previous period's `RightsHolderPeriodBalance.ClosingBalance` and each relevant `Advance.OutstandingBalance`, not by assuming a zero starting point. This makes "re-run a closed period and confirm identical results" (the brief's required regression test, §5) a statement about re-running *given the same prior-period closing balances as input*, not about the period in isolation — an important nuance for how that test must be written in Phase 2.

## Consequences

- `Period` creation/close logic must enforce strict sequential closing per tenant (you cannot close period N+1 before period N, since N+1 needs N's closing balances) — a new invariant to test, not previously identified.
- The reproducibility regression test's acceptance criterion (Phase 2) is revised to fix the prior period's closing balances as part of the test's given state, not to assume they're always zero.
- `RightsHolderPeriodBalance` and `Advance` both need to appear in the ER diagram and Phase 2 schema work — tracked in [02-target-architecture.md](../02-target-architecture.md) and [04-migration-plan.md](../04-migration-plan.md), both updated alongside this ADR.
