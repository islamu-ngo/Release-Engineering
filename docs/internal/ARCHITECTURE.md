# Platform Architecture

**ISLAMU Release Engineering** is an **open-source (MIT), three-layer internal release platform for ISLAMU (`islamu-ngo/*`)**. It separates shared release decisions from caller-owned builds, permissions and approvals.

> **Scope Invariant:** Every module, differ, Action, and artifact format exists solely to serve `islamu-ngo/*` repositories. We do not design for external organizations, non-GitHub CI providers, or speculative capabilities outside ISLAMU's roadmap.
>
> **Operational Chain Overview:** See the [caller lifecycle](../public/release-lifecycle.md) for everyday checks, signed release stages and per-repository upgrades.

---

## 1. The Three-Layer Model

```text
+-----------------------------------------------------------------------------+
| LAYER 3: Consumer Repositories (Release-Engineering, Event, Configurator)   |
|  - .config/dotnet-tools.json  (pins ISLAMU.Release version)                 |
|  - .githooks/commit-msg       (local preflight hook)                        |
|  - eng/release/release.config.yaml + policy/*.yaml + trust/allowed-signers  |
|  - .github/workflows/release.yml (build, approvals and caller signing)       |
+------------------------------------+----------------------------------------+
                                     | SHA-pinned calls & tool invocation
                                     v
+-----------------------------------------------------------------------------+
| LAYER 2: Shared CI Orchestration (islamu-ngo/Release-Engineering)           |
|  - Composite Actions (run in caller's job -> per-repo Fulcio OIDC SAN):     |
|      actions/preflight-tag          actions/prepare-and-seal                |
|      actions/sign-and-attest        actions/publish-release                 |
|      actions/append-contributors                                            |
|  - Reusable Workflows (build & lint only; no Fulcio release signing):       |
|      .github/workflows/_container-build.yml                                 |
|      .github/workflows/_workflow-security.yml                               |
+------------------------------------+----------------------------------------+
                                     | invokes offline CLI + pinned binaries
                                     v
+-----------------------------------------------------------------------------+
| LAYER 1: Lean Governance CLI (src/Release.Cli / `ISLAMU.Release`)           |
|  - Core: release identity, diagnostics, policy and inventory                |
|  - Application: release operations and comparison strategies               |
|  - Infrastructure: tools, parsing, Git, SSH and filesystem effects          |
|  - Verified oasdiff plus four built-in comparison strategies               |
|  - Two-tier single-read sealing and complete-set promotion                 |
|  - Offline tag, namespace signature and changelog verification              |
|  - Pure-DI System.CommandLine 2.0.0 GA Surface (`Commands/`, 12 commands)   |
+------------------------------------+----------------------------------------+
                                     | delegates heavy lifting via SHA-256 pins
                                     v
+-----------------------------------------------------------------------------+
| ADOPTED PERMISSIVE OSS TOOLCHAIN (MIT / Apache-2.0)                         |
|  git-cliff (2.14.2) | oasdiff (1.44.0) | nFPM (2.49.2) | Syft (1.57.2)      |
|  MinVer (8.0.0) | Trivy | cosign | actions/attest | actionlint | zizmor     |
+-----------------------------------------------------------------------------+
```

---

## 2. Layer 1: Lean `Release.Cli` (`ISLAMU.Release`) Design

The solution ([`Release.slnx`](../../Release.slnx)) places the CLI host in `src/Release.Cli/` and tests in `tests/Release.Cli.Tests/`. The `ISLAMU.Release` NuGet tool package exposes `islamu-release` through `Release.Cli.dll`.

[`Release.Infrastructure.csproj`](../../src/Release.Infrastructure/Release.Infrastructure.csproj) embeds both offline defaults in `Release.Infrastructure.dll`. The `Release.Cli.Resources` prefix is part of each logical resource name, not the owning assembly.

| Source | Logical resource name |
|---|---|
| `eng/release/toolchain.lock.json` | `Release.Cli.Resources.toolchain.lock.json` |
| `src/Release.Infrastructure/Resources/cliff.base.toml` | `Release.Cli.Resources.cliff.base.toml` |

### Structural Architecture Gates (Enforced via IL & Embedded PDB Tests)

`ArchitectureBoundaryTests` reconciles the solution, project files, evaluated Release compile inputs, project references, assembly metadata and first-party DLLs in a locally packed tool. Build and test-only executables have distinct roles and must not ship.

The test adapter reads one captured image without loading the assembly or resolving dependencies. `CompiledReferences` records the enclosing policy owner separately from the defining token, reference kind and optional IL offset. A type argument is a dependency, not the receiver of the enclosing call. The same applies to types found only in constraints, catch handlers, referenced signatures, call sites, properties, events and selected attributes. Tokens identify sites within one image only. A malformed required site invalidates the inspection, even after earlier sites succeeded.

`ProductImagePolicy` applies the same checks to four untrimmed outputs and their packed copies. Only the CLI has a managed entry point. Each product grants internal access exactly once to `Release.Cli.Tests`. Only Infrastructure embeds the lock and template, both byte-identical to their source files. `PackageCensus` separately checks exact ZIP and dependency inventories and compares all six neutral DLLs with the same pack's publish output. A tagged producer supplies its own source inputs, not the harness checkout. None of these comparisons establishes independent release approval.

`Release.Application` references only Core. `PrepareRelease` resolves history once through `IReleaseHistory`. Before comparison, `PublicationProjector.Bind` uses `LinkedCommit.BindVisible` to associate each fragment with exactly one visible commit of matching type and scope. Visible commits without a `Change-Id` keep their own guidance. An omitted commit cannot claim a fragment. `ReleaseContextEvaluator` still sees the entire range, including omitted and merge commits, for counts and display IDs.

Comparisons use those same endpoints. `PublicationProjector.Project` uses the bound associations, not a second fragment lookup, to produce a neutral `PublicationProjection`. Infrastructure's `RenderingMapper` translates it to git-cliff. The renderer returns the exact context bytes it used with the rendered notes; `IPreparedOutput` publishes those bytes without another serialization. Git, filesystem, YAML, the rendering template and CLI options stay outside the application operation.

The inspector uses IL, signatures and embedded PDB declaration records to check:

1. **Zero Hardcoded Consumer Strings (`REL-INV-001`):** Check the complete user-string heap, string field and property constants, parameter defaults, selected attribute strings and the two governed UTF-8 resources. Report the category and numeric site, never the literal, parser message or PDB path. This is not a scan of arbitrary binary resources or dynamically constructed values.
2. **Strict Layer Boundaries:** Command-line parsing, console output and process exits belong to the CLI. Only `Release.Cli.Composition` may reference Infrastructure. `HttpClient` is confined exclusively to `Release.Infrastructure.Tools.ToolchainDownloader`.
3. **Acyclic Layer Direction:** Core has no project dependencies. Application references only Core. Infrastructure references both, never the CLI. The host composes those assemblies; build and automation hosts do not ship. See [ADR-004](adr/ADR-004-offline-project-boundaries.md).
4. **Strict One-Top-Level-Type-Per-File Layout:** Each authored source file in a shipping assembly declares one top-level type. `Release.Core` has no project dependencies. `OperationResult` controls success and failure creation; `FailureKind` becomes a numeric exit only at CLI presentation. `ReleaseIdentity` requires exact version/tag identity, not merely equal precedence.

`Release.Core.Models` keeps comparison family, severity and release baseline typed through evaluation. Enum conversion belongs to the source-generated JSON boundary, not the decision rules. `ArtifactInventory` accepts neutral package claims and returns validated files without importing a serialization or filesystem type. The renderer and sealer consume that same decision.

### Release identity and history

`ReleaseManifestInput.Create` captures authored values, not Git evidence. An initial release requires `DeclaredBase`. For a previous tag, `ReleaseRange.ResolveAsync` looks up the exact tag including build metadata and passes its peeled commit to `ReleaseBaseline.Resolve`. A declared commit constrains that lookup; it cannot replace it. A conflict stops preparation before the history read. `ReleaseRange` binds this baseline to one resolved `Head` and the commits from `base..head`. `PrepareRelease` uses those same OIDs for comparison.

`ReleaseContextEvaluator.Evaluate` accepts `ReleaseBaseline`, never the authored manifest alone. Version progression uses SemVer precedence; the request and manifest must match by exact identity. `ReleaseContextDocument` retains `SemVerVersion`, `DateOnly`, the optional previous `SemVerVersion`, the full base `GitOid` and ordered range OIDs. It does not expose the authoring manifest. The write-only `ReleaseContextConverter` registered in `ReleaseJsonContext` and the git-cliff `RenderingMapper` derive the v1 strings, including distinct short display IDs. Neither public document is a source of resolved evidence.

### Product assemblies (`src/`)

1. **Core values and diagnostics; Infrastructure YAML and JSON**:
   - Strongly typed value objects (`SemVerVersion`, `GitOid`, `Sha256Digest`, `OpenSshNamespace`, `SafeRelativePath`, `ChangeId`, `DiagnosticCodes`, `OperationResult<T>`), path-traversal/symlink guards (`PathSafety`), strict fail-closed YAML parser (`StrictYamlParser`), and AOT/trim-safe source-generated `ReleaseJsonContext` (`JsonSerializerIsReflectionEnabledByDefault=false`).
2. **`Release.Infrastructure/Yaml/`**:
   - `ContractSectionReader` reads `contracts.differs` using `StrictYamlParser`. Only `kind`, `paths` and `root` are valid entry keys. The reader rejects duplicate kinds and supplies `.env.example` only when `configuration` omits both selectors. Core's `ContractDifferConfig.Create` snapshots the paths, validates exactly one permitted selector form and binds the `DifferKind` to its `ContractDiffFamily`. See the [selector table](../public/configuration-reference.md#contract-selectors).
   - Strongly typed `ReleaseConfigLoader` for `eng/release/release.config.yaml` (`schemaVersion: 1`). Enforces strict allowed keys, `\A...\z`-anchored regex validation (`\Aislamu\.[a-z0-9-]+\.release-checksums\z`), symlink rejection, and zero defaults for consumer identity.
3. **`Release.Infrastructure/Tools/`**:
   - `IRepositoryFiles.ResolveLock` reads one configured or embedded lock per command. `ToolchainLockLoader` validates all entries and maps the JSON document to an immutable `Release.Application.Inputs.ToolPins` selection for one platform. `ensure-tools` and `verify-tools` resolve the entire ordered request before touching the cache. Neither provisioning nor verification accepts a lock path.
   - `prepare` passes the same selection to comparison and rendering. `diff-contracts` also resolves it before comparison, even without an enabled external differ. The adapters verify the cached executable against its `ResolvedToolLockEntry` after writing temporary inputs and immediately before each launch. A pin is not evidence that cached bytes are still valid.
   - Offline-verifiable binary store backed by `eng/release/toolchain.lock.json` v2 (`git-cliff 2.14.2`, `oasdiff 1.44.0`, `nfpm 2.49.2`, `syft 1.57.2` across `linux-x64`, `linux-arm64`, `osx-arm64`, `windows-x64`). MSBuild embeds that same file as `Release.Cli.Resources.toolchain.lock.json`; `win-x64` is a publishing RID, not a tool platform. Verifies archive SHA-256 before safe extraction and executable SHA-256 before atomic cache promotion and before every offline execution.
4. **Core rules and publication adapters**:
   - `CommitPolicyEvaluator` parses commit text and trailers. It shares `ChangeEligibility` with `ChangeDraft.Create` for type, scope, visibility and default group. `create-change` binds title, summary and optional group as fields, never as commit text. Only a public draft with single-line title and group and checked public prose can reach `CreateChange`. A draft has no caller-supplied ID, backport flag or impacts.
   - `CreateChange` resolves the input directory and passes the draft to `IChangeFragmentStore`. Infrastructure holds one reservation per version tree and UTC year while it scans filenames, asks `ChangeId.AllocateNext` for the next sequence, and atomically publishes without overwrite. Sequence 9999 exhausts that year; cancellation or failure releases the reservation without consuming an ID. The YAML writer accepts only the allocated ID and validated draft. Reading an authored fragment with impacts remains a separate operation.
   - `ReleasePolicyLoader`, `ContentSafetyScanner` (emails, tokens, private keys, embargo markers), `ReleaseInputValidator`, `ReleaseContextEvaluator`, `GitCliffConfigSynthesizer` (dynamically generates `cliff.toml` from `scope-registry.yaml` + neutral bundled Tera template), `RenderingMapper` (allowlisted JSON with neutral contributor identities), and `GitCliffRenderer` (strictly `--no-exec --offline`).
5. **`Release.Application/Strategies/`**:
   - Tree listings carry regular-file blob IDs. Identical immutable IDs skip duplicate migration and curation reads. For an unchanged JSON schema, validate the content once; identity alone does not establish supported semantics. Never reuse reads across archive or publication verification.
   - `ContractDiffRequest.Targets` carries a per-run selection. For EF, `MigrationSelection` lists only the outermost required directories per endpoint, checks each nested selector against segment boundaries, then supplies the same ordered before/after paths to coverage and comparison. A selector with no matching source on either side fails, even when a sibling matched. The 64-source fixture allows four Git calls for discovery and comparison, plus two separate endpoint checks.
   - `GitHistoryCapture` accepts NUL-terminated commit records as process output arrives. Invalid identifiers, encoding, incomplete records, exceeded budgets and a nonzero Git exit all discard the range. The process runner retains the output ceiling even when delivering chunks to a consumer.
   - Commands supply the comparison origin explicitly. `ContractDiffDocument` reports endpoint OIDs and per-family coverage. `disabled` means unconfigured. `no-baseline` requires an enabled family and absent base in direct initial comparison. An initial `prepare` has a base. For `compared`, distinguish no findings from changes by family, not `targetCount`. Unsupported semantics and execution failures stop comparison, not additional successful states. `prepare` passes successful evidence unchanged to rendering.
   - `CliApplication` calls `ContractDiffPipeline.CreateComplete` with one `IContractDiffer` per `DifferKind`. Duplicate, undefined or missing registrations fail construction. Unit tests can inject subsets through the internal constructor; a configured but unregistered kind fails even without a baseline. Dispatch uses the typed kind, not the coverage label. `ContractDiffVocabulary.FamilyName` formats the validated family, including `oasdiff` → `openapi` and `ef-migrations` → `migrations`.
   - `ContractDiffPipeline` validates each endpoint as a Git commit before dispatch. It resolves literal file targets against the union of the selected revisions, including adds and removals. Each root must yield eligible entries; an empty selection fails instead of producing an unchanged claim.
   - `OasDiffContractDiffer` invokes SHA-256-verified `oasdiff changelog BASE HEAD --format json`. Version 1.44.0 returns `0` for identical inputs, additions and breaking removals. Parse severity from findings, not process status. Exit `102` maps to `oasdiff_spec_parse_failed`; other nonzero exits and malformed JSON map to `oasdiff_execution_failed`. Discard partial findings and never forward stderr or parser messages.
   - Parameterized ISLAMU differs: `ConfigurationContractDiffer` (selected configuration files, no strategy fallback), `JsonSchemaContractDiffer` (supported JSON Schema inputs), `EfMigrationContractDiffer` (EF Core migrations), and `DefinitionStoreContractDiffer` (Configurator Definition Store manifests).
   - `SupportedSchema` parses each distinct document in a file pair once. It rejects duplicate decoded keys and unsupported validation keywords, then retains ordinal property names, required names and a `SchemaInputDomain` per node, not borrowed JSON elements. Without matching blob IDs both endpoints are read. Equal text can reuse the parsed tree.
   - `SchemaInputDomain` intersects scalar enums with the type set, expands `number` to include integers, requires exact decimal representation and distinguishes a missing enum from an empty one. A required but undeclared property has unrestricted values. Property removal remains breaking for generated clients even when instance validation would permit it.
   - `JsonSchemaContractDiffer` compares decoded segments ordinally and formats locations only when emitting findings. ASCII identifiers use dot notation; every other name uses a JSON string inside brackets. `file#$.a.b` and `file#$["a.b"]` remain distinct in both the diff and rendering context. Keep independent findings at one location; coverage counts files, not rules. The pipeline and release evaluator use the same breaking classification.
6. **`Release.Infrastructure/FileSystem/`**:
   - `StagedDirectory` owns a private sibling of an absent destination. Both preparation and sealing close their output streams before a single directory move. There is no copy fallback. Cancellation before promotion discards only scratch; after promotion the winner belongs to the caller. This is atomic visibility, not power-loss durability.
   - `CapturedMetadata` binds catalog validation to the bytes staged. `ReleaseWorkspace` passes only the repository slug, version and optional expected commit to `SealedArchiveReader` for identity checks. The reader checks the version's exact tag and validates all archived owners, including reserved detached evidence names, before streaming any member. Current deliverable declarations and new-release storage limits have no role in replay.
   - `ChecksumList` formats new lists and parses captured lists without filesystem access. Each lowercase digest is followed by two spaces, a portable filename and LF, in strictly increasing ordinal filename order. The reader checks the captured manifest digest and each member's digest and size, then returns the original checksum capture in `VerifiedBundle` for signature verification and ledger projection. It never regenerates or reopens the checksum evidence.
   - During sealing, `CycloneDxSubject` checks the captured predicate's `metadata.component` file identity and SHA-256 against its owner before any promotion. Filename pairing or a hash of the predicate alone cannot detect an exchange made before catalog creation. Runtime component coverage is a separate, payload-specific qualification check.
   - `ReleaseImageManifestValidator` (`release-images.v1.json` for 0/1/N configured container images with immutable `@sha256:` digests across registries).
   - `ReleasePackageManifestBuilder` (`release-packages.v1.json` streaming hashes for binary archives, `nFPM` Linux packages, WASM bundles, `.nupkg`, and paired `Syft` CycloneDX SBOMs).
     `DeliverableSectionReader` maps `none` and `cyclonedx-json` to `SbomMode` at the YAML boundary. Package formats stay caller-defined, with `application/octet-stream` for unknown formats.
     `ArtifactInventory.Create` consumes each raw `ArtifactClaim` once. It checks generated and imported entries against declarations, including format, media type, pattern and bounds. Each `ValidatedPackage` owns one binary `File` and either a complete `Predicate` (portable paired name, parsed digest and byte count) or none. Overlap checks and ordinal ID sorting use those validated packages, never a second read of caller claims.
     `RenderingManifestLoader` projects the read-only package list in ID order. `ReleaseArtifactSealer` assigns each predicate its package directly, checks the captured predicate bytes against that claim and checks its subject against the binary. Ownership ignores filename case; checksum lines use the original names in ordinal order.

     `ArtifactInventory` also names the four required metadata files for preparation and sealing. `ArtifactLimits.ForNewMember` selects the lesser of the file's tier limit and the 100 MiB Git storage limit. Preparation checks each encoded document before writing the set; sealing checks the generated manifest and checksum list before writing either or promoting the scratch directory. Historical verification uses the tier limits alone. These are per-file ceilings, not a budget shared across the archive.
   - `ReleaseArtifactSealer`: two-tier streaming single-read `TOCTOU`-free sealer (`ArrayPool<byte>` + `IncrementalHash` + `FileShare.Read` + atomic output staging):
     - Tier 1 (`Metadata`, <= 16 MiB) and Tier 2 (`BinaryPackage`, <= 1 GiB per file)
     - Emits lexicographically sorted LF-terminated `SHA256SUMS` and canonical `release-artifact-manifest.v1.json`, rejecting symlinks, non-NFC filenames, traversal, extra unsealed files, ceiling breaches, and output clobber.
7. **Infrastructure Git and OpenSSH adapters**:
   - `GitRepositoryValidator`, `GitTagSignatureVerifier` (`verify-release-tag`: annotated tag object check + `git verify-tag --raw` OpenSSH signature verification against `allowed-signers`), `SshBlobSignatureVerifier` (`verify-checksums`: offline `SHA256SUMS` byte checks + `ssh-keygen -Y verify` strictly bound to `trust.checksumNamespace`), and `PublicChangelogSynchronizer` (`sync-public-changelog [--check]`).
8. **CLI binding, composition, commands and presentation**:
   - `SealRelease`, `VerifyRelease` and `SyncLedger` are application operations. Handlers supply parsed options to them, never instantiate an adapter. `verify-checksums` supplies the exact release identity and may accept a missing signature unless `--require-signature` is set. A present signature must always verify. Only this standalone diagnostic reports the signer.
   - `SyncLedger` asks `ILedgerWriter` to resolve the destination pair and both archive roots before discovery. Its `ArchiveVerificationRequest` has no signature-mode option: verification checks each archived inventory and requires its captured checksum list to verify under the configured namespace. Only then does `SignedArchive` project the release identity and captured checksum digest, without a signer or a second read. The same layout carries the original page and manifest into the writer. Each replacement checks for drift; the two files are not a transaction.
   - `Release.Build ledger-update` compares the candidate with a separately reviewed prior inventory, including detached evidence, to detect removal of an entire version.
   - The public rendering context supplies a sanitized header, not the original commit body. `RenderingMapper` carries migration prose in `commit.extra.breakingDescription` so git-cliff does not reconstruct the instruction from the header. Check both the JSON projection and the rendered operator and developer sections.
   - Pure-DI `CliApplication` built on `System.CommandLine 2.0.0` GA wiring all 12 subcommands (`preflight-commit`, `preflight-range`, `create-change`, `ensure-tools`, `verify-tools`, `verify-release-tag`, `diff-contracts`, `build-package-manifest`, `prepare`, `seal-artifacts`, `verify-checksums`, `sync-public-changelog`) with deterministic exit codes (`0`, `1`, `2`, `64`).
   - `CommandContextLoader` distinguishes an absent standalone configuration from an invalid input. A successful lock result without an override selects embedded pins; a failed result stops all four lock consumers. `ToolSelection` owns the four-tool default and rejects empty lists. Both tool commands buffer successful results until all requested tools pass.

### Dual Distribution Strategy

The self-release build produces two candidate formats. Neither implies publication or downstream qualification:

- **Local .NET tool:** `ISLAMU.Release` (`islamu-release`) is qualified from an isolated folder. The workflow's direct NuGet push uses `NuGet/login` and is a separate, unqualified external operation.
- **Standalone:** `CliPackages.CreateAsync` cross-publishes trimmed single-file `linux-x64`, `linux-arm64`, `osx-arm64` and `win-x64` archives on Linux. `RuntimeClosure.RunNativeAsync` publishes again on each native host. It does not execute the transferred member.

---

## 3. Layer 2: Composite Actions & Reusable Workflows

### Composite Actions (`actions/*`)
Preflight and preparation call `actions/lib/cli.sh`. Self `source` requires the same Action repository, pristine checkout and approved HEAD matching the workflow SHA, then locked restore. Downstream `standalone` requires independent approval of the Action SHA and equal producer revision, HTTPS origin, archive SHA-256 and executable SHA-256. The caller downloads the archive. The adapter verifies its single executable member and checks the `--version` revision suffix. Neither mode restores a caller tool manifest.

1. `actions/preflight-tag` — Tag object & SSH signature check + non-clobber existing-release guard.
2. `actions/prepare-and-seal` provisions `git-cliff` and `oasdiff`, adds nFPM for requested formats and Syft for `sbom-files`, then builds `release-packages.v1.json` even for image-only stages (`packages: []`). It runs configured comparisons and `git-cliff --no-exec`, seals and verifies the result. The package catalog is not optional in this Action's output.
3. `actions/sign-and-attest` — Executes `cosign sign-blob` / `cosign verify-blob`, optional OCI digest `cosign sign`, and `actions/attest` SLSA provenance directly inside the caller's job.
4. `actions/publish-release` uploads only to a new draft. It verifies the complete asset inventory, downloaded bytes, body and remote tag before requesting promotion. A matching existing draft receives no uploads. This is not a transaction across resources.
5. `actions/append-contributors` — Model 2 email-free mutable contributor credit updater.

### Reusable Workflows (`.github/workflows/*`)
1. `_container-build.yml` pushes a Buildx index with SBOM and minimal provenance by digest only to GHCR and any configured mirror. Trivy then scans the remote GHCR digest for `linux/amd64` and `linux/arm64`, not the mirror. Both must pass before outputs. See [scan failure handling](SECURITY_MODEL.md#4-workflow-hardening-checklist). The build has `contents: read` and `packages: write`, not signing rights.
2. `_workflow-security.yml` — SHA-256-verified `actionlint`, SHA-pinned `zizmor`, 40-char Action SHA-pin audit across `.github/workflows/**` and `actions/**`, and Dockerfile `@sha256:` base-image audit.

---

## 4. Delivery Roadmap (Waves 1–4)

1. **Wave 1 (`PR-CLI-CORE` — Active):** Implemented `Release.slnx`, `src/Release.Cli/`, `tests/Release.Cli.Tests/` (`TUnit` + `Verify.TUnit` snapshots + IL boundary gates + Worst Break adversarial & real-binary parity tests), unified 4-tool `toolchain.lock.json` v2, self-dogfooding `eng/release/`, and self-CI (`.github/workflows/ci.yml`).
2. **Wave 2 (automation candidate):** Five Composite Actions, two reusable workflows, `Release.Build validate` and `.github/workflows/release.yml`. Hosted qualification, recovery and release approval remain separate. See the [runbook](RELEASE_RUNBOOK.md).
3. **Wave 3 (proposed Configurator migration):** Agree on the product matrix and compare the existing release process with the shared CLI and Actions before retiring any responsibilities.
4. **Wave 4 (`ISLAMU Event` Cutover & Org Rollout):** Migrate `ISLAMU Event` from its in-repo `eng/release/ISLAMU.ReleaseEngineering` to `.config/dotnet-tools.json` + SHA-pinned Actions, then onboard remaining ISLAMU repos (`SecretKit`, `Control-Plane`, `PaaSKit`, etc.).
