# Governance & Engineering Conventions

Operational governance standards for **`islamu-ngo/Release-Engineering`**.

---

## 1. Repository Branching & Change Posture

- **ISLAMU-Internal Scope Boundary:** Open-source (MIT) for supply-chain transparency and verifiable trust, but scoped strictly to internal release needs of `islamu-ngo/*` repositories. Proposals must name the concrete ISLAMU repository that needs the capability; requests for generic external-org features or non-GitHub CI providers are out of scope.
- **Default & Integration Branch:** `main`. All feature, bug-fix, documentation, and dependency-bump pull requests branch from and target `main`.
- **Pre-1.0 Greenfield Posture:** Until `v1.0.0` is tagged, prefer clean breaking simplifications to `release.config.yaml`, CLI flags, manifest schemas, and Action interfaces over legacy compatibility shims. Document every breaking change in `docs/public/` and `docs/internal/` in the same PR.
- **Atomic PRs:** One pull request equals one logical change. Never mix unrelated formatting rewrites, dependency bumps, and feature additions.

---

## 2. Coding & Scripting Standards

### C# / `.NET 10` (`src/`, `tests/`)
- File-scoped namespaces (`namespace ISLAMU.Release.Sealing;`).
- `Nullable=enable`, `TreatWarningsAsErrors=true`, `EnableNETAnalyzers=true`, `AnalysisMode=Recommended`, `AllowUnsafeBlocks=false`.
- Central Package Management (`Directory.Packages.props`) with committed `packages.lock.json` and `RestoreLockedMode=true` in CI.
- Explicit XML `<summary>` doc comments on public CLI command types, contracts, and configuration models.
- Immutable data contracts (`sealed record` / `IReadOnlyList<T>` / `IReadOnlyDictionary<TKey, TValue>`) for policies, diffs, and manifests.
- Zero `#pragma warning disable`, zero `[SuppressMessage]` workarounds, and zero `ABOUTME:` headers.

### POSIX Bash & GitHub Actions (`actions/`, `.github/workflows/`, `eng/`)
- Strict mode (`set -euo pipefail` in bash steps; `set -eu` in POSIX `sh` hooks).
- All inputs passed via `env:` and double-quoted (`"$VAR"`).
- No ad-hoc Python or Node.js scripts anywhere in the repository; persistent logic is C# (`.NET 10`) or POSIX Bash.
- Every Action `uses:` pinned to a 40-character commit SHA with an inline tag comment (`# vX.Y.Z`).

---

## 3. Commit & PR Taxonomy

All commits and PR titles follow Conventional Commits (`type(scope): subject`):

- **Allowed types:** `feat`, `fix`, `refactor`, `docs`, `test`, `chore`, `ci`, `deps`
- **Public platform scopes:** `cli`, `actions`, `workflows`, `manifests`, `differs`, `packaging`, `signing`, `trust`, `config`, `toolchain`
- **Engineering scopes:** `ci`, `dependencies`, `architecture`, `documentation`, `release`, `testing`, `build`, `security`

---

## 4. Review & Ownership

- Critical paths (`.github/**`, `actions/**`, `eng/**`, `src/**`, `Directory.*.props`, `global.json`, security & release docs) are protected by [`.github/CODEOWNERS`](../../.github/CODEOWNERS).
- Every PR runs through [`AI_REVIEW.md`](../../AI_REVIEW.md) before review.
- Durable architectural insights and non-obvious root causes are logged in [`dev/_journal/`](../../dev/_journal/README.md) and promoted to ADRs or `QUICK_REFERENCE.md` per [`PROMOTION_RULES.md`](../../dev/_journal/PROMOTION_RULES.md).
