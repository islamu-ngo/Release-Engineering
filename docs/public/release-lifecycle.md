# End-to-End Release Lifecycle & Multi-Repository Chain

How **ISLAMU Release Engineering** is consumed across **ISLAMU Event**, **ISLAMU Configurator**, and every future `islamu-ngo/*` repository — from everyday local commits and pull requests through signed release tags, automated supply-chain publication, air-gapped offline countersigning, and organization-wide platform upgrades.

---

## Does Pushing to `main` Automatically Cut a Release?

**No — pushing or merging to `main` (or `develop`) does NOT automatically publish a release, build final release packages, or write to the public changelog.**

That is a deliberate security invariant of `islamu-ngo/Release-Engineering`'s **split-trust model** (see [Security & Threat Model](../internal/SECURITY_MODEL.md)):

- **GitHub Actions CI never holds your private SSH signing key and never decides on its own to cut a release.**
- Instead, **everyday pushes and pull requests to `main`/`develop` run continuous governance checks**, while **the full automated release pipeline triggers only when a maintainer pushes an offline SSH-signed annotated Git tag (`vX.Y.Z`)** from their workstation or hardware FIDO2 key.

Once you push that signed tag (`git push origin v0.1.0`), **everything from build → contract diffing → 3-persona release notes → SBOMs → sealing → Cosign/SLSA signing → GitHub Release publication is 100% automated**. The only manual step afterward is a short post-release offline countersignature (`SHA256SUMS.sig`) and changelog-ledger PR, which cannot run in CI without giving CI your private SSH key.

---

## 1. What Every Consumer Repository Installs (0 Lines of Release C#)

Instead of copying 25,000+ lines of release code into every repository, **ISLAMU Event**, **ISLAMU Configurator**, and every future `islamu-ngo/*` repository installs only **5 small declarative files (~150–200 lines total)** (see [Getting Started](getting-started.md) and [ADR-001](../internal/adr/ADR-001-three-layer-shared-release-platform.md)):

| File in Consumer Repo | Role |
|---|---|
| `.config/dotnet-tools.json` | Pins the exact `ISLAMU.Release` (`islamu-release`) version from **NuGet.org** — restores anonymously (`dotnet tool restore`) with zero PAT needed. *(Non-`.NET` repositories such as docs, web, or `skills` use the SHA-256-verified standalone `islamu-release` binary from GitHub Releases instead.)* |
| `.githooks/commit-msg` (3 lines) | Calls `dotnet tool run islamu-release -- preflight-commit "$1"` on every local commit. |
| `eng/release/release.config.yaml` | Declares what is unique to *that* repository: OpenSSH namespace (`islamu.<repo>.release-checksums`), deliverable catalog (container images and/or binary/OS packages), enabled contract differs, and changelog paths. |
| `eng/release/policy/{release-policy,scope-registry}.yaml` + `eng/release/trust/{allowed-signers,rotation-history.md}` | Defines that repository's valid commit scopes, embargo keywords, and enrolled maintainer public SSH key(s). *(Plus `MinVer` in `Directory.Build.props` so `.NET` assembly/package versions come automatically from `v*` tags, and optional `nfpm.yaml` for Linux native packages.)* |
| `.github/workflows/release.yml` (~120–180 lines) + `workflow-security.yml` + `.github/dependabot.yml` | Calls the 5 **Composite Actions** and 2 **Reusable Workflows** in `islamu-ngo/Release-Engineering`, all pinned to exact **40-character commit SHAs** (never `@main` or `@v1`). |

---

## 2. How the Two CI/CD Loops Work

### Loop A: Everyday Work — Local Commits & PR / Push to `main` or `develop`

This loop **validates everything continuously** without publishing releases:

1. **On your workstation (100% offline):**
   - Run `dotnet tool restore` once.
   - With `.githooks/commit-msg` installed, `islamu-release preflight-commit` checks Conventional Commits, registered scopes, breaking signals and at most one optional `Change-Id:`. `prepare` checks the actual fragments against the selected commit range. Nonbreaking internal types and engineering scopes are omitted automatically. An explicit skip requires a reason. The self-release policy requires both `!` and a nonempty `BREAKING CHANGE:` footer for breaking changes, which remain visible regardless of scope.
2. **In GitHub Actions on PR / push to `main` or `develop`:**
   - **Normal product CI** builds and tests the repository as usual.
   - **Workflow security gate** calls `islamu-ngo/Release-Engineering/.github/workflows/_workflow-security.yml@<40-char-sha>` (runs `actionlint`, SHA-pinned `zizmor`, 40-char Action SHA-pin audit across both workflows and Composite Actions, and `@sha256:` Dockerfile base-image pin audit).
   - **Release governance checks**: Release Engineering runs `preflight-range` and `sync-public-changelog --check` with the built CLI on pull requests targeting `main` and pushes to `main`. The latter verifies signed archives and compares the generated section of [the changelog](changelog/README.md) and its [publication manifest](changelog/publication-manifest.v1.json) without writing. Before the first release, run `islamu-release sync-public-changelog` once and track both generated files with an empty release list. A missing manifest is not an empty ledger.
   - *(Optional dev/staging containers: if a repository wants branch container builds on `develop`/`main`, `_container-build.yml` supports `push-mode: tagged` for branch builds and `push-mode: digest-only` for release tags — branch pushes never publish a GitHub Release or touch release notes.)*

### Loop B: Cutting a Release — Automated Tag-Driven Pipeline (`git push origin vX.Y.Z`)

When you are ready to ship a release (`v0.1.0`, `v0.2.0-rc.1`, etc.):

#### Step 1: Pre-Tag Intent & Offline Dry-Run (Local)

- Commit `eng/release/inputs/<version>/{release.yaml,summary.md}` and any linked `changes/CHG-*.yaml` files. Keep these out of the verified archive.
- Optionally preview everything offline before tagging:
  ```bash
  dotnet tool run islamu-release -- prepare --version "0.1.0" --dry-run
  ```
- Review the **Contract comparison** section. Match the displayed head and base to the intended commits. An initial release with an explicit base still compares selected targets. Disabled checks and checks without a baseline are not evidence of compatibility.
- Cut and push an **offline SSH-signed annotated tag** with your dedicated release key:
  ```bash
  git -c gpg.format=ssh -c user.signingKey=~/.ssh/islamu_release_ed25519 \
    tag -s v0.1.0 "$(git rev-parse HEAD^{commit})" -m "Release v0.1.0"
  git push origin v0.1.0
  ```

#### Step 2: Automated GitHub Actions Release Pipeline (6 Jobs in Consumer `release.yml`)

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
2. build             (ONLY repo-specific job — Event vs Configurator vs other repos)
   • Builds OCI containers via reusable `_container-build.yml` (digest-only + Buildx SBOM + Trivy CVE scan)
   • AND/OR builds native binaries, `nFPM` Linux packages, WASM bundles, `.nupkg` (versioned by `MinVer`)
  │
  ▼
3. prepare-and-seal  (Composite: actions/prepare-and-seal)
   • Restores `islamu-release` and SHA-256-verifies external tools (`git-cliff`, `oasdiff`, `nFPM`, `Syft`)
   • Runs `Syft` CycloneDX SBOMs (`*.cdx.json`) for binary packages & `build-package-manifest` (`release-packages.v1.json`)
   • Runs configured contract differs (`oasdiff`, `.env.example`, EF migrations, JSON Schemas, Definition Store)
   • Synthesizes `cliff.toml` from repo's `scope-registry.yaml` and runs offline `git-cliff --no-exec`
     → generates zero-PII 3-persona `release-notes.md` WITH the real post-build image digests & package hashes embedded
   • Runs two-tier single-read `seal-artifacts` → `release-artifact-manifest.v1.json` + deterministic `SHA256SUMS`
  │
  ▼
4. sign-and-attest   (Composite: actions/sign-and-attest — runs INSIDE caller repo's job!)
   • `cosign sign-blob --yes --bundle SHA256SUMS.sigstore.json` + immediate `cosign verify-blob` self-check
   • `cosign sign` on every OCI image `@sha256:...` digest
   • `actions/attest` v4: emits SLSA Build provenance for all binaries/manifests/images + CycloneDX SBOM attestations
   • Because it is a Composite Action (ADR-003), Sigstore Fulcio binds the identity strictly to:
     https://github.com/islamu-ngo/<Event|Configurator>/.github/workflows/release.yml@refs/tags/vX.Y.Z
  │
  ▼
5. publish-release   (Composite: actions/publish-release)
   • Creates/resumes a DRAFT GitHub Release, checks `.tag_name`/`.prerelease`/asset inventory
   • Uploads all sealed assets, binaries, SBOMs, manifests, `SHA256SUMS`, and `SHA256SUMS.sigstore.json`
   • Performs round-trip SHA-256 verification of uploaded bytes against `SHA256SUMS`
   • Atomically flips `draft: false` once (locking tag & assets under GitHub Immutable Releases)
   • Publishes the 3-persona release notes live on the GitHub Release page + Job Step Summary
  │
  ▼
6. append-contributors (Composite: actions/append-contributors, best-effort `continue-on-error: true`)
   • Appends email-free GitHub handle credits (Model 2) to the mutable release body without touching sealed assets
```

See [Actions & Reusable Workflows](actions-and-workflows.md) and [ADR-003](../internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md) for full permission boundaries and Fulcio OIDC details.

**Release Engineering self-publication:** In addition to the generic consumer flow, the repository publishes its tool to NuGet before GitHub promotion. A registry conflict cannot confirm which build NuGet accepted. Only a confirmed original push and matching seal and bundle evidence allow a GitHub-only retry. Package search availability is a separate post-release check. For uncertain results, [stop and reconcile read-only](../internal/RELEASE_RUNBOOK.md#if-publication-stops).

#### Step 3: Post-Release Offline Countersigning & Tracked Changelog Sync (2-Minute Local Step → PR)

The **GitHub Release page already has the full 3-persona release notes and Cosign/SLSA proofs** immediately after job 5. To also enable **air-gapped offline verification** and update the repository's tracked `docs/public/changelog/README.md` (see [Verification & Trust](verification-and-trust.md#step-4-air-gapped-offline-verification-sha256sumssig) and [Release Runbook](../internal/RELEASE_RUNBOOK.md#5-post-release-verification-offline-countersigning--changelog-sync)):

1. Download the entire published asset set into `docs/internal/releases/<version>/`, including packages and SBOMs. Verify `SHA256SUMS` online with `cosign verify-blob`, check each listed file and verify provenance before countersigning.
2. Countersign offline with your private SSH key under that repository's unique hierarchical namespace:
   ```bash
   ssh-keygen -Y sign -f ~/.ssh/islamu_release_ed25519 \
     -n "islamu.<repo>.release-checksums" \
     "docs/internal/releases/<version>/SHA256SUMS"
   ```
3. Run `dotnet tool run islamu-release -- sync-public-changelog` — this verifies `SHA256SUMS.sig` offline and deterministically updates `docs/public/changelog/README.md` and `publication-manifest.v1.json`.
4. Stage the complete archive and both ledger files. Run `islamu-release sync-public-changelog --check` in a fresh checkout of those bytes. Resolve any missing or changed member before merging the archive and changelog PR.

---

## 3. How Each ISLAMU Repository Differs (Same Platform, Repo-Specific Config)

Because `ISLAMU.Release` and the shared Actions hardcode **zero** consumer specifics, every repository plugs in only its own `eng/release/release.config.yaml` and `build` job (see [Configuration Reference](configuration-reference.md)):

| Dimension | **ISLAMU Event** | **ISLAMU Configurator** | **Future Repos (`Event-Control-Plane`, `iLoveIbadah_API`, `islamu.ngo`, `SecretKit`, docs/skills)** |
|---|---|---|---|
| **How CLI is installed** | `.config/dotnet-tools.json` (`ISLAMU.Release` from NuGet.org) | `.config/dotnet-tools.json` (`ISLAMU.Release` from NuGet.org) | `.config/dotnet-tools.json` for `.NET` repos; verified standalone single-file binary for non-`.NET` repos |
| **SSH Checksum Namespace** | `islamu.event.release-checksums` | `islamu.configurator.release-checksums` | `islamu.<repo-slug>.release-checksums` (one operator key, zero cross-repo replay) |
| **Repo-specific `build` job** | Calls `_container-build.yml` for 4 OCI images (`api`, `blazor`, `standalone`, `migration`) | `dotnet publish` (7 CLI RIDs, 4 Terminal RIDs, Desktop `linux-x64` + `nFPM` `.pkg.tar.zst`/`.deb`/`.rpm`, Browser WASM `.tar.gz`) + calls `_container-build.yml` for `browser` OCI image | Only what that repo ships: `_container-build.yml` for APIs/web, `dotnet pack` + `NuGet/login` for libraries, or static tarballs |
| **Enabled Contract Differs** | `oasdiff` (OpenAPI 3.0/3.1), `configuration` (`.env.example` + schemas), `ef-migrations` | `json-schemas` (5 Configurator schemas), `definition-store` (`store/`) | Any subset declared in `contracts.differs` (or `[]`) |
| **Sealed Manifests** | `release-images.v1.json` + `release-artifact-manifest.v1.json` + `SHA256SUMS` | `release-images.v1.json` + `release-packages.v1.json` (incl. `Syft` CycloneDX SBOMs) + `release-artifact-manifest.v1.json` + `SHA256SUMS` | Automatically emits only the manifests matching declared deliverables |
| **Fulcio OIDC Signing Identity** | `.../islamu-ngo/Event/.github/workflows/release.yml@refs/tags/vX.Y.Z` | `.../islamu-ngo/Configurator/.github/workflows/release.yml@refs/tags/vX.Y.Z` | `.../islamu-ngo/<REPO>/.github/workflows/release.yml@refs/tags/vX.Y.Z` |

---

## 4. How Platform Upgrades Roll Out Across All ISLAMU Repositories

Whenever you improve `ISLAMU.Release`, upgrade `git-cliff` / `oasdiff` / `nFPM` / `Syft`, or harden a Composite Action in `islamu-ngo/Release-Engineering` (see [Release Policy](../internal/RELEASE_POLICY.md)):

1. Fix it **once** in `islamu-ngo/Release-Engineering` and cut a signed tag (e.g., `v0.2.0`).
2. `Release-Engineering` dogfoods itself — publishing `ISLAMU.Release 0.2.0` to NuGet.org (via keyless OIDC `NuGet/login`) and standalone single-file binaries to GitHub Releases.
3. **Dependabot** (`github-actions` + `nuget` ecosystems) automatically opens small bump PRs in `Event`, `Configurator`, and every other ISLAMU repository updating `.config/dotnet-tools.json` and the 40-char Action commit SHAs (`# v0.1.0` → `# v0.2.0`).
4. Each consumer repository's CI validates the bump PR, you merge, and the entire organization stays cryptographically pinned with zero copy-paste and zero silent `@main` drift.

> **Unsigned Preview / Nightly Builds:** If an ISLAMU repository ever chooses to publish automated nightly or preview builds on pushes to `main`/`develop`, those builds deliberately remain **unsigned dev/preview artifacts** (CI build artifacts or `:dev` container tags) — never pretending to be human-authorized signed releases — so the split-trust guarantee for adopters stays intact.

---

## Related Guides

- [Getting Started](getting-started.md) — Step-by-step consumer repository onboarding.
- [Configuration Reference](configuration-reference.md) — Complete `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and `nfpm.yaml` schemas.
- [Actions & Reusable Workflows](actions-and-workflows.md) — Detailed inputs, outputs, permissions, and container registry configuration.
- [Verification & Trust Guide](verification-and-trust.md) — Online Cosign/SLSA and offline air-gapped `SHA256SUMS.sig` verification commands.
