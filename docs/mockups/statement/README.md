# Statement Mock-up (Phase 0a)

**All data in this folder is fictional, clearly labelled SAMPLE, and exists for design review only.** No real author, agreement, or sales figure.

**Gate:** per Addendum 1 to the architecture brief, Phase 0 does not start until the owner has reviewed this mock-up and `gap-note.md`.

| File | What it is | Audience |
|---|---|---|
| `fixture.json` | Hand-built, fully-worked data for one fictional Dalenii Digital author (Niamh Cassidy), period H1 2026: 3 books (ebook + paperback), KDP + D2D sales in EUR/USD/GBP, one co-authored title with a 60/40 split, a partly-recouped advance, one return, one prior-period adjustment, and a payment-threshold carry-forward. All arithmetic verified programmatically, not by hand. | — (data) |
| `statement-payee.html` | The clean royalty statement Niamh would actually receive: plain language, no internal IDs, no publisher-side figures, no co-author's exact amount. Open in a browser, Print → Save as PDF. | **Author / rights holder** |
| `statement-ledger.html` | The internal reconciliation view behind that statement: raw entity IDs, full per-sales-line detail, FX sources, the full calculation-trace appendix, publisher's retained share, and the co-author's exact split. Everything in `statement-payee.html` traces back to a row here. | **Publisher staff / internal only** |
| `statement.csv` | Flat CSV export of the same underlying data (ledger-level detail — closer in spirit to `statement-ledger.html` than to the payee view). | Internal / bookkeeping |
| `gap-note.md` | Every figure mapped to the target-architecture entity/field that produces it, including six real gaps this exercise found (now fixed) and a few that remain open. | — |

**Why two HTML files:** an early draft mixed both audiences into one document — it leaked internal ledger jargon (tenant IDs, raw entity references, the publisher's own retained share, a co-author's exact euro figure) into what's supposed to be a clean, trustworthy document for an author to read. That's finding #6 in `gap-note.md`. The split mirrors a separation the architecture already has — `Statement` (payee-facing) vs. `LedgerEntry`/`CalculationTrace` (internal) are different entities in `02-target-architecture.md` — the first draft just didn't render that separation.

**Reusability:** `fixture.json` is deliberately structured (explicit IDs, full-precision intermediate values alongside rounded final values) so it can become a golden-file test input in Phase 2 without rework.
