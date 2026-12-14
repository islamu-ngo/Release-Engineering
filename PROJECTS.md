# PROJECTS.md — Repository Map & Verification Owners

Authoritative map of all surfaces in **`islamu-ngo/Release-Engineering`**, their ownership boundaries, current initialization status, and targeted verification commands.

## Repository Layout

| Path | Kind | Status | Purpose |
|---|---|---|---|
| `src/ISLAMU.Release/` | `.NET 10` CLI (`islamu-release`) | Planned (Wave 1) | Lean (~4,000–5,000 LOC) offline-first release governance CLI packed as a NuGet `.NET` tool and self-contained single-file binaries. |
| `tests/ISLAMU.Release.Tests/` | `TUnit` test project | Planned (Wave 1) | Unit, contract-differ, real-binary parity, and adversarial invariant-breaker tests (`SHA256SUMS`, `ssh-keygen -Y`, `git-cliff`, `oasdiff`). |
| `actions/preflight-tag/` | GitHub Composite Action | Planned (Wave 2) | Verifies offline-signed annotated SSH tags (`allowed-signers`), tag-object identity, and non-clobber existing-release guard. |
| `actions/prepare-and-seal/` | GitHub Composite Action | Planned (Wave 2) | Runs `diff-contracts`, offline `git-cliff` 3-persona rendering, `Syft` binary SBOMs (when configured), and single-read `seal-artifacts`. |
| `actions/sign-and-attest/` | GitHub Composite Action | Planned (Wave 2) | Executes Cosign keyless OIDC signing and GitHub SLSA `actions/attest` directly inside the caller repo's job (`ADR-003`). |
| `actions/publish-release/` | GitHub Composite Action | Planned (Wave 2) | Hardened draft create/resume, `.tag_name`/`.prerelease`/asset-identity verification, round-trip byte check, and atomic publish-once. |
| `actions/append-contributors/` | GitHub Composite Action | Planned (Wave 2) | Model 2 email-free mutable contributor credit updater. |
| `.github/workflows/_container-build.yml` | Reusable Workflow | Planned (Wave 2) | Digest-only multi-arch Docker Buildx, Buildx SBOM, Trivy CVE scan, and variable-driven GHCR / optional secondary registry push. |
| `.github/workflows/_workflow-security.yml` | Reusable Workflow | Planned (Wave 2) | Reusable `actionlint`, `zizmor`, 40-char Action SHA-pin audit, and Dockerfile digest-pin audit. |
| `.github/workflows/ci.yml` & `release.yml` | Self-CI & Dogfood Release | Planned (Wave 1–2) | Builds, tests, audits, and self-releases `ISLAMU.Release` to NuGet.org (Trusted Publishing OIDC) and GitHub Releases. |
| `eng/release/trust/` | Trust Root | Active | Enrolled public SSH signing keys (`allowed-signers`) scoped to `git,islamu.release-engineering.release-checksums` and `rotation-history.md`. |
| `eng/release/policy/` | Policy & Toolchain Lock | Planned (Wave 1) | Repository `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and SHA-256 `toolchain.lock.json`. |
| `docs/public/` | Public Guides | Active | Consumer repository onboarding, configuration reference, Actions/workflows reference, verification & trust guide, and changelog ledger. |
| `docs/internal/` | Internal Specifications | Active | Architecture, security model, ADRs, developer guide, testing standards, release runbook/policy/checklist, governance, and IP policy. |
| `dev/` | Local Workbench | Active | Tracked scaffolding (`README.md`, `active/README.md`, `backlog/README.md`, `_journal/`) plus gitignored local plans, backlogs, and reports. |
| `assets/images/adopters/ISLAMU/` | Brand Assets | Active | Draft ISLAMU logo files (`CC BY 4.0`, see folder `LICENSE.md`). |
| `islamic-value-sensitive-design/` | I-VSD Anchor | Active | Value-sensitive design traceability for sovereign, verifiable, zero-PII release engineering. |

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
| `src/ISLAMU.Release/**` (Wave 1+) | `dotnet build src/ISLAMU.Release/ISLAMU.Release.csproj --configuration Release -m:1 -nr:false --verbosity quiet`<br>`dotnet test --project tests/ISLAMU.Release.Tests/ISLAMU.Release.Tests.csproj --configuration Release --verbosity quiet` |
| `actions/**` or `.github/workflows/**` (Wave 2+) | `actionlint`<br>`zizmor .github/workflows actions` |
| `eng/release/trust/**` | `ssh-keygen -Y find-principals -f eng/release/trust/allowed-signers -s <sig>` / format & fingerprint check against `rotation-history.md` |
| `docs/**`, `README.md`, `CONTRIBUTING.md`, `dev/**` | Verify relative Markdown links resolve, `git diff --check`, zero `ABOUTME:` headers, and dual-track parity (`docs/public/` ↔ `docs/internal/`) |
