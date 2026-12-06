# PublishingTracker — Deployment, Containerization, & Operations Guide

Production and operational guide for containerizing, deploying, and operating the **PublishingTracker ecosystem**:
- **`PublishingTracker.Api`**: ASP.NET Core REST endpoints and hosted Streamable HTTP `/mcp` server.
- **`PublishingTracker.Agent`**: Authenticated two-stage agent orchestrator (`POST /api/agent/query`), semantic retrieval (`PublishingTracker.Rag`), and `CompositeToolProvider`.
- **`PostgreSQL + pgvector`**: Relational book/edition catalog and vector embedding store (`vector(1536)`).
- **`PublishingTracker.HealthProbe`**: Minimal AOT-ready native health probe executable for chiseled containers.
- **Phase 7 SSO federated login** (optional, off by default): OpenID Connect sign-in hosted in `PublishingTracker.Api`. See [§8](#8-sso-federated-login-phase-7).

---

## 1. System Architecture & Topology

```
                               ┌────────────────────────────────────────────────────────┐
                               │                    Reverse Proxy /                     │
                               │                Ingress / API Gateway                   │
                               └───────────┬────────────────────────────────┬───────────┘
                                           │                                │
                                           │ TLS Termination                │ TLS Termination
                                           │ Path: /mcp, /api/*             │ Path: /api/agent/*
                                           ▼                                ▼
                     ┌──────────────────────────────────┐     ┌──────────────────────────────────┐
                     │ Container: publishingtracker-api │     │ Container: publishingtracker-agt │
                     │   • .NET 10 Chiseled / Non-root  │     │   • .NET 10 Chiseled / Non-root  │
                     │   • Port: 8080 (HTTP)            │     │   • Port: 8080 (HTTP)            │
                     │   • Hosted /mcp Streamable HTTP  │     │   • Two-Stage Agent Loop         │
                     │   • Health: /health/ready        │     │   • Health: /health/ready        │
                     └─────────────────┬────────────────┘     └─────────────────┬────────────────┘
                                       │                                        │
                                       │ PerRequestBearerHandler                │
                                       │ Internal network connection            │
                                       └────────────────────────────────────────┤
                                                                                │
                                        ┌───────────────────────────────────────┴───────────────────┐
                                        │                                                           │
                                        ▼                                                           ▼
                      ┌───────────────────────────────────┐                       ┌───────────────────────────────────┐
                      │ Container: postgres (pgvector)    │                       │ OpenTelemetry Collector / OTLP    │
                      │   • pgvector/pgvector:pg17        │                       │   • Azure App Insights / Grafana  │
                      │   • Port: 5432                    │                       │   • Metrics, Traces & Redacted Logs
                      │   • Relational Catalog + RAG      │                       └───────────────────────────────────┘
                      └───────────────────────────────────┘
```

---

## 2. Hardened Chiseled Container Architecture

Both services use multi-stage builds rooted in `Publishing-Tracker/apps/api/`:
- **Build Stage:** `mcr.microsoft.com/dotnet/sdk:10.0` compiles the target service and `tools/PublishingTracker.HealthProbe`.
- **Runtime Stage:** `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled` provides a minimal Ubuntu Noble base stripped of shells (`/bin/sh`, `/bin/bash`), package managers (`apt`, `dpkg`), and curl/wget utilities.

### Security Attributes
1. **Non-Root Execution:** Runs strictly under UID `1654:1654` (`app`).
2. **Read-Only Root Filesystem:** Root filesystem can be mounted read-only (`read_only: true`), with writable `/tmp` (tmpfs) and `/app/temp_uploads` (mounted volume).
3. **No Shell Surface:** Eliminates shell escape vectors and arbitrary script execution inside containers.

---

## 3. Health & Readiness Probing (`PublishingTracker.HealthProbe`)

Because chiseled containers lack `curl` and `wget`, healthchecks are performed using the lightweight `PublishingTracker.HealthProbe` utility compiled during the Docker build stage and placed at `/app/healthcheck`.

### Health Endpoints
- **`/health`**: Flat aggregate health status across all registered checks.
- **`/health/live`**: Process liveness probe (returns HTTP 200 immediately if process is responsive).
- **`/health/ready`**: Readiness probe checking:
  - `PublishingTracker.Api`: Database connection status + `temp_uploads` storage availability.
  - `PublishingTracker.Agent`: Database connection status (`database`) + MCP API host `/health/live` reachability (`mcp-api`).

### HealthProbe Usage
```bash
# Probe default readiness URL (http://localhost:8080/health/ready, 5s timeout)
/app/healthcheck

# Probe specific URL with custom timeout (in seconds)
/app/healthcheck http://localhost:8080/health/ready 5
```
**Exit Codes:**
- `0`: HTTP 2xx response received within timeout.
- `1`: Non-2xx response, network failure, or timeout.

---

## 4. Network Security & Internal Transport Policy

### `AIProvider:AllowInsecureInternalHttp` Guard
- In development/testing environments, internal Docker network communication between containers (e.g., `http://api:8080/mcp`) is permitted when `AIProvider__AllowInsecureInternalHttp=true`.
- **Production Guard (`ADR-011`):** Startup validation strictly prohibits `AllowInsecureInternalHttp` outside `Development` or `Testing`. Attempting to set `AllowInsecureInternalHttp=true` with `ASPNETCORE_ENVIRONMENT=Production` causes immediate startup termination.
- In production, internal calls must route through TLS endpoints (via reverse proxy, service mesh mTLS, or internal certificates).

### Destination Trust Evaluation (`AIProviderOptions.IsEndpointTrusted`)
- **HTTPS:** Always trusted across all environments.
- **HTTP Loopback (`localhost`, `127.0.0.1`):** Trusted in `Development` and `Testing` only.
- **HTTP Internal Container Hosts (`api`, `publishingtracker-api`):** Trusted only when `AllowInsecureInternalHttp=true` AND environment is `Development` or `Testing`.
- **All other HTTP destinations:** Strictly rejected with `InvalidOperationException`.

### `Jwt:Key` Minimum Entropy & OpenTelemetry OTLP Export
- Both `PublishingTracker.Api` and `PublishingTracker.Agent` fail fast on startup if `Jwt:Key` is shorter than **32 UTF-8 bytes (256 bits)** for HMAC-SHA256.
- Setting `OTEL_EXPORTER_OTLP_ENDPOINT` enables out-of-process OTLP span export in `PublishingTracker.Agent` (`EnableSensitiveData = false`).

---

## 5. Startup Synchronization & Database Migrations

### Startup Lifecycle
1. **PostgreSQL** starts and satisfies the healthcheck probe (`pg_isready -U postgres -d publishingtracker_dev`).
2. **`PublishingTracker.Api`** boots:
   - Evaluates `Database:MigrateOnStartup` (defaults to `Environment.IsDevelopment()`, or overridden via environment variable).
   - If enabled, runs `db.Database.Migrate()` to create/update relational tables and pgvector extension.
   - Becomes healthy once database connectivity is verified.
   - Phase 7 adds migration `AddUserExternalLogins` (makes `Users.PasswordHash` nullable and creates `UserExternalLogins`). It applies through the same mechanism; see [§8.4](#84-database-migration).
3. **`PublishingTracker.Agent`** boots:
   - Configured with `depends_on: { api: { condition: service_healthy }, postgres: { condition: service_healthy } }`.
   - Never runs migrations directly (single authoritative migration owner).
   - Immediately verifies PostgreSQL schema readiness (`rag_document_chunks` query) outside `Testing` and fails fast with a clear diagnostic error if migrations are missing.
   - If `Rag:AutoSeedOnStartup=true`, reads markdown guides from `/app/docs/rag-corpus` and idempotently seeds vector embeddings into PostgreSQL.

### Shutdown Alignment
- `HostOptions.ShutdownTimeout` is set to **`75s`** in `PublishingTracker.Agent`.
- Docker Compose `stop_grace_period` is set to **`80s`**.
- This guarantees in-flight agent loops (bounded by `AgentLoopOptions.OverallTimeout = 60s`) terminate gracefully without SIGKILL corruption.

---

## 6. Local Docker Compose Stack

Start the complete local stack from the repository root:

```powershell
# 1. Default zero-key local stack (AIProvider__Type defaults to ollama; zero API keys in Compose env)
docker compose -f Publishing-Tracker/apps/api/docker-compose.yml up --build

# 2. Non-Ollama hosted provider stack (file-mounted Docker secrets at /run/secrets/, never env vars)
New-Item -ItemType Directory -Force Publishing-Tracker/apps/api/.secrets | Out-Null
Set-Content -NoNewline Publishing-Tracker/apps/api/.secrets/ai_provider_api_key.secret "<your-gemini-or-openrouter-key>"
Set-Content -NoNewline Publishing-Tracker/apps/api/.secrets/jwt_key.secret "YourSecureDevelopmentSecretKeyAtLeast32BytesLong!"
$env:AI_PROVIDER_TYPE="gemini" # optional; docker-compose.secrets.yml defaults to gemini
docker compose -f Publishing-Tracker/apps/api/docker-compose.yml -f Publishing-Tracker/apps/api/docker-compose.secrets.yml up --build
```

> [!WARNING]
> **Never store or inject cloud LLM API keys via `docker-compose.yml` `environment:` blocks.** Environment variables persist in container config metadata (`docker inspect`) and process listings. Use the 3-tier secret pattern wired across the solution:
> 1. **Local Native Dev (`dotnet run`):** Store keys outside the repository with `.NET User Secrets` (`dotnet user-secrets --project Publishing-Tracker/apps/api/src/PublishingTracker.Agent set "AIProvider:ApiKey" "<key>"` and `UserSecretsId = publishingtracker-agent-dev-secrets`).
> 2. **Docker Compose / Containers:** Mount gitignored secret files via [docker-compose.secrets.yml](../Publishing-Tracker/apps/api/docker-compose.secrets.yml) into `/run/secrets/` (loaded cleanly by `ContainerSecretsConfiguration.AddContainerSecrets()` and `*_FILE` resolution in `AIProviderSetup.Resolve`).
> 3. **Cloud / Production (Azure App Service + Neon PostgreSQL):** Use `SystemAssigned` Managed Identity + Azure Key Vault (`Key Vault Secrets User` RBAC) with `@Microsoft.KeyVault(SecretUri=...)` references configured in [main.bicep](../Publishing-Tracker/infra/bicep/main.bicep) and [appservice.bicep](../Publishing-Tracker/infra/bicep/modules/appservice.bicep).

### Services & Port Mappings
| Service | Container Name | Host Port | Internal Port | Description |
|---|---|---|---|---|
| PostgreSQL | `publishingtracker-postgres` | `5435` (default, or `POSTGRES_PORT`) | `5432` | PostgreSQL 17 with `pgvector` extension |
| API | `publishingtracker-api` | `7285` | `8080` | REST API + `/mcp` Streamable HTTP endpoint |
| Agent | `publishingtracker-agent` | `7290` | `8080` | Natural language agent endpoint (`/api/agent/query`) |

---

## 7. Operations Runbook

### 7.1 Cold Boot Verification
```bash
# 1. Verify all containers are healthy
docker compose ps

# 2. Check API health endpoint
curl -i http://localhost:7285/health/ready

# 3. Check Agent health endpoint
curl -i http://localhost:7290/health/ready

# 4. Obtain JWT from API
TOKEN=$(curl -s -X POST http://localhost:7285/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email":"author-a@example.test","password":"Password123!"}' | jq -r .token)

# 5. Query Agent endpoint
curl -s -X POST http://localhost:7290/api/agent/query \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"question":"Which audiobooks are missing metadata?"}' | jq .
```

### 7.2 Zero-Downtime Rolling Update (Azure Container Apps / ECS)
1. Deploy new revision of `PublishingTracker.Api`.
2. Traffic shifts only after `/health/ready` probe succeeds.
3. Deploy new revision of `PublishingTracker.Agent`.
4. Agent container drains in-flight queries within the 75s shutdown grace window.

### 7.3 Secret Rotation (JWT Signing Key)
1. Generate new 256-bit HMAC key.
2. Update key in secrets vault (Azure Key Vault / AWS Secrets Manager).
3. Restart `PublishingTracker.Api` and `PublishingTracker.Agent` simultaneously.
4. Clients re-authenticate at `/api/auth/login` to obtain fresh tokens with the new key.

---

## 8. SSO Federated Login (Phase 7)

Specification: [Phase-7-SSO-Federated-Login.md](Phase-7-SSO-Federated-Login.md). SSO is **off unless configured**: with no provider credentials the API starts normally, `GET /api/auth/sso/providers` returns `[]` and the UI shows no SSO buttons. Only `PublishingTracker.Api` needs SSO configuration. The Agent is unaffected because the API keeps issuing its own JWT.

### 8.1 Configuration Keys

| Key | Required when a provider is enabled | Notes |
|---|---|---|
| `Sso:FrontendCallbackUrl` | Yes | Absolute URL of the UI route `/auth/sso/callback`, e.g. `https://<ui-host>/auth/sso/callback`. Must be HTTPS outside Development/Testing. |
| `Sso:Providers:<key>:Authority` | Yes | HTTPS OIDC issuer, e.g. `https://accounts.google.com`, or `https://login.microsoftonline.com/consumers/v2.0` (Microsoft personal accounts) or `https://login.microsoftonline.com/<tenant-id>/v2.0` (one organisation). Multi-tenant `common`/`organizations` is not supported. |
| `Sso:Providers:<key>:ClientId` | Yes | **Secret store.** |
| `Sso:Providers:<key>:ClientSecret` | Yes | **Secret store.** |
| `Sso:Providers:<key>:DisplayName` | No | Button label; defaults to the key. |
| `Sso:Providers:<key>:AllowEmailLinking` | No (default `false`) | Auto-link to a pre-existing **SSO-only** account (no password) when the IdP asserts `email_verified`; a password account at the same email is always refused regardless of this flag (see [Phase-7-SSO-Federated-Login.md §2](Phase-7-SSO-Federated-Login.md#2-account-linking-rules)). Shipped `false` for both Google and Microsoft. |
| `Sso:Providers:<key>:AllowSignup` | No (default `true`) | Allow new accounts from this provider. |

The committed [appsettings.json](../Publishing-Tracker/apps/api/src/PublishingTracker.Api/appsettings.json) ships `google` and `microsoft` entries with **blank** `Authority`, `ClientId` and `ClientSecret` (disabled).

**Startup fails fast** (`Invalid SSO configuration: …`) when:
- a provider is partially configured (some but not all of `Authority` / `ClientId` / `ClientSecret`),
- an enabled provider's `Authority` is not HTTPS, or its key does not match `^[a-z0-9-]{1,32}$`,
- a provider is enabled but `Sso:FrontendCallbackUrl` is missing, or is HTTP outside Development/Testing.

### 8.2 Secrets (3-tier pattern)
Provider credentials follow the same three tiers as the JWT key and AI provider keys:
1. **Local (`dotnet run`):** `dotnet user-secrets --project Publishing-Tracker/apps/api/src/PublishingTracker.Api set "Sso:Providers:google:ClientSecret" "<secret>"` (likewise `Authority` and `ClientId`).
2. **Containers:** mount files named `Sso__Providers__google__ClientId` and `Sso__Providers__google__ClientSecret` (optionally with a `.secret` or `.txt` suffix) into `/run/secrets/`. `ContainerSecretsConfiguration` maps `__` to `:`. *[docker-compose.secrets.yml](../Publishing-Tracker/apps/api/docker-compose.secrets.yml) does not yet declare these secrets; add them per deployment.*
3. **Azure:** [keyvault.bicep](../Publishing-Tracker/infra/bicep/modules/keyvault.bicep) (Step 7.4) declares four `@secure()` params — `ssoGoogleClientId`, `ssoGoogleClientSecret`, `ssoMicrosoftClientId`, `ssoMicrosoftClientSecret` — each wired to a conditional Key Vault secret (created only when non-empty): `Sso--Providers--google--ClientId`, `Sso--Providers--google--ClientSecret`, `Sso--Providers--microsoft--ClientId`, `Sso--Providers--microsoft--ClientSecret`. [main.bicep](../Publishing-Tracker/infra/bicep/main.bicep) accepts the same four params and passes them through to the `keyVault` module. Reference the resulting secrets from App Service settings `Sso__Providers__google__ClientId` / `Sso__Providers__google__ClientSecret` (and the Microsoft equivalents) with `@Microsoft.KeyVault(SecretUri=...)` — the `--` separator in the Key Vault secret name maps to `:`/`__` the same way other secrets in this guide do.

### 8.3 Identity Provider Registration
For each provider and environment, register the redirect URI **`{ApiBaseUrl}/signin-<key>`** (for example `https://<api-host>/signin-google`). It must be the API's public HTTPS address. Behind a reverse proxy or TLS-terminating ingress, enable forwarded headers so the API builds `https://` redirect URIs.

### 8.4 Database Migration
- Migration `AddUserExternalLogins` must be applied before enabling SSO (`Database:MigrateOnStartup=true`, or apply it as part of the release).
- **Rollback caveat:** once SSO-only users exist, `Users.PasswordHash` contains `NULL` values and the migration's `Down` (restoring `NOT NULL`) will fail. Treat it as forward-only in production.
- **Step 7.4 adds migration `AddSsoCodeStores`** (creates `SsoLoginCodes` and `SsoLinkIntentCodes`, the tables backing the shared code store in [§8.5](#85-scaling)). It must also be applied — via the same `Database:MigrateOnStartup=true` mechanism, or as part of the release — before the shared store will function; until it is applied, the `SsoLoginCodes`/`SsoLinkIntentCodes` tables do not exist and any call into `DbSsoCodeStore`/`DbSsoLinkIntentStore` will fail. It has been generated but **not yet applied to any database**. No rollback caveat: both tables hold only short-lived (60s) redemption codes, so `Down` (dropping them) is always safe.

### 8.5 Scaling
As of Step 7.4, the one-time sign-in and account-link codes are stored in the database (`DbSsoCodeStore` / `DbSsoLinkIntentStore`, registered `Scoped` in DI), not in process memory, so **multiple API instances behind a load balancer now share the same redemption state** — no session affinity is required for `/api/auth/sso/*` on that account. (The original `InMemorySsoCodeStore` / `InMemorySsoLinkIntentStore` remain in the codebase for reference but are no longer wired by `AddInfrastructureServices`.) The short-lived `__pt_sso` handshake cookie is still encrypted with ASP.NET Core Data Protection, so multi-instance deployments still need a shared Data Protection key ring regardless of the code-store change.

### 8.6 Rate Limiting
`POST /api/auth/sso/{provider}/login` and `POST /api/auth/sso/exchange` are rate-limited via ASP.NET Core's `Microsoft.AspNetCore.RateLimiting` middleware: a fixed-window policy named `"sso"`, partitioned per client IP (`RateLimitPartition.GetFixedWindowLimiter`), permits 10 requests/minute per IP with `QueueLimit = 0`. Exceeding it returns `429 Too Many Requests`. Behind a reverse proxy, ensure forwarded headers are configured so `HttpContext.Connection.RemoteIpAddress` reflects the real client IP rather than the proxy's — otherwise all traffic through that proxy shares one rate-limit bucket.

### 8.7 Runbook Checks
```bash
# SSO advertised providers (expect [] when disabled)
curl -s https://<api-host>/api/auth/sso/providers

# Starting sign-in should redirect (302) to the provider's authorize endpoint
curl -s -o /dev/null -w "%{http_code} %{redirect_url}
" https://<api-host>/api/auth/sso/google/login
```
- **Rotating a provider client secret:** create the new secret at the provider, update the secret store, restart `PublishingTracker.Api`, then revoke the old secret. Existing JWTs stay valid because they are signed with `Jwt:Key`, not the provider secret.
- **Disabling a provider quickly:** clear its `ClientSecret` *and* `ClientId` *and* `Authority` (a partial set fails startup) and restart. Users already signed in keep their JWT until it expires.
