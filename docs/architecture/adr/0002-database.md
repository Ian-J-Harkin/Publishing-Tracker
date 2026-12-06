# ADR 0002: Stay on PostgreSQL (Neon), schema-separated, not Azure SQL

## Context

The brief (§6) asks for a recommendation between Azure SQL and Azure Database for PostgreSQL, justified against what's already there. [01-current-state.md](../01-current-state.md) confirms the solution already runs on PostgreSQL via Npgsql, with production hosted on external Neon (not an Azure-provisioned DB), and already uses Postgres-specific features: `jsonb` (`PlatformEditionMetadata.MetadataJson`) and `pgvector` (RAG embeddings, shared solution-wide).

## Options considered

1. **Azure SQL / Azure Database for PostgreSQL (Azure-provisioned)**, replacing Neon. Would bring the DB under the same Azure RBAC/networking boundary as the rest of the infra. Rejected as the primary database: it's a migration with no functional benefit — the brief's own ledger/reporting needs (numeric precision, strong transactions, `jsonb` for calculation traces) are equally well served by Postgres, and Azure SQL would mean re-doing the pgvector-dependent RAG module on a different engine or running two database products.
2. **Continue on Neon PostgreSQL, same instance, new schemas** (recommended). `catalogue`, `ledger`, `agreements`, `statements` as separate Postgres schemas alongside the existing default schema (effectively `rag`/app tables). No new infrastructure, no new database engine to operate, reuses the existing `NeonConnection` Key Vault secret and Bicep wiring as-is.
3. **Continue on Neon, but provision a second, separate Postgres instance/project for the royalty tables.** Cleaner physical isolation between the Agent/MCP/RAG track and the royalty platform, but doubles the managed-Postgres cost and adds a second connection string/secret to operate, for a benefit (blast-radius isolation) that schema separation plus the existing per-module EF `DbContext`/migration boundaries already deliver at this scale.

## Decision

Option 2: stay on Neon PostgreSQL, add new schemas for the royalty modules, keep one connection string/instance.

## Consequences

- Zero new database infrastructure to provision or secure; Key Vault/Bicep/managed-identity wiring is unchanged.
- `numeric(19,4)` (see ADR 0007) and native Postgres transactions give the money-handling guarantees the brief needs without a platform switch.
- Schema separation is a logical boundary only — a bug in one module's migrations could theoretically affect another module's tables in the same instance. Mitigated by: separate `DbContext` per module (no cross-schema EF navigation at the Ledger/Catalogue boundary — Ledger references Catalogue only by numeric id, never by EF navigation property), and by keeping the Agent track's own tables (`RagDocumentChunks`) untouched by any royalty migration.
- If the product later needs to isolate a specific tenant's data physically (e.g. a large publisher wanting a dedicated database), that's a future per-tenant database-per-tenant decision, not blocked by this one — connection strings are already configuration, not hardcoded.
