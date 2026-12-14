# PROJECTS.md — Repository Map & Verification Owners

Authoritative map of all surfaces in **`islamu-ngo/Release-Engineering`**, their ownership boundaries, current initialization status, and targeted verification commands.

## Repository Layout

| Path | Kind | Status | Purpose |
|---|---|---|---|
| `Release.slnx` | `.NET 10` Solution | Active | Root solution binding `src/Release.Cli` and `tests/Release.Cli.Tests`. |
| `src/Release.Cli/` | `.NET 10` CLI (`ISLAMU.Release` / `islamu-release`) | Active | Offline-first release governance CLI (12 subcommands, strict 1-type-per-file layout, trim/single-file safe) packed as a NuGet `.NET` tool and trimmed self-contained single-file binaries. |
| `tests/Release.Cli.Tests/` | `TUnit` test project | Active | Behavioral, IL/PDB architecture-boundary, contract-differ, `Verify.TUnit` snapshot, real-binary parity (`git-cliff`, `oasdiff`, `git`, `ssh-keygen -Y`), and adversarial invariant-breaker tests. |
| `.github/workflows/ci.yml` | Self-CI Workflow | Active | SHA-pinned, read-only CI enforcing locked Release build, real-binary `TUnit` suite, `dotnet format whitespace`, self-dogfooding `preflight-range`, anonymous NuGet tool pack/restore smoke, and trimmed single-file `linux-x64` smoke. |
| `.githooks/commit-msg` | Local Git Hook | Active | Thin POSIX `sh` hook delegating commit validation to `islamu-release preflight-commit`. |
| `eng/release/release.config.yaml` & `policy/` & `toolchain.lock.json` | Policy & Toolchain Lock | Active | Repository's own self-dogfooding `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and unified 4-tool SHA-256 `toolchain.lock.json` v2. |
| `eng/release/trust/` | Trust Root | Active | Enrolled public SSH signing keys (`allowed-signers`) scoped to `git,islamu.release-engineering.release-checksums` and `rotation-history.md`. |
| `actions/preflight-tag/` | GitHub Composite Action | Planned (`PR-ACTIONS-AND-RELEASE`) | Verifies offline-signed annotated SSH tags (`allowed-signers`), tag-object identity, and non-clobber existing-release guard. |
| `actions/prepare-and-seal/` | GitHub Composite Action | Planned (`PR-ACTIONS-AND-RELEASE`) | Runs `diff-contracts`, offline `git-cliff` 3-persona rendering, `Syft` binary SBOMs (when configured), and single-read `seal-artifacts`. |
| `actions/sign-and-attest/` | GitHub Composite Action | Planned (`PR-ACTIONS-AND-RELEASE`) | Executes Cosign keyless OIDC signing and GitHub SLSA `actions/attest` directly inside the caller repo's job (`ADR-003`). |
| `actions/publish-release/` | GitHub Composite Action | Planned (`PR-ACTIONS-AND-RELEASE`) | Hardened draft create/resume, `.tag_name`/`.prerelease`/asset-identity verification, round-trip byte check, and atomic publish-once. |
| `actions/append-contributors/` | GitHub Composite Action | Planned (`PR-ACTIONS-AND-RELEASE`) | Model 2 email-free mutable contributor credit updater. |
| `.github/workflows/_container-build.yml` | Reusable Workflow | Planned (`PR-ACTIONS-AND-RELEASE`) | Digest-only multi-arch Docker Buildx, Buildx SBOM, Trivy CVE scan, and variable-driven GHCR / optional secondary registry push. |
| `.github/workflows/_workflow-security.yml` | Reusable Workflow | Planned (`PR-ACTIONS-AND-RELEASE`) | Reusable `actionlint`, `zizmor`, 40-char Action SHA-pin audit, and Dockerfile digest-pin audit. |
| `.github/workflows/release.yml` | Dogfood Release Workflow | Planned (`PR-ACTIONS-AND-RELEASE`) | Self-releases `ISLAMU.Release` to NuGet.org (Trusted Publishing OIDC) and GitHub Releases (`v0.1.0+`). |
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
| `.github/workflows/**` or `actions/**` | `actionlint`<br>`zizmor --offline --pedantic .github/workflows` *(plus `actions` once Wave 2 lands)* |
| `eng/release/policy/**`, `eng/release/release.config.yaml` | `dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- preflight-range --target 5250ba3 --head HEAD` |
| `eng/release/trust/**` | `ssh-keygen -Y find-principals -f eng/release/trust/allowed-signers -s <sig>` / format & fingerprint check against `rotation-history.md` |
| `docs/**`, `README.md`, `CONTRIBUTING.md`, `dev/**` | Verify relative Markdown links resolve, `git diff --check`, zero `ABOUTME:` headers, and dual-track parity (`docs/public/` <-> `docs/internal/`) |
