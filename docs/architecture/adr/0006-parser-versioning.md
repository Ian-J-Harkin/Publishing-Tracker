# ADR 0006: Versioned parser-per-source-and-format, raw file retained in Blob Storage, staged RevenueEvent before promotion

## Context

The brief (§4.2) requires: raw uploaded files retained unchanged and linked to parsed results; parsers versioned per source and format since statement formats vary and change over time; idempotent re-import; and a review queue for unmatched catalogue lines. [01-current-state.md §4](../01-current-state.md) found none of this exists today — a single generic, user-column-mapped CSV importer with no raw-file retention (files are deleted after processing), app-level-only dedup with no DB constraint, and no review queue (unmatched rows silently auto-create placeholder catalogue entries).

## Options considered

1. **Extend the existing generic `ColumnMappingDto` approach to also accept KDP/D2D presets.** Rejected — this treats "KDP format" as just a saved column mapping, which can't express real statement quirks (multi-section layouts, header/footer rows, per-territory breakdowns, format changes between KDP statement revisions) that a column-mapping UI can't model, and gives no natural "version" concept to pin a parser to a specific historical format.
2. **A parser registry: one `IStatementParser` implementation per `(Source, FormatVersion)` pair, selected explicitly at import time** (recommended). `RawStatementFile` (new: blob reference, content hash, upload timestamp, source, declared format version) is retained unchanged in Blob Storage regardless of outcome. Parsing writes to a staging table of normalized `RevenueEvent` rows (not directly into `Sale`/ledger-affecting tables), each tagged with its source `ImportJobId`. Catalogue matching happens against the staged rows; unmatched rows go to `MatchReviewQueue` for a human to resolve (link to existing Book/Edition, or create new) rather than auto-creating placeholder entities.
3. **Fully generic schema-inference parsing (auto-detect columns/format).** Rejected as unnecessary complexity for the brief's MVP sources (KDP, D2D) which have known, stable-enough header shapes once real sample files are available — auto-detection adds risk (silent misparsing) without a clear requirement driving it.

## Decision

Option 2. Introduce `RawStatementFile` (Blob Storage + DB metadata row, content-hash-based idempotency check at upload time to reject exact re-uploads), a parser registry keyed on `(Source, FormatVersion)`, a staged `RevenueEvent` table distinct from any ledger-affecting table, and `MatchReviewQueue` for unmatched rows. Period-overlap detection (does this file's date range already have imported data for this tenant?) is a second, independent idempotency check beyond the file-hash check, since a publisher could upload a *different* file covering an already-imported period.

Real KDP/D2D parsers cannot be built without real (anonymised) sample statements, which don't exist in the repo yet — this ADR fixes the *shape* of the pipeline; writing `KdpParserV1`/`D2DParserV1` is Phase 1 work blocked on the owner supplying samples under `samples/statements/<source>/`, per the brief's own instruction.

## Consequences

- Clean separation between "ingest and normalize" and "allocate royalties" — the Ledger module only ever reads `RevenueEvent`, never raw files or source-specific formats, which is what keeps the neutral-vocabulary rule (§6 of the brief) enforceable.
- Raw file retention has a real storage-cost and GDPR-retention policy implication (statements may contain no personal data, or may contain rights-holder-identifying info depending on source) — flagged in [05-risks-and-open-questions.md](../05-risks-and-open-questions.md), not resolved here.
- A new failure mode to design for: a parser version mismatch (file doesn't match the declared format) must fail loudly and go to the review queue, not silently misparse — an explicit acceptance criterion for Phase 1.
