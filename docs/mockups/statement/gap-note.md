# Gap Note — What the Mock-up Statement Found

## Why this document exists

Before writing any real code, I built a fake royalty statement by hand, using made-up numbers for a fictional author (Niamh Cassidy).

Then I went through every number on that statement and asked one question for each: **"Does the architecture I already designed actually have a place to store this?"**

For most numbers, the answer was yes. For five, the answer was no — the architecture had a gap. I fixed all five as part of this same piece of work. This document is a record of what was actually wrong, not just a clean summary of the final result — the whole point of doing this exercise before building anything is to catch mistakes while they're still cheap to fix, so it's worth knowing what it actually caught.

---

## The five things that were missing

### 1. Nowhere to store "money carried forward from last time"

The statement has this line:

> Opening balance (carried forward from last period): €18.40

That's money Niamh earned last period but didn't get paid, because it was below the €50 minimum payout threshold. It's supposed to roll over and get added to this period's payment instead.

**The problem:** the architecture had no concept of "a running balance, per author, per period" anywhere. There was simply nowhere to put that €18.40.

**The fix:** added a new table called `RightsHolderPeriodBalance` — one row per author per period, storing the balance coming in (opening) and the balance going out (closing, which becomes next period's opening balance).

---

### 2. Advances were mentioned, but didn't actually exist

The plan always said the system would support advances (money paid up front against future royalties). But when I actually tried to draw the data model, there was no `Advance` table anywhere — it had only ever been written down as a word, not as something the database could actually store.

**The fix:** added a real `Advance` table, with the original amount, how fast it's being paid back, and — importantly — a balance that carries forward from period to period (so the system remembers that Niamh still owes €152.95 against her advance going into next period).

---

### 3. No way to record returns separately from sales

One line item is a paperback sale where 3 copies were later returned. The original design just had a generic "units" field — it couldn't tell the difference between "43 sold" and "40 net after 3 returns."

**The fix:** split that one field into three: units sold, units returned, units given away free.

---

### 4. A correction couldn't point back to what it was correcting

This statement includes an adjustment: a $45 correction from a sale six months ago, discovered late and added to *this* period instead of changing the old, already-closed one (the rule is: never edit closed history, always correct forward).

**The problem:** the plan always said corrections work this way, but the actual data model had no field letting one entry say "I am a correction to that other entry." There was no link between them.

**The fix:** added that link — an adjustment entry now explicitly references the original entry it's correcting.

---

### 5. The "show your working" box was empty

The statement's calculation-trace appendix shows exactly how a number was worked out — which sale, what exchange rate, what rate was applied, what got rounded. That's a core promise of this whole project: every figure should be explainable.

**The problem:** the architecture had a box labeled "calculation trace" on the diagram, but it was just a box — nothing said what information it actually had to contain.

**The fix:** spelled out exactly what a calculation trace has to record: which sales it's based on, what exchange rate was used and where that rate came from, what rate rule applied, and the number both before and after rounding.

---

### 6. The first draft mixed up who the statement is for

This one wasn't found by checking figures against the architecture — it was caught by a human (you) reading the rendered result and noticing it didn't feel right. It's the most important finding in this document, so it gets its own number even though it's a different kind of problem than the first five.

**The problem:** the first version of the statement put internal engineering detail directly in front of the author — things like raw database IDs (`RE-001`, `AGV-NC-2025-01`), a direct reference to an internal design document (`ADR 0007`), the publisher's own retained share of the money, and the co-author's exact euro amount (which isn't even Niamh's business to see — that's Sean's private figure, on her statement).

**Why that happened:** a royalty statement actually needs to serve two completely different readers — the author, who wants a clean, trustworthy "here's what you earned and why," and the publisher's own bookkeeping, which needs every raw number and formula for audit purposes. The first draft tried to be both documents at once, and ended up being a good fit for neither.

**The fix:** split it into two separate files:

- **`statement-payee.html`** — what the author actually sees. Plain language, no internal IDs, no publisher figures, no co-author's exact numbers. Still explains *how* two of the numbers were worked out, just in a sentence a human can read, not a formula full of entity codes.
- **`statement-ledger.html`** — the internal version, with everything the payee statement leaves out: every raw ID, every formula, the publisher's own share, the full trace for every line.

The reassuring part: this didn't require redesigning anything underneath. The architecture already had two separate concepts for this — a `Statement` (for the author) and a `LedgerEntry`/`CalculationTrace` (internal) are different entities in the design. The first draft just rendered both into one page instead of respecting the separation that was already there.

---

## Things that are still genuinely open (not fixed, just noted)

These aren't gaps the mock-up proved exist — they just didn't come up in this particular fictional example, so they're still open questions rather than solved problems:

- **What happens if a deal pays 100% of the money to the author**, leaving the publisher with nothing on that line? The rounding rules need a special case for this, and it's written down, but this mock-up's numbers never actually trigger it, so it's never been tested in practice.
- **Tax and VAT** — deliberately not touched. Still an open decision, not part of this exercise.
- **Exactly how "money actually arrived in the bank" gets recorded day to day** — the mock-up shows *that* this distinction matters (see the rounding section below), but not the operational detail of who types that number in or how it gets there.

---

## The rounding change (the one that actually matters most)

This is the single biggest thing this exercise changed, so it's worth explaining on its own.

**The original plan:** round every individual sales line to the cent, as soon as it's calculated.

**The problem with that:** a book that sold in two different countries (say, the US and the UK) ends up as two separate sales lines. If you round each one to the cent *before* adding them together, you can lose or gain a cent compared to adding them up first and rounding once at the end. That doesn't sound like much — until a book has sold through dozens of territories and channels over a year, and all those tiny one-cent differences stop cancelling out and start adding up to a total that doesn't match what you'd expect from the raw numbers.

**The concrete proof, from this mock-up:** Niamh's "The Lantern Keeper's Daughter" ebook sold in both the US and UK. Add the two together first, then round once: **€278.10**. Round each one separately, then add: **€278.11**. Same sales, same rates, one cent different — purely because of *when* you round.

**The fix:** round once per line **on the final statement**, not once per raw sale. So "US sales + UK sales for this book, this format, this channel" get added together at full precision first, and only the final total gets rounded to the cent.

This matters because a publisher statement needs to be something a rights holder can trust down to the cent — and "the total doesn't quite match if you re-add the lines" is exactly the kind of thing that erodes that trust, even when it's technically just rounding.
