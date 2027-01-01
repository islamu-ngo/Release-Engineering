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

Prefer a direct SDK command or pinned Action over a script. When automation needs logic, use C# in the existing project that owns the operation. This includes build tasks, validation, fixtures and test drivers. Do not introduce a second implementation for CI.

### C# / `.NET 10` (`src/`, `tests/`, `eng/automation/`)
- Solution format: [`Release.slnx`](../../Release.slnx) with file-scoped namespaces (`namespace Release.Infrastructure.FileSystem;`).
- **One top-level type per file:** Each authored `.cs` file declares one top-level type. A partial type may span files. For the four shipping projects, `ArchitectureBoundaryTests` checks authored documents against embedded PDB evidence and requires each declaration's namespace to belong to that assembly. Review changed files in `tests/` and `eng/automation/` manually for the one-type rule. Their compile inventories do not establish which types each file declares.
- **Strict layer direction & isolation:** Keep console access, `System.CommandLine`, and exit mapping inside the CLI. `HttpClient` belongs only to `Release.Infrastructure.Tools.ToolchainDownloader`. Core references no project; Application references only Core. Local adapters depend inward and do not reference the host. See [ADR-004](adr/ADR-004-offline-project-boundaries.md). No consumer identifiers in any shipped assembly.
- **Composition only:** `Release.Cli.Composition` wires the concrete adapters. Command handlers and option binding depend on application operations or narrow effect contracts. The compiled boundary test checks signatures and bodies; moving a construction into a handler is not an allowed convenience.
- `Nullable=enable`, `TreatWarningsAsErrors=true`, `EnableNETAnalyzers=true`, `AnalysisMode=Recommended`, `AllowUnsafeBlocks=false`, `EnableTrimAnalyzer=true`, `EnableSingleFileAnalyzer=true`, `EnableAotAnalyzer=true`, `JsonSerializerIsReflectionEnabledByDefault=false`.
- [`Directory.Packages.props`](../../Directory.Packages.props) alone enables Central Package Management and declares package versions. Keep the committed `packages.lock.json` files and the existing locked CI restore policy.
- [`.editorconfig`](../../.editorconfig) applies the `Async` suffix convention to methods declared with `async` under `src/` and `eng/automation/`. It does not apply to synchronous methods, `Task`-returning methods without `async`, or test methods. The naming rule stays at warning severity; do not enable `IDE1006` globally just to enforce this rule, because it also reports interface and field naming.
- Immutable strongly typed domain primitives and data contracts (`readonly record struct`, `sealed record`, `IReadOnlyList<T>`, `IReadOnlyDictionary<TKey, TValue>`) instead of stringly typed APIs.
- Zero `#pragma warning disable`, zero `[SuppressMessage]` workarounds, and zero `ABOUTME:` headers.

The existing repository-wide exceptions remain unchanged. `CA1014` does not require the tools and tests to declare a CLS-compliance contract they do not offer. `CA1859` lets code expose read-only collection interfaces at layer boundaries instead of exposing concrete collection types for a performance suggestion. `CA2007` does not impose a blanket `ConfigureAwait` convention on the executable hosts, the layers they own, or their tests. The separate test-only exceptions in [`Directory.Build.props`](../../Directory.Build.props) cover BDD names and common assertion patterns. Narrow these settings only when evaluated diagnostics show that the narrower scope still covers the intended cases.

The NuGet tool package is `ISLAMU.Release`, the command is `islamu-release`, and its entry assembly is `Release.Cli`. `Release.Infrastructure` owns the embedded resources `Release.Cli.Resources.toolchain.lock.json` and `Release.Cli.Resources.cliff.base.toml`; the `Release.Cli` prefix is part of their logical names, not the assembly that contains them.

### Shell exceptions (`actions/`, `.github/workflows/`, `.githooks/`)
- Keep only the runner adapter that a technical constraint requires. Git needs an executable hook; it dispatches to the built CLI. The Linux composite Actions must also run without an SDK. `actions/lib/cli.sh` establishes trust **before** the CLI can run. Preflight and preparation bind caller context and invoke the CLI and pinned tools.
- Signing, release upload and optional credits execute without a checkout in privileged caller jobs. Do not compile code there, ship a second unreviewed host, execute the release payload, or give the offline CLI a GitHub client. Retain the independent subject check and the streaming, no-replacement transport controls at that boundary. Reconsider them only with an independently approved SDK-free replacement and equivalent failure evidence.
- Strict mode (`set -euo pipefail` in bash steps; `set -eu` in POSIX `sh` hooks).
- All inputs passed via `env:` and double-quoted (`"$VAR"`).
- No ad-hoc Python or Node.js scripts anywhere in the repository; persistent logic is C# (`.NET 10`) or POSIX Bash.
- Every Action `uses:` pinned to a 40-character commit SHA with an inline tag comment (`# vX.Y.Z`).

---

## 3. Commit & PR Taxonomy

All commits and PR titles must follow Conventional Commits (`type(scope): subject`). The [commit hook](../../.githooks/commit-msg) checks local commit messages against the [release policy](../../eng/release/policy/release-policy.yaml) and [scope registry](../../eng/release/policy/scope-registry.yaml). Review the PR title separately.

- **Release-visible types (`releaseVisibleTypes`):** `feat`, `fix`, `perf`, `revert`, `docs`
- **Internal types (`internalTypes`):** `test`, `refactor`, `style`, `build`, `ci`, `chore`
- **Public platform scopes (`publicScopes`):** `cli`, `differs`, `manifests`, `trust`, `actions`, `workflows`, `security`
- **Engineering scopes (`engineeringScopes`):** `ci`, `dependencies`, `architecture`, `documentation`, `release`, `testing`, `build`
- **Breaking signals:** Our `bang: true` policy requires both `!` in the header and a nonempty `BREAKING CHANGE:` footer. Breaking commits remain visible, including internal types and engineering scopes.
- **Changelog omission:** Nonbreaking internal types and engineering scopes are omitted automatically. Explicit `Changelog: skip` requires a nonempty `Changelog-Reason:` trailer. Never skip a breaking change.
- **Vocabulary:** Type and scope names start with a lowercase ASCII letter and contain lowercase ASCII letters, digits or hyphens. `CommitVocabulary` supplies both the header grammar and the group used by policy and git-cliff. Custom visible types default to `Changes`.

---

## 4. Review & Ownership

- [CODEOWNERS](../../.github/CODEOWNERS) routes review of `tests/**`, `.editorconfig` and `Release.slnx` to `@amirakrari` alongside workflows, Actions, engineering and product sources, build configuration and selected security and release documents. `RequiredGateTests` checks the last exact entry for each of those three patterns. Confirm effective routing with the steward on the target branch. Local entries do not establish hosted review requests, approval or branch protection.
- Every PR runs through [`AI_REVIEW.md`](../../AI_REVIEW.md) before review.
- Durable architectural insights and non-obvious root causes are logged in [`dev/_journal/`](../../dev/_journal/README.md) and promoted to ADRs or `QUICK_REFERENCE.md` per [`PROMOTION_RULES.md`](../../dev/_journal/PROMOTION_RULES.md).

### Dependency proposals

Treat [Dependabot](../../.github/dependabot.yml) updates as proposals. The configured `ci` and `deps` prefixes do not guarantee a conforming title or commit. For a nonbreaking dependency update, require `build(dependencies): <description>` on the PR and on the update entering `main`. Apply the breaking signals in section 3 when required.

Inspect the actual proposal and the commits the chosen merge method would retain. For a squash, check the final message with `islamu-release preflight-commit <message-file>`. If retaining commits, check the proposed history with `preflight-range`. Renaming a PR does not repair retained commits. Hold integration until the subject and preflight checks pass. Record the proposal, merge method, checked subject and result in the review.
