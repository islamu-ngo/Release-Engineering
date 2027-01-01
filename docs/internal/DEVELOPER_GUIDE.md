# Developer Guide

Local development and qualification boundaries for **`islamu-ngo/Release-Engineering`**.

---

## 1. Mental Model

Keep decisions in `Release.Core`, operations and effect contracts in `Release.Application`, and local adapters in `Release.Infrastructure`. The CLI only composes and presents them. When dependencies change, review both ordinary project lockfiles and `eng/release/standalone-dependencies.json`. Standalone builds use `obj/packages.<RID>.lock.json` for each participating project, not the ordinary locks.

Think of this repository as a **cryptographically verified release engine with zero product-specific knowledge**:

- **`src/Release.Cli/`** (Layer 1, active — NuGet PackageId `ISLAMU.Release`, command `islamu-release`) is a lean `.NET 10` CLI bound by [`Release.slnx`](../../Release.slnx) that reads a consumer repo's `eng/release/release.config.yaml` and runs offline governance, contract diffing, `git-cliff` note rendering, deterministic two-tier streaming sealing, and OpenSSH verification.
- **`tests/Release.Cli.Tests/`** (active) enforces behavioral contracts, IL/Embedded-PDB architecture boundaries (1-type-per-file, acyclic layer direction, zero consumer hardcoding), `Verify.TUnit` snapshots, Worst Break adversarial invariants, and real-binary parity (`git-cliff`, `oasdiff`, `git`, `ssh-keygen -Y`).
- **`actions/*`** (Layer 2) contains five Composite Actions that wire `islamu-release`, `cosign`, and `actions/attest` directly inside a consumer repo's job so Fulcio binds OIDC certificates to the consumer repo's own identity.
- **`.github/workflows/_*.yml`** (Layer 2) are reusable workflows for multi-arch container builds (`_container-build.yml`) and workflow security auditing (`_workflow-security.yml`).
- **`eng/release/`** is this repository's **own** consumer configuration — `Release-Engineering` dogfoods its own CLI and trust model when validating commits and cutting `vX.Y.Z` releases of itself.

---

## 2. Prerequisites

- **`.NET 10` SDK** matching [`global.json`](../../global.json) (`10.0.404`).
- **Git** (`>= 2.34` for OpenSSH `gpg.format=ssh` tag signing and verification).
- **OpenSSH** (`ssh-keygen -Y` support for offline `SHA256SUMS.sig` verification).
- **Workflow linters:** `kjanat/actionlint` `1.17.1` (supports GitHub.com `$/` syntax) and `zizmor` `1.33.1`. Verify the Linux x64 actionlint archive against the SHA-256 in [`_workflow-security.yml`](../../.github/workflows/_workflow-security.yml).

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

### Targeted Build, Test, Tool Provisioning & Format

Never run `.NET` builds or test suites in parallel. Always build one project at a time in `Release` mode:

```bash
# Build CLI and test project serially in Release mode (TreatWarningsAsErrors=true)
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity quiet

# Provision all four pinned tools for the unfiltered suite
dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- ensure-tools --tools git-cliff,oasdiff,nfpm,syft
dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- verify-tools --tools git-cliff,oasdiff,nfpm,syft

# Run full TUnit test suite (or filter a single test class)
dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build
dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/*<TestClass>/*"

# Verify formatting against .editorconfig
dotnet format whitespace Release.slnx --verify-no-changes --no-restore

# Validate repository commits against self-dogfooding policy
dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- preflight-range --target 5250ba3f965849cbb1713418206dfcfd2a3672da --head HEAD
```

Omit `--tools` on both commands to provision and verify the full four-tool release set. Empty `--tools`, `--platform` and `--cache-dir` values fail with exit 64. Explicit configuration and lock errors must be fixed, not bypassed by retrying with bundled pins.

### Dual Packaging Verification (NuGet Tool + Trimmed Single-File Binary)

`consumer-smoke` checks the full version including the producer revision. It verifies the local feed copy before restore, then compares restored packages and extracted tool files before launch. For transferred packages supply the independently approved identity via `ISLAMU_TOOL_APPROVAL` as described in [consumer conformance](TESTING.md#consumer-conformance). A matching adjacent checksum is insufficient. Neither local restore nor this smoke supplies hosted trust. See [source and standalone bootstrap](ARCHITECTURE.md#composite-actions-actions).

Native CI rebuilds on the matching runner. To qualify Linux-produced archives, check the exact transferred archive, single member, mode where applicable and executable digest independently, then exercise that member without privileges on each matching host. A rebuild from the same commit is not a substitute.

```bash
# Pack NuGet .NET tool (ISLAMU.Release.*.nupkg)
dotnet pack src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -m:1 -nr:false --output "$TMPDIR/nupkg"
# Supply exactly one candidate from a fresh output directory.
dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- consumer-smoke "$TMPDIR"/nupkg/ISLAMU.Release.*.nupkg

# Publish trimmed self-contained single-file linux-x64 binary (does not touch packages.lock.json)
dotnet publish src/Release.Cli/Release.Cli.csproj --configuration Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:PublishTrimmed=true -p:PackAsTool=false -m:1 -nr:false --output "$TMPDIR/singlefile"
```

### Workflow & Action Linting

Run on Linux x64 after the three builds above. The Action fixtures publish the trimmed CLI once, build a synthetic self-release in isolation and use the read-only registry verifier. Do not run these suites concurrently with other .NET work.

```bash
dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll validate .
dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build -- --treenode-filter '/*/Release.Cli.Tests.Actions/*/*'
actionlint
zizmor --offline --pedantic .github/workflows actions
```

### Documentation Verification

When editing `docs/`, `README.md`, `CONTRIBUTING.md`, or `dev/`:
- Confirm every relative link resolves to an existing file.
- Verify `git diff --check` reports zero trailing whitespace or conflict markers.
- Confirm zero `ABOUTME:` headers exist and dual-track parity between `docs/public/` and `docs/internal/` holds per [`DOCUMENTATION_ARCHITECTURE.md`](DOCUMENTATION_ARCHITECTURE.md).

---

## 4. Self-Dogfooding Rule

Every capability added to `Release.Cli` (`ISLAMU.Release`) or `actions/*` is exercised by `Release-Engineering` itself before downstream consumer repositories (`Configurator`, `Event`) adopt it:

- `Release-Engineering` validates its own commits with `.githooks/commit-msg` and `islamu-release preflight-commit` / `preflight-range`.
- `create-change --version <version>` allocates a `CHG-YYYY-NNNN` ID under `eng/release/inputs/<version>/changes`. `ChangeFragmentStore` reserves the year before scanning and holds the reservation through the no-overwrite write. `ChangeIdPolicy` computes the next sequence from the supplied identifiers only.
- `ChangeReservation` uses the lifetime of a named handle for local contention, without acquiring thread ownership across asynchronous writes. Only an existing live handle yields `change_allocation_busy`. The exclusive file also guards against other writers outside that namespace. If its creation fails, including a leftover file, return `change_allocation_failed`. Never infer contention from a later file lookup or delete a reservation you did not create. Independent clones still require conflict review.
- `prepare` reads release inputs once and checks `--version` against `release.yaml`. `ReleaseRange` resolves `HEAD` and the previous tag's commit (or the required initial `baseCommitOid`) once. An explicit base that disagrees with the tag fails with `git_tag_target_mismatch`. The same commit IDs drive the policy range, contract diff and release context.
- `CommitPolicyEvaluator` applies the same checks to preflight and preparation. It rejects embargo markers and detected secrets even in omitted commits, requires a reason for explicit skips, and rejects email addresses in public or breaking prose. Git co-author attribution stays out of the rendering context.
- `Release-Engineering` seals its own NuGet `.nupkg` and self-contained single-file binaries in `release-packages.v1.json` and `SHA256SUMS`.
- `Release-Engineering` signs its own tags and `SHA256SUMS.sig` under `eng/release/trust/allowed-signers` (`islamu.release-engineering.release-checksums`).
