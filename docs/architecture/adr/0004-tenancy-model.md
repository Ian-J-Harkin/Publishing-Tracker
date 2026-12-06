# ADR 0004: Introduce a first-class Tenant above User; existing single-user-ownership model does not meet multi-tenant requirements as-is

> **Update (Addendum 1.C.1):** the open question below about whether the Agent/MCP/RAG track's Catalogue reads should be tenant- or user-scoped is now resolved by the owner: **tenant-scoped**, using the same `TenantId` query filter as every other module. A dedicated cross-tenant isolation test for the Agent track's own Catalogue reads is now a required acceptance criterion (see [04-migration-plan.md](../04-migration-plan.md) Phase 4.1), not an open question.

> **Addendum — R-Phase 1 actual implementation (2026-12-06):** the foundation slice of this decision shipped on `feature/phase1-tenancy-foundation` (see [R-Phase-1-Tenancy-Foundation.md](../../R-Phase-1-Tenancy-Foundation.md)), with three deliberate narrowings from the decision below, each tracked as a known gap rather than silently dropped:
> - **No `TenantRole` yet.** `User` gained `TenantId` only, not a role field — every tenant today is still 1:1 with its original user, so "admin vs. staff" has nothing to distinguish yet. Add `TenantRole` when multi-user-per-tenant membership is actually built.
> - **`Edition`/`Platform`/`PlatformEditionMetadata` did not get their own `TenantId` column.** Isolation for these is enforced by filtering through `Book.TenantId` (e.g. `Edition` via `e.Book.TenantId`), not a direct column as this ADR originally specified. This is less exposed to drift (one `TenantId` to keep correct per catalogue item, not three), but it is a real deviation from "`TenantId` is added to ... `Edition` ... `Platform`" above — revisit if a future entity needs to be queried tenant-scoped without an eager `Book` join.
> - **The Agent/MCP/RAG track's Catalogue reads are NOT yet tenant-scoped.** Despite Addendum 1.C.1 resolving this as a required acceptance criterion, R-Phase 1 did not touch `PublishingTracker.Agent`/`Mcp` — `PublishingTracker.Agent.Tests` stayed at 83/83, unchanged. This remains open and should not be read as done.

## Context

[01-current-state.md §9](../01-current-state.md) flagged this as open: today, `Book`/`Edition`/`Platform`/`ImportJob` are owned directly by a `UserId`, with EF global query filters scoping reads to `CurrentUserId`. This models "one user owns their own catalogue" — adequate for the Agent/MCP/RAG portfolio demo's single-user-per-account shape, but the brief's §4.6 requires **one tenant per publisher**, with multiple staff/admin users per tenant, strict data isolation between tenants, and (later) a rights-holder portal that is explicitly not a tenant member.

## Options considered

1. **Keep `UserId`-based ownership, treat "tenant" as a derived grouping of users.** Rejected — there is no clean way to express "two staff members at the same publisher share a catalogue" under the current model without either duplicating data per user or retrofitting a many-to-many User↔Book relation that the query-filter pattern wasn't designed for; the brief's own note that today's filters don't cover `Edition`/`PlatformEditionMetadata` by direct query makes this riskier to patch than to replace properly.
2. **Introduce `Tenant` as a first-class entity; `Book`/`Edition`/`Platform`/`ImportJob`/new Ledger-Agreements-Statements tables all carry `TenantId`; `User` gets a `TenantId` + role within that tenant** (recommended).
3. **Introduce `Tenant` but keep it 1:1 with `User` for now, deferring multi-user-per-tenant to Phase 4.** Rejected as a false simplification — it would require the exact same schema migration as option 2 (adding `TenantId` everywhere) while still not meeting §4.6's "publisher staff" requirement at MVP, so there's no migration-effort saved by deferring, only a second migration later.

## Decision

Option 2. Add `Tenant` (maps 1:1 to "Publisher" in the brief's language — e.g. Dalenii Digital is one `Tenant`). `TenantId` is added to `Book`, `Edition` (denormalized from Book for filter performance, matching the existing Edition/PlatformEditionMetadata gap called out in 01-current-state.md), `Platform`, `ImportJob`, and all new Ledger/Agreements/Statements tables. `User` gains `TenantId` + `TenantRole` (publisher admin / publisher staff). EF global query filters are rewritten to scope on `TenantId` resolved from the authenticated user's claims, replacing today's `UserId`-based filters, and are extended to actually cover `Edition`/`PlatformEditionMetadata` directly (closing the gap the current plan doc already flags as defense-in-depth-only).

`RightsHolder` (new, Agreements module) is **not** a `User` or tenant member — it's data owned by a tenant, with an optional future link to a `User` account for portal access (Phase 4), kept as a separate concern from tenant staff accounts.

## Consequences

- Requires a real data migration: every existing `Book`/`Edition`/`Platform`/`ImportJob` row needs a `TenantId` backfilled (one tenant per existing `UserId`, as a 1:1 bootstrap, since there's no multi-user tenant today) before the new multi-tenant filters go live. This is Phase 0/1 work, not incidental — see [04-migration-plan.md](../04-migration-plan.md).
- The existing Agent/MCP/RAG track reads `Book`/`Edition` for its own tools — resolved (Addendum 1.C.1): these read paths get the same `TenantId` filter as every other module. This is a small, mechanical change to the Agent track's query paths, but it must ship with its own cross-tenant isolation test (mirroring the pattern already proven in the Agent track's existing two-user isolation tests) before being considered done — not assumed safe just because the filter pattern is copied.
- `SsoCodeStore`/`UserExternalLogin` (Phase 7) needs no structural change — identity (who is this person) stays separate from tenancy (which publisher's data can they see), which is the correct separation of concerns going forward.
