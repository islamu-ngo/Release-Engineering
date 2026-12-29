# End-to-End Release Lifecycle & Multi-Repository Chain

This is the intended caller lifecycle. Event and Configurator illustrate different release shapes, not completed migrations. The self-release workflow has additional NuGet gates.

---

## Does Pushing to `main` Automatically Cut a Release?

**No — pushing or merging to `main` (or `develop`) does NOT automatically publish a release, build final release packages, or write to the public changelog.**

That is a deliberate security invariant of `islamu-ngo/Release-Engineering`'s **split-trust model** (see [Security & Threat Model](../internal/SECURITY_MODEL.md)):

- **GitHub Actions CI never holds your private SSH signing key and never decides on its own to cut a release.**
- A `v*` tag push starts the release workflow. Preflight must verify the annotated tag, its offline SSH signature and target before the build proceeds. A matching tag name alone is not authorization.

Protected jobs may require human approval. The tag authorizes source, not the resulting bytes. Publication, verification, offline countersigning and archive review are separate decisions.

---

## 1. What the consumer owns

Use [Getting Started](getting-started.md) to review the repository files and protected settings together:

| File in Consumer Repo | Role |
|---|---|
| `.config/dotnet-tools.json` or verified standalone | Pins a developer tool. Use an isolated local package folder for unpublished candidates. Neither a manifest nor a local package supplies the hosted CLI. |
| Local commit hook | Chain `preflight-commit` into the existing hook without replacing it. |
| `eng/release/release.config.yaml` | Declares what is unique to *that* repository: OpenSSH namespace (`islamu.<repo>.release-checksums`), deliverable catalog (container images and/or binary/OS packages), enabled contract differs, and changelog paths. |
| `eng/release/policy/{release-policy,scope-registry}.yaml` + `eng/release/trust/{allowed-signers,rotation-history.md}` | Defines that repository's valid commit scopes, embargo keywords, and enrolled maintainer public SSH key(s). *(Plus `MinVer` in `Directory.Build.props` so `.NET` assembly/package versions come automatically from `v*` tags, and optional `nfpm.yaml` for Linux native packages.)* |
| `.github/workflows/release.yml`, security workflow and protected caller settings | Pin external calls to full commit SHAs. Approve bootstrap inputs separately and keep signing in the caller's job. |

---

## 2. How the Two CI/CD Loops Work

### Loop A: Everyday Work — Local Commits & PR / Push to `main` or `develop`

Configure checks for the caller's integration branches. Release Engineering itself targets `main`.

1. **On your workstation:**
   - Install the approved CLI and provision required tools before disconnecting.
   - With `.githooks/commit-msg` installed, `islamu-release preflight-commit` checks Conventional Commits, registered scopes, breaking signals and at most one optional `Change-Id:`. `prepare` checks the actual fragments against the selected commit range. Nonbreaking internal types and engineering scopes are omitted automatically. An explicit skip requires a reason. The self-release policy requires both `!` and a nonempty `BREAKING CHANGE:` footer for breaking changes, which remain visible regardless of scope.
2. **In GitHub Actions on PR / push to `main` or `develop`:**
   - **Normal product CI** builds and tests the repository as usual.
   - **Workflow security gate** calls `islamu-ngo/Release-Engineering/.github/workflows/_workflow-security.yml@<40-char-sha>` (runs `actionlint`, SHA-pinned `zizmor`, 40-char Action SHA-pin audit across both workflows and Composite Actions, and `@sha256:` Dockerfile base-image pin audit).
   - **Release governance checks**: Release Engineering runs `preflight-range` and `sync-public-changelog --check` with the built CLI on pull requests targeting `main` and pushes to `main`. The latter verifies signed archives and compares the generated section of [the changelog](changelog/README.md) and its [publication manifest](changelog/publication-manifest.v1.json) without writing. Before the first release, run `islamu-release sync-public-changelog` once and track both generated files with an empty release list. A missing manifest is not an empty ledger.
   - `_container-build.yml` has no tagged mode. Calling it from a branch still writes to registries.

### Loop B: Cutting a Release — Automated Tag-Driven Pipeline (`git push origin vX.Y.Z`)

When you are ready to ship a release (`v0.1.0`, `v0.2.0-rc.1`, etc.):

#### Step 1: Pre-Tag Intent & Offline Dry-Run (Local)

- Commit `eng/release/inputs/<version>/{release.yaml,summary.md}` and any linked `changes/CHG-*.yaml` files. Keep these out of the verified archive.
- Retain the offline preview in a fresh directory before tagging:
  ```bash
  dotnet tool run islamu-release -- prepare --version "0.1.0" --output-dir preview
  ```
- For a validation pass without files to review, replace `--output-dir preview` with `--dry-run`. Do not combine the options.
- Review the **Contract comparison** section. Match the displayed head and base to the intended commits. An initial release with an explicit base still compares selected targets. Disabled checks and checks without a baseline are not evidence of compatibility.
- Cut and push an **offline SSH-signed annotated tag** with your dedicated release key:
  ```bash
  git -c gpg.format=ssh -c user.signingKey=~/.ssh/islamu_release_ed25519 \
    tag -s v0.1.0 "$(git rev-parse HEAD^{commit})" -m "Release v0.1.0"
  git push origin v0.1.0
  ```

#### Step 2: Caller release stages (not a fixed job count)

Both read-only CLI stages use [approved bootstrap inputs](actions-and-workflows.md#1-composite-actions-actions). Self `source` builds a pristine checkout matching the approved workflow revision. Downstream `standalone` verifies a separately downloaded Linux archive and its executable against independent pins, not the caller's tool manifest.

```text
Push signed tag vX.Y.Z
  │
  ▼
1. preflight         (Composite: actions/preflight-tag)
   • Runs `islamu-release verify-release-tag` (annotated tag + SSH signature in allowed-signers + exact commit OID)
   • Fails closed if a published GitHub Release already exists for vX.Y.Z
   • Resolves GHCR default + optional CONTAINER_REGISTRY mirror variables
  │
  ▼
2. build             (product-specific)
   • Buildx pushes by digest to GHCR and any mirror before Trivy scans GHCR only.
   • Both Linux platforms must pass for outputs. Failure does not undo a push.
   • Stage any native binaries, WASM bundles and packages separately.
  │
  ▼
3. prepare-and-seal  (Composite: actions/prepare-and-seal)
   • Provisions git-cliff and oasdiff, plus nFPM for requested packaging and Syft for requested SBOMs.
   • Builds release-packages.v1.json even for image-only builds (packages: []).
   • Runs configured contract differs (`oasdiff`, `.env.example`, EF migrations, JSON Schemas, Definition Store)
   • Synthesizes `cliff.toml` from repo's `scope-registry.yaml` and runs offline `git-cliff --no-exec`
     → renders `release-notes.md` from filtered JSON including any supplied image digests and package hashes
   • Runs two-tier single-read `seal-artifacts` → `release-artifact-manifest.v1.json` + deterministic `SHA256SUMS`
  │
  ▼
4. sign-and-attest   (Composite: actions/sign-and-attest — runs INSIDE caller repo's job!)
   • `cosign sign-blob --yes --bundle SHA256SUMS.sigstore.json` + immediate `cosign verify-blob` self-check
   • `cosign sign` on every OCI image `@sha256:...` digest
   • `actions/attest`: file and image provenance, separate CycloneDX predicate per paired package digest
   • Because it is a Composite Action (ADR-003), Sigstore Fulcio binds the identity strictly to:
     https://github.com/islamu-ngo/<Event|Configurator>/.github/workflows/release.yml@refs/tags/vX.Y.Z
  │
  ▼
5. publish-release   (Composite: actions/publish-release)
   • Creates/resumes a DRAFT GitHub Release, checks `.tag_name`/`.prerelease`/asset inventory
   • Uploads the sealed set and Sigstore bundle only to a new draft. Existing drafts must already be complete.
   • Performs round-trip SHA-256 verification of uploaded bytes against `SHA256SUMS`
   • Rechecks draft body, inventory and remote tag before requesting promotion. No cross-registry transaction.
   • Stop on uncertain results. Verify immutable release settings separately.
  │
  ▼
6. append-contributors (optional, after publication)
   • Appends email-free GitHub handle credits (Model 2) to the mutable release body without touching sealed assets
```

See [Actions & Reusable Workflows](actions-and-workflows.md) and [ADR-003](../internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md) for full permission boundaries and Fulcio OIDC details.

**Self-publication design, not an observed release:** The workflow requires original NuGet push success before GitHub promotion. Neither a conflict nor later visibility establishes acceptance. Only confirmed original success and matching seal and bundle evidence allow a same-run GitHub-only continuation. For uncertain results, [stop and reconcile read-only](../internal/RELEASE_RUNBOOK.md#if-publication-stops).

#### Step 3: Post-release offline countersigning and tracked changelog sync

The initial assets do not include `SHA256SUMS.sig`. Follow [Verification & Trust](verification-and-trust.md) and the [operator runbook](../internal/RELEASE_RUNBOOK.md#5-post-release-verification-offline-countersigning--changelog-sync):

1. Download the entire published asset set into `docs/internal/releases/<version>/`, including packages and SBOMs. Verify `SHA256SUMS` online with `cosign verify-blob`, check each listed file and verify provenance before countersigning.
2. Countersign offline with your private SSH key under that repository's unique hierarchical namespace:
   ```bash
   ssh-keygen -Y sign -f ~/.ssh/islamu_release_ed25519 \
     -n "islamu.<repo>.release-checksums" \
     "docs/internal/releases/<version>/SHA256SUMS"
   ```
3. Run `dotnet tool run islamu-release -- sync-public-changelog` — this verifies `SHA256SUMS.sig` offline and deterministically updates `docs/public/changelog/README.md` and `publication-manifest.v1.json`.
4. Stage the complete archive and both ledger files. Run `islamu-release sync-public-changelog --check` in a fresh checkout of those bytes. Compare against a separately retained prior inventory: the command checks discovered versions, not whether an old version disappeared together with both ledger entries. Stop on any missing or changed member. The repository supplies the new countersigned archive and ledger only after the reviewed PR merges.

---

## 3. How Each ISLAMU Repository Differs (Same Platform, Repo-Specific Config)

Illustrative profiles from the [Configuration Reference](configuration-reference.md), not approved product matrices:

| Dimension | **ISLAMU Event** | **ISLAMU Configurator** | **Future Repos (`Event-Control-Plane`, `iLoveIbadah_API`, `islamu.ngo`, `SecretKit`, docs/skills)** |
|---|---|---|---|
| **SSH Checksum Namespace** | `islamu.event.release-checksums` | `islamu.configurator.release-checksums` | `islamu.<repo-slug>.release-checksums` (one operator key, zero cross-repo replay) |
| **Deliverables** | Four OCI images | Browser image, CLI and browser archives, desktop Debian package | Reviewed catalog for that product |
| **Enabled Contract Differs** | `oasdiff`, `configuration` (`.env.example`), `ef-migrations` | `json-schemas`, `definition-store` | Configured subset or `[]` |
| **Action catalogs** | Image catalog and empty package catalog | Image and package catalogs with paired package SBOMs | Package catalog plus image catalog when supplied |
| **Fulcio OIDC Signing Identity** | `.../islamu-ngo/Event/.github/workflows/release.yml@refs/tags/vX.Y.Z` | `.../islamu-ngo/Configurator/.github/workflows/release.yml@refs/tags/vX.Y.Z` | `.../islamu-ngo/<REPO>/.github/workflows/release.yml@refs/tags/vX.Y.Z` |

---

## 4. How Platform Upgrades Roll Out Across All ISLAMU Repositories

Review each repository separately under the [release policy](../internal/RELEASE_POLICY.md). A dependency PR is a proposal, not approval of the [complete pin set](getting-started.md#step-5-review-each-upgrade). Rehearse the caller before switching protected settings and code together.

> **Unsigned Preview / Nightly Builds:** If an ISLAMU repository ever chooses to publish automated nightly or preview builds on pushes to `main`/`develop`, those builds deliberately remain **unsigned dev/preview artifacts** (CI build artifacts or `:dev` container tags) — never pretending to be human-authorized signed releases — so the split-trust guarantee for adopters stays intact.

---

## Related Guides

- [Getting Started](getting-started.md) — Step-by-step consumer repository onboarding.
- [Configuration Reference](configuration-reference.md) — Complete `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and `nfpm.yaml` schemas.
- [Actions & Reusable Workflows](actions-and-workflows.md) — Detailed inputs, outputs, permissions, and container registry configuration.
- [Verification & Trust Guide](verification-and-trust.md) — Online Cosign/SLSA and offline air-gapped `SHA256SUMS.sig` verification commands.
