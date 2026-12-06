# ADR 0005: Keep the existing homegrown JWT/OIDC SSO; add Entra External ID as a configured provider when needed, don't rebuild auth now

## Context

The brief (§4.6) asks for an identity recommendation on Azure that leaves room for a future Microsoft Marketplace SaaS listing (explicitly out of scope to build now). [01-current-state.md](../01-current-state.md) found Phase 7 (current branch) already delivers a working federated-login system: `UserExternalLogin` keyed on `(Issuer, Subject)` — explicitly not email — with `Provider` as an informational label, backing Google and Microsoft OIDC today, plus solid test coverage (collision/linking policy, one-time code redemption, replay protection).

## Options considered

1. **Migrate to Microsoft Entra External ID (CIAM) now**, replacing the custom JWT/OIDC flow. Rejected for this phase: it would mean rebuilding and re-testing a system that already works and is well-covered by tests, for a benefit (Marketplace readiness) that isn't needed yet per the brief's own scope statement, and risks regressing Phase 7's test suite for no near-term functional gain.
2. **Keep the existing system, add Entra External ID as one more OIDC provider when Marketplace listing becomes real** (recommended). The existing `UserExternalLogin` model is already provider-agnostic — it was designed to key identity on issuer+subject precisely so a new OIDC provider is a configuration addition (new `SsoOptions` provider entry), not a schema or code change.
3. **Build a thin abstraction now that could swap to Entra External ID later without code changes.** Rejected as unnecessary — option 2's abstraction already exists (the `(Issuer, Subject)` key and `SsoOptions` provider list), so building a second abstraction on top of it would be speculative work the brief explicitly discourages ("do not build other verticals or speculative abstractions now" — the same spirit applies here).

## Decision

Option 2. No identity rebuild for this phase. When Microsoft Marketplace SaaS listing is actually pursued (explicitly future, out of scope now), add Microsoft Entra External ID as an additional entry in the existing SSO provider configuration, reusing `UserExternalLogin` as-is.

## Consequences

- Tenancy (ADR 0004) and identity stay cleanly separated: identity answers "who is this person," tenancy answers "which publisher's data can they see." Entra External ID, when added, plugs into the identity side only.
- No work item needed in the migration plan for identity beyond what ADR 0004 already requires (wiring `TenantId` onto `User`).
- Risk: if Marketplace SaaS Fulfillment APIs, when eventually built, require specific claims or a specific Entra tenant-linking pattern that the current `UserExternalLogin` schema doesn't anticipate, a small follow-up migration may be needed then — acceptable, since building for an unconfirmed future API shape now would be guessing.
