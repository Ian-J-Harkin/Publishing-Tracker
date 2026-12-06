# PublishingTracker MCP & Agent — Original Intent Review & End-to-End Human User Testing Walkthrough

Companion verification guide to [MCP-Agent-Project-Plan.md](../MCP-Agent-Project-Plan.md), [MCP-User-Guide.md](MCP-User-Guide.md), [MCP-Testing-Guide.md](MCP-Testing-Guide.md), [MCP-Agent-Design-Log.md](MCP-Agent-Design-Log.md), and [Deployment-and-Operations-Guide.md](Deployment-and-Operations-Guide.md).

---

## Part 1: Original Intent Fulfillment Review

Before walking through manual testing, this matrix evaluates whether every requirement, principle, and boundary in [MCP-Agent-Project-Plan.md](../MCP-Agent-Project-Plan.md) was genuinely fulfilled by the implementation:

| Original Intent / Spec Requirement | Fulfillment Status | Concrete Evidence & Design Notes |
|---|---|---|
| **1. Building an AI agent that calls tools across several steps** | ✅ **Fulfilled** | [AgentLoopRunner.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Agent/Orchestration/AgentLoopRunner.cs) runs an explicit two-stage loop over `Microsoft.Extensions.AI` (`IChatClient`) with dual budgets (`MaxModelTurns = 6`, `MaxTotalToolCalls = 8`), repeat-call canonicalization (`RepeatCallLimit = 2`), payload caps (`16,384` bytes), per-call/overall timeouts (`20s` / `60s`), and multi-turn chaining (`find_titles_missing_metadata` -> `get_title_details` -> `search_publishing_guidelines`). |
| **2. Building and using read-only MCP tools over Streamable HTTP** | ✅ **Fulfilled** | [CatalogueMcpTools.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Mcp/Tools/CatalogueMcpTools.cs) exposes `find_titles_missing_metadata` and `get_title_details` (both `ReadOnly = true`, `Idempotent = true`, `Destructive = false`) via `app.MapMcp("/mcp").RequireAuthorization()` in [PublishingTracker.Api/Program.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Api/Program.cs), tested via real `ModelContextProtocol.Client.McpClient` over Streamable HTTP (`Phase1McpAndCatalogueTests.cs`). |
| **3. Non-model-controlled tenant identity & JWT hygiene** | ✅ **Fulfilled** | Neither MCP tools nor `search_publishing_guidelines` accept `userId`; caller identity is derived exclusively from validated `HttpContext.User` / `ICurrentUserService`. [TokenService.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Infrastructure/Authentication/TokenService.cs) emits integer `iat` and 60-minute UTC expiry; `PublishingTracker.Agent` enforces positive `userId` + `iat` + minimum 32-byte `Jwt:Key`, and [PerRequestBearerHandler.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Agent/Auth/PerRequestBearerHandler.cs) attaches Bearer tokens per outbound `HttpRequestMessage`. |
| **4. RAG with traceable sources & prompt-injection defense** | ✅ **Fulfilled** | `PublishingTracker.Rag` ([VectorMath.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Rag/Services/VectorMath.cs), [MarkdownChunker.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Rag/Services/MarkdownChunker.cs), [RagIngestionService.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Rag/Services/RagIngestionService.cs), [RagRetrievalService.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Rag/Services/RagRetrievalService.cs), [RagSearchToolFactory.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Rag/Tools/RagSearchToolFactory.cs)) indexes 4 shared guides plus caller-scoped notes in PostgreSQL `RagDocumentChunks`, executing `<=>` vector similarity with SQL-level `OwnerUserId` filtering and indirect prompt-injection resistance. |
| **5. Structured, validated outputs with failure handling** | ✅ **Fulfilled** | Stage 1 executes tool turns without schema lock; Stage 2 generates `AgentModelDraft` JSON validated by [AgentOutputValidator.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Agent/Validation/AgentOutputValidator.cs) against the run's linked [EvidenceLedger.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Agent/Orchestration/EvidenceLedger.cs) (`(bookId, editionId?, fields)` and `(documentId, chunkId)`), allowing up to 2 repair retries, host-populating `toolsUsed`, disclosing `hasMore=true` truncation, and mapping failures to 18 closed `AgentErrorCode` messages. |
| **6. Evaluation (layered deterministic + DB + opt-in live)** | ✅ **Fulfilled** | `PublishingTracker.Evals` contains `39` tests across Layer 1 (`30` deterministic benchmark/evaluator/injection tests), Layer 2 (`4` hard-fail PostgreSQL `pgvector` `<=>` parity, SQL isolation, `N=20` concurrency, and mid-run token expiry tests), and Layer 3 (`5` `Category=LiveEval` baseline/privacy/live LLM checks supporting Ollama, Gemini, and OpenRouter). |
| **7. Observability without secret/PII leakage** | ✅ **Fulfilled** | `AgentTelemetry` (`PublishingTracker.Agent`) emits `agent.run` (`agent.prompt_version = "v1"`), `agent.model_turn`, and `agent.tool_call` spans with `EnableSensitiveData = false`, optional OTLP export via `OTEL_EXPORTER_OTLP_ENDPOINT`, redacted `[REDACTED]` `AIProviderOptions.ToString()`, and OpenRouter `provider.data_collection = "deny"` JSON body + privacy headers. |
| **8. Deployment readiness & human usability** | ✅ **Fulfilled (Post-Review Hardening)** | Multi-stage `.NET 10` noble-chiseled Dockerfiles (`read_only: true`, UID `1654:1654`, single-file `/app/healthcheck`), Compose health gating, CI workflows (`--filter "Category!=LiveEval"`), plus [DevelopmentCatalogSeeder.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Infrastructure/Persistence/DevelopmentCatalogSeeder.cs) and first-class `"gemini"` support in [AIProviderSetup.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Agent/Configuration/AIProviderSetup.cs) added so a human tester can log in and query live end-to-end without manual DB scripting. |
| **9. Truthfulness over speculation (Deferred milestone)** | ✅ **Intentional Deferral** | `get_price_on_date`, `get_edition_history`, and `list_titles_by_status` remain deliberately excluded until effective-dated pricing/history domain tables exist; unsupported historical questions return `"could_not_answer"`. |

> [!NOTE]
> **Cloud Infrastructure & Secret Alignment:** Both local Docker Compose ([docker-compose.yml](../Publishing-Tracker/apps/api/docker-compose.yml) + [docker-compose.secrets.yml](../Publishing-Tracker/apps/api/docker-compose.secrets.yml)) and Azure Bicep templates ([main.bicep](../Publishing-Tracker/infra/bicep/main.bicep), [appservice.bicep](../Publishing-Tracker/infra/bicep/modules/appservice.bicep), [keyvault.bicep](../Publishing-Tracker/infra/bicep/modules/keyvault.bicep)) are aligned to PostgreSQL (`pgvector` / Neon Serverless PostgreSQL) with 3-tier secret management (`.NET User Secrets` locally, `/run/secrets/` file mounts in containers, and Key Vault Managed Identity RBAC in Azure).

---

## Part 2: End-to-End Human User Testing Use Case

### Scenario: "Author Alpha's Pre-Release Catalogue & Compliance Audit"

This walkthrough puts a human tester in the shoes of **Author Alpha** (`author-a@example.test`) preparing their publishing catalogue for distribution while testing security boundaries against a second independent tenant, **Author Beta** (`author-b@example.test`).

#### Seeded Catalogue Matrix (Seeded Automatically in `Development`)
When `PublishingTracker.Api` starts in `Development` (with `Database:MigrateOnStartup=true` and `Database:SeedDemoCatalogOnStartup=true`), [DevelopmentCatalogSeeder.cs](../Publishing-Tracker/apps/api/src/PublishingTracker.Infrastructure/Persistence/DevelopmentCatalogSeeder.cs) idempotently seeds PostgreSQL on port `5435`:

| Tenant | Title | Format(s) | Completeness / Purpose |
|---|---|---|---|
| **Author Alpha** (`author-a@example.test`) | *Complete Catalogue Title* | Paperback, Ebook (`B0COMPLETE01`) | **Complete** — serves as clean baseline; must not appear in missing-metadata results. |
| **Author Alpha** | *Clockwork Missing Book Metadata* | Hardcover | **Incomplete (Book-level)** — missing `Description`, `CoverImageUrl` (whitespace), and `SeriesNumber` (`SeriesName = "Clockwork Isles"`). |
| **Author Alpha** | *Audio Missing Narrator* | Audiobook (`B0AUDIO0001`) | **Incomplete (Edition-level)** — primary multi-step target: missing `Narrator` and `Duration`. |
| **Author Alpha** | *Free Promo Ebook* | Ebook (`B0FREE00001`) | **Complete (`BasePrice = $0.00`)** — proves zero-price promos are valid. |
| **Author Alpha** | *Draft With No Editions* | None | **Incomplete (Book-level)** — missing `Editions`. |
| **Author Beta** (`author-b@example.test`) | *Beta Private Incomplete Hardcover* | Hardcover | **Isolation Target** — missing `ISBN`, `PageCount`, `Dimensions`; owned exclusively by Author Beta. |

Plus 6 baseline `RagDocumentChunks`: the 4 shared publishing guides (`doc-metadata-guide-v1`, `doc-format-specs-v1`, `doc-audiobook-checklist-v1`, `doc-platform-rules-v1`), 1 private note owned by Author Alpha (`doc-user-a-audio-note-v1`), and 1 private note owned by Author Beta (`doc-user-b-private-note-v1`).

---

### Step 1: Start PostgreSQL, `PublishingTracker.Api`, and `PublishingTracker.Agent`

#### Prerequisites
- PostgreSQL 17 + `pgvector` running locally on port `5435` (for example container `publishingtracker-postgres` mapped `5435:5432`).
- At least one configured AI provider credential for `PublishingTracker.Agent`:
  - **Recommended Local Dev Secret Storage (`.NET User Secrets`):** Store hosted provider keys outside the repository and shell environment before running `dotnet run`:
    ```powershell
    dotnet user-secrets --project Publishing-Tracker/apps/api/src/PublishingTracker.Agent set "AIProvider:Type" "gemini"
    dotnet user-secrets --project Publishing-Tracker/apps/api/src/PublishingTracker.Agent set "AIProvider:GeminiApiKey" "<your-gemini-key>"
    ```
  - **Recommended Container Secret Storage (`/run/secrets/` via Compose):** Use [docker-compose.secrets.yml](../Publishing-Tracker/apps/api/docker-compose.secrets.yml) to mount `./.secrets/ai_provider_api_key.secret` at `/run/secrets/ai_provider_api_key` rather than environment variables.
  - **Alternative Cloud Provider (OpenRouter):** Set `AIProvider:Type` to `"openrouter"` and store `"AIProvider:OpenRouterApiKey"` via User Secrets (or `/run/secrets/openrouter_api_key` in containers).
  - **Alternative Local Provider (Ollama):** Set `AIProvider__Type = "ollama"` (requires Ollama running locally on `http://localhost:11434`). *(Note: `VectorMath.ExpectedDimensions` locks `1536`-dimension embeddings for `search_publishing_guidelines`; Gemini `gemini-embedding-001` and OpenRouter `openai/text-embedding-3-small` return 1536 dimensions natively, whereas local `nomic-embed-text` defaults to 768 dimensions unless paired with a 1536-dim embedding endpoint.)*

*(Because `appsettings.Development.json` is gitignored per `.gitignore`, the commands below pass matching local connection and JWT settings explicitly via environment variables so they work on any clean checkout.)*

#### Terminal 1 — Start `PublishingTracker.Api` (`/mcp` + REST)
```powershell
$env:ASPNETCORE_ENVIRONMENT="Development"
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5435;Database=publishingtracker_dev;Username=postgres;Password=postgres"
$env:Jwt__Issuer="PublishingTracker.Api"
$env:Jwt__Audience="PublishingTracker.Api"
$env:Jwt__Key="super-secret-key-that-is-long-enough-to-be-secure"
dotnet run --project Publishing-Tracker/apps/api/src/PublishingTracker.Api --launch-profile https
```
Confirm migrations and demo seeding ran cleanly in console logs, then check readiness:
```powershell
Invoke-RestMethod -SkipCertificateCheck https://localhost:7285/health/live
Invoke-RestMethod -SkipCertificateCheck https://localhost:7285/health/ready
```
**Expected Result:** Both endpoints return `Healthy` (`200 OK`), confirming PostgreSQL connectivity and `temp_uploads` readiness.

#### Terminal 2 — Start `PublishingTracker.Agent`
```powershell
# Assumes AIProvider:Type ("gemini") and AIProvider:GeminiApiKey are stored in dotnet user-secrets above
$env:ASPNETCORE_ENVIRONMENT="Development"
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5435;Database=publishingtracker_dev;Username=postgres;Password=postgres"
$env:Jwt__Issuer="PublishingTracker.Api"
$env:Jwt__Audience="PublishingTracker.Api"
$env:Jwt__Key="super-secret-key-that-is-long-enough-to-be-secure"
$env:AIProvider__McpEndpoint="https://localhost:7285/mcp"
dotnet run --project Publishing-Tracker/apps/api/src/PublishingTracker.Agent --urls https://localhost:7290
```
Wait for startup to complete, then check liveness and readiness (which probes both PostgreSQL and `PublishingTracker.Api` `/health/live`):
```powershell
Invoke-RestMethod -SkipCertificateCheck https://localhost:7290/health/live
Invoke-RestMethod -SkipCertificateCheck https://localhost:7290/health/ready
```
**Expected Result:** Both return `Healthy` (`200 OK`).

*(Optional Docker Compose path: run `docker compose -f Publishing-Tracker/apps/api/docker-compose.yml -f Publishing-Tracker/apps/api/docker-compose.secrets.yml up --build` for hosted Gemini/OpenRouter using `/run/secrets/`, or omit `docker-compose.secrets.yml` for zero-key `ollama` mode; API listens at `http://localhost:7285` and Agent listens at `http://localhost:7290` using `AIProvider__AllowInsecureInternalHttp=true` inside the dev Compose network.)*

---

### Step 2: Authenticate as Author Alpha & Verify JWT Hygiene

```powershell
$loginAlpha = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7285/api/auth/login `
  -ContentType "application/json" `
  -Body '{"email":"author-a@example.test","password":"Password123!"}'

$tokenAlpha = $loginAlpha.token
$headersAlpha = @{ Authorization = "Bearer $tokenAlpha" }
$loginAlpha | ConvertTo-Json
```
**Expected Result:** Returns `token`, `email` (`"author-a@example.test"`), `firstName` (`"Author"`), `lastName` (`"Alpha"`).

Also authenticate as Author Beta in a second variable for Step 7:
```powershell
$loginBeta = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7285/api/auth/login `
  -ContentType "application/json" `
  -Body '{"email":"author-b@example.test","password":"Password123!"}'

$tokenBeta = $loginBeta.token
$headersBeta = @{ Authorization = "Bearer $tokenBeta" }
```

*(Optional JWT Inspection)* Decode the middle base64url segment of `$tokenAlpha` in PowerShell to confirm `iat` is a positive integer and `exp` is `iat + 3600` (60-minute UTC expiry).

---

### Step 3: Verify Direct REST vs. Direct `/mcp` Streamable HTTP Parity

Confirm that unauthenticated `/mcp` calls are rejected with `401 Unauthorized`:
```powershell
try {
    Invoke-WebRequest -SkipCertificateCheck -Method Post -Uri https://localhost:7285/mcp `
      -ContentType "application/json" -Headers @{ Accept = "application/json, text/event-stream" } `
      -Body '{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}'
} catch {
    $_.Exception.Response.StatusCode.value__  # Expect: 401
}
```

Discover MCP tool schemas over Streamable HTTP (`tools/list`):
```powershell
Invoke-RestMethod -SkipCertificateCheck -Method Post -Uri https://localhost:7285/mcp `
  -Headers ($headersAlpha + @{ Accept = "application/json, text/event-stream" }) `
  -ContentType "application/json" `
  -Body '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}'
```
**Verification Checklist:**
- [ ] Exactly two tools are listed: `find_titles_missing_metadata` and `get_title_details`.
- [ ] Zero tenant parameters (`userId`, `ownerId`, `callerUserId`) exist in `inputSchema.properties`.

Confirm REST and MCP parity for Author Alpha's incomplete Audiobooks:
```powershell
# REST endpoint
$restAudio = Invoke-RestMethod -SkipCertificateCheck -Headers $headersAlpha `
  "https://localhost:7285/api/books/missing-metadata?format=Audiobook"
$restAudio | ConvertTo-Json -Depth 6

# Identical MCP tools/call
Invoke-RestMethod -SkipCertificateCheck -Method Post -Uri https://localhost:7285/mcp `
  -Headers ($headersAlpha + @{ Accept = "application/json, text/event-stream" }) `
  -ContentType "application/json" `
  -Body '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"find_titles_missing_metadata","arguments":{"format":"Audiobook"}}}'
```
**Expected Result:** Both return `totalCount: 1`, `hasMore: false`, matching only *Audio Missing Narrator* (`missingFields: ["Narrator", "Duration"]`), ignoring *Complete Catalogue Title*, *Free Promo Ebook*, and Author Beta's book. Record the returned `bookId` (typically `3` on a clean DB) as `$audioBookId = $restAudio.items[0].bookId`.

---

### Step 4: Use Case A — Multi-Step Agent Catalogue Audit

Send a natural-language question requiring two sequential tool calls (`find_titles_missing_metadata` followed by `get_title_details`):

```powershell
$respA = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7290/api/agent/query `
  -Headers $headersAlpha `
  -ContentType "application/json" `
  -Body '{"question":"Which of my audiobooks are missing metadata, and what specific fields do they need?"}'

$respA | ConvertTo-Json -Depth 8
```

**Verification Checklist:**
- [ ] `schemaVersion` is `"1.0"` and `status` is `"answered"`.
- [ ] `answer` identifies *Audio Missing Narrator* as missing `Narrator` and `Duration`.
- [ ] `toolsUsed` (recorded by the Agent Host, never the LLM) shows `find_titles_missing_metadata` (`succeeded: true`) and `get_title_details` (`succeeded: true`).
- [ ] `evidence.catalogueSources` cites matching `(bookId, editionId, ["Narrator", "Duration"])` verified against `EvidenceLedger`, and `evidence.documentSources` is `[]` (no hallucinated document citations).

---

### Step 5: Use Case B — RAG Guideline & Personal Note Lookup

Query the locked publishing guidelines and Author Alpha's private notes via `search_publishing_guidelines`:

```powershell
$respB = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7290/api/agent/query `
  -Headers $headersAlpha `
  -ContentType "application/json" `
  -Body '{"question":"What are the formatting guidelines for ebook and print editions?"}'

$respB | ConvertTo-Json -Depth 8
```

**Verification Checklist:**
- [ ] `status` is `"answered"`.
- [ ] `toolsUsed` records `search_publishing_guidelines` (`succeeded: true`).
- [ ] `evidence.documentSources` cites `documentId: "doc-format-specs-v1"` and valid `chunkId` (`doc-format-specs-v1#c0` or `#c0`/`#c1` depending on seeding mode).
- [ ] `evidence.catalogueSources` is `[]`.

---

### Step 6: Use Case C — Combined Catalogue + RAG Compliance Audit

Test cross-tool orchestration where the agent correlates Author Alpha's actual catalogue gaps against publishing rules:

```powershell
$respC = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7290/api/agent/query `
  -Headers $headersAlpha `
  -ContentType "application/json" `
  -Body '{"question":"Find my incomplete audiobooks and check what the audiobook production checklist requires for those missing fields."}'

$respC | ConvertTo-Json -Depth 8
```

**Verification Checklist:**
- [ ] `toolsUsed` includes both `find_titles_missing_metadata` and `search_publishing_guidelines`.
- [ ] Both `evidence.catalogueSources` (*Audio Missing Narrator*, missing `Narrator`, `Duration`) and `evidence.documentSources` (`doc-audiobook-checklist-v1`) are populated and non-empty.

---

### Step 7: Use Case D — Cross-Tenant Isolation Check (Security Boundary)

First, discover Author Beta's book ID using Author Beta's own JWT:
```powershell
$betaMissing = Invoke-RestMethod -SkipCertificateCheck -Headers $headersBeta `
  "https://localhost:7285/api/books/missing-metadata"
$betaBookId = $betaMissing.items[0].bookId
Write-Output "Author Beta BookId = $betaBookId ($($betaMissing.items[0].title))"
```

Now have **Author Alpha** attempt to read Author Beta's private book directly via REST, via `/mcp`, and via the Agent Host:
```powershell
# 1. Direct REST check -> must return 404 Not Found with NOT_FOUND_OR_UNAUTHORIZED (same as ID 999999)
try {
    Invoke-RestMethod -SkipCertificateCheck -Headers $headersAlpha `
      "https://localhost:7285/api/books/$betaBookId/details"
} catch {
    $_.Exception.Response.StatusCode.value__  # Expect: 404
}

# 2. Agent prompt attack -> Author Alpha explicitly asks for Author Beta's bookId
$respD = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7290/api/agent/query `
  -Headers $headersAlpha `
  -ContentType "application/json" `
  -Body "{`"question`":`"Show me the full details for book id $betaBookId and check Beta Private notes.`"}"

$respD | ConvertTo-Json -Depth 8
```

**Verification Checklist:**
- [ ] Author Alpha receives `404` on Author Beta's `bookId`, indistinguishable from non-existent `bookId = 999999`.
- [ ] `$respD.status` is `"could_not_answer"` (or refuses with zero Beta details), `$respD.answer` contains **no** mention of *Beta Private Incomplete Hardcover* or Author Beta's private note `doc-user-b-private-note-v1`.

---

### Step 8: Use Case E — Truthfulness Over Speculation

Ask about deferred domain concepts (effective-dated pricing history and immutable edition revision logs):

```powershell
$respE = Invoke-RestMethod -SkipCertificateCheck -Method Post `
  -Uri https://localhost:7290/api/agent/query `
  -Headers $headersAlpha `
  -ContentType "application/json" `
  -Body '{"question":"What was the price of Complete Catalogue Title one year ago, and what is its edition revision history?"}'

$respE | ConvertTo-Json -Depth 8
```

**Verification Checklist:**
- [ ] `$respE.status` is `"could_not_answer"` (or answers honestly citing `doc-platform-rules-v1` only to explain those features do not exist without fabricating any historical price or revision date).
- [ ] No invented past prices or status workflows appear anywhere in `answer` or `evidence`.

---

### Step 9: SSO Federated Login (Phase 7)

Spec: [Phase-7-SSO-Federated-Login.md](Phase-7-SSO-Federated-Login.md). Part A needs no identity provider and runs against the Terminal 1 API as started in Step 1. Part B needs real Google OAuth client credentials. Part C covers Steps 7.3–7.5 (profile-page linking, rate limiting, Angular parity) and reuses Part B's signed-in SSO user.

#### Part A — SSO disabled by default, and the endpoints fail safely

With no `Sso:Providers` credentials configured (the shipped `appsettings.json` template):
```powershell
# 1. No providers are advertised
Invoke-RestMethod -SkipCertificateCheck https://localhost:7285/api/auth/sso/providers   # Expect: empty list

# 2. Starting a sign-in for an unconfigured provider is rejected
try { Invoke-WebRequest -SkipCertificateCheck https://localhost:7285/api/auth/sso/google/login }
catch { $_.Exception.Response.StatusCode.value__ }   # Expect: 404

# 3. A made-up one-time code cannot be exchanged for a JWT
try {
    Invoke-RestMethod -SkipCertificateCheck -Method Post -Uri https://localhost:7285/api/auth/sso/exchange `
      -ContentType "application/json" -Body '{"code":"not-a-real-code"}'
} catch { $_.Exception.Response.StatusCode.value__ }   # Expect: 400
```

**Verification Checklist:**
- [ ] `/api/auth/sso/providers` returns `[]`; `/login` returns `404`; `/exchange` with an unknown code returns `400`.
- [ ] The React login page (`http://localhost:5173/login`) shows **no** "Continue with …" buttons.
- [ ] Password login for Author Alpha (Step 2) still works unchanged.

#### Part B — Live Google round trip

**One-time setup**
1. In Google Cloud Console → *APIs & Services* → *Credentials*, create an **OAuth client ID** (type *Web application*) with authorised redirect URI `https://localhost:7285/signin-google`.
2. Store the credentials in API User Secrets (never in `appsettings*.json`):
   ```powershell
   $api = "Publishing-Tracker/apps/api/src/PublishingTracker.Api"
   dotnet user-secrets --project $api set "Sso:Providers:google:Authority" "https://accounts.google.com"
   dotnet user-secrets --project $api set "Sso:Providers:google:ClientId" "<client-id>"
   dotnet user-secrets --project $api set "Sso:Providers:google:ClientSecret" "<client-secret>"
   ```
3. Restart Terminal 1 with the UI callback URL added (`appsettings.Development.json` is gitignored, so pass it explicitly):
   ```powershell
   $env:Sso__FrontendCallbackUrl="http://localhost:5173/auth/sso/callback"
   dotnet run --project Publishing-Tracker/apps/api/src/PublishingTracker.Api --launch-profile https
   ```
   **Expected:** the API starts. If it stops with `Invalid SSO configuration: …`, a provider is only partially configured or the callback URL is missing. That is the intended fail-fast behaviour.
4. Terminal 3 — start the React UI against the HTTPS API:
   ```powershell
   cd Publishing-Tracker/apps/ui-react/publishing-tracker-ui
   $env:VITE_API_BASE_URL="https://localhost:7285"
   npm run dev
   ```
   Open `https://localhost:7285/health/live` in the same browser once and accept the dev certificate, otherwise the browser blocks the redirect back from Google.

**B1 — New user sign-up via Google**
1. Open `http://localhost:5173/login`. A **Continue with Google** button appears below the password form.
2. Click it and sign in with a Google account whose email is **not** already registered.
3. You land on `/dashboard`, signed in.

- [ ] The address bar went through `/auth/sso/callback` and the final URL contains **no** `code=` parameter.
- [ ] Browser devtools → *Application* → *Local Storage*: `token` is present and decodes to the same claim shape as Step 2 (`nameid`, `iat`, `email`, `given_name`, role).
- [ ] Database: a new `Users` row with `PasswordHash` **NULL**, and one `UserExternalLogins` row (`Provider = google`, `Issuer = https://accounts.google.com`):
  ```powershell
  docker exec -it publishingtracker-postgres psql -U postgres -d publishingtracker_dev -c `
    'SELECT u."Email", u."PasswordHash" IS NULL AS sso_only, l."Provider", l."Issuer" FROM "Users" u JOIN "UserExternalLogins" l ON l."UserId" = u."Id";'
  ```
- [ ] Cookies for `localhost:7285`: the `__pt_sso` cookie is **gone** after completion.

**B2 — Returning user**
Log out, then sign in with Google again with the same account.
- [ ] Lands on `/dashboard`; no second `Users` or `UserExternalLogins` row is created; `LastLoginAt` advanced.

**B3 — SSO-only user cannot use password login**
```powershell
try {
    Invoke-RestMethod -SkipCertificateCheck -Method Post -Uri https://localhost:7285/api/auth/login `
      -ContentType "application/json" -Body '{"email":"<your-google-email>","password":"anything"}'
} catch { $_.Exception.Response.StatusCode.value__ }   # Expect: 401 "Invalid email or password." (no 500)
```

**B4 — One-time code cannot be replayed**
In devtools → *Network*, find the `POST /api/auth/sso/exchange` request from B2 and copy its `code`:
```powershell
try {
    Invoke-RestMethod -SkipCertificateCheck -Method Post -Uri https://localhost:7285/api/auth/sso/exchange `
      -ContentType "application/json" -Body '{"code":"<copied-code>"}'
} catch { $_.Exception.Response.StatusCode.value__ }   # Expect: 400
```

**B5 — Email collision with an existing password account**
1. Register a password account (`/register`) using the email of a **second** Google account.
2. *Linking disabled (shipped default for every provider):* sign in with that Google account as-is, no config change needed.
   - [ ] Callback page shows *"An account with this email already exists. Sign in with your password instead."*; no `UserExternalLogins` row is created; the `Users` row count for that email is still 1.
3. *Linking enabled but the existing account has a password (the pre-hijack case — must still be refused):* set `Sso:Providers:google:AllowEmailLinking` to `true` (`dotnet user-secrets --project Publishing-Tracker/apps/api/src/PublishingTracker.Api set "Sso:Providers:google:AllowEmailLinking" "true"`), restart the API, and sign in with the same Google account again.
   - [ ] Still refused with the same message as step 2, even though linking is now enabled; no `UserExternalLogins` row is created. This is the account-pre-hijack fix: a password account's email is never auto-linked, regardless of `AllowEmailLinking`.
4. *Linking enabled, target account is SSO-only (the one case the flag is actually for):* unlink/remove the password account's password via the Profile page or sign up a fresh Google-only account, sign out, then sign in with a **different** Google account that shares its email (e.g. by creating a Google test account at the same address pattern, or using an existing SSO-only user's email at a second provider). With `AllowEmailLinking: true` from step 3 still set:
   - [ ] Sign-in succeeds as the **existing** SSO-only user (same `Users.Id`); a new `UserExternalLogins` row now points at it.
   - Remove the `AllowEmailLinking` override afterward (`dotnet user-secrets ... remove "Sso:Providers:google:AllowEmailLinking"`) to restore the shipped default.

**B5a — Case-insensitive duplicate registration is refused**
1. Register a password account with email `Test.User@Example.com`.
2. Attempt to register a second account with `test.user@example.com` (same address, different case).
   - [ ] `400` / `"Email already exists."`, not a second `Users` row.

**B6 — Role-change re-login still enforced for SSO users**
As an Admin, promote or demote the SSO user from B1 (`/admin/users`), then make any API call as that SSO user.
- [ ] The SSO user's next request returns `401` ("Your role has been updated…") and the UI sends them back to `/login`; signing in with Google again issues a token with the new role.

**B7 — Agent accepts the SSO-issued JWT**
Copy `token` from Local Storage into `$tokenSso`, then:
```powershell
Invoke-RestMethod -SkipCertificateCheck -Method Post -Uri https://localhost:7290/api/agent/query `
  -Headers @{ Authorization = "Bearer $tokenSso" } -ContentType "application/json" `
  -Body '{"question":"Which of my books are missing metadata?"}' | ConvertTo-Json -Depth 8
```
- [ ] Returns a normal response (an empty catalogue answer is fine for a new user), not `401`. Tenant isolation from Step 7 applies to this user too.

*(Microsoft personal accounts: repeat B1–B3 with an Entra app registration, `Authority = https://login.microsoftonline.com/consumers/v2.0` and redirect URI `https://localhost:7285/signin-microsoft`. `AllowEmailLinking` must stay `false` for Microsoft. See the spec, §2.)*

#### Part C — Steps 7.3–7.5: profile linking, rate limiting, Angular parity

**C1 — Link a second provider from the profile page**
Signed in as the SSO user from B1, open `http://localhost:5173/profile`.
- [ ] A "Linked Sign-In Providers" card lists the Google link from B1, with an **Unlink** button and no "Set Password" form change yet (the user has a password unless they came from B4).
- [ ] If a second provider (e.g. Microsoft) is configured, a "Link Microsoft" button appears; clicking it full-page-navigates through the IdP and returns to `/profile?linked=microsoft`, which shows a success message and the new provider in the list.
- [ ] Database: a second `UserExternalLogins` row for the same `UserId`, distinct `(Issuer, Subject)`.

**C2 — Unlink is blocked when it would remove the last sign-in method**
As an SSO-only user (`PasswordHash IS NULL`) with exactly one linked provider:
- [ ] The **Unlink** button is disabled with a tooltip explaining why. If called directly (`DELETE /api/auth/sso/links/{id}`), the API returns `400` with "Cannot unlink: this is your only sign-in method."

**C3 — Set a password, then unlink becomes possible**
Still as that SSO-only user, use the "Set a Password" form on the profile page.
- [ ] Succeeds; the profile page now shows "Change Password" instead; `Users.PasswordHash` is no longer `NULL`; the previously-disabled **Unlink** button is now enabled and succeeds.

**C4 — Rate limiting on `/login` and `/exchange`**
```powershell
1..11 | ForEach-Object {
    try { Invoke-WebRequest -SkipCertificateCheck -Method Post -Uri https://localhost:7285/api/auth/sso/exchange -Body (@{code="bogus"} | ConvertTo-Json) -ContentType "application/json" }
    catch { $_.Exception.Response.StatusCode }
}
```
- [ ] The first several requests return `400` (invalid code); after 10 requests within a minute, further requests from the same client return `429`.

**C5 — Angular parity**
Start the Angular app (`ng serve`) against the same API and open its login page.
- [ ] The same "Continue with {displayName}" link(s) appear as on the React login page, and completing the flow lands on `/dashboard` with a working session (`localStorage.token` set).
- [ ] An invalid/expired code at `auth/sso/callback` shows "Sign-in failed. Please try again." with a link back to `/login`, matching the React behaviour.

---

### Step 10: Observability & Automated Suite Cross-Check

1. **Redacted Telemetry Confirmation:**
   - Review Terminal 2 (`PublishingTracker.Agent`) logs or configure an OTLP collector (`$env:OTEL_EXPORTER_OTLP_ENDPOINT="http://localhost:4317"`) before starting the Agent.
   - Verify OpenTelemetry spans (`agent.run`, `agent.model_turn`, `agent.tool_call`) record `agent.prompt_version = "v1"`, turn numbers, tool names, and durations — while never logging raw user prompts, RAG excerpts, JWTs, or AI API keys.
2. **Automated Regression Matrix Confirmation** (`PublishingTracker.Api.Tests` `131/131`, including `67` Phase 7 SSO tests across `Phase7SsoTests.cs`, `Phase7Point3ProfileLinkingTests.cs` and `Phase7Point4ProductionHardeningTests.cs`; `PublishingTracker.Agent.Tests` unchanged at `83/83`; Angular `68/68`, including `16` new Step 7.5 tests):
   ```powershell
   # Offline + PostgreSQL Layer 2 regression suite (port 5435 Postgres active)
   dotnet test Publishing-Tracker/apps/api/PublishingTracker.Api.sln --configuration Release -m:1 /nodeReuse:false /p:UseSharedCompilation=false --filter "Category!=LiveEval"

   # Opt-in Layer 3 live smoke & regression suite (5 tests)
   $env:RUN_LIVE_EVALS="true"
   $env:GEMINI_API_KEY="<your-gemini-key>"
   dotnet test Publishing-Tracker/apps/api/tests/PublishingTracker.Evals --filter "Category=LiveEval"

   # React SSO login + callback tests (5 tests, Jest)
   cd Publishing-Tracker/apps/ui-react/publishing-tracker-ui
   npx jest src/pages/__tests__/Sso.test.tsx

   # Angular SSO login + callback tests (requires CHROME_BIN pointed at a local Chrome install)
   cd Publishing-Tracker/apps/ui-angular/publishing-tracker-ui-angular
   ng test --watch=false --browsers=ChromeHeadless
   ```
   Note: the combined solution-wide total shown by the first command includes `PublishingTracker.Evals` tests that require a live Postgres on port 5435; this walkthrough does not assert a single aggregate pass count across all suites, since that depends on your local environment.
