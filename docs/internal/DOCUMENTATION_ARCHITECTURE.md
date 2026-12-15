# Documentation Architecture & Dual-Track Parity

**ISLAMU Release Engineering** separates documentation into two intentional tracks so consumer maintainers and adopters get crisp, actionable guides while core contributors and AI agents get exhaustive technical specifications.

---

## 1. Track Boundaries

| Track | Path | Audience | Style Rules |
|---|---|---|---|
| **Public Documentation** | `docs/public/` | Consumer repo maintainers, CI authors, self-hosters, auditors | Plain GitHub-flavored Markdown, zero raw HTML, copy-pasteable configs & CLI verification commands, no internal C# class names or build trivia. |
| **Internal Specifications** | `docs/internal/` | Core contributors, security reviewers, AI coding agents | Exhaustive invariants, threat models, ADRs, exact schemas, file/module boundaries, testing & self-release runbooks. |
| **Local Workbench** | `dev/` | Active developer & agent sessions | Tracked scaffolding (`README.md`, `active/README.md`, `backlog/README.md`, `_journal/`); ephemeral plans (`dev/active/*`), backlogs (`dev/backlog/*`), and research reports (`dev/report/`) are gitignored. |

---

## 2. Twin Parity Matrix

Whenever a PR modifies any external surface below, **both** the Public Guide and its Internal Technical Anchor must be updated in the same PR:

| External Surface Changed | Public Guide (`docs/public/`) | Internal Anchor (`docs/internal/`) |
|---|---|---|
| End-to-end consumer release lifecycle, everyday PR vs. signed-tag loops, multi-repo chain, and Dependabot rollout | [`release-lifecycle.md`](../public/release-lifecycle.md) | [`ARCHITECTURE.md`](ARCHITECTURE.md), [`SECURITY_MODEL.md`](SECURITY_MODEL.md), [`RELEASE_POLICY.md`](RELEASE_POLICY.md), [`RELEASE_RUNBOOK.md`](RELEASE_RUNBOOK.md) |
| Consumer onboarding, `.config/dotnet-tools.json`, `.githooks/commit-msg`, standalone binary distribution | [`getting-started.md`](../public/getting-started.md) | [`ARCHITECTURE.md`](ARCHITECTURE.md), [`DEVELOPER_GUIDE.md`](DEVELOPER_GUIDE.md) |
| `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, `nfpm.yaml`, manifest schemas | [`configuration-reference.md`](../public/configuration-reference.md) | [`ARCHITECTURE.md`](ARCHITECTURE.md), [`QUICK_REFERENCE.md`](QUICK_REFERENCE.md) |
| Composite Actions (`actions/*`), reusable workflows (`_container-build.yml`, `_workflow-security.yml`), registry variables | [`actions-and-workflows.md`](../public/actions-and-workflows.md) | [`ARCHITECTURE.md`](ARCHITECTURE.md), [`SECURITY_MODEL.md`](SECURITY_MODEL.md), [`ADR-003`](adr/ADR-003-composite-actions-oidc-identity-isolation.md) |
| Signed tag verification, Cosign/SLSA verification, `allowed-signers`, hierarchical OpenSSH namespaces, `SHA256SUMS.sig` | [`verification-and-trust.md`](../public/verification-and-trust.md) | [`SECURITY_MODEL.md`](SECURITY_MODEL.md), [`RELEASE_RUNBOOK.md`](RELEASE_RUNBOOK.md) |
| Released versions & changelog ledger | [`changelog/README.md`](../public/changelog/README.md) | [`RELEASE_POLICY.md`](RELEASE_POLICY.md), [`RELEASE_CHECKLIST.md`](RELEASE_CHECKLIST.md) |
| Adopted OSS tools (`git-cliff`, `oasdiff`, `nFPM`, `MinVer`, `Syft`, `Trivy`, `cosign`) | [`README.md`](../../README.md), [`THIRD-PARTY-NOTICES.md`](../../THIRD-PARTY-NOTICES.md) | [`ADR-002`](adr/ADR-002-build-vs-buy-oss-tooling-stack.md), [`IP_GOVERNANCE.md`](IP_GOVERNANCE.md) |

---

## 3. Resolving Disagreements

If public documentation, internal specifications, and source code disagree:
1. Determine whether the divergence is a **product bug** (code violated the intended invariant) or a **stale doc** (intentional behavior change left docs behind).
2. Never silently rewrite a security invariant to match buggy code.
3. Update code and both documentation tracks atomically once the authoritative behavior is confirmed.
