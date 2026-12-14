# Third-Party Notices

ISLAMU-authored source code, Composite Actions, workflows, and technical documentation in **`islamu-ngo/Release-Engineering`** are licensed under the **[MIT License](LICENSE)**.

This repository also includes or invokes third-party community texts, brand assets, libraries, and standalone open-source binaries that retain their own respective licenses. Including or pinning a third-party tool or asset does not relicense it under MIT.

---

## 1. Repository-Included Third-Party & Non-MIT Assets

| Path | Material | Copyright / Steward | License | Notes |
|---|---|---|---|---|
| [`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md) | Contributor Covenant 3.0 | Organization for Ethical Source | **CC BY-SA 4.0** | Adapted with ISLAMU reporting contact (`contact@openislamu.org`); full upstream attribution preserved in file. |
| [`assets/images/adopters/ISLAMU/`](assets/images/adopters/ISLAMU/LICENSE.md) | Draft ISLAMU Logo (`islamu-logo-text-only-v2.png`, `islamu-logo-text-only-v2.svg`) | Copyright © 2026 Amir Akrari | **CC BY 4.0** | No trademark rights granted; see [`assets/images/adopters/ISLAMU/LICENSE.md`](assets/images/adopters/ISLAMU/LICENSE.md). |

---

## 2. Adopted External OSS Toolchain (Pinned by SHA-256 at Runtime / CI)

These standalone permissively licensed tools are not vendored in Git source; they are fetched by SHA-256 digest (`toolchain.lock.json`) or pinned in CI workflows. All licenses are permissive and compatible with MIT distribution.

| Tool | Upstream Repository | License | Purpose |
|---|---|---|---|
| **git-cliff** (`2.14.2`) | https://github.com/orhun/git-cliff | MIT OR Apache-2.0 | Offline changelog generation, SemVer bump cross-check, Tera templates |
| **oasdiff** | https://github.com/oasdiff/oasdiff | Apache-2.0 | OpenAPI 3.0 & 3.1 contract diffing and breaking-change detection |
| **nFPM** | https://github.com/goreleaser/nfpm | MIT | Zero-dependency Linux native packaging (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk`) |
| **Syft** | https://github.com/anchore/syft | Apache-2.0 | Offline CycloneDX / SPDX SBOM generation for binary/directory artifacts |
| **Trivy** | https://github.com/aquasecurity/trivy | Apache-2.0 | OCI container image and SBOM CVE vulnerability scanning |
| **Cosign** | https://github.com/sigstore/cosign | Apache-2.0 | Keyless OIDC blob and container signing & verification |
| **actionlint** | https://github.com/rhysd/actionlint | MIT | Static GitHub Actions workflow validation |
| **zizmor** | https://github.com/zizmorcore/zizmor | MIT | Static security analysis for GitHub Actions workflows and Composite Actions |
| **OpenSSH** | https://www.openssh.com/ | BSD / OpenSSH | Offline Ed25519 & FIDO2 Git tag and `SHA256SUMS.sig` signing/verification |

---

## 3. Managed `.NET` Packages (Central Package Management)

Managed `.NET` NuGet dependencies are pinned centrally in [`Directory.Packages.props`](Directory.Packages.props) and locked per project via `packages.lock.json`:

| Package | License | Usage |
|---|---|---|
| **MinVer** (`8.0.0`) | Apache-2.0 | Build-time (`PrivateAssets="all"`) Git-tag semantic versioning |
| **YamlDotNet** (`18.1.0`) | MIT | Policy, scope registry, release config, and fragment YAML parsing |
| **TUnit** / **TUnit.Core** (`1.63.0`) | MIT | Automated test framework (`Microsoft.Testing.Platform`) |
| **Verify.TUnit** (`31.28.0`) | MIT | Snapshot verification for rendered release notes and manifests |
| **SonarAnalyzer.CSharp** (`10.31.0.145097`) | LGPL-3.0-only (build-time static analyzer only, never redistributed) | Compile-time static code analysis (`PrivateAssets="all"`) |

> **Policy Note:** Build-time-only static analyzers (`PrivateAssets="all"`) are never bundled into published CLI binaries or NuGet packages. Every redistributed runtime dependency must be permissively licensed (MIT, Apache-2.0, BSD, or ISC). See [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md).
