# PROJECTS.md — Repository Map & Verification Owners

Authoritative map of all surfaces in **`islamu-ngo/Release-Engineering`**, their ownership boundaries, current initialization status, and targeted verification commands.

## Repository Layout

| Path | Kind | Status | Purpose |
|---|---|---|---|
| `Release.slnx` | `.NET 10` Solution | Active | Product assemblies, build host, tests and managed test peer. |
| `src/Release.Core/` | `.NET 10` library | Active | Release values, identity, typed diagnostics, policy decisions and artifact ownership. No other project references. Shipped with the CLI, not a separate package. |
| `src/Release.Application/` | `.NET 10` library | Active | Prepare, seal, verify and ledger operations, comparison strategies, typed inputs and outputs, and effect interfaces. References only Core. |
| `src/Release.Infrastructure/` | `.NET 10` library | Active | Local files, Git, SSH, processes, external tools, generated JSON and strict YAML. Owns both embedded resources. References Application and Core. |
| `src/Release.Cli/` | `.NET 10` CLI (`ISLAMU.Release` / `islamu-release`) | Active | Offline-first release governance CLI (12 subcommands, strict 1-type-per-file layout, trim/single-file safe) packed as a NuGet `.NET` tool and trimmed self-contained single-file binaries. |
| `tests/Release.Cli.Tests/` | `TUnit` test project | Active | Unit, contract, architecture, end-to-end and real-tool integration tests. `Fixtures` holds shared helpers. Reviewed JSON and Markdown snapshots stay adjacent to their tests. |
| `tests/TestChild/`, `tests/TrimProbe/` | Non-packable test executables | Active | Managed process lifetime and offline GitHub transport fixtures, plus an independent library trim probe. Neither is included in the shipped CLI. |
| `.github/workflows/ci.yml` | Self-CI Workflow | Active | SHA-pinned, read-only CI enforcing locked Release builds, real-binary `TUnit` tests, formatting, `preflight-range`, packed-tool installation, standalone dependency checks and native trimmed smoke jobs. |
| `.githooks/commit-msg` | Local Git Hook | Active | Thin POSIX `sh` hook delegating commit validation to `islamu-release preflight-commit`. |
| `eng/release/release.config.yaml` & `policy/` & `toolchain.lock.json` | Policy & Toolchain Lock | Active | Repository's own self-dogfooding `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and unified 4-tool SHA-256 `toolchain.lock.json` v2. |
| `eng/release/trust/` | Trust Root | Active | Enrolled public SSH signing keys (`allowed-signers`) scoped to `git,islamu.release-engineering.release-checksums` and `rotation-history.md`. |
| `tests/Release.Cli.Tests/Actions/` | TUnit integration tests | Active | Caller-policy controls, real Git hook, trusted launch, signing subjects and disposable publication stores. |
| `eng/release/inputs/` | Self-release | Active | Versioned author inputs. |
| `eng/automation/Release.Build/` | Build host | Active | Non-packable C# executable. Validates caller files, packages four RIDs, verifies the isolated tool and original registry receipts, and rehearses without publishing. No dependency from the product CLI. |
| `actions/preflight-tag/` | Composite Action | Active | Verifies annotated SSH tags, remote object identity and release state. |
| `actions/prepare-and-seal/` | Composite Action | Active | Resolves the CLI via `actions/lib/cli.sh`, provisions pinned tools, builds optional Linux packages, generates SBOMs, prepares notes and seals artifacts. |
| `actions/sign-and-attest/` | Composite Action | Active | Caller-owned keyless signing and provenance, package SBOM and image attestations. |
| `actions/publish-release/` | Composite Action | Active | Draft creation or exact resume, round-trip verification, and single publication update. |
| `actions/append-contributors/` | Composite Action | Active | Optional public handles in the mutable release body. |
| `.github/workflows/_container-build.yml` | Reusable Workflow | Active | Digest-only multi-arch Buildx, SBOM, Trivy scans, GHCR and optional secondary registry. |
| `.github/workflows/_workflow-security.yml`, `workflow-security.yml` | Reusable Workflow and self-caller | Active | Trusted validator checkout, actionlint, offline zizmor and pin audits. |
| `.github/workflows/release.yml` | Self-release workflow | Pre-release | NuGet.org Trusted Publishing and GitHub Releases. Requires [operator configuration](docs/internal/RELEASE_RUNBOOK.md). |
| `docs/public/` | Public Guides | Active | Consumer repository onboarding, configuration reference, Actions/workflows reference, verification & trust guide, and changelog ledger. |
| `docs/internal/` | Internal Specifications | Active | Architecture, security model, ADRs, developer guide, testing standards, release runbook/policy/checklist, governance, and IP policy. |
| `dev/` | Local Workbench | Active | Tracked scaffolding (`README.md`, `active/README.md`, `backlog/README.md`, `_journal/`) plus gitignored local plans, backlogs, and reports. |
| `assets/images/adopters/ISLAMU/` | Brand Assets | Active | Draft ISLAMU logo files (`CC BY 4.0`, see folder `LICENSE.md`). |
| `islamic-value-sensitive-design/` | I-VSD Anchor | Active | Value-sensitive design traceability (`workstreams/i-vsd-shared-release-platform.md`) for sovereign, verifiable, zero-PII release engineering. |

## Targeted Verification Commands

Run only the checks owning the files you changed. Never run `.NET` builds or test suites in parallel.

### Constrained `.NET` Environment Setup

```bash
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5
```

### By Surface

| Changed Surface | Verification Commands |
|---|---|
| `src/Release.Cli/**`, `tests/Release.Cli.Tests/**`, `Directory.*.props` | `dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet`<br>`dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity quiet`<br>`dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build`<br>`dotnet format whitespace Release.slnx --verify-no-changes --no-restore` |
| `.github/workflows/**` or `actions/**` | `actionlint` (kjanat 1.17.1)<br>`zizmor --offline --pedantic .github/workflows actions`<br>`dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll validate .` and the [Action tests](docs/internal/TESTING.md#required-check-inventory) after the serial Release builds |
| `eng/automation/Release.Build/**` or `eng/release/inputs/**` | After the serial Release build, run `dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- rehearse 0.1.0` with all four verified tools and runtime packs cached |
| `eng/release/policy/**`, `eng/release/release.config.yaml` | `dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- preflight-range --target 5250ba3f965849cbb1713418206dfcfd2a3672da --head HEAD` |
| `eng/release/trust/**` | `ssh-keygen -Y find-principals -f eng/release/trust/allowed-signers -s <sig>` / format & fingerprint check against `rotation-history.md` |
| `docs/**`, `README.md`, `CONTRIBUTING.md`, `dev/**` | Verify relative Markdown links resolve, `git diff --check`, zero `ABOUTME:` headers, and dual-track parity (`docs/public/` <-> `docs/internal/`) |
