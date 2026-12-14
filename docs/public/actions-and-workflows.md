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

### `actions/preflight-tag`
Verifies the release tag and enforces immutability before any build runs.

- **Checks performed:**
  1. Confirms `GITHUB_REF` is an annotated Git tag matching `v<semver>` (anchored with `\z`).
  2. Verifies the OpenSSH signature against the repository's `eng/release/trust/allowed-signers` under the `git` namespace.
  3. Verifies exact tag-object SHA identity against `refs/tags/<tag>` (prevents tag spoofing).
  4. Fails closed if a published (non-draft) GitHub Release already exists for `<tag>` (non-clobber guard).
- **Required permissions:** `contents: read`
- **Outputs:** `version`, `prerelease` (`true`/`false`), `tag_object`, `commit_sha`.

### `actions/prepare-and-seal`
Generates contract diffs, renders 3-persona release notes, produces binary SBOMs (if configured), and seals deterministic manifests in a single `TOCTOU`-free read pass.

- **Steps performed:**
  1. Restores `ISLAMU.Release` (`islamu-release`) and verifies external binaries (`git-cliff`, `oasdiff`, `Syft`) against `toolchain.lock.json` SHA-256 digests.
  2. Runs configured contract differs (`oasdiff` for OpenAPI 3.0/3.1, plus `.env.example`, JSON Schema, EF migrations, or Definition Store).
  3. Invokes `git-cliff --no-exec` offline over allowlisted zero-PII JSON context to generate Operator, User, and Developer release notes and public changelog entries.
  4. Generates CycloneDX SBOMs via `Syft` for any configured binary/WASM/Linux packages.
  5. Seals `release-artifact-manifest.v1.json`, `release-images.v1.json` (if images exist), `release-packages.v1.json` (if packages exist), and `SHA256SUMS` in one verified read pass.
- **Required permissions:** `contents: read`

### `actions/sign-and-attest`
Produces keyless OIDC signatures and SLSA Build provenance attestations directly under the caller repository's identity.

- **Steps performed:**
  1. Signs `SHA256SUMS` and sealed manifests with Sigstore **`cosign sign-blob`** (keyless OIDC) and immediately self-verifies each bundle with **`cosign verify-blob`** against the caller's exact `--certificate-identity`.
  2. Signs OCI image digests (when `release-images.v1.json` is present) by immutable `@sha256:...` digest.
  3. Emits GitHub SLSA Build provenance attestations (`actions/attest`) for every sealed archive, package, and container digest.
- **Required permissions:** `contents: read`, `id-token: write`, `attestations: write` (plus `packages: write` when signing GHCR container digests).

### `actions/publish-release`
Creates or safely resumes a draft GitHub Release, verifies uploaded bytes end-to-end, and publishes atomically once.

- **Guards enforced:**
  1. Refuses to overwrite an already-published release.
  2. When resuming a failed draft release, validates `.tag_name`, `.prerelease`, and exact asset inventory identity before continuing.
  3. Performs round-trip SHA-256 verification of uploaded release assets against the sealed `SHA256SUMS` before flipping `draft: false`.
  4. Emits an auditable GitHub Step Summary listing exact image digests, package digests, and verification commands.
- **Required permissions:** `contents: write`

### `actions/append-contributors`
Appends Model 2 email-free mutable contributor credits (GitHub handle / display name only — zero email addresses) to release notes after publication without altering sealed `SHA256SUMS` artifacts.

- **Required permissions:** `contents: write`

---

## 2. Reusable Workflows (`.github/workflows/*`)

### `_container-build.yml`
Digest-only, multi-arch OCI container build, scan, SBOM, and variable-driven registry publication workflow.

- **Zero-Config GHCR Default:** With zero repository variables or secrets configured, publishes automatically to `ghcr.io/<repo-owner>/<image-suffix>` using the built-in `GITHUB_TOKEN`.
- **Optional Secondary Registry Mirroring (e.g., Docker Hub later, zero YAML edits):**
  Configure in GitHub Repository Settings → *Secrets and variables → Actions*:
  - **Repository Variables:**
    - `CONTAINER_REGISTRY` (e.g., `docker.io`)
    - `CONTAINER_REGISTRY_USER` (your Docker Hub org or username)
  - **Repository Secret:**
    - `CONTAINER_REGISTRY_PASSWORD` (access token with push scope)

  When set, the single Buildx build pushes the identical multi-arch image digest to both GHCR and the secondary registry and seals every exact registry URL and `@sha256:...` digest into `release-images.v1.json`.
- **Security Gates Included:**
  - Digest-pinned `FROM ...@sha256:...` base image verification
  - Buildx SBOM & provenance generation
  - **`Trivy`** CVE vulnerability scan gate prior to digest promotion

### `_workflow-security.yml`
Reusable CI security gate called by every consumer repository on pull requests touching `.github/**`, `actions/**`, or `**/Dockerfile`:

- Runs **`actionlint`** for static workflow syntax, expression typing, and shellcheck analysis.
- Runs **`zizmor`** for GitHub Actions security auditing (script injection, overly broad token permissions, unpinned actions, cache poisoning).
- Enforces full 40-character commit SHA pinning across all `uses:` references.
- Enforces `@sha256:` digest pinning across Dockerfiles.

---

## 3. Keeping Pins Up to Date

Consumer repositories should never float on `@main`. Enable `.github/dependabot.yml` with the `github-actions` ecosystem so Dependabot automatically submits reviewed SHA-pin bump PRs whenever a new `vX.Y.Z` tag of `islamu-ngo/Release-Engineering` is published.
