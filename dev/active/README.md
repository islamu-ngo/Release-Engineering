# Active Workstreams (`dev/active/`)

This directory holds **active, local development workstreams** governed by the Dev-Doc Triad (`*-plan.md`, `*-tasks.md`, `*-context.md`).

## Gitignore Policy & Rationale

- Subdirectories under `dev/active/` are **gitignored** (`dev/active/*`).
- **Why?** Task checkboxes, granular phase execution statuses, dirty worktree logs, and session contexts are ephemeral local working memory. Gitignoring them prevents commit log churn, PR noise, and branch merge conflicts.
- **Tracked Anchor:** Only `dev/active/README.md` is committed to Git to anchor the directory structure.

## Tool Access Guidelines for AI Agents & Developers

- **Direct File Tools:** AI agents and IDEs should access files in `dev/active/<task>/` using native file tools by deterministic path.
- **No Ad-Hoc Script Hacks:** Direct file tools operate directly on the OS filesystem and work seamlessly on gitignored paths. Never use ad-hoc Python or JavaScript scripts for file manipulation (see [`AGENTS.md`](../../AGENTS.md)).
- **Discovery:** Use directory listing or inspect the known workstream path directly; recursive fuzzy search tools skip gitignored folders by default.

## Graduation of Durable Artifacts

Active workstream docs are working memory during execution. Durable knowledge must never stay trapped in an ephemeral folder:

- **Durable Decisions & Findings:** Record in [`dev/_journal/`](../_journal/README.md).
- **Architectural Standards:** Record as an ADR in [`docs/internal/adr/`](../../docs/internal/adr/README.md).
- **Deep Research / Audits:** Keep in `dev/report/` locally and distill durable specifications into `docs/internal/`.
- **Task Completion:** When a workstream is verified and its deliverables are merged into `main`, move its local folder from `dev/active/<task>/` into `dev/zarchive/<task>/` (or delete it locally).
