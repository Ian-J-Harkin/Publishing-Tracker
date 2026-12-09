# Deployment Runbook — Dalenii Pilot (R-Phase 0 Epic 0.3)

Manual deployment is accepted for the Dalenii pilot (the CI/CD deploy gap tracked in [01-current-state.md §5](01-current-state.md) does not block it — see [05-risks-and-open-questions.md](05-risks-and-open-questions.md)). Because this system holds financial records, "manual" must still mean **repeatable and recorded**, not ad hoc. Follow this runbook for every deployment; record every run on the [release checklist](release-checklist-template.md).

This covers `PublishingTracker.Api` only — the one component the royalty platform's data depends on. There is currently no deploy target provisioned for `apps/ui-react` or `apps/ui-angular` (no Static Web App or equivalent in `infra/bicep/main.bicep`), so neither is in scope here. `PublishingTracker.Agent` is the Agent/MCP/RAG track (A-Phase, frozen) and is provisioned by the same Bicep template but is not this runbook's concern.

## 0. What you need before starting

- Azure CLI (`az`) logged in to the subscription that holds `rg-publishing-tracker-<env>` (the same credential CI uses as `AZURE_CREDENTIALS`, or your own `az login` if you have Contributor access).
- The target environment's Neon connection string. It lives in Key Vault (`kv-publishing-tracker-<env>`, secret `NeonConnection`) — fetch it rather than keeping a copy lying around:
  ```
  az keyvault secret show --vault-name kv-publishing-tracker-<env> --name NeonConnection --query value -o tsv
  ```
- Neon console or CLI (`neonctl`) access to the project backing `kv-publishing-tracker-<env>`'s `NeonConnection` secret, for the backup step.
- `dotnet` 10 SDK and the `dotnet-ef` tool (`dotnet tool install --global dotnet-ef` if not already present) locally.
- A blank [release checklist](release-checklist-template.md) copy, filled in as you go — not reconstructed from memory afterward.

`<env>` below is `dev` or `prod`. The Dalenii pilot runs in `prod` (there is no staging slot — `rg-publishing-tracker-prod`'s App Service Plan is Basic (B1), which does not support deployment slots; see §5).

## 1. Build

```
cd Publishing-Tracker/apps/api
dotnet restore PublishingTracker.Api.sln
dotnet build PublishingTracker.Api.sln --configuration Release
dotnet test PublishingTracker.Api.sln --configuration Release --filter "Category!=LiveEval"
```

Do not deploy a build that didn't restore/build/test cleanly here, even if CI passed on the PR — this is the artifact that actually ships, build it fresh.

```
dotnet publish src/PublishingTracker.Api/PublishingTracker.Api.csproj --configuration Release --output ./publish-output
```

Zip the publish output (the thing `az webapp deploy` actually uploads):

```
cd ./publish-output
zip -r ../publishingtracker-api-<commit-sha>.zip .
cd ..
```

Name the zip after the commit SHA you're deploying (`git rev-parse --short HEAD`) and keep it — it's your rollback artifact (§5) and goes in the release checklist's "version/commit" field.

## 2. Back up the database — before touching anything else

**This step happens before step 3, every time, with no exceptions.** A migration that looks additive-only in review can still fail partway through, or fail a later test the reviewer didn't think to run; the backup is what makes that recoverable.

Create a named Neon branch as of right now, before any migration runs:

```
neonctl branches create --project-id <neon-project-id> --parent <prod-branch-name> --name pre-deploy-<commit-sha>-<yyyyMMdd-HHmm>
```

(Or via the Neon console: Branches → Create branch → parent = the pilot's production branch, name = the same `pre-deploy-...` convention, so it's identifiable later.)

Record the branch name on the release checklist. This is the restore point for §5 — Neon's own automatic point-in-time recovery window is a backstop, not a substitute for a named, deploy-specific snapshot you can find by name six months from now.

## 3. Run the migration

Confirm first that `Database:MigrateOnStartup` is **not** relied on for this: the app defaults it to `false` in `Production` (`builder.Environment.IsDevelopment()` is the fallback in `Program.cs`), and `infra/bicep/modules/appservice.bicep` does not set it as an App Setting — so in both `dev` and `prod` App Services today, the app will **not** migrate itself on boot. Run the migration explicitly, deliberately, from here:

```
cd Publishing-Tracker/apps/api
dotnet ef database update \
  --project src/PublishingTracker.Infrastructure \
  --startup-project src/PublishingTracker.Api \
  --connection "<the NeonConnection value from step 0>"
```

Watch the output for the migration name(s) actually applied. If it fails partway through a multi-migration run, **stop** — do not proceed to step 4. Diagnose against the branch you created in step 2 (`dotnet ef database update <last-known-good-migration> --connection "<the branch's own connection string>"` is a safe place to reproduce the failure without touching the pilot's real branch further), fix forward, and re-run step 3 only once you understand what happened. Do not deploy new application code on top of a database that isn't in the state that code expects.

Record the migration name(s) applied (or "none — no pending migrations") on the release checklist.

## 4. Deploy the code

```
az webapp deploy \
  --resource-group rg-publishing-tracker-<env> \
  --name app-publishing-tracker-api-<env> \
  --src-path ./publishingtracker-api-<commit-sha>.zip \
  --type zip
```

App Service restarts the site as part of this. Give it a minute before smoke-testing.

## 5. Smoke test

```
dotnet run --project tools/PublishingTracker.HealthProbe -- \
  https://app-publishing-tracker-api-<env>.azurewebsites.net/health/ready 15
```

`/health/ready` runs `AddDbContextCheck<PublishingTrackerDbContext>` — a real check that the deployed app can actually reach the database you just migrated, not just that the process started. A non-zero exit from `HealthProbe` means **do not consider this deployment done** — go to rollback below.

Beyond the probe, exercise one real request end to end before signing off — e.g. authenticate and hit `GET /api/books` — since `/health/ready` only proves DB connectivity, not that routing/auth/the specific endpoints you changed actually work.

Record the smoke-test result (pass/fail, and what you checked beyond the probe) on the release checklist.

## 6. Rollback

There is no deployment slot on this App Service Plan tier (B1 Basic) to swap back to — rollback is redeploying the previous known-good artifact, not a slot swap. This is exactly why step 1 names every zip after a commit SHA and keeps it.

**Code-only issue** (migration was fine, the new code itself is broken): redeploy the previous commit's zip the same way as step 4:
```
az webapp deploy --resource-group rg-publishing-tracker-<env> --name app-publishing-tracker-api-<env> --src-path ./publishingtracker-api-<previous-commit-sha>.zip --type zip
```
Then re-run the step 5 smoke test against the rolled-back build.

**Migration caused the problem** (data is now in a shape the previous code doesn't expect, or the migration itself corrupted something): this is a deliberate decision, not an automatic one — EF Core's `Down()` method exists per migration but nothing in this pipeline runs it automatically in `prod`, and running it against live data without checking it first is its own risk. Options, worst-to-best understood:
- Point the app's `NeonConnection` at the pre-deploy branch from step 2 (Neon console → promote/restore from branch, or repoint the Key Vault secret and restart the App Service) if the branch's data is recent enough to accept losing anything written since the backup.
- Run the specific migration's `Down()` by name (`dotnet ef database update <migration-before-the-bad-one> --connection "..."`) only after confirming in the pre-deploy branch that `Down()` actually reverses cleanly — don't assume it does just because it compiles (see the verification pattern used for `BackfillRevenueEventFxAndUnitsFields` in [04-migration-plan.md](04-migration-plan.md)'s Epic 1.3i note, which checked this against a disposable copy before trusting it).
- Whichever path, redeploy the previous commit's zip (above) once the database is back to a state that code expects.

Record on the release checklist whether a rollback happened, and which path was used.

## 7. After

Confirm the filled-in release checklist for this deployment is saved somewhere durable (not left in a terminal scrollback) before closing this out. The first real deployment to `prod` using this runbook and the checklist template is itself the acceptance criterion for this epic — see the open item in [05-risks-and-open-questions.md](05-risks-and-open-questions.md) until that happens.
