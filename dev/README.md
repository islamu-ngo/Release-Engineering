# Developer Workbench (`dev/`)

The `dev/` directory holds engineering working memory, active implementation plans, durable lessons learned, deferred backlog ledgers, and deep research reports for **`islamu-ngo/Release-Engineering`**.

## Directory Map & Git-Tracking Policy

| Path | Git-Tracked? | Purpose |
|---|---|---|
| [`dev/README.md`](README.md) | Tracked | You are here — router over the local developer workbench. |
| [`dev/active/`](active/README.md) | Anchor `README.md` tracked; subdirectories gitignored | Active local implementation plans using the Dev-Doc Triad (`*-plan.md`, `*-tasks.md`, `*-context.md`). |
| [`dev/backlog/`](backlog/README.md) | Anchor `README.md` tracked; entries gitignored | Deferred work, quarantined test failures, and successor workstreams not absorbed into an active PR. |
| [`dev/_journal/`](_journal/README.md) | **Fully tracked** | Durable engineering findings, root causes, and system-wide decisions (`journal.md`, `MAJOR_DECISIONS.md`) that outlive any single session. |
| `dev/report/` | Gitignored | Deep research reports, architecture audits, and strategy memos kept locally until distilled into ADRs or `docs/`. |
| `dev/zarchive/` | Gitignored | Completed local Dev-Doc Triad workstreams retired after their production deliverables land on `main`. |

## Graduation Flow

Keep knowledge flowing from ephemeral local notes into durable repository truth:

1. **Research & Audit (`dev/report/`)** → Distill settled decisions into [`docs/internal/adr/`](../docs/internal/adr/README.md) and [`dev/_journal/MAJOR_DECISIONS.md`](_journal/MAJOR_DECISIONS.md).
2. **Active Planning & Execution (`dev/active/<task>/`)** → Ship production code, tests, Actions, and dual-track docs; retire completed plans to `dev/zarchive/<task>/`.
3. **Non-Obvious Lessons (`dev/_journal/journal.md`)** → Promote recurring patterns to [`docs/internal/QUICK_REFERENCE.md`](../docs/internal/QUICK_REFERENCE.md) or [`docs/internal/GOVERNANCE.md`](../docs/internal/GOVERNANCE.md) per [`PROMOTION_RULES.md`](_journal/PROMOTION_RULES.md).
