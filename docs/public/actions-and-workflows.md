# Composite Actions & Reusable Workflows

ISLAMU Release Engineering exposes **five SHA-pinned Composite Actions** and **two SHA-pinned Reusable Workflows**. Every consumer repository pins them to a full 40-character commit SHA with an inline version tag comment (for example, `# v0.1.0`) — never `@main` or a mutable major tag.

---

## Why Composite Actions for Signing & Publishing?

Caller context and the identity of a reusable workflow are distinct. Our verifier requires the exact caller `release.yml` at its tag, not a shared workflow identity. Keep Cosign and release attestations in a **Composite Action** in the caller's job. Expected certificate identities include:

- `https://github.com/islamu-ngo/Event/.github/workflows/release.yml@refs/tags/v0.1.0`
- `https://github.com/islamu-ngo/Configurator/.github/workflows/release.yml@refs/tags/v0.1.0`

Reusable workflows are used strictly for build and security-lint jobs (`_container-build.yml`, `_workflow-security.yml`) where per-repo Fulcio signing identity is not issued. See [`ADR-003`](../internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md).

Before adoption, follow the [acceptance checklist](../internal/HOSTED_ACCEPTANCE.md). Release Engineering owns [synthetic consumer qualification](../internal/TESTING.md#consumer-conformance) and native CI. An isolated caller must demonstrate cross-repository Action consumption, effective permissions and its own signing identity. Production applications need not host the test suite or supply test credentials.

For the ISLAMU acceptance caller, one human steward makes the final review, merge, approval and offline signing decisions. Three independent AI assessments cover architecture, security and operational reliability. They and the required CI checks supply evidence, not GitHub approvals. The `release` environment must require the steward's explicit approval even when they initiated the run. Allow self-review, disable administrator bypass and restrict access to the authorized tags.

Keep the organization-wide Codecov integration separate from release automation. Do not reference or forward `CODECOV_TOKEN` in release or audit jobs, export the secrets context or use `secrets: inherit`. Protect workflow changes and review the pinned call chain. Declare each job's permissions explicitly. In the file-only sandbox, audit and preparation need only `contents: read`; only the protected caller signing job may request OIDC and attestation writes. Never grant the sandbox production deployment or signing credentials.

During qualification, test the `.nupkg` from a local folder only, with an isolated cache and the exact reviewed digest. Do not commit the package or publish it to NuGet. That installation checks the developer tool, **not** hosted trust. Downstream Actions start from the separately pinned standalone archive below. Remote registry acknowledgement remains a separate operational check.

---

The four native smoke jobs in Release Engineering CI build from the event checkout and its `global.json`. Redirecting a native job to another ref does not validate the proposed revision.

## 1. Composite Actions (`actions/*`)

Use fresh Linux runners with full Git history and `contents: read` for preflight and preparation. Neither job needs signing or publication rights. Both require `cli-revision`, the reviewed 40-character lowercase Release Engineering commit. The release steward must supply this independently of the files being released.

| Mode | Resolution |
|---|---|
| `standalone` (default) | Set `cli-archive` to a local Linux `.tar.gz`. Pin the archive with `cli-archive-sha256` and its single executable `islamu-release` with `cli-sha256` (lowercase hex). The Action pin must equal `cli-revision`. No SDK required. |
| `source` | Self-release only. The Action repository must be the caller. Build the pristine checkout with locked restore only when its HEAD and the workflow SHA both match `cli-revision`. |

Review the producer commit, HTTPS URL and both SHA-256 values together. The caller downloads the archive in each clean job and passes a local path, not a URL. The caller workflow SHA is not the producer pin. For a first run, a trusted build of that reviewed revision can supply the archive without a previous public release. For subsequent runs verify the [signed distribution](verification-and-trust.md) before approving new pins. Store pins in separately controlled caller settings, **not** in the stage, a manifest downloaded beside the CLI or outputs computed from the incoming archive. The Action captures the verified bytes in runner temporary storage, checks executable mode, and compares `--version` with the approved revision before CLI policy runs. A tag, a NuGet version or a successful download alone is insufficient. Hosted `tool` and extracted `cli-path` inputs have been removed.

### `actions/preflight-tag`
Verifies the release tag and enforces immutability before any build runs.

- **Checks performed:**
  1. Confirms `GITHUB_REF` is an annotated Git tag matching `v<semver>` (anchored with `\z`).
  2. Verifies the OpenSSH signature against the repository's `eng/release/trust/allowed-signers` under the `git` namespace.
  3. Verifies exact tag-object SHA identity against `refs/tags/<tag>` (prevents tag spoofing).
  4. Fails closed if a published (non-draft) GitHub Release already exists for `<tag>` (non-clobber guard).
- **Required permissions:** `contents: read`
- **Inputs:** `token` (caller job token); optional `registry` and `registry-user` together for a secondary registry. No registry password is needed here.
- **Outputs:** `version`, `prerelease` (`true`/`false`), `tag-object` (annotated object), `commit` (peeled commit), `mirror` (`true`/`false`). The checkout, event commit, signed tag name and live remote reference must agree.

### `actions/prepare-and-seal`

**Breaking runner prerequisite:** supply a separately reviewed self-contained C# Release.Build host
at `$RUNNER_TOOL_CACHE/islamu/release-build` on a trusted Linux runner. The runner steward installs
it outside the job checkout and protects it against replacement. No executable is bundled with the
Action. Do not treat an unprovisioned hosted runner, a PATH lookup, or the candidate CLI as that
trust root. The producer's read-only preparation job targets the `islamu-release-preparation` group.
Callers must select an equivalently isolated, provisioned runner for this job only. See
[provisioning](../internal/RELEASE_RUNBOOK.md#provision-preparation-independently).

Bash only launches this host. After validating the selected CLI inputs, the host requires the event tag, event SHA and checkout to match preflight before starting a source build or probing a standalone executable. In standalone mode the host verifies the independently pinned archive,
executable and revision before asking the CLI for tool paths. No installed .NET runtime or SDK is
needed. Source mode is reserved for self-release and still needs the SDK and a pristine verified
checkout. The host retains preparation with `--output-dir`, checks the seal and only then emits
`directory` and `subjects`. It does not sign, publish or request credentials.
Generates contract diffs, renders 3-persona release notes, produces binary SBOMs (if configured), and seals deterministic manifests in a single `TOCTOU`-free read pass.

Use unique [portable filenames](configuration-reference.md#package-filenames) in the stage. For example, `tool.zip` owns `tool.zip.cdx.json` when CycloneDX is enabled. A different suffix, a case-only alias, or an SBOM for a package configured with `sbom: none` fails sealing.

The Action keeps package inputs in `directory`, prepares metadata in a separate `prepared` directory, and returns the verified `sealed` directory. Only transfer the returned directory. Neither metadata nor checksums are added to the package stage by the sealing command.

- **Required:** `version`, `commit` from preflight and `directory`, a fresh flat directory containing package files and any `release-images.v1.json`. Do not put human inputs or existing seals there.
- **Optional:** `release-dir` (defaults to `eng/release/inputs/<version>`, never the signed archive), `nfpm-config` plus `nfpm-formats` (comma-separated `deb,rpm,apk,archlinux`), and `sbom-files` (one literal staged filename per line, including any newly generated packages that require SBOMs). `RELEASE_VERSION` is available to nFPM. Syft writes `<filename>.cdx.json`. The CLI checks the result against the repository catalog.
- **Prebuilt inventories:** If a builder already supplies `<filename>.cdx.json`, stage it with its package and omit that filename from `sbom-files`. Self-release uses this path for all four archives. Its component inventory comes from the same SDK publish operation, with separate archive and member digests. The attestation subject is the archive, not the build directory. Check component coverage separately from checksum validity.
- **Outputs:** `directory` is a new verified directory, not the input directory. `subjects` is a JSON array containing `files`, every SBOM-backed package filename, and each declared canonical OCI reference. Transfer the directory, not just its path, between runners.

- **Steps performed:**
  1. Matches the event tag, event SHA and checkout to the preflight outputs. Resolves `ISLAMU.Release` and provisions `git-cliff` and `oasdiff`, plus `nFPM` only for requested packaging and `Syft` only for requested scans. Only provisioning and dependency restoration need network access.
  2. Builds requested native packages, scans `sbom-files` with Syft and creates `release-packages.v1.json` even when `packages` is empty.
  3. Runs configured contract differs against committed inputs.
  4. Invokes `git-cliff --no-exec` offline over filtered JSON to render release notes. The public ledger is a later offline operation.
  5. Seals the optional image manifest, package manifest (empty array for image-only builds), notes, JSON contexts and deliverables. Emits `release-artifact-manifest.v1.json` and `SHA256SUMS`, then runs `verify-checksums`.
- **Required permissions:** `contents: read`

### `actions/sign-and-attest`

For self-release, the signing matrix must contain `files` and exactly the four SBOM-backed package filenames from the sealed catalog. A substituted filename blocks both registry readiness and GitHub continuation, even if the matrix size is unchanged.
Produces keyless OIDC signatures and SLSA Build provenance attestations directly under the caller repository's identity.

Run one matrix leg per `subject` from preparation, passing the downloaded `directory` to each. Every leg checks the entire sealed inventory, package and SBOM ownership, and unique digest-only image references before accepting its own subject. A leg cannot prove the other legs ran: require successful completion of the entire matrix. `token` defaults to the caller token. Only `files` (default) returns `bundle`, the verified file outside the sealed directory. Upload it separately. The action requires the caller's `.github/workflows/release.yml` on the release tag. Authenticate to the target registry before an OCI leg.

- **Steps performed:**
  1. Cosign `3.1.6` signs `SHA256SUMS` (covering the manifests) and immediately verifies `SHA256SUMS.sigstore.json` against the exact caller identity and GitHub OIDC issuer.
  2. Signs OCI image digests (when `release-images.v1.json` is present) by immutable `@sha256:...` digest.
  3. `actions/attest` `4.2.2` emits file and image provenance, and a separate CycloneDX predicate for each paired **package** digest. OCI provenance is also pushed to the registry.
- **Required permissions:** `contents: read`, `id-token: write`, `attestations: write` (plus `packages: write` when signing GHCR container digests).

### `actions/publish-release`
Creates a draft or verifies an already complete draft before requesting promotion. A lost response requires read-only reconciliation, not another promotion request. This does not roll back earlier registry writes.

The action does not establish registry acceptance. In Release Engineering's own workflow, `registry-ready` binds the sealed candidate to the signing bundle before the first NuGet push. `verify-acceptance` requires the original successful acknowledgement before this action can run. Both artifacts are downloaded by immutable ID with digest mismatch treated as failure. A duplicate version or lost response is a stop, not a successful retry. See the [operator recovery procedure](../internal/RELEASE_RUNBOOK.md#if-publication-stops).

- **Inputs:** `directory` (flat sealed files), `bundle` (the separately verified `SHA256SUMS.sigstore.json` outside that directory), `tag` (`v` plus SemVer), `tag-object` (annotated object SHA), `commit` (peeled commit SHA), and `token` (caller job token). The tag determines prerelease status; build metadata does not.
- **Outputs:** `release-id` and `url` after successful publication.
- **Runner:** Linux with Bash, GNU coreutils, curl and jq. Allow temporary disk space for a private copy of the inputs. Serialize runs per tag without cancelling an active publisher.
- **Guards enforced:**
  1. Refuses to overwrite an already-published release.
  2. Only a new draft receives uploads. Each upload needs one unambiguous acknowledgement. A resumed draft must match the tag, prerelease flag, sealed notes and full asset set, including the original bundle. Investigate partial drafts manually; reruns never repair or replace assets.
  3. Performs round-trip SHA-256 verification of uploaded release assets against the sealed `SHA256SUMS` before flipping `draft: false`.
  4. Emits an auditable GitHub Step Summary listing exact image digests, package digests, and verification commands.
- **Required permissions:** `contents: write`

### `actions/append-contributors`
Pass `release-id` from publication, the same `directory`, and `token`. The action resolves public commits in `release-rendering-context.v1.json` to GitHub user handles only. It appends credits once to the current published body, never to sealed files. Missing identities are skipped; API failure does not invalidate publication.

- **Required permissions:** `contents: write`

---

## 2. Reusable Workflows (`.github/workflows/*`)

### `_container-build.yml`
Digest-only, multi-arch OCI container build, scan, SBOM, and variable-driven registry publication workflow.

Inputs: `image-suffix` (default: repository name), `context` (`.`) and `dockerfile` (`Dockerfile`). The caller grants `contents: read` and `packages: write`, never signing privileges. Outputs are `digest`, `ghcr-reference` and `secondary-reference` (empty without a mirror). The caller assembles `release-images.v1.json` using these outputs, one entry per configured image. There is no tagged push mode.

- **GHCR default:** Push to `ghcr.io/<repo-owner>/<image-suffix>` using the built-in `GITHUB_TOKEN` with package write access.
- **Optional secondary registry mirror:**
  Configure in GitHub Repository Settings → *Secrets and variables → Actions*:
  - **Repository Variables:**
    - `CONTAINER_REGISTRY` (e.g., `docker.io`)
    - `CONTAINER_REGISTRY_USER` (your Docker Hub org or username)
  - **Repository Secret:**
    - `CONTAINER_REGISTRY_PASSWORD` (access token with push scope)

  Forward the optional password explicitly under `secrets:` when calling the workflow. All three settings must be present together. Use a lowercase DNS hostname without port or scheme and a lowercase namespace. Buildx pushes by digest to both destinations. No tag is promoted; only after both Linux platform scans pass does the workflow expose references to the caller.
- **Security Gates Included:**
  - Digest-pinned `FROM ...@sha256:...` base image verification
  - Buildx SBOM & provenance generation
  - **Trivy after push:** Scan the remote GHCR digest for `linux/amd64` then `linux/arm64`, blocking on HIGH or CRITICAL vulnerabilities or scan errors. The mirror is not scanned. Failure withholds outputs, not the registry writes. Record each destination and digest, scanner version, policy, database freshness and each platform result, including scans not reached. Hold unresolved digests for read-only reconciliation. The three workflow outputs are not a scan report.

### `_workflow-security.yml`
No inputs or secrets. Grant `contents: read`. The [self-caller](../../.github/workflows/workflow-security.yml) runs on PRs and pushes to `main` and on manual dispatch. The gate selects the SDK and builds `Release.Build` at the defining workflow's exact SHA **before** checking out the caller. It passes the caller directory to `validate` as data. It does not evaluate caller projects or install hooks. Same-repository `$/` references require GitHub.com; consumer calls still use full commit SHAs.

- Runs **`actionlint`** for static workflow syntax, expression typing, and shellcheck analysis.
- Runs **`zizmor`** with strict offline collection and online audits disabled. The wrapper receives a non-credential placeholder rather than a GitHub access token. The scan covers script injection, overly broad permissions, unpinned actions and cache poisoning.
- Checks external Action and reusable workflow pins in `.github/workflows`, `actions` and `.github/actions`, including nested Actions. Audit jobs cannot request signing grants.
- Enforces `@sha256:` digest pinning across Dockerfiles.

Step names are display text. Release Engineering checks the job-local step IDs, their order, and what each step actually runs. Producer CI checks that the event checkout, repository SDK and Release builds precede the full test suite. Renaming a step does not rename a required GitHub check. Verify the required **job check names** separately in the caller's branch protection settings.

Use one YAML mapping per workflow or `action.yml`/`action.yaml`. Duplicate keys, merges, aliases, anchors and explicit tags are not supported. Other YAML data beside an Action is not interpreted as Action metadata. For a local check, run `dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll validate /path/to/caller` **from a trusted, built Release Engineering checkout**, not from the caller.

---

## 3. Keeping Pins Up to Date

Never float on `@main`. Review [all pins and protected settings](getting-started.md#step-5-review-each-upgrade) even when Dependabot proposes a change.
