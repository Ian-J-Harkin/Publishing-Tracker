# Release Checklist Template (R-Phase 0 Epic 0.3)

Copy this block for every deployment to the Dalenii pilot (`prod`) or `dev`. Fill it in live, during the deployment — not reconstructed afterward from memory. Keep completed copies appended below the template in this same file, most recent first, so there's one place with the full deployment history.

## Template

```
### Deployment — <YYYY-MM-DD HH:MM> <timezone>

- Environment: dev | prod
- Version/commit deployed: <git short SHA>
- Deployed by: <name>
- Pre-deploy DB backup: <Neon branch name from runbook §2> — created <yes/no>
- Migration(s) applied: <migration name(s), or "none — no pending migrations">
- Migration result: <clean | failed — see notes>
- Code deploy result: <az webapp deploy succeeded | failed — see notes>
- Smoke test (HealthProbe /health/ready): <pass | fail>
- Smoke test (manual endpoint check): <what was checked> — <pass | fail>
- Rollback needed: <no | yes — see notes>
- Rollback path used (if any): <redeploy previous zip | restore from branch | migration Down() | combination>
- Notes:
```

## History

*(No real deployment has happened yet — this epic's own acceptance criterion is the first entry below, recorded live when it occurs. Do not backfill a placeholder entry here.)*
