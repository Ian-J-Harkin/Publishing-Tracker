# Phase 7 — SSO via Federated Login (Option A)

> [!NOTE]
> **Status: Steps 7.1–7.2 implemented and tested; not yet verified against a live IdP.**
> On `feature/phase7-sso-federated-login`: 36 new SSO tests in `PublishingTracker.Api.Tests` (`Phase7SsoTests.cs`; suite 100/100), `PublishingTracker.Agent.Tests` unchanged (83/83), 5 React Jest tests (`src/pages/__tests__/Sso.test.tsx`). Migration `AddUserExternalLogins` generated and not yet applied to any shared database. The real Google/Microsoft round trip (§8 Manual) is still pending: no provider credentials are configured yet. **Step 7.3 (Profile page account linking) is the next to-do**; Steps 7.4–7.5 are not started.

Companion phase specification to [MCP-Agent-Project-Plan.md](../MCP-Agent-Project-Plan.md), [Phase-0-Baseline-and-Contracts.md](Phase-0-Baseline-and-Contracts.md) and [Phase-6-Deployment-and-Operational-Readiness.md](Phase-6-Deployment-and-Operational-Readiness.md).

---

## 1. Purpose, Scope, and System Boundaries

### Goal
Let users sign in with an external OpenID Connect identity provider (initially **Google** and **Microsoft**) instead of, or as well as, email + password, **without changing the token model the rest of the system relies on**.

### The decision: federate login, keep issuing our own JWT
Two approaches were considered:

| | **A. Federated login, own JWT (chosen)** | B. External IdP issues access tokens |
|---|---|---|
| Who issues the bearer token | `PublishingTracker.Api` (`TokenService`, HMAC-SHA256) — unchanged | Entra ID / Auth0 / Keycloak (RS256, JWKS) |
| Api + Agent JWT validation | Unchanged | Rewritten in both `Program.cs` files |
| `RoleValidationMiddleware` (`NameId` int + `iat`) | Unchanged | Reworked (string `sub`, IdP role mapping) |
| Agent → `/mcp` token forwarding (`PerRequestBearerHandler`) | Unchanged | Audience problem: needs On-Behalf-Of or shared audience |
| Frontend token storage / axios interceptor | Unchanged | Replaced with MSAL / `oidc-client-ts` |
| Enterprise SAML, IdP-enforced MFA/conditional access | Not provided | Provided |

Option A delivers "Sign in with Google / Microsoft" with a blast radius confined to the auth endpoints, the `User` model and the login page. The `UserExternalLogin` table it introduces is reused if the system later migrates to Option B.

```
 Browser (React UI)             PublishingTracker.Api                         IdP (Google / Microsoft)
 ──────────────────             ─────────────────────                         ────────────────────────
 click "Sign in with Google"
   ──GET /api/auth/sso/google/login──▶ Challenge("sso-google")  (PKCE, state, nonce)
                                        ──302──────────────────────────────▶ /authorize
                                                                              user authenticates
   ◀────────────────────────────────────────────────────────────302 /signin-google?code=…
   ──GET /signin-google?code=…────────▶ OIDC handler: code→id_token, validate
                                        sign in "sso-external" cookie (5 min)
                                        302 /api/auth/sso/google/complete
   ──GET …/complete───────────────────▶ read cookie → FederatedLoginCommand
                                        find-or-create User → TokenService.CreateToken
                                        store JWT under one-time code (60 s, single use)
                                        clear cookie
   ◀──302 {FrontendCallbackUrl}?code=X─
 /auth/sso/callback
   ──POST /api/auth/sso/exchange {code}─▶ redeem code (atomic remove)
   ◀──200 AuthResponse { token, … }────
 AuthContext.login(token) → /dashboard   (identical to password login from here on)
```

### Invariants
1. **No change to the bearer token.** SSO users receive exactly the JWT `TokenService.CreateToken` issues today (`NameId`, `iat`, `email`, `given_name`, `surname`, `role`). The Agent, MCP and `RoleValidationMiddleware` are untouched.
2. **Identity key is `(iss, sub)`, never email.** An external identity is matched on the validated `iss` and `sub` claims of the ID token. Email is a mutable, sometimes unverified attribute.
3. **No JWT in a URL.** The callback redirect carries only a random, single-use, 60-second code. The JWT is delivered in a `POST` response body.
4. **No open redirects.** The post-login destination is the fixed, configured `Sso:FrontendCallbackUrl`. No `returnUrl` is accepted from the request.
5. **Providers are opt-in by configuration.** A provider is registered only when its `Authority`, `ClientId` and `ClientSecret` are all present. With no providers configured, the SSO endpoints list an empty set and `login` returns `404`.
6. **Password login is unaffected**, and is refused cleanly (not thrown) for SSO-only users whose `PasswordHash` is null.

---

## 2. Account Linking Rules

`FederatedLoginCommand` resolves an external identity to a `User` in this order:

1. **Existing link** — a `UserExternalLogin` row with matching `(Issuer, Subject)` exists → sign in as that user; update `LastLoginAt`.
2. **Link to existing account by email** — only if **all** hold:
   - the provider is configured with `AllowEmailLinking = true`, and
   - the ID token carries `email_verified = true`, and
   - exactly one user has that email.
   → create the link, sign in.
3. **Email collision without trust** — a user with that email exists but rule 2 does not hold → **refuse** with `email_in_use`. The user must sign in with their password (account linking from the Profile page is Step 7.3).
4. **New user** — no user with that email → if the provider allows sign-up (`AllowSignup`, default `true`), create a `User` with `PasswordHash = null` and a link row. Role follows the existing register rule: the first user in the system becomes `Admin`, everyone else `User`.
5. **No email claim** → refuse with `email_missing`.

> [!WARNING]
> **Why `AllowEmailLinking` defaults to `false`:** Microsoft Entra ID does not emit `email_verified`, and the `email` claim of a multi-tenant Entra token is tenant-controlled. Auto-linking on it allows account takeover ("nOAuth"). Enable it only for providers that verify email ownership (Google does).

---

## 3. Data Model

### 3.1 `User` changes
- `PasswordHash` becomes `string?` (nullable column). Existing rows are unaffected.
- New factory `User.CreateExternal(email, firstName, lastName, role)` — no password.
- New `bool HasPassword => PasswordHash is not null`.
- `LoginUserQuery` and `ChangePasswordCommand` treat a null hash as "no password": login returns the generic invalid-credentials failure; change-password returns a distinct failure.

### 3.2 New `UserExternalLogins` table

| Column | Type | Notes |
|---|---|---|
| `Id` | int PK | |
| `UserId` | int FK → `Users.Id` | `ON DELETE CASCADE` |
| `Provider` | varchar(64) | configured provider key, e.g. `google` (display / audit) |
| `Issuer` | varchar(256) | validated `iss` |
| `Subject` | varchar(256) | validated `sub` |
| `EmailAtLink` | varchar(320) | email when linked (audit only) |
| `CreatedAt` / `LastLoginAt` | timestamptz | |

Unique index on `(Issuer, Subject)`; index on `UserId`. EF migration: `AddUserExternalLogins`.

---

## 4. API Surface

| Method & path | Auth | Purpose |
|---|---|---|
| `GET /api/auth/sso/providers` | anonymous | `[{ name, displayName }]` of enabled providers (drives the UI buttons) |
| `GET /api/auth/sso/{provider}/login` | anonymous | OIDC challenge; `404` for unknown provider |
| `GET /signin-{provider}` | handler-owned | OIDC redirect URI (`CallbackPath`) — register this with the IdP |
| `GET /api/auth/sso/{provider}/complete` | `sso-external` cookie | find-or-create user, mint one-time code, redirect to UI |
| `POST /api/auth/sso/exchange` | anonymous | `{ code }` → `AuthResponse` (same DTO as `/api/auth/login`); `400` if invalid/expired/used |

Failures on `complete` redirect to `{FrontendCallbackUrl}?error={code}` with one of `sso_failed`, `email_in_use`, `email_missing`, `signup_disabled`. Details are logged server-side only.

### OIDC handler settings (per provider)
- Authorization-code flow with PKCE (`ResponseType = code`, `UsePkce = true`).
- `ResponseMode = query`, so correlation/nonce cookies work as `SameSite=Lax` on a top-level redirect (no `SameSite=None` requirement).
- `MapInboundClaims = false` so `sub`, `iss`, `email`, `email_verified` keep their OIDC names.
- Scopes: `openid profile email`. `SaveTokens = false` — the IdP's tokens are discarded after the claims are read.
- `SignInScheme = "sso-external"`: a short-lived (5 min), `HttpOnly`, `SameSite=Lax` cookie used only to carry the authenticated external principal from `/signin-{provider}` to `/complete`. It is deleted in `/complete`.

### One-time code store
`ISsoCodeStore` (Application interface) with `InMemorySsoCodeStore` (Infrastructure): 32 random bytes, base64url, 60 s TTL, redeemed via atomic `TryRemove`. **Single-instance only** — scaling the API horizontally requires swapping in a shared store (Redis / Postgres row with `DELETE … RETURNING`) behind the same interface (Step 7.4).

---

## 5. Configuration

```jsonc
"Sso": {
  "FrontendCallbackUrl": "http://localhost:5173/auth/sso/callback",
  "Providers": {
    "google": {
      "DisplayName": "Google",
      "Authority": "https://accounts.google.com",
      "ClientId": "",            // secret store
      "ClientSecret": "",        // secret store
      "AllowEmailLinking": true,
      "AllowSignup": true
    },
    "microsoft": {
      "DisplayName": "Microsoft",
      // Use a tenant-specific authority (single org) or "consumers" (personal accounts).
      // Multi-tenant "common"/"organizations" needs a tenant-aware issuer validator — out of scope.
      "Authority": "https://login.microsoftonline.com/consumers/v2.0",
      "ClientId": "",
      "ClientSecret": "",
      "AllowEmailLinking": false,
      "AllowSignup": true
    }
  }
}
```

- `ClientId` / `ClientSecret` follow the Phase 6 three-tier secret model: .NET User Secrets locally (`dotnet user-secrets set "Sso:Providers:google:ClientSecret" …`), `/run/secrets/Sso__Providers__google__ClientSecret` in containers, Key Vault in Azure.
- Provider keys must match `^[a-z0-9-]{1,32}$`. They form the scheme name `sso-{key}` and callback path `/signin-{key}`.
- Startup fails fast if any provider is enabled and `FrontendCallbackUrl` is missing or not an absolute `http(s)` URL (HTTPS is required outside Development/Testing), if an enabled provider's `Authority` is not HTTPS, or if a provider is only partially configured (some but not all of `Authority` / `ClientId` / `ClientSecret` set). A provider with all three empty is simply disabled, which is how the `appsettings.json` template ships.
- IdP registration: redirect URI = `{ApiBaseUrl}/signin-{key}` for each environment.

---

## 6. Frontend (React)

- `LoginPage` fetches `/api/auth/sso/providers` and renders a "Continue with {displayName}" button per provider (full-page navigation to `{VITE_API_BASE_URL}/api/auth/sso/{name}/login`). No buttons render if the list is empty or the call fails.
- New public route `/auth/sso/callback` (`SsoCallbackPage`): reads `code` or `error`, `POST`s the code to `/api/auth/sso/exchange`, then calls `AuthContext.login(token)` and navigates to `/dashboard`. The code is removed from the address bar (`history.replaceState`) before the exchange.
- Token storage, the axios interceptor and admin detection are unchanged.
- Angular UI parity is Step 7.5.

---

## 7. Implementation Steps

| Step | Scope | Status |
|---|---|---|
| **7.1** | Backend: `User` nullable hash + `CreateExternal`, `UserExternalLogin` entity/config/migration, `FederatedLoginCommand`, `ISsoCodeStore`, `SsoOptions` + validated provider registration, SSO endpoints, null-hash guards in login/change-password, tests | Done (pending live IdP check) |
| **7.2** | React: provider buttons, `/auth/sso/callback` page, tests | Done (pending live IdP check) |
| 7.3 | Profile page: list linked providers, link a provider to a signed-in account, unlink (blocked if it would leave no sign-in method), "set password" for SSO-only users | **To do (next)** |
| 7.4 | Production hardening: shared code store for multi-instance, rate limiting on `/exchange` and `/login`, Bicep/Key Vault entries for provider secrets, structured audit log of link/sign-up events | Not started |
| 7.5 | Angular UI parity; update [Human-User-Testing-Walkthrough.md](Human-User-Testing-Walkthrough.md) and [Deployment-and-Operations-Guide.md](Deployment-and-Operations-Guide.md) | Not started |

## 8. Test Plan

**Unit (`PublishingTracker.Api.Tests`)**
- `FederatedLoginCommand`: existing link signs in; new identity creates user + link; first-ever user becomes `Admin`; verified email + `AllowEmailLinking` links; unverified email or linking disabled → `email_in_use`; missing email → `email_missing`; `AllowSignup = false` → `signup_disabled`.
- `InMemorySsoCodeStore`: redeem once; second redeem fails; expired code fails.
- `LoginUserQuery` with an SSO-only user returns invalid-credentials (no exception). `ChangePasswordCommand` for an SSO-only user fails cleanly.
- `SsoOptions` validation: bad provider key, missing callback URL, non-HTTPS callback outside Development.

**Integration (`TestWebAppFactory`)**
- `GET /api/auth/sso/providers` returns `[]` with no providers configured.
- `GET /api/auth/sso/unknown/login` → `404`.
- `GET /api/auth/sso/google/complete` without the external cookie → redirect with `error=sso_failed`.
- `POST /api/auth/sso/exchange` with an unknown code → `400`; with a code minted through the store → `200` and a JWT that authenticates against a protected endpoint; replay → `400`.

**Manual (per environment)** — real Google / Microsoft round trip; new-user sign-up; collision with an existing password account; role-change re-login still enforced for SSO users.

## 9. Out of Scope
- SAML / enterprise SSO for customer organisations (use a broker such as Entra External ID, Auth0, Keycloak or WorkOS if needed. That is a step towards Option B).
- Non-OIDC OAuth2 providers (e.g. GitHub) — need a custom claims mapping on `AddOAuth`.
- Multi-tenant Entra (`common` / `organizations` authority).
- Single logout / IdP session termination. Signing out of PublishingTracker discards the local JWT only.
