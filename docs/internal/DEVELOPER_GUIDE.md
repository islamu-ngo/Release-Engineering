# Developer Guide

A 5-minute mental model for contributing to **`islamu-ngo/Release-Engineering`**.

---

## 1. Mental Model

Think of this repository as a **cryptographically verified release engine with zero product-specific knowledge**:

- **`src/ISLAMU.Release/`** (Layer 1, planned Wave 1) is a lean `.NET 10` CLI (`islamu-release`) that reads a consumer repo's `eng/release/release.config.yaml` and runs offline governance, contract diffing, `git-cliff` note rendering, deterministic single-read sealing, and OpenSSH verification.
- **`actions/*`** (Layer 2, planned Wave 2) are five SHA-pinned GitHub Composite Actions that wire `islamu-release`, `cosign`, and `actions/attest` directly inside a consumer repo's job so Fulcio binds OIDC certificates to the consumer repo's own identity.
- **`.github/workflows/_*.yml`** (Layer 2, planned Wave 2) are reusable workflows for multi-arch container builds (`_container-build.yml`) and workflow security auditing (`_workflow-security.yml`).
- **`eng/release/`** is this repository's **own** consumer configuration — `Release-Engineering` dogfoods its own CLI and trust model when cutting `vX.Y.Z` releases of itself!

---

## 2. Prerequisites

- **`.NET 10` SDK** matching [`global.json`](../../global.json) (`10.0.404`).
- **Git** (`>= 2.34` for OpenSSH `gpg.format=ssh` tag signing and verification).
- **OpenSSH** (`ssh-keygen -Y` support for offline `SHA256SUMS.sig` verification).
- **Workflow linters** (when editing `.github/` or `actions/`): `actionlint` and `zizmor`.

---

## 3. Local Development Loop

Always work on a focused feature branch cut from **`main`** and target **`main`** with your PR.

### Constrained `.NET` Environment

Use the standard ISLAMU constrained MSBuild/Roslyn flags to prevent background compiler server leaks and memory spikes:

```bash
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5
mkdir -p "$TMPDIR"
```

### Targeted Build, Test & Format (Wave 1+)

```bash
# Build single project in Release mode (TreatWarningsAsErrors=true)
dotnet build src/ISLAMU.Release/ISLAMU.Release.csproj --configuration Release -m:1 -nr:false --verbosity quiet

# Run TUnit test suite (or filter a single test class)
dotnet test --project tests/ISLAMU.Release.Tests/ISLAMU.Release.Tests.csproj --configuration Release --verbosity quiet
dotnet test --project tests/ISLAMU.Release.Tests/ISLAMU.Release.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/*<TestClass>/*"

# Check formatting against .editorconfig
dotnet format whitespace --verify-no-changes
```

### Workflow & Action Linting (Wave 2+)

```bash
actionlint
zizmor .github/workflows actions
```

### Documentation Verification

When editing `docs/`, `README.md`, `CONTRIBUTING.md`, or `dev/`:
- Confirm every relative link resolves to an existing file.
- Verify `git diff --check` reports zero trailing whitespace or conflict markers.
- Confirm dual-track parity between `docs/public/` and `docs/internal/` per [`DOCUMENTATION_ARCHITECTURE.md`](DOCUMENTATION_ARCHITECTURE.md).

---

## 4. Self-Dogfooding Rule

Every capability added to `ISLAMU.Release` or `actions/*` should be exercised by `Release-Engineering` itself before downstream consumer repositories (`Configurator`, `Event`) adopt it:

- `Release-Engineering` validates its own commits with `islamu-release preflight-commit`.
- `Release-Engineering` seals its own NuGet `.nupkg` and self-contained single-file binaries in `release-packages.v1.json` and `SHA256SUMS`.
- `Release-Engineering` signs its own tags and `SHA256SUMS.sig` under `eng/release/trust/allowed-signers` (`islamu.release-engineering.release-checksums`).
