# AGENTS.md — Contribution Constitution

The always-on contract for every AI tool and human contributor working in **`islamu-ngo/Release-Engineering`**. It defines what must never happen, where authority lives, how to verify changes, and how to communicate clearly.

## Posture

- **Open-Source Internal Tooling (`islamu-ngo/*` Only):** Public and MIT-licensed for full cryptographic transparency and auditability, but strictly scoped to the release needs of **ISLAMU repositories**. Never add speculative generic abstractions, external CI-provider backends, or features not directly required by an ISLAMU repository.
- **Pre-Release Greenfield (`main` branch):** Zero external adopters; breaking changes that simplify CLI contracts, YAML schemas, Composite Actions, or reusable workflows are preferred over compatibility shims. Obsolete flags, fields, and scripts are deleted rather than shimmed.

## Authority

| Order | Source | Answers |
|---|---|---|
| 1 | [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md) & [`docs/internal/SECURITY_MODEL.md`](docs/internal/SECURITY_MODEL.md) | Non-negotiable supply-chain, cryptographic, build, and architectural invariants |
| 2 | [`docs/internal/ARCHITECTURE.md`](docs/internal/ARCHITECTURE.md) & [`docs/internal/adr/README.md`](docs/internal/adr/README.md) | 3-layer boundaries, CLI/Action seams, manifest contracts, and Build-vs-Buy decisions |
| 3 | [`docs/internal/GOVERNANCE.md`](docs/internal/GOVERNANCE.md) & [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md) | Coding conventions, documentation parity, and MIT/clean-room IP rules |
| 4 | [`PROJECTS.md`](PROJECTS.md) & [`docs/internal/TESTING.md`](docs/internal/TESTING.md) | Project layout, ownership boundaries, and verification commands |
| 5 | [`AI_REVIEW.md`](AI_REVIEW.md) & [`CONTRIBUTING.md`](CONTRIBUTING.md) | Pre-PR self-review checklist and submission requirements |

When any rule conflicts with a request, stop and ask the user. Never assume an exception.

## Prohibitions

1. **Stay Strictly Within ISLAMU Scope — Without Hardcoding One Product:** Never invent generic multi-CI backends, plugin frameworks, or features beyond what `islamu-ngo/*` repositories actually need. At the same time, never hardcode one specific ISLAMU repository's name, container image catalog, commit scopes, or OpenSSH namespace (`islamu.event.*`, `islamu.configurator.*`) inside `ISLAMU.Release` code, shared Composite Actions, or reusable workflows — all per-repo values come from `eng/release/release.config.yaml` or explicit Action inputs.
2. **Preserve Per-Repo OIDC Identity:** Never move Cosign keyless signing or GitHub SLSA attestation (`actions/attest`) into a cross-repo reusable workflow; signing must execute inside Composite Actions in the caller repository's own job (`ADR-003`).
3. **Never Compromise Offline Trust:** Never require GitHub API calls or live network access for local `prepare`, `diff-contracts`, `seal-artifacts`, `verify-release-tag`, `verify-checksums`, or `sync-public-changelog`. Never place private SSH keys, signing credentials, or long-lived API tokens in source, tests, `.env`, or CI secrets.
4. **Cryptographic Pinning Only:** Never reference third-party GitHub Actions, reusable workflows, container base images, or external OSS binaries by mutable tag (`@main`, `@v1`, `:latest`). Pin full 40-character commit SHAs or SHA-256 digests (`toolchain.lock.json` / `@sha256:...`).
5. **No Untrusted Shell Interpolation:** Never interpolate `${{ inputs.* }}`, `${{ github.* }}`, or untrusted git/commit data directly inside GitHub Actions `run:` scripts. Bind strictly through `env:` and double-quoted POSIX Bash variables. Always run `actionlint` and `zizmor` on workflow/Action edits.
6. **Fail-Closed Cryptography & Parsing:** Never hash files in separate read passes from upload/sealing (`TOCTOU`), never anchor security regexes with `$` instead of `\z`, never invoke `git-cliff` without `--no-exec`, never leak contributor emails or embargoed security content into published release notes, and never overwrite or clobber a published release or tag.
7. **Respect Build vs. Buy:** Never re-implement OpenAPI diffing (`oasdiff`), Linux package generation (`nFPM`), Git-tag `.NET` versioning (`MinVer`), binary SBOM generation (`Syft`), or changelog templating (`git-cliff`) in custom C# (`ADR-002`).
8. **MIT Clean-Room IP Hygiene:** Never copy third-party proprietary or copyleft source code, snippets, or non-permissive runtime dependencies into this MIT-licensed repository. Preserve notices for existing third-party assets (`THIRD-PARTY-NOTICES.md`).
9. **Tooling Language Discipline:** Never run or author ad-hoc Python or JavaScript/Node.js scripts. Persistent repository tooling is C# (`.NET 10`) or POSIX Bash in `eng/` or `actions/`.
10. **Strict Compiler & Build Discipline:** Never suppress warnings (`#pragma warning disable`, `[SuppressMessage]`, `NoWarn` inflation) to pass a build, never disable analyzers, and never run `.NET` builds or test suites in parallel.
11. **Honest Testing & Verification:** Never write tautological tests that mirror production formulas or mock internal core logic, never report an unexecuted command as passed, and never commit or push without explicit user authorization.
12. **Clean Style & Dual-Track Docs:** Never generate `ABOUTME:` headers or block-scoped C# namespaces; always update both `docs/public/` and `docs/internal/` in the same PR when external contracts, commands, schemas, or verification steps change.

## Verification

Target the affected projects and surfaces individually; one `.NET` project at a time; Release configuration; record every command and exit outcome honestly:

```bash
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5

dotnet build <Project.csproj> --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet
dotnet test --project <TestProject.csproj> --configuration Release --no-build -- --treenode-filter "/*/*/*<TestClass>/*"

# Workflow and Composite Action verification (when .github/ or actions/ change)
actionlint
zizmor .github/workflows actions
```

Pure documentation changes run link, hygiene, and `git diff --check` verification without unnecessary product builds.

## Readable Technical Communication

Applies to commit messages, PR descriptions, plans, reports, progress updates, and decision requests:

- Lead with the concrete problem, who is affected, what changes, and why it matters; then explain the technical mechanism and reasoning.
- Improve readability by **adding clear explanations, never by stripping technical detail, invariants, or exact identifiers**.
- **Final Teaching Summary:** Before ending a task, pausing, or claiming completion, teach the developer what changed — concrete files, patterns, invariants, data/control flow, verification executed, and what remains — so they understand the work without opening the diff.
- **Self-Contained Decision Briefs:** Never force the user to open `dev/active/` plan files or decode cryptic phase IDs to answer a question or approve a step. Always include: (1) Context & current position, (2) Plain-English substance alongside any labels, (3) The exact decision & trade-off, (4) Numbered actionable options with a clear recommendation, and (5) Immediate next action.

## Local Overrides

If `AGENTS.local.md` exists in the repository root (gitignored), follow it: it extends or overrides this file with machine-specific constraints.
