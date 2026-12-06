# CI & Infrastructure Known Issues

Tracked, pre-existing problems found while auditing CI status ahead of the
`PR #2 → #4 → #1 → #3` merge (2026-12-06). None of these were introduced by
that merge; none block it. Listed here so they get fixed independently,
on their own schedule, by whoever picks them up.

---

## 1. `PublishingTracker.Evals` pgvector tests are flaky in CI

**Symptom:** `API CI` intermittently fails on different `AgentMcpIntegrationEvalTests`
/ `RealPgvector_*` tests each run (seen on PR #2 and PR #3, different test
names each time), with:
```
System.InvalidOperationException : TEST_POSTGRES_CONNECTION is required for
Phase 5 Layer 2 pgvector evaluation tests, but connecting to
'Host=localhost;Port=5432;Database=publishingtracker_tests;...' failed:
23505: duplicate key value violates unique constraint "pg_database_datname_index"
```

**Cause (likely):** a test-database creation race — multiple test
classes/workers trying to create the same Postgres database name
concurrently against the shared CI Postgres container.

**Fix direction:** serialize database creation (e.g. a `[CollectionDefinition]`
fixture around the pgvector tests), or have each test worker create a
uniquely-named database instead of a shared `publishingtracker_tests`.

---

## 2. React lint failures in `setupTests.ts`

**Symptom:** `UI React CI` fails the lint step:
```
3:1   error  Use "@ts-expect-error" instead of "@ts-ignore" ...  @typescript-eslint/ban-ts-comment
4:38  error  A `require()` style import is forbidden            @typescript-eslint/no-require-imports
```
in `Publishing-Tracker/apps/ui-react/publishing-tracker-ui/src/setupTests.ts`.

**Cause:** pre-existing lint debt in the test setup file, not touched by
recent feature work.

**Fix direction:** replace `@ts-ignore` with `@ts-expect-error`; convert the
`require()` call to an ES `import`.

---

## 3. `Infra IaC` workflow fails preflight — missing repo secrets

**Symptom:** `Infra IaC` → `What-if (dev)` fails before doing anything:
```
##[error]Missing required secret: AZURE_CREDENTIALS
##[error]Missing required secret: NEON_CONNECTION_STRING_DEV
Preflight checks failed. Add the missing secrets and rerun.
```

**Cause:** `AZURE_CREDENTIALS` and `NEON_CONNECTION_STRING_DEV` were never
configured as GitHub Actions repo secrets. Consistent with the production/dev
Neon database itself being archived or deleted — there's currently no live
Azure/Neon environment for this workflow to target.

**Fix direction:** either configure the two secrets against a real
dev environment when one exists again, or disable/skip this workflow
while there's no infra to validate against, so it stops reporting a
false "failure" on every PR.

---

## 4. `pull_request` CI workflows only trigger on `branches: [main]`

**Symptom:** a PR whose base is **not** `main` (e.g. one feature branch based
on another, or a fix branch based on a feature branch) never gets any CI run
at all — not a failure, just silence. Retargeting an already-open PR's base
to `main` (e.g. via `gh pr edit --base main`) does **not** retroactively
trigger a run either, since GitHub's default `pull_request` trigger types
(`opened`, `synchronize`, `reopened`) don't include `edited`, which is what a
base-branch change produces.

**Observed:** PR #1 (`feature/phase7-sso-federated-login` → originally
`refactor/clean-architecture-phase2`, later retargeted to `main`) and PR #4
(`fix/sso-email-linking` → `feature/phase7-sso-federated-login`) never
triggered any workflow run for this reason.

**Fix direction:** this may be intentional (keep CI cost down, since `main`
is the only branch anything actually ships from), but it means a human has to
know to push an empty commit (or otherwise force a `synchronize` event) after
retargeting a PR's base, or just trust the branch's own CI history / a local
test run instead. Worth a one-line note in the contributing docs either way.
