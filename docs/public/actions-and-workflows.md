# Composite Actions & Reusable Workflows

ISLAMU Release Engineering exposes **five SHA-pinned Composite Actions** and **two SHA-pinned Reusable Workflows**. Every consumer repository pins them to a full 40-character commit SHA with an inline version tag comment (for example, `# v0.1.0`) — never `@main` or a mutable major tag.

---

## Why Composite Actions for Signing & Publishing?

In GitHub Actions, a cross-repo reusable workflow sets the OIDC `job_workflow_ref` claim inside the Sigstore Fulcio signing certificate to the **shared** workflow's repository URL. By contrast, a **Composite Action** executes directly inside the calling repository's job, so Fulcio binds the certificate to the exact calling repository and tag:

- `https://github.com/islamu-ngo/Event/.github/workflows/release.yml@refs/tags/v0.1.0`
- `https://github.com/islamu-ngo/Configurator/.github/workflows/release.yml@refs/tags/v0.1.0`

Reusable workflows are used strictly for build and security-lint jobs (`_container-build.yml`, `_workflow-security.yml`) where per-repo Fulcio signing identity is not issued. See [`ADR-003`](../internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md).

---

## 1. Composite Actions (`actions/*`)

Use Linux runners and full Git history for preflight and preparation. Both accept `cli-mode`:

| Mode | Resolution |
|---|---|
| `tool` (default) | Restore `.config/dotnet-tools.json` and invoke `dotnet tool run islamu-release`. |
| `source` | Build this repository's `src/Release.Cli` in Release configuration for self-publication. |
| `standalone` | Require an executable `cli-path` and trusted 64-character lowercase `cli-sha256` of the extracted executable. |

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
Generates contract diffs, renders 3-persona release notes, produces binary SBOMs (if configured), and seals deterministic manifests in a single `TOCTOU`-free read pass.

Use unique [portable filenames](configuration-reference.md#package-filenames) in the stage. For example, `tool.zip` owns `tool.zip.cdx.json` when CycloneDX is enabled. A different suffix, a case-only alias, or an SBOM for a package configured with `sbom: none` fails sealing.

The Action keeps package inputs in `directory`, prepares metadata in a separate `prepared` directory, and returns the verified `sealed` directory. Only transfer the returned directory. Neither metadata nor checksums are added to the package stage by the sealing command.

- **Required:** `version`, `commit` from preflight and `directory`, a fresh flat directory containing package files and any `release-images.v1.json`. Do not put human inputs or existing seals there.
- **Optional:** `release-dir` (defaults to `eng/release/inputs/<version>`, never the signed archive), `nfpm-config` plus `nfpm-formats` (comma-separated `deb,rpm,apk,archlinux`), and `sbom-files` (one literal staged filename per line, including any newly generated packages that require SBOMs). `RELEASE_VERSION` is available to nFPM. Syft writes `<filename>.cdx.json`. The CLI checks the result against the repository catalog.
- **Outputs:** `directory` is a new verified directory, not the input directory. `subjects` is a JSON array containing `files`, every SBOM-backed package filename, and each declared canonical OCI reference. Transfer the directory, not just its path, between runners.

- **Steps performed:**
  1. Resolves `ISLAMU.Release` and provisions `git-cliff`, `oasdiff`, `nFPM` and `Syft` with `ensure-tools --print-paths`. Only provisioning and dependency restoration need network access.
  2. Runs configured contract differs (`oasdiff` for OpenAPI 3.0/3.1, plus `.env.example`, JSON Schema, EF migrations, or Definition Store).
  3. Invokes `git-cliff --no-exec` offline over allowlisted zero-PII JSON context to generate Operator, User, and Developer release notes and public changelog entries.
  4. Generates CycloneDX SBOMs via `Syft` for any configured binary/WASM/Linux packages.
  5. Seals the optional image manifest, package manifest (empty array for image-only builds), notes, JSON contexts and deliverables. Emits `release-artifact-manifest.v1.json` and `SHA256SUMS`, then runs `verify-checksums`.
- **Required permissions:** `contents: read`

### `actions/sign-and-attest`

For self-release, the signing matrix must contain `files` and exactly the four SBOM-backed package filenames from the sealed catalog. A substituted filename blocks both registry readiness and GitHub continuation, even if the matrix size is unchanged.
Produces keyless OIDC signatures and SLSA Build provenance attestations directly under the caller repository's identity.

Run one matrix leg per `subject` from preparation, passing the downloaded `directory` to each. `token` defaults to the caller token. Only `files` (default) returns `bundle`, the verified file outside the sealed directory. Upload it separately. The action requires the caller's `.github/workflows/release.yml` on the release tag. Authenticate to the target registry before an OCI leg.

- **Steps performed:**
  1. Cosign `3.1.6` signs `SHA256SUMS` (covering the manifests) and immediately verifies `SHA256SUMS.sigstore.json` against the exact caller identity and GitHub OIDC issuer.
  2. Signs OCI image digests (when `release-images.v1.json` is present) by immutable `@sha256:...` digest.
  3. `actions/attest` `4.2.2` emits file and image provenance, and a separate CycloneDX predicate for each paired **package** digest. OCI provenance is also pushed to the registry.
- **Required permissions:** `contents: read`, `id-token: write`, `attestations: write` (plus `packages: write` when signing GHCR container digests).

### `actions/publish-release`
Creates or safely resumes a draft GitHub Release, verifies uploaded bytes end-to-end, and publishes atomically once.

The action does not establish registry acceptance. In Release Engineering's own workflow, `registry-ready` binds the sealed candidate to the signing bundle before the first NuGet push. `verify-acceptance` requires the original successful acknowledgement before this action can run. Both artifacts are downloaded by immutable ID with digest mismatch treated as failure. A duplicate version or lost response is a stop, not a successful retry. See the [operator recovery procedure](../internal/RELEASE_RUNBOOK.md#if-publication-stops).

- **Inputs:** `directory` (flat sealed files), `bundle` (the separately verified `SHA256SUMS.sigstore.json` outside that directory), `tag` (`v` plus SemVer), `tag-object` (annotated object SHA), `commit` (peeled commit SHA), and `token` (caller job token). The tag determines prerelease status; build metadata does not.
- **Outputs:** `release-id` and `url` after successful publication.
- **Runner:** Linux with Bash, GNU coreutils, curl and jq. Allow temporary disk space for a private copy of the inputs. Serialize runs per tag without cancelling an active publisher.
- **Guards enforced:**
  1. Refuses to overwrite an already-published release.
  2. Only a new draft receives uploads. A resumed draft must match the tag, prerelease flag, sealed notes and full asset set, including the original bundle. Investigate partial drafts manually; reruns never repair or replace assets.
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

- **Zero-Config GHCR Default:** With zero repository variables or secrets configured, publishes automatically to `ghcr.io/<repo-owner>/<image-suffix>` using the built-in `GITHUB_TOKEN`.
- **Optional Secondary Registry Mirroring (e.g., Docker Hub later, zero YAML edits):**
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
  - **`Trivy`** CVE vulnerability scan gate prior to digest promotion

### `_workflow-security.yml`
No inputs or secrets. Grant `contents: read`. The [self-caller](../../.github/workflows/workflow-security.yml) runs on PRs and pushes to `main` and on manual dispatch. The gate checks out the validators at the defining workflow's exact SHA separately from the caller. Same-repository `$/` references require GitHub.com; consumer calls still use full commit SHAs.

- Runs **`actionlint`** for static workflow syntax, expression typing, and shellcheck analysis.
- Runs **`zizmor`** with strict offline collection and online audits disabled. The wrapper receives a non-credential placeholder rather than a GitHub access token. The scan covers script injection, overly broad permissions, unpinned actions and cache poisoning.
- Enforces full 40-character commit SHA pinning across all `uses:` references.
- Enforces `@sha256:` digest pinning across Dockerfiles.

---

## 3. Keeping Pins Up to Date

Consumer repositories should never float on `@main`. Enable `.github/dependabot.yml` with the `github-actions` ecosystem so Dependabot automatically submits reviewed SHA-pin bump PRs whenever a new `vX.Y.Z` tag of `islamu-ngo/Release-Engineering` is published.
