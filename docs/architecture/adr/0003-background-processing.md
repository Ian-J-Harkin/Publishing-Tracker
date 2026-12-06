# ADR 0003: Background processing — Azure Container Apps Jobs for royalty runs, not Azure Functions

## Context

The brief (§6) asks for a recommendation between Azure Functions, Container Apps jobs, or a hosted worker for imports, period runs, and PDF generation, with an instruction to keep it simple. [01-current-state.md](../01-current-state.md) found the existing import pipeline already uses an in-process `BackgroundService` with a `System.Threading.Channels.Channel<T>` queue inside `PublishingTracker.Api` — a hosted-worker pattern, already running in production today for imports (albeit with gaps: no raw-file retention, weak idempotency, no transactional job boundary — tracked separately, not a processing-model problem).

## Options considered

1. **Azure Functions** (Consumption or Premium). Rejected for period-close and PDF generation specifically: default HTTP-triggered/timer-triggered execution has timeout limits that complicate a potentially long-running, multi-step allocation run across many revenue events for a larger tenant; multi-step workflows with retries would push toward Durable Functions, adding an orchestration model on top of the simpler in-process patterns the team already has working (`ScriptedChatClient`-style deterministic doubles, MediatR handlers) — net more moving parts, not less, for this team's existing toolset.
2. **Continue purely as an in-process hosted worker inside `PublishingTracker.Api`** (status quo, extended). Simplest to deploy (no new Azure resource at all). Rejected as the sole mechanism for royalty-specific work: period-close and PDF generation must not share fate, memory ceiling, or restart/redeploy cycles with the web process serving live HTTP traffic to publisher staff and (later) the rights-holder portal — a bug or OOM in PDF rendering shouldn't be able to take down login/API availability, and a web-process redeploy mid-run shouldn't silently abandon a period-close.
3. **Azure Container Apps Jobs** (recommended). Reuses the Docker/Dockerfile skillset and multi-stage build pattern already proven for `PublishingTracker.Api` and `PublishingTracker.Agent`. Jobs can be triggered on-demand (period close, explicitly requested by staff) or scheduled, run to completion with their own retry policy, and scale independently of the web tier. Consumption pricing keeps cost low at today's volume (periodic, not always-on).

## Decision

- Keep the existing in-process hosted-worker pattern for lightweight, fast, synchronous-ish work: CSV import processing (as today), bounded by the fixes already required for correctness (ADR-independent — see [01-current-state.md §4](../01-current-state.md) and the migration plan).
- Introduce `PublishingTracker.Royalty.Worker` as a new deployable, run as an **Azure Container Apps Job**, for: period-close royalty runs, and PDF/CSV statement generation. `PublishingTracker.Api` enqueues a job trigger (e.g. via a lightweight message/row-based queue in Postgres, or the Container Apps Jobs API directly) rather than running this work in-process.

## Consequences

- Two processing models exist side by side (in-process worker for imports, Container Apps Job for royalty runs/statements) rather than one uniform model — an intentional trade-off for isolating the financially-sensitive, longer-running work, not an accident. Document this clearly so a future contributor doesn't "simplify" by merging them without re-deriving this reasoning.
- One new Azure resource type (Container Apps Environment + Job) to operate, alongside the existing App Service Plan — a small addition to the Bicep, estimated at a few euros/month at current volume (see cost table in [02-target-architecture.md](../02-target-architecture.md)).
- Enables the reproducibility regression test (re-running a closed period and confirming identical results) to be run as the same Container Apps Job definition in a test/staging context, rather than needing a separate harness.
