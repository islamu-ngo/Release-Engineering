# Testing Strategy

Testing in **`islamu-ngo/Release-Engineering`** prioritizes **adversarial invariant verification** and **real-binary parity** over superficial mock coverage. Because this repository enforces cryptographic and supply-chain boundaries across every ISLAMU product, tests must prove that invalid or tampered inputs **fail closed**.

---

## 1. Framework & Conventions

- **Runner:** `Microsoft.Testing.Platform` configured in [`global.json`](../../global.json) with **TUnit** (`TUnit`, `TUnit.Core`) and **`Verify.TUnit`** for snapshot verification of rendered release notes and canonical JSON manifests.
- **Serial Execution:** Run one test project at a time in `Release` configuration under `ISLAMU_EXECUTION_PROFILE=constrained`.
- **Naming:** Test names describe the exact scenario and expected fail-closed outcome clearly (e.g., `VerifyTag_WhenTagIsLightweight_RejectsWithoutSigningPass`, `VerifySignature_WhenNamespaceBelongsToAnotherRepo_FailsClosed`). Avoid meaningless `Test` / `Async` suffixes.
- **No Tautological Tests:** Expected checksums, canonical JSON strings, and parsed policy outputs must derive from independent literal fixtures — never by calling the same production helper inside the assertion.
- **No Mocking Internal Core Logic:** Test `Configuration`, `Policy`, `Sealing`, and `Trust` directly with real temporary directories and real synthetic Git repos. Mock only network boundaries when testing download-failure paths.

---

## 2. Three-Ring Verification Model

For `prepare`, exercise the signed-tag fixture with both a root restriction and a newly constrained, already-required property. A fix-only commit must not bypass either the major bump or the migration guidance check. Exercise both explicit manifest flags with empty, blank and missing paths: each must fail before output. Omitted flags remain valid.

Tests are grouped by their execution needs under `tests/Release.Cli.Tests`: `Unit` exercises deterministic rules, `Contracts` checks external shapes and bytes, `Integration` uses local tools or Git, `EndToEnd` exercises command binding and `Architecture` checks compiled and CI boundaries. Shared fixtures live under `Fixtures`; reviewed snapshots remain beside their tests. Registry and rehearsal driver tests remain under `Commands` until those drivers migrate.

Build `eng/automation/Release.Build/Release.Build.csproj` in Release. On Linux x64, run `dotnet run --project eng/automation/Release.Build/Release.Build.csproj -c Release --no-build -- runtime-closure`. It checks cold and warm isolated package caches for each RID against `eng/release/standalone-dependencies.json`, including resolved IDs, versions, NuGet content hashes and raw package SHA-512 digests. The SDK supplies the native app host; downloaded packs are checked separately. Do not regenerate expectations as part of the gate.

The non-packable `tests/TrimProbe` roots all three libraries to surface trim warnings in code not used by a particular CLI invocation. The architecture census checks the exact roots. Separately, `native-smoke <RID>` on the matching runner publishes the normal executable without those roots, provisions verified tools and exercises the embedded lock, the template and usage errors.

| Ring | Scope | When to Run |
|---|---|---|
| **Ring 1 (Fast In-Memory & Synthetic Fixtures)** | Config parsing, scope routing, embargo scanning, `\z` regex boundaries, manifest serialization, path-traversal guards | Continuously during coding (`--treenode-filter`) |
| **Ring 2 (Real-Binary & Real-Git Parity)** | Actual `git tag -s`, `ssh-keygen -Y sign/verify`, `git-cliff --no-exec`, `oasdiff`, `nfpm`, `syft` against ephemeral temp repos and synthetic keys | At every feature/phase exit |
| **Ring 3 (Workflow & Supply-Chain Gate)** | `actionlint`, `zizmor .github/workflows actions`, 40-char SHA-pin audit, `gitleaks`, and full Release build + test run | Before every PR and release tag |

---

## 3. Mandatory Adversarial Invariant-Breaker Matrix

Run `ArchitectureBoundaryTests` from the Release test build. Its serial distribution check evaluates each project and packs the CLI with `--no-build`. A successful run writes `architecture-census.txt` next to the test assembly with UTC time, checkout HEAD, roles, compile counts, declarations, assembly references and packed subjects. HEAD identifies the checkout, not a digest of uncommitted changes. Inspect the census again after merging.

`CompiledReferences` uses Mono.Cecil only in the test project to read signatures and instruction operands. It attributes nested state machines to their enclosing type, including generic calls after `await`. `AssemblyIlInspector` separately reads the user-string heap and embedded PDB. Keep these checks independent of the project and package census. When upgrading TUnit or Cecil, verify the resolved `Mono.Cecil.dll` in the test output matches the direct package: the coverage extension also supplies a copy. Neither the reader nor the test host belongs in the CLI package.

The gate compares first-party project and assembly identities, not arbitrary reflection targets, runtime plugin behavior or third-party dependency safety. The embedded PDB check includes methodless types, but does not attribute generated `.g.cs` code to authored files. Inspect the actual published and trimmed executables separately.

The pinned zizmor action forwards its token input to `GH_TOKEN`, even with online audits disabled. An empty value fails argument parsing. Reproduce the credential-free invocation with `GH_TOKEN=offline ZIZMOR_OFFLINE=true zizmor --strict-collection --no-online-audits -- .github/workflows actions` in addition to the pedantic scan. The literal `offline` is not a credential.

`RehearsalConsumerTests` runs the built host with a conflicting parent SDK, a stale developer package and an exact candidate from `dotnet pack --no-build`. A missing candidate must fail even when another build of that version is present. `Verify packed consumer` and the trimmed Linux smoke use an external synthetic repository with no custom lock or template. Both must verify the embedded tool pins, render the fixture's notes and return 64 for an invalid option. Provision `git-cliff` and `oasdiff` first.

The fixture uses the default versioned input directory under the Git root. On Unix the regression test deliberately reaches the scratch directory through a temporary alias, as on macOS. This must not relax the CLI's rejection of linked input paths. On Windows the host must also remove read-only Git objects from its own disposable repository. Require a zero process exit, not just the smoke output printed before cleanup.

Every security-critical subsystem must maintain explicit negative tests proving fail-closed behavior:

1. **Tag & Signature Verification (`Integration/`):**
   - Lightweight tag pointing to a signed commit → **rejected**.
   - Valid `SHA256SUMS.sig` signed under `islamu.event.release-checksums` replayed against `islamu.configurator.release-checksums` → **rejected**.
   - Valid signature from an unenrolled or revoked key → **rejected**.
   - Tag name containing a trailing newline (`v0.1.0\n`) → **rejected** (`\z` anchor).
2. **Artifact Sealing (`Contracts/`):**
   - `ReleaseImageManifestValidatorTests` supplies literal malformed envelopes and checks the empty catalog. `ImageCatalogTests` runs both commands as child processes against the same malformed entries and a valid control. Require exit 2, one safe `image_manifest_invalid` diagnostic, no success output, no stage or destination and no reflected fields. An abort is a failed test. Strict decoding belongs only to `ImageCatalogReader`, not the shared generated context's defaults.
   - Single-byte tamper in any sealed file after `SHA256SUMS` generation → **detected & rejected**.
   - Path traversal (`../escape.txt`) or symlink escaping staging directory → **rejected**.
   - Non-deterministic map/file ordering across platforms → **normalized & identical bytes**.
3. **Binary Toolchain Verification (`Integration/`):**
   - `ProcessLifetimeTests` starts the non-packable `tests/TestChild` peer. A named pipe reports the ready PID, including a descendant that inherits redirected streams. Check exit after cancellation and timeout, not just the runner diagnostic. Exercise independent stdout and stderr budgets. No shell is required.
   - SHA-256 mismatch on cached or downloaded `git-cliff` / `oasdiff` / `syft` binary → **rejected before process spawn**.
   - Missing lockfile entry for requested platform/architecture → **fails closed**.
4. **Release Notes & Privacy (`Unit/` and `Integration/`):**
   - Verify required breaking categories with both release and fragment guidance, including quoted names with surrounding spaces. Preparation trims policy and guidance names consistently.
   - `PublicProjectionTests` checks both impact sources, headings, contributor prose and custom template output with the real renderer. A rejection must leave all four prior files byte-identical, create no new output directory and omit the rejected text from both output streams. Clean guidance appears once per entry.
   - Commit trailer or author metadata containing email addresses (`user@example.com`) → **stripped from rendered context**.
   - Commit or fragment containing embargoed markers (`EMBARGOED`, `DO-NOT-PUBLISH`) → **blocks release preparation**.
   - `git-cliff` config attempting shell command execution → **blocked via `--no-exec`**.
5. **Publishing & Workflow Actions (`actions/*`):**
   - Existing published (non-draft) GitHub Release for target tag → **aborts without modifying release**.
   - Existing draft release with mismatched `.tag_name`, `.prerelease`, or stale extra asset → **fails closed**.
   - Untrusted tag/input containing shell metacharacters (`$(id)`, `; rm -rf`) → **treated as literal data via `env:` quoting**.

After a Release build, run `for suite in tests/Actions/*.sh; do bash "$suite" || exit 1; done` on Linux. `preflight.sh` creates a disposable repository and SSH identity, tests the real CLI and simulates GitHub responses. `validators.sh` checks both YAML surfaces, Dockerfile stages and permissions. `sign-and-attest.sh` checks caller identity, sealed subject membership and tampering. `publication.sh` replaces curl only, records writes and stores uploaded binary bytes independently for download. It exercises tag movement, paginated collisions, exact draft resume, asset substitution, checksum and bundle corruption, and handle-only body updates under API failure. No credentials or live repository are required.

The test assumes the caller has verified the bundle and serialized publication per tag. Rechecking the draft, asset IDs and remote tag immediately before `PATCH` narrows but cannot eliminate concurrent edits by other writers. The fixture does not test GitHub permissions, HTTP redirects or server-side immutability.
