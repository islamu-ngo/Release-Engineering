# Configuration Reference

Every consumer repository declares its release surface in **`eng/release/release.config.yaml`**, its commit governance in **`eng/release/policy/`**, and its offline operator trust root in **`eng/release/trust/`**. No product-specific constants live inside `ISLAMU.Release`.

---

## 1. `eng/release/release.config.yaml`

Top-level declarative manifest describing how `ISLAMU.Release` prepares, diffs, seals, and verifies releases for a single repository.

### Schema Overview

| Key | Required | Description |
|---|---|---|
| `schemaVersion` | Yes | Currently `"1"`. |
| `product.name` | Yes | Human-readable product name used in release note headings (e.g., `"ISLAMU Event"`). |
| `product.slug` | Yes | Lowercase repository slug used in manifest IDs and validation (e.g., `"event"`, `"configurator"`). |
| `product.repository` | Yes | Canonical `owner/repo` identifier (e.g., `"islamu-ngo/Event"`). |
| `trust.allowedSignersPath` | Yes | Path to the OpenSSH `allowed-signers` file (default: `"eng/release/trust/allowed-signers"`). |
| `trust.checksumNamespace` | Yes | Domain-separated OpenSSH blob-signing namespace in hierarchical dot format: `islamu.<repo>.release-checksums`. |
| `changelog.publicPath` | Yes | Path to the entries-only public changelog ledger (default: `"docs/public/changelog/README.md"`). |
| `changelog.archiveRoot` | Yes | Path for immutable per-version sealed release archives (default: `"docs/internal/releases"`). |
| `changelog.cliffConfigPath` | No | Optional custom `cliff.toml` override; defaults to the built-in 3-persona template bundled in `ISLAMU.Release`. |
| `artifacts.images` | No | List of OCI container image definitions sealed into `release-images.v1.json`. Leave `[]` for non-container repos. |
| `artifacts.packages` | No | List of binary archive, WASM bundle, Linux native package (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk`), or NuGet package patterns sealed into `release-packages.v1.json`. |
| `artifacts.sbom.binaryTool` | No | `"syft"` (default when `packages` is non-empty) or `"none"`. Generates CycloneDX JSON SBOMs offline for binary directories/archives. |
| `differs` | No | Ordered list of enabled contract differs: `openapi` (delegated to pinned `oasdiff`), `env-example`, `json-schemas`, `ef-migrations`, `definition-store`. |
| `fragments.directory` | No | Optional path for high-impact release fragments (`CHG-*.yaml`) when manual upgrade/migration commentary is needed. |

---

### Example A: Container-First Multi-Service Platform (`ISLAMU Event`)

```yaml
schemaVersion: "1"

product:
  name: "ISLAMU Event"
  slug: "event"
  repository: "islamu-ngo/Event"

trust:
  allowedSignersPath: "eng/release/trust/allowed-signers"
  checksumNamespace: "islamu.event.release-checksums"

changelog:
  publicPath: "docs/public/changelog/README.md"
  archiveRoot: "docs/internal/releases"

artifacts:
  images:
    - id: "api"
      nameSuffix: "islamu-event-api"
      dockerfile: "src/Explore.API/Dockerfile"
      platforms: ["linux/amd64", "linux/arm64"]
    - id: "blazor"
      nameSuffix: "islamu-event-blazor"
      dockerfile: "src/Explore.Blazor/Dockerfile"
      platforms: ["linux/amd64", "linux/arm64"]
    - id: "standalone"
      nameSuffix: "islamu-event-standalone"
      dockerfile: "src/Event.Standalone/Dockerfile"
      platforms: ["linux/amd64", "linux/arm64"]
    - id: "migration"
      nameSuffix: "islamu-event-migration"
      dockerfile: "src/Explore.MigrationRunner/Dockerfile"
      platforms: ["linux/amd64", "linux/arm64"]
  packages: []

differs:
  - kind: "openapi"
    tool: "oasdiff"
    currentSpec: "artifacts/openapi/current.json"
    baselineArchiveFile: "openapi-baseline.json"
  - kind: "env-example"
    path: ".env.example"
  - kind: "ef-migrations"
    root: "src"
```

---

### Example B: Multi-Target Binary, Desktop, Linux Package & Browser Utility (`ISLAMU Configurator`)

```yaml
schemaVersion: "1"

product:
  name: "ISLAMU Configurator"
  slug: "configurator"
  repository: "islamu-ngo/Configurator"

trust:
  allowedSignersPath: "eng/release/trust/allowed-signers"
  checksumNamespace: "islamu.configurator.release-checksums"

changelog:
  publicPath: "docs/public/changelog/README.md"
  archiveRoot: "docs/internal/releases"

artifacts:
  images:
    - id: "browser"
      nameSuffix: "islamu-configurator-browser"
      dockerfile: "src/Configurator.Browser/Dockerfile"
      platforms: ["linux/amd64", "linux/arm64"]
  packages:
    - id: "cli"
      glob: "dist/islamu-configurator-cli-*.{tar.gz,zip}"
      kind: "archive"
    - id: "terminal"
      glob: "dist/islamu-configurator-terminal-*.{tar.gz,zip}"
      kind: "archive"
    - id: "desktop"
      glob: "dist/islamu-configurator-desktop-*.{tar.gz,zip,pkg.tar.zst,deb,rpm}"
      kind: "native-package"
    - id: "browser-wasm"
      glob: "dist/islamu-configurator-browser-wasm-*.tar.gz"
      kind: "static-bundle"
  sbom:
    binaryTool: "syft"
    format: "cyclonedx-json"

differs:
  - kind: "json-schemas"
    directory: "schemas"
  - kind: "definition-store"
    directory: "store"
```

---

## 2. `eng/release/policy/scope-registry.yaml`

Controls which Conventional Commit scopes are accepted by `.githooks/commit-msg` and how `git-cliff` routes entries across User, Operator, and Developer release note sections:

```yaml
schemaVersion: "1"
publicScopes:
  - cli
  - desktop
  - browser
  - self-hosting
  - security
engineeringScopes:
  - ci
  - dependencies
  - architecture
  - documentation
  - release
  - testing
  - build
```

- Commits with a scope outside both lists fail `preflight-commit` immediately.
- `publicScopes` surface in Operator and User notes; `engineeringScopes` surface in Developer notes.

---

## 3. `eng/release/policy/release-policy.yaml`

Governs SemVer enforcement, embargo checks, and optional high-impact fragment rules:

```yaml
schemaVersion: "1"
tagPrefix: "v"
requireSignedAnnotatedTags: true
forbidEmailAddressesInNotes: true
embargo:
  forbidKeywords: ["EMBARGOED", "DO-NOT-PUBLISH"]
fragments:
  mode: "optional-high-impact" # Commits drive routine notes; CHG-*.yaml used only for breaking upgrades or security advisories
```

---

## 4. Linux Native Packaging via `nFPM` (`eng/packaging/nfpm.yaml`)

For repositories shipping Linux native binaries (such as `ISLAMU Configurator` Desktop or CLI), define one declarative `nfpm.yaml` instead of maintaining distro-specific `PKGBUILD` or `dpkg-deb` shell scripts. Running `nFPM` on standard `ubuntu-24.04` runners outputs Arch Linux `.pkg.tar.zst`, Debian/Ubuntu `.deb`, Fedora `.rpm`, and Alpine `.apk` packages deterministically:

```yaml
name: "islamu-configurator"
arch: "${NFPM_ARCH}"
platform: "linux"
version: "${RELEASE_VERSION}"
maintainer: "ISLAMU <contact@openislamu.org>"
description: "Offline-first software configuration assistant"
homepage: "https://github.com/islamu-ngo/Configurator"
license: "MIT"
contents:
  - src: "./publish/linux-x64/islamu-configurator-desktop"
    dst: "/usr/bin/islamu-configurator-desktop"
    file_info:
      mode: 0755
```

Every emitted package is automatically hashed into `release-packages.v1.json`, scanned for SBOM metadata with `Syft`, sealed in `SHA256SUMS`, signed with Cosign, and attested with `actions/attest`.
