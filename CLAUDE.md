# CLAUDE.md

Guidance for Claude and other coding agents working in this repository.

## Repository map (read this first)

### Where things live
- **Git root:** `C:\Github\PublishingTracker` (GitHub: `Ian-J-Harkin/Publishing-Tracker`, so the local folder and the remote are named differently).
- **All application code is one level down in `Publishing-Tracker/`:**
  - `Publishing-Tracker/apps/api/PublishingTracker.Api.sln`: .NET API, Agent, MCP, RAG (`src/`, `tests/`)
  - `Publishing-Tracker/apps/ui-react/publishing-tracker-ui`: React UI (primary)
  - `Publishing-Tracker/apps/ui-angular/publishing-tracker-ui-angular`: Angular UI (parity track)
  - `Publishing-Tracker/infra/`: Bicep/IaC
  - `Publishing-Tracker/package.json`: npm workspaces root. Run `npm` commands from `Publishing-Tracker/`, not the git root.
- **Specs, CI and agent files are at the git root:** `docs/`, `.github/workflows/`, `CLAUDE.md`.
- **CI:** run the root `run_ci_checks.bat`. It only calls `Publishing-Tracker/run_ci_checks.bat`, which is the real script.

### Which README is canonical
- **`/README.md` (git root) is canonical.** `Publishing-Tracker/README.md` is an older copy that links to `Docs_gemini/`. Don't update it or rely on it.
- Note: the "Additional documentation" links at the bottom of the root README still point into `Docs_gemini/` (archive). For current docs, use `docs/`.

### Which docs are current
| Location | Status |
|---|---|
| `docs/` | **Current.** Phase specs, `docs/architecture/` (handoff, ADRs, migration plan), guides. |
| `docs/architecture/00-handoff-summary.md` | Current, but it uses unprefixed "Phase n" for the **royalty** track. Read those as R-Phase n. |
| `Docs_gemini/` | **Archive.** Pre-clean-architecture epics, walkthroughs and reviews. Use for history only. |
| `_bmad-output/` | **Archive / human-frozen.** Old A-Phase planning notes. Don't edit. |
| `MCP-Agent-Project-Plan.md` (root) | **Archive.** Original A-track plan; superseded by `docs/Phase-*.md`. |
| `.gemini/`, `session-state/`, `*.txt` test/error logs | Noise. Ignore. |
| `Publishing-Tracker/apps/api/docs/rag-corpus/` | RAG seed data, not documentation. |

### Phase names: three schemes collide
1. **A-Phase n**: AI-agent/MCP/RAG portfolio track. Specs are `docs/Phase-0…7-*.md`. The filenames have **no** `A-` prefix, but every `docs/Phase-n-*.md` is A-Phase n. A-Phase 7 = SSO.
2. **R-Phase n**: royalty platform. Specs are `docs/R-Phase-*.md` plus `docs/architecture/`. Branches `feature/phase0-*` and `feature/phase1-*` are **R-Phases**, even though they aren't prefixed.
3. **"Phase 2 refactor"**: the older Clean Architecture/MediatR migration (branch `refactor/clean-architecture-phase2`, now merged, `Docs_gemini/clean_architecture_phase2_walkthrough.md`). This is neither A-Phase 2 nor R-Phase 2.

Test classes such as `Phase3EvidenceAndValidationTests` use A-Phase numbers.
In anything you write, always prefix: R-Phase n / A-Phase n / "clean-architecture refactor".

### Branches
- **Base branch for new work: `main`.** Branch from `main` unless the owner names another base. `refactor/clean-architecture-phase2` (PR #2) and `feature/phase7-sso-federated-login` (PR #1) are both merged into `main` and are historical. Don't branch from them.
- Fetch can fail from agent sandboxes (proxy 403). If `origin/*` looks stale, say so rather than assuming local refs are current.

### Local clones
- **Current:** `C:\Github\PublishingTracker`. Use this one.
- **Stale:** `C:\Users\ijhar\Documents\GitHub\PublishingTracker` (old `main` only). Don't read or edit it. If you find yourself in it, stop and switch.
