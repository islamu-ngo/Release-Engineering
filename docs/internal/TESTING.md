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

`AssemblyIlInspector` captures a single-module assembly once. Platform metadata supplies identities, the full user-string heap and embedded PDB evidence. `CompiledReferences` uses private `AsmResolver.DotNet` 6.1.0 with a throwing listener and no runtime context. Its visitor distinguishes a direct member from its generic arguments. A generated `MoveNext` keeps its own token and instruction offset under the enclosing policy owner. Run `CompiledReferenceTests` for decorated signatures, malformed late operands, cycle rejection, sidecar refusal and same-name isolation.

Check `Release.Cli.Tests.dll` assembly references, not just filenames: require `AsmResolver.DotNet`, reject Cecil. Review `project.assets.json`, the test `.deps.json` and the selected files together. Coverage can supply `Mono.Cecil.dll` to the test output; ILLink carries a separate tool copy. Neither belongs in the CLI package. After changing these dependencies, run `PrimitivesTests` with `--coverage --coverage-output-format cobertura` and check for covered product lines.

For the four shipping projects, the census matches compile inputs to embedded PDB documents and checks each mapped declaration against the project's assembly role. A known namespace in the wrong product fails even if the assembly identity and references are correct. `Release.Cli.Program` belongs only to the host. Run `Census_RejectsKnownDeclarationInWrongProduct` for the four cross-product controls.

The document check includes methodless types and excludes generated `.g.cs` documents. A partial type may appear in several authored files, but a second distinct top-level type in one file fails. For Build, TestChild, TrimProbe and the test suite, review changed files manually for this rule. The census checks compile inputs there, not a declaration map.

The gate compares first-party project and assembly identities, not arbitrary reflection targets, runtime plugin behavior or third-party dependency safety. Inspect the actual published and trimmed executables separately.

Keep the platform `CustomAttribute.DecodeValue` provider limited to `InternalsVisibleTo`, `AssemblyMetadata`, `JsonSerializable` and the reviewed `JsonSourceGenerationOptions` shapes. It interprets type names locally and knows the underlying types of the selected JSON enums. A new named option needs an explicit case and fixture. Other attribute constructor dependencies do not imply their payloads were decoded.

Use the ordinary `src/Release.Cli/bin/Release/net10.0/publish` produced by the same pack for byte comparisons. Capture both source inputs from the detached producer before invoking `package`. Keep those expectations unchanged when mutating the ZIP. A wrong assembly behind a valid filename must fail identity; changing bytes without changing identity must fail the publish comparison. Neither case is covered by an installed-file comparison alone.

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
   - `ToolchainStoreTests` pins the exact synthetic ZIP or compressed tar bytes so extraction, not download verification, decides the outcome. Require `toolchain_archive_invalid` for a corrupt ZIP local header or a truncated tar member. Put traversal and forbidden links **after** a valid candidate and require `toolchain_archive_unsafe_entry` without the private entry name. Rejections must leave the fresh cache empty.
   - Two matching basenames in distinct directories must fail as ambiguous. A case-only decoy must leave the expected installed bytes intact, and a directory alone must not qualify. The ZIP boundary cases deliberately pin a different executable: at 256 MiB expect `toolchain_sha256_mismatch`, one byte over expect `toolchain_executable_too_large`. Allow space for a 256 MiB staging file.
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

Build the CLI, tests and `Release.Build` serially in Release and provision all four pinned tools as described [below](#consumer-conformance), then run the full project on Linux x64. To focus on Action behavior, use `dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build -- --treenode-filter '/*/Release.Cli.Tests.Actions/*/*'`. No credentials or live repository are required. The initial SDK restore and trimmed publish may need network access; warm those caches before testing offline.

- `PreflightTests` exercises the real trimmed Linux CLI, source launch, archive and mode checks, signed tag, simulated GitHub reads and byte-for-byte preparation parity. The SDK-free test removes `dotnet` from the launch path, not from the machine.
- `WorkflowPolicyTests` covers nested Actions, workflows, Dockerfile stages and unsigned audit/build permissions. `SigningSubjectTests` checks caller identity and resealed catalog mismatches even on unrelated matrix legs.
- `PublicationRegistryTests` drives the built registry verifier with disposable one-byte A and B packages and a no-replacement store. `TestChild` stands in for `gh` or `curl` only inside a fixture. It records writes and retains upload bytes independently for download. Require no GitHub writes after lost or duplicate acknowledgement or a same-size substitution. Only confirmed A can continue with one promotion and no second push. `PublicationTests` exercises tag movement, paginated collisions, partial drafts, asset substitution, checksum and bundle corruption, and handle-only credits under ambiguous or failed responses.

The test assumes the caller has verified the bundle and serialized publication per tag. Rechecking the draft, asset IDs and remote tag immediately before `PATCH` narrows but cannot eliminate concurrent edits by other writers. The fixture does not test GitHub permissions, HTTP redirects or server-side immutability.

### Configuration comparison

Run `ConfigurationContractDifferTests` for case-sensitive ASCII keys, optional `export`, spaces and tabs, CRLF, comments and literal defaults. Check that removing a key is breaking, adding one is informational and changing only the value produces one warning. A malformed baseline or an invalid or repeated head assignment must fail with `contract_diff_failed`. Count blank and comment lines when checking the one-based line number. Never echo the rejected input or path.

Run `ComparisonCoverageTests` against real Git objects. Comparing a valid revision to itself must report one compared configuration file and no changes. Repeat with malformed guidance or a duplicate key: require exit 2, empty stdout, a safe diagnostic on stderr and no new comparison document. For a changed default after an extra `=`, check the warning and exclude both private values from stdout, stderr and JSON.

## Consumer conformance

Run `InterruptedWriteTests` for cancellation after writing, unavailable parents, competing destinations
and disappeared scratch. The losing writer must leave the winning bytes intact. Scratch cleanup is
best effort and must never replace a primary failure or cancellation.

`BuildProcessTests` loads the built host by path, without making it a test assembly dependency.
Run the `TestChild` apphost directly: with no arguments it exits 64. The failure must identify
`trim-probe`, not index an absent argument. Check both redirected pipes (1,048,576 characters
each), timeout and cancellation after readiness, and cleanup without losing the primary failure.
Use a short temporary root for Unix named pipes. Pair this with `LedgerUpdateTests` for the
stale-ledger and retired-key refusals, then `runtime-closure` for the genuine three-root probe.

`StandaloneInventory` checks the archive subject, member digest, Syft components and captured SDK manifest. `StandaloneBundle` uses AsmResolver's directory on the same member bytes, not a byte search. Require unique `DepsJson` and `RuntimeConfigJson` entries at `Release.Cli.deps.json` and `Release.Cli.runtimeconfig.json`, the expected runtime, the trimmed SDK target's managed and satellite inventory and the four embedded product identities. Inspect the trimmed entry points without applying untrimmed friend or reference rules. Fail on compressed selected content, unreadable entries or inconsistent sizes rather than falling back.

The full two-version test appends the newer manifest to a private copy of each earlier executable. On that same copy, require the earlier manifest to match and the newer one to fail the selector. Never run this copy. Keep the independent stale-SBOM transition, wrong roles, duplicate paths, missing entries, truncated directory, tooling and identity controls. This fixture covers our pinned SDK outputs, not arbitrary binaries or native execution on the other three hosts.

**Linux x64, local evidence only.** A local fixture can see a write attempt, but cannot prove a hosted identity. Running CI in the provider can prove native execution, but cannot show whether a consumer signs as itself.

Keep the laboratory in `tests/Release.Cli.Tests/Conformance/` with reviewed data under `tests/fixtures/`. Use the existing TUnit project, real CLI, disposable Git histories and offline trust fixtures. Require both the first release and a later release anchored to the first signed tag:

| Shape | Independent expectations at the release boundary |
|---|---|
| `ToolDistribution` | One installed NuGet tool, four standalone archives, executable modes, four SBOM pairs and five signing subjects. |
| `ContainerPlatform` | Four images with two immutable references each, no binary packages, nine subjects and expected OpenAPI, configuration and migration changes. |
| `HybridApplication` | Browser and CLI archives, a Debian package, three SBOM pairs, an image, five subjects and expected schema and Definition Store changes. |

Review expected notes, comparisons, inventory, subject bindings and ledger entries independently. Observe variable object IDs from Git and digests from original inputs, not from the output under test. Reject equal-count substitutions, incomplete archives and tampered bytes. Keep recovery decisions in the existing transport tests. The full replay must work after provisioning from this checkout alone, with no private rehearsal files, outside repositories or remote NuGet feed.

For the self-release, `RegistryRecoveryTests` replaces the Windows x64 archive and its predicate with a Windows arm64 pair, and separately moves the Windows predicate to the NuGet tool. Each catalog retains five packages, four predicates and matching checksums. A matrix-only control retains the intact catalog and checksums but replaces the Windows x64 preparation subject with Windows arm64, keeping five subjects. The read-only identity step receives `steps.prepare.outputs.subjects` through `SIGNING_SUBJECTS`; `registry-candidate` calls `RequireMatch` against the catalog before emitting a candidate. Each negative requires exit 1, its exact refusal and no output file; the intact control requires the reviewed subjects and original package digest in the candidate. Existing ready and retry checks remain independent. `PublicationRegistryTests` exercises the reviewed prerelease filenames on the recovery path. After verifying the catalog and signing plan, rehearsal prints the observed package, SBOM and subject totals in `rehearsal_ok`.

Use the SDK in `global.json`, Git with OpenSSH signing, `ssh-keygen`, Bash, GNU tar, gzip, binutils (`ar`), jq and coreutils. Start at the repository root with the [constrained environment](DEVELOPER_GUIDE.md#constrained-net-environment). Use a fresh HOME, a private TMPDIR and fresh NuGet package and HTTP caches for a cold replay. Provision online first:

```text
dotnet build src/Release.Cli/Release.Cli.csproj -c Release -m:1 -nr:false -p:RestoreLockedMode=true
dotnet build eng/automation/Release.Build/Release.Build.csproj -c Release -m:1 -nr:false -p:RestoreLockedMode=true
dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj -c Release -m:1 -nr:false -p:RestoreLockedMode=true
src/Release.Cli/bin/Release/net10.0/Release.Cli ensure-tools --tools git-cliff,oasdiff,nfpm,syft
src/Release.Cli/bin/Release/net10.0/Release.Cli verify-tools --tools git-cliff,oasdiff,nfpm,syft
dotnet run --project eng/automation/Release.Build/Release.Build.csproj -c Release --no-build -- runtime-closure
dotnet run --project eng/automation/Release.Build/Release.Build.csproj -c Release --no-build -- warm-runtime-packs
```

`runtime-closure` discards its isolated caches. On Linux x64 the [CI](../../.github/workflows/ci.yml) `provision-packs` step then calls `warm-runtime-packs`. Build reads the producer cache from the ordinary CLI build's `src/Release.Cli/obj/project.assets.json`. For each serial RID restore, Build checks the effective cache path, reviewed pack versions and SHA-512 archive hashes, and ordinary lock hashes. Warm-up assets and per-project RID locks go into disposable scratch storage. Keep the producer cache and SDK selection unchanged through the full suite.

`RuntimeProvisioningTests` observes evaluated properties and NuGet assets in a temporary project tree, checks for checkout residue and Build workspace cleanup, and checks that an incorrect reviewed pack hash fails before reporting the RID as warmed. `RequiredGateTests` independently checks SDK selection, provisioning order and native RID/runner pairs. Neither cross-restore nor cache presence proves native execution.

Then disconnect. On Linux with user namespaces the following commands provide network isolation:

```text
unshare -Urn dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj -c Release --no-build -- --treenode-filter '/*/Release.Cli.Tests.Conformance/NotesTests/*'
RELEASE_CONFORMANCE=compact unshare -Urn dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj -c Release --no-build -- --treenode-filter '/*/Release.Cli.Tests.Conformance/*/*'
RELEASE_CONFORMANCE=full unshare -Urn dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj -c Release --no-build
```

`NotesTests` is a setup control, not a seventh release. Compact mode tests transport with inert tool-package contents, not installation or standalone coverage. Both levels build real hybrid payloads. Full mode also runs the producer in two private, independently tagged clones at HEAD, installs each exact package through a fresh folder-only feed and checks all four executable archives against the reviewed component list. Commit the reviewed inputs before treating a qualification result as evidence for a revision. The Linux executable runs here; extraction alone says nothing about native execution elsewhere. CI selects full mode for the unfiltered suite. A full history selection must finish all six version observations, not just discover three test names.

Each history verifies the signed tag, direct and Action preparation, all subject outputs, the countersigned index export and the public ledger. The two-version comparison uses the retained first export, not the new projection as its own baseline. `LedgerUpdateTests` separates historical verification from current signing rights. Require a nonzero result for missing tools, tampering, missing members, stale metadata and wrong ownership. Temporary repositories and keys belong to the test process and are removed on disposal. Keep only the test report and non-sensitive measurements. Use producer CI for transfers and native execution; reserve the [persistent caller](HOSTED_ACCEPTANCE.md) for independent permissions and identity. No protected signing or publishing on PRs.

Inspect `tests/Release.Cli.Tests/bin/Release/net10.0/conformance-census.txt` only alongside the matching successful test run. Each row records producer revision, fixture commit, level, stage and archive bytes, cumulative `.git` bytes, case time, non-local clone time and ledger replay time. The first compact publish may include shared setup cost. These are local measurements, not hosted traffic or capacity guarantees. Never transfer an earlier result to different bytes. For a separate local package handoff, set `ISLAMU_TOOL_APPROVAL` to the independently retained `ISLAMU.Release:<version>:<40-character-revision>:<length>:<lowercase-sha256>` before `consumer-smoke`. Without it the check covers a freshly packed local original at HEAD, not independent authorization of an external package.

The test executable invalidates the previous census before starting the runner. Run one invocation
at a time per output directory. Each invocation has a unique pending path; compact and filtered runs
are diagnostic only. The report requires `0.1.0` and `0.1.1` exactly once each for
`ContainerPlatform`, `HybridApplication` and `ToolDistribution`. The test executable checks those
staged identities and the full mode after the unfiltered runner succeeds, then moves the staged
file into place. Never use `.pending` as evidence. Retain the census with the matching successful
`dotnet test` result before starting another run.

For both ToolDistribution versions, the fixture builds Release.Build in the independently tagged clone
and uses that host for `package` and `binary-smoke`. Warm the producer's NuGet cache during the online
provisioning above, not just the temporary closure caches. If overriding `NUGET_PACKAGES`, keep the same
absolute path during provisioning and disconnected replay. The clone uses that local cache for the
locked host build and its nested pack and publish restores; ordinary locks stay tracked and RID locks
remain separate. A missing package is a provisioning failure, not a reason to use the outer host.

## Required check inventory

`RequiredGateTests` reads parsed workflow mappings. In `build-and-test`, `checkout`, `setup-sdk` and `build-products` must select the event checkout and repository SDK, then build the CLI and test project in Release before provisioning. `full-suite` must identify exactly one step that runs the unfiltered test project in full mode using those outputs. In `native`, the same pinned event checkout and repository SDK must precede the Build host compilation. The unique `native-smoke` command must use that host and the matrix RID. The census accepts the SDK transport with or without `--no-banner`, never test selection flags. The reusable audit checks the policy checkout, SDK, validator build, caller checkout, validation, actionlint and offline audit in that order. The actionlint check compares the complete command, not just its last line.

Keep the dispatch drill's output bindings intact: `pack` supplies the proof, the `upload` in each producing job supplies that job's artifact identity, and `capture` supplies the retained record. Reusing `upload` across jobs is valid; duplicating it within one job is not. A display-name edit should pass, while a changed ID, producer role or output reference should fail. Use `--treenode-filter '/*/*/*RequiredGateTests/*'` for the focused check, not as a substitute for the unfiltered CI run.

Both `CI` and `Workflow security` run for pull requests and pushes to `main` and on dispatch. These are **expected** check names; the repository owner must check branch protection separately. CI builds the reviewed checkout with read-only permissions. The reusable audit instead executes policy from the defining workflow SHA against a separate caller directory; it never runs the caller's build or hooks.

| Job / check | Invocation or owner | Negative drill | Positive evidence |
|---|---|---|---|
| Build, Test, Format & Packaging Smoke | Serial locked CLI, test and `Release.Build` builds; `ensure-tools`, `verify-tools`, full `dotnet test` | Wrong test project, skipped job, bad lock, altered cached tool | `RequiredGateTests`, `ToolchainStoreTests`, full test count and architecture census |
| Same | `sync-public-changelog --check`, `dotnet format whitespace`, `preflight-range --target 5250ba3f965849cbb1713418206dfcfd2a3672da --head HEAD` | Stale ledger, formatting drift, invalid commit, wrong full preflight target with the same prefix | Unchanged projections, zero diff, accepted range; `RequiredGateTests` detects the substituted target |
| Same | TUnit `Actions` namespace, including `bash -n` on runner entry points | Removed suite, rejected hook message, wrong tag, incomplete subjects or ambiguous transport | CLI preflight, exact signing outputs, disposable write transcript |
| Same | `dotnet pack`, `consumer-smoke`, `runtime-closure`, Linux trimmed `binary-smoke` | Wrong feed, missing RID/assembly, changed resource | Exact package digest, eight cold/warm results, rooted probe and real embedded rendering |
| Native smoke (`linux-x64`, `linux-arm64`, `osx-arm64`, `win-x64`) | `native-smoke` on each matching runner | Remove a matrix row or request a foreign RID | One successful execution **on each** native platform |
| Authorized CI dispatch only | `drill-pack`, `drill-leg`, `drill-record`, `drill-resume` in `Release.Build` | Changed archive or executable, extra member, lost mode, stale run, missing original, divergent bundle | Four exact transferred members on matching runners, one witness and an interrupted then resumed continuation in each order |
| security / Audit caller workflows and actions | `workflow-security.yml` → `_workflow-security.yml`, `Release.Build validate ../source`, verified actionlint and offline strict zizmor | Redirect policy checkout, remove a validator or linter, allow mutable nested Actions, unpinned `FROM` or audit OIDC | `RequiredGateTests` mutates parsed workflow copies and checks the intact workflow; `WorkflowPolicyTests` uses the actual policy executable |

The full test project owns archive, comparison, privacy, process lifetime, version, architecture and recovery drills. Tag-only jobs never replace the PR checks. Rerun `RequiredGateTests` after changing any invocation. `CommitHookTests` uses a disposable Git repository and does not change your `core.hooksPath`.

`TransferDrillTests` invokes the built host with disposable local transfers and a traced substitute executable. It checks refusal before launch and requires both original identity and original bytes on retry. `RequiredGateTests` mutates the dispatch guard, permissions, leg selection, witness owner, required dependencies and immutable downloads. These tests are not hosted evidence. Use the [authorized drill procedure](HOSTED_ACCEPTANCE.md#nonpublishing-producer-drill) to observe runner scheduling and retained outputs.
