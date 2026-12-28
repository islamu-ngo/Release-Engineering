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

These standalone permissively licensed tools are not vendored in Git source; they are fetched by exact archive and executable SHA-256 digest (`eng/release/toolchain.lock.json` v2) or pinned in CI workflows. All licenses are permissive and compatible with MIT distribution.

| Tool | Pinned Version | Upstream Repository | License | Purpose |
|---|---|---|---|---|
| **git-cliff** | `2.14.2` | https://github.com/orhun/git-cliff | MIT OR Apache-2.0 | Offline changelog generation, SemVer bump cross-check, Tera templates (`--no-exec --offline`) |
| **oasdiff** | `1.44.0` | https://github.com/oasdiff/oasdiff | Apache-2.0 | OpenAPI 3.0 & 3.1 contract diffing and breaking-change detection (`changelog --format json`) |
| **nFPM** | `2.49.2` | https://github.com/goreleaser/nfpm | MIT | Zero-dependency Linux native packaging (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk`) |
| **Syft** | `1.57.2` | https://github.com/anchore/syft | Apache-2.0 | Offline CycloneDX / SPDX SBOM generation for binary/directory artifacts |
| **Trivy** | `0.77.0` | https://github.com/aquasecurity/trivy | Apache-2.0 | Linux amd64 and arm64 OCI vulnerability scan gate |
| **Cosign** | `3.1.6` | https://github.com/sigstore/cosign | Apache-2.0 | Keyless OIDC blob and container signing & verification |
| **actionlint** | `1.17.1` | https://github.com/kjanat/actionlint | MIT (Kaj Kowalski, rhysd) | Workflow validation including same-commit `$/` references |
| **zizmor** | `1.33.1` | https://github.com/zizmorcore/zizmor | MIT | Static security analysis for GitHub Actions workflows and Composite Actions |
| **OpenSSH** | System `>= 8.2` | https://www.openssh.com/ | BSD / OpenSSH | Offline Ed25519 & FIDO2 Git tag and `SHA256SUMS.sig` signing/verification |

---

## 3. Managed `.NET` Packages (Central Package Management)

Managed `.NET` NuGet dependencies are pinned centrally in [`Directory.Packages.props`](Directory.Packages.props) and locked per project via `packages.lock.json`:

| Package | Version | License | Usage |
|---|---|---|---|
| **System.CommandLine** | `2.0.0` | MIT | Strongly typed CLI command tree, argument parsing, and deterministic exit codes |
| **YamlDotNet** | `18.1.2` | MIT | Strict policy, scope registry, release config, fragment and build-time workflow YAML parsing |
| **MinVer** | `8.0.0` | Apache-2.0 | Build-time (`PrivateAssets="all"`) Git-tag semantic versioning |
| **AsmResolver.DotNet** | `6.1.0` | MIT | Compiled reference and artifact inspection (test project only, `PrivateAssets="all"`) |
| **AsmResolver.PE**, **AsmResolver.PE.File**, **AsmResolver** | `6.1.0` | MIT | Transitive test-only dependencies of AsmResolver.DotNet |
| **TUnit** / **TUnit.Core** | `1.63.0` | MIT | Automated test framework (`Microsoft.Testing.Platform`, test project only) |
| **Verify.TUnit** | `31.28.0` | MIT | Snapshot verification for rendered release notes and manifests (test project only) |
| **SonarAnalyzer.CSharp** | `10.31.0.145097` | LGPL-3.0-only (build-time static analyzer only, never redistributed) | Compile-time static code analysis (`PrivateAssets="all"`) |

The coverage extension and ILLink tooling also carry their own MIT-licensed `Mono.Cecil.dll` files. These are not direct project references or CLI runtime dependencies.

> **Policy Note:** Build-time-only static analyzers (`PrivateAssets="all"`) are never bundled into published CLI binaries or NuGet packages. Every redistributed runtime dependency must be permissively licensed (MIT, Apache-2.0, BSD, or ISC). See [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md).

## 4. CI-only GitHub Actions

These are invoked at the full commit IDs in [workflows](.github/workflows/) and [Composite Actions](actions/), not redistributed in `ISLAMU.Release`.

| Upstream | Version | License |
|---|---|---|
| `actions/checkout`, `actions/setup-dotnet` | `7.0.1`, `6.1.0` | MIT |
| `actions/upload-artifact`, `actions/download-artifact` | `7.0.2`, `8.0.2` | MIT |
| `actions/attest` | `4.2.2` | MIT |
| `sigstore/cosign-installer` | `4.1.4` | Apache-2.0 |
| `NuGet/login` | `1.2.0` | Apache-2.0 |
| `docker/setup-qemu-action`, `docker/setup-buildx-action`, `docker/login-action` | `4.4.0`, `4.4.1`, `4.8.0` | Apache-2.0 |
| `zizmorcore/zizmor-action` | `0.10.0-rc1` | MIT |
