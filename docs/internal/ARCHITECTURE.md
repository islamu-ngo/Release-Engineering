# Platform Architecture

**ISLAMU Release Engineering** is an **open-source (MIT), three-layer internal release platform for ISLAMU (`islamu-ngo/*`)** that eliminates cross-repository release tooling duplication across ISLAMU projects while preserving strict cryptographic isolation and full public transparency for adopters verifying ISLAMU releases.

> **Scope Invariant:** Every module, differ, Action, and artifact format exists solely to serve `islamu-ngo/*` repositories. We do not design for external organizations, non-GitHub CI providers, or speculative capabilities outside ISLAMU's roadmap.

---

## 1. The Three-Layer Model

```text
+-----------------------------------------------------------------------------+
| LAYER 3: Consumer Repositories (Event, Configurator, SecretKit, ...)        |
|  - .config/dotnet-tools.json  (pins islamu.release version)                 |
|  - .githooks/commit-msg       (3-line local preflight hook)                 |
|  - eng/release/release.config.yaml + policy/*.yaml + trust/allowed-signers  |
|  - .github/workflows/release.yml (~120-180 lines; owns ONLY product build)  |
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
| LAYER 1: Lean Governance CLI (ISLAMU.Release / `islamu-release`, ~4-5k LOC) |
|  - Verified Binary Store (`toolchain.lock.json` SHA-256 verification)       |
|  - Commit, Scope, Embargo & Optional Fragment Policy Engine                 |
|  - Repo-Specific Contract Differs (.env.example, JSON Schema, EF, Store)    |
|  - Single-Read TOCTOU-Free Artifact Sealer & Manifest Emitter               |
|  - Offline Tag, OpenSSH Namespace Signature & Changelog Verifiers           |
+------------------------------------+----------------------------------------+
                                     | delegates heavy lifting via SHA-256 pins
                                     v
+-----------------------------------------------------------------------------+
| ADOPTED PERMISSIVE OSS TOOLCHAIN (MIT / Apache-2.0)                         |
|  git-cliff (2.14.2) | oasdiff | nFPM | MinVer (8.0.0) | Syft | Trivy        |
|  cosign | actions/attest | actionlint | zizmor | OpenSSH                    |
+-----------------------------------------------------------------------------+
```

---

## 2. Layer 1: Lean `ISLAMU.Release` CLI Design

Extracting Event's hardened release code while delegating commodity parsing/packaging to mature OSS binaries reduces custom C# from ~15,378 LOC down to a focused **~4,000–5,000 LOC** core divided into six clean modules under `src/ISLAMU.Release/`:

1. **`Configuration/`**: Strongly typed loader and validator for `eng/release/release.config.yaml`, `release-policy.yaml`, and `scope-registry.yaml`. Enforces strict schema validation, `\z`-anchored regex checks for slugs/namespaces (`^islamu\.[a-z0-9-]+\.release-checksums\z`), and path-traversal rejection.
2. **`Toolchain/`**: Offline-verifiable binary resolver backed by `toolchain.lock.json`. Verifies exact SHA-256 hashes of `git-cliff`, `oasdiff`, `nfpm`, and `syft` before execution and blocks untrusted binaries or mutable URLs.
3. **`Policy/`**: Conventional Commit parser (`preflight-commit`), scope classification (`publicScopes` vs. `engineeringScopes`), embargo keyword scanner, optional high-impact `CHG-*.yaml` fragment reader, and allowlisted zero-PII JSON context projector for `git-cliff --no-exec`.
4. **`Differs/`**:
   - **`OpenApiContractDiffer`**: Thin adapter invoking pinned `oasdiff diff --format json` (native OpenAPI 3.0/3.1 + JSON Schema 2020-12) and mapping breaking/additive classifications into normalized contract-diff records.
   - **`.NET` & Repo-Specific Differs**: Focused differs for `.env.example` keys, JSON Schema files (`schemas/`), EF Core migration ledgers, and Configurator Definition Store catalogs — surfaces where no universal standalone OSS binary exists.
5. **`Sealing/`**: Single-read `TOCTOU`-free file hasher and deterministic canonical JSON emitter producing:
   - `SHA256SUMS` (sorted lexicographically by normalized POSIX relative path, LF endings)
   - `release-artifact-manifest.v1.json` (top-level release descriptor binding version, tag object, commit SHA, and all emitted manifests)
   - `release-images.v1.json` (present when `artifacts.images` is non-empty: immutable `@sha256:...` digests and exact registry URLs per image)
   - `release-packages.v1.json` (present when `artifacts.packages` is non-empty: platform/RID, package kind, SHA-256 digest, byte size, and paired CycloneDX SBOM digest per archive/installer/WASM bundle)
6. **`Trust/`**: Offline OpenSSH verifiers (`verify-release-tag` validating annotated tag objects + `allowed-signers` under `git`, `SshBlobSignatureVerifier` validating `SHA256SUMS.sig` under `trust.checksumNamespace`) and `sync-public-changelog --check` verifying bounded `<!-- BEGIN GENERATED RELEASES -->` updates offline.

### Dual Distribution Strategy

Every release of `islamu-ngo/Release-Engineering` distributes `ISLAMU.Release` in two complementary forms:

- **NuGet.org `.NET` Tool (`ISLAMU.Release`, command `islamu-release`):** Published via **NuGet Trusted Publishing (OIDC)** using `NuGet/login` (zero stored NuGet API keys). Chosen over GitHub Packages because NuGet.org allows **anonymous `dotnet tool restore`** for every developer and CI runner without requiring a personal access token.
- **Self-Contained Single-File Binaries on GitHub Releases:** Built for `linux-x64`, `linux-arm64`, `osx-arm64`, and `win-x64`, sealed in `SHA256SUMS`, signed with Cosign, and attested via `actions/attest` so any future non-`.NET` ISLAMU repository (such as documentation or web repos) can execute `islamu-release` with zero `.NET` SDK installed.

---

## 3. Layer 2: Composite Actions & Reusable Workflows

### Composite Actions (`actions/*`)
1. `actions/preflight-tag` — Tag object & SSH signature check + non-clobber existing-release guard.
2. `actions/prepare-and-seal` — Restores `islamu-release`, runs enabled differs, renders 3-persona notes via `git-cliff --no-exec`, runs `Syft` SBOMs for binary artifacts, and emits sealed manifests + `SHA256SUMS`.
3. `actions/sign-and-attest` — Executes `cosign sign-blob` / `cosign verify-blob`, optional OCI digest `cosign sign`, and `actions/attest` SLSA provenance directly inside the caller's job.
4. `actions/publish-release` — Draft create/resume, `.tag_name`/`.prerelease`/asset-identity verification, round-trip byte check against `SHA256SUMS`, atomic publish, and Step Summary generation.
5. `actions/append-contributors` — Model 2 email-free mutable contributor credit updater.

### Reusable Workflows (`.github/workflows/*`)
1. `_container-build.yml` — Multi-arch Buildx build, digest-only publishing to GHCR (default) + optional variable-driven secondary mirror (`CONTAINER_REGISTRY` / `CONTAINER_REGISTRY_USER` / `CONTAINER_REGISTRY_PASSWORD`), Buildx SBOM, and `Trivy` CVE scan gate.
2. `_workflow-security.yml` — `actionlint`, `zizmor`, 40-char Action SHA-pin audit, and Dockerfile `@sha256:` base-image audit.

---

## 4. Delivery Roadmap (Waves 1–4)

1. **Wave 1 (Core CLI Extraction & Dogfooding):** Implement lean `src/ISLAMU.Release/` (~4–5k LOC), `tests/ISLAMU.Release.Tests/` (`TUnit` + adversarial + real-binary parity tests), `toolchain.lock.json`, and self-CI.
2. **Wave 2 (Shared Actions, Workflows & `v0.1.0` Self-Release):** Implement the 5 Composite Actions and 2 reusable workflows, pass `actionlint` + `zizmor`, configure NuGet Trusted Publishing, and cut `v0.1.0` via self-dogfooding.
3. **Wave 3 (`ISLAMU Configurator` Migration):** Delete Configurator's ~28.8k LOC legacy pre-PR1 release theater, retire stale `CHG-*.yaml` backlog, adopt `ISLAMU.Release`, `MinVer`, `nFPM`, `Syft`, and a thin ~160-line `release.yml`.
4. **Wave 4 (`ISLAMU Event` Cutover & Org Rollout):** Migrate `ISLAMU Event` from its in-repo `eng/release/ISLAMU.ReleaseEngineering` to `.config/dotnet-tools.json` + SHA-pinned Actions, then onboard remaining ISLAMU repos (`SecretKit`, `Control-Plane`, `PaaSKit`, etc.).
