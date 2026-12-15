<a name="readme-top"></a>

<div align="center">

<img src="assets/images/adopters/ISLAMU/islamu-logo-text-only-v2.png" alt="ISLAMU logo" width="200" />

# ISLAMU Release Engineering

Shared, cryptographically verifiable, offline-first release engineering platform built as **internal open-source infrastructure for all ISLAMU (`islamu-ngo/*`) repositories**.

ISLAMU Release Engineering powers release automation, contract diffing, multi-audience release notes, artifact sealing, keyless OIDC attestation, and offline SSH trust verification across ISLAMU Event, ISLAMU Configurator, and the wider ISLAMU ecosystem.

> 🏛️ **Scope — Open-Source for Trust, Strictly ISLAMU-Internal:** This repository is public and **MIT-licensed** so self-hosters, adopters, and security auditors can inspect every line of ISLAMU's release supply chain (and fork freely under MIT). However, **it is designed, scoped, and maintained exclusively for ISLAMU's own repositories** — we do not build general-purpose CI adapters or unbounded features outside what ISLAMU projects actually need.

> 🚧 **Pre-release:** The CLI, five Composite Actions and two reusable workflows are implemented. No official release has been published yet. See the [operator runbook](docs/internal/RELEASE_RUNBOOK.md) for the rehearsal and hosted prerequisites.

[![GitHub License][github-license-shield]][github-license-link]
[![GitHub Repo Stars][github-stars-shield]][github-stars-link]
[![GitHub Last Commit][github-last-commit-shield]][github-last-commit-link]
[![Contributors][github-contributors-shield]][github-contributors-link]
[![Discussions][github-discussions-shield]][github-discussions-link]
[![Discord][discord-shield]][discord-link]
[![Documentation][docs-shield]][docs-hub-link]
[![Donate via Stripe][stripe-shield]][stripe-donation-link]

[**Documentation Hub**](docs/README.md) · [**Consumer Quick Start**](docs/public/getting-started.md) · [**Configuration Reference**](docs/public/configuration-reference.md) · [**Verification & Trust**](docs/public/verification-and-trust.md) · [**Developer Guide**](#-documentation-public-guides-vs-internal-specifications) · [**Sponsor**](#-sponsors)

</div>

## About ISLAMU Release Engineering

The CLI ships as one tool containing the host, application, infrastructure and core assemblies. CI checks the [standalone dependency manifest](eng/release/standalone-dependencies.json), publishes a separate rooted trim probe and runs the normal executable on each supported native target. See the [verification guide](docs/internal/TESTING.md) for what each check proves.

**ISLAMU Release Engineering** is an **open-source (MIT), three-layer internal release platform for ISLAMU (`islamu-ngo/*`)** designed so every ISLAMU repository — whether a multi-container `.NET` platform (`ISLAMU Event`), a cross-platform native CLI/TUI/Desktop/WASM utility (`ISLAMU Configurator`), a NuGet library (`SecretKit`), or a future ISLAMU documentation/web repository — ships with **identical cryptographic rigor** and **zero copy-pasted release code**.

Instead of duplicating tens of thousands of lines of custom C# and GitHub Actions YAML into every ISLAMU repository, this repository owns the release engine once and exposes clean, SHA-pinned building blocks that ISLAMU repositories adopt in under an hour. Keeping this internal tooling public ensures complete transparency for anyone verifying ISLAMU software releases.

### Explicit Scope Boundary

- **In Scope:** Capabilities directly required to build, diff, seal, sign, attest, verify, and publish repositories under `islamu-ngo/*`.
- **Out of Scope:** Multi-CI-provider abstractions (GitLab CI, CircleCI, Jenkins), external-organization support SLAs, or speculative features not needed by an ISLAMU repository. External teams are welcome to inspect or fork under the [MIT License](LICENSE), without expectation of upstream support.

## ✨ Who It Serves

### Repository Maintainers & Release Operators

- **🔐 Split-Trust Release Authority:** Human maintainers authorize every release offline with a dedicated Ed25519 or hardware-backed FIDO2 SSH key (`git tag -s` and `SHA256SUMS.sig`), while CI handles ephemeral keyless Sigstore Cosign signing and GitHub SLSA provenance — **zero long-lived signing secrets in CI**.
- **🧩 One Release Engine, Any Artifact Shape:** Supports OCI multi-arch container images (`release-images.v1.json`), native desktop/CLI/WASM binary archives and Linux native packages (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk` via `release-packages.v1.json`), and NuGet packages from one declarative `eng/release/release.config.yaml`.
- **📰 Three-Persona Release Notes from Clean History:** Generates Operator, User, and Developer release views plus a chronological `docs/public/changelog/README.md` directly from Conventional Commits via verified offline **`git-cliff`**, with optional `CHG-*.yaml` fragments reserved strictly for high-impact upgrades.
- **🔍 Automated Contract-Drift Detection:** Detects OpenAPI 3.0/3.1 breaking changes via **`oasdiff`**, plus `.NET`/repo-specific diffs for `.env.example`, JSON Schemas, EF Core migration ledgers, and Configurator definition stores.
- **🛡️ Hardened, Idempotent Publishing:** Non-clobber existing-release guards, single-read `TOCTOU`-free SHA-256 sealing, draft-asset identity & round-trip byte verification, and safe retry semantics built once and shared everywhere.

### Self-Hosters & Downstream Adopters

- **✅ Verifiable Offline and Online:** Verify any ISLAMU release online using keyless **`cosign verify-blob`** + **`gh attestation verify`** with exact per-repository OIDC identities, or completely offline in air-gapped environments using the repository's enrolled OpenSSH `allowed-signers` trust root and domain-separated `islamu.<repo>.release-checksums` signatures.
- **📦 Complete Supply-Chain Transparency:** Every container image and binary archive ships with deterministic `SHA256SUMS`, CycloneDX/SPDX SBOMs (Buildx + **`Syft`**), vulnerability scan gates (**`Trivy`**), and SLSA provenance attestations.
- **🌐 Zero Vendor Lock-In:** Local release preparation, contract diffing, manifest sealing, changelog sync, and signature verification all work **100% offline** with no GitHub API dependency, and container publishing defaults to GHCR with optional variable-driven mirroring to Docker Hub or private registries.

### Security Auditors & ISLAMU Contributors

- **🔍 Radical Supply-Chain Transparency:** Every build step, signing action, manifest schema, and trust rule governing ISLAMU releases is 100% public, SHA-pinned, and independently auditable.
- **⚡ Under-One-Hour ISLAMU Repo Onboarding:** New `islamu-ngo/*` repositories adopt the full platform with 5 small configuration files (`.config/dotnet-tools.json`, a 3-line `.githooks/commit-msg`, `eng/release/release.config.yaml`, policy/trust files, and a ~120–180-line `.github/workflows/release.yml`).
- **🔄 Fix Once, Roll Out Safely Across ISLAMU:** Upgrades to `ISLAMU.Release`, Composite Actions, or pinned OSS tools (`git-cliff`, `oasdiff`, `nFPM`, `Syft`) roll out across all ISLAMU repositories via reviewed Dependabot PRs — never unpinned `@main` drift.
- **🆓 Permissive MIT License:** Built exclusively on permissively licensed (MIT / Apache-2.0) off-the-shelf tools and clean-room C# / POSIX Bash so both AGPLv3 (`ISLAMU Event`) and MIT (`ISLAMU Configurator`, `SecretKit`) ISLAMU repositories consume it without licensing friction.

---

## 🏛️ Three-Layer Platform Architecture

ISLAMU Release Engineering separates shared machinery from repository-specific build steps across three clean layers:

| Layer | Owner | What Lives Here |
|---|---|---|
| **Layer 1: `ISLAMU.Release` CLI (`islamu-release`)** | `islamu-ngo/Release-Engineering` | Lean `.NET 10` governance CLI (~4,000–5,000 LOC) published to **NuGet.org** via **NuGet Trusted Publishing (OIDC)** and as self-contained single-file binaries on GitHub Releases. Owns SHA-256 verified binary resolution (`toolchain.lock.json`), commit/policy/embargo checks, `.NET`/repo-specific contract differs, deterministic artifact sealing, tag/signature verification, and offline changelog sync. |
| **Layer 2: SHA-Pinned Composite Actions & Reusable Workflows** | `islamu-ngo/Release-Engineering` | Five **Composite Actions** (`actions/preflight-tag`, `actions/prepare-and-seal`, `actions/sign-and-attest`, `actions/publish-release`, `actions/append-contributors`) that run inside the caller repo's own job — preserving exact per-repository Sigstore Fulcio OIDC identities — plus two **Reusable Workflows** (`_container-build.yml` and `_workflow-security.yml`). |
| **Layer 3: Thin Consumer Repo Config** | Each ISLAMU repository (`Event`, `Configurator`, etc.) | `.config/dotnet-tools.json`, 3-line `.githooks/commit-msg`, declarative `eng/release/release.config.yaml`, `eng/release/policy/{release-policy,scope-registry}.yaml`, `eng/release/trust/allowed-signers`, and a thin `.github/workflows/release.yml` (~120–180 lines) containing only that product's own build steps. |

See [`docs/internal/ARCHITECTURE.md`](docs/internal/ARCHITECTURE.md) and [`ADR-001`](docs/internal/adr/ADR-001-three-layer-shared-release-platform.md) for the complete technical architecture.

---

## 🧰 Adopted Open-Source Toolchain (Build vs. Buy)

Rather than maintaining tens of thousands of lines of custom parsers and packagers, ISLAMU Release Engineering adopts battle-tested, permissively licensed single-binary OSS tools — all cryptographically pinned by SHA-256 — and keeps custom C# strictly focused on ISLAMU governance and sealing:

| Capability | Adopted Tool | License | Role |
|---|---|---|---|
| **Changelog & 3-Persona Rendering** | [**`git-cliff`**](https://git-cliff.org/) (`2.14.2`) | MIT / Apache-2.0 | Offline git history traversal, SemVer bump cross-check, Tera templates, Model 2 email-free contributors. |
| **OpenAPI 3.0 / 3.1 Diffing** | [**`oasdiff`**](https://github.com/oasdiff/oasdiff) | Apache-2.0 | Native OpenAPI 3.1 + JSON Schema 2020-12 breaking-change detection (`--format json`). |
| **Linux Native Packaging** | [**`nFPM`**](https://nfpm.goreleaser.com/) | MIT | Builds Arch `.pkg.tar.zst`, Debian/Ubuntu `.deb`, Fedora `.rpm`, and Alpine `.apk` natively on `ubuntu-24.04` runners. |
| **`.NET` Tag Versioning** | [**`MinVer`**](https://github.com/adamralph/minver) | Apache-2.0 | Zero-config MSBuild versioning directly from signed `v*` Git tags. |
| **Binary / Directory SBOMs** | [**`Syft`**](https://github.com/anchore/syft) | Apache-2.0 | Offline CycloneDX / SPDX SBOM generation for CLI, TUI, Desktop, WASM, and library archives. |
| **Vulnerability Scanning** | [**`Trivy`**](https://trivy.dev/) | Apache-2.0 | OCI container image and SBOM CVE gating. |
| **Keyless Signing & Provenance** | [**`cosign`**](https://github.com/sigstore/cosign) & **`actions/attest`** | Apache-2.0 / MIT | Ephemeral OIDC keyless signing and GitHub SLSA Build Level 3 attestations. |
| **Workflow Security Linting** | [**`actionlint`**](https://github.com/rhysd/actionlint) & [**`zizmor`**](https://github.com/zizmorcore/zizmor) | MIT | Static GitHub Actions validation, script-injection detection, and SHA-pin enforcement. |

See [`ADR-002: Build-vs-Buy OSS Tooling Stack`](docs/internal/adr/ADR-002-build-vs-buy-oss-tooling-stack.md) for why these tools were selected and why alternatives such as GoReleaser OSS, Cocogitto, `release-please`, and `GitVersion` were intentionally skipped.

---

## 🛡️ Security & Cryptographic Guarantees

Security fails closed across every release boundary:

- **🔐 Offline Human Signing Root:** Dedicated Ed25519 or hardware-backed FIDO2 SSH key (`eng/release/trust/allowed-signers`) with hierarchical per-repo namespaces (`islamu.<repo>.release-checksums`).
- **🪪 Per-Repo Fulcio OIDC Isolation:** Signing executes in Composite Actions inside the caller's job so every repository's Sigstore certificate binds directly to `https://github.com/islamu-ngo/<REPO>/.github/workflows/release.yml@refs/tags/v<version>` — see [`ADR-003`](docs/internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md).
- **🔒 Zero Long-Lived CI Secrets:** Keyless Cosign OIDC, GitHub `GITHUB_TOKEN`, and NuGet Trusted Publishing (`NuGet/login`) eliminate static signing keys and API tokens.
- **📦 Single-Read Sealing & Round-Trip Verification:** `TOCTOU`-free single-pass SHA-256 hashing, verified binary downloads (`toolchain.lock.json`), and non-clobber draft verification before release publication.
- **🙈 Zero-PII Release Context:** Strict allowlisted JSON projection guarantees contributor emails, internal tokens, and embargoed security drafts never enter published release notes.

See [`docs/internal/SECURITY_MODEL.md`](docs/internal/SECURITY_MODEL.md) and [`docs/public/verification-and-trust.md`](docs/public/verification-and-trust.md) for full details.

---

## 🚀 Quick Start

### For ISLAMU Repositories (Adopting ISLAMU Release Engineering)

Once `v0.1.0` is published, onboard an `islamu-ngo/*` repository in five small steps:

1. Pin `islamu.release` in `.config/dotnet-tools.json` (or use the SHA-256-verified standalone binary for non-`.NET` ISLAMU repositories).
2. Add the 3-line `.githooks/commit-msg` hook calling `dotnet tool run islamu-release -- preflight-commit "$1"`.
3. Create `eng/release/release.config.yaml`, `eng/release/policy/{release-policy,scope-registry}.yaml`, and `eng/release/trust/allowed-signers`.
4. Add a thin `.github/workflows/release.yml` (~120–180 lines) calling the SHA-pinned Composite Actions and your repo's own build job.
5. Configure `.github/dependabot.yml` so new `Release-Engineering` releases open automated SHA-pin and tool-version bump PRs.

Follow the step-by-step **[Consumer Quick Start Guide](docs/public/getting-started.md)** and **[Configuration Reference](docs/public/configuration-reference.md)**.

### For Developers & Contributors

```bash
git clone https://github.com/islamu-ngo/Release-Engineering.git
cd Release-Engineering
```

Build and test one project at a time under the constrained local profile:

```bash
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5
mkdir -p "$TMPDIR"
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
src/Release.Cli/bin/Release/net10.0/Release.Cli ensure-tools --print-paths
dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build
for suite in tests/Actions/*.sh; do bash "$suite" || exit 1; done
dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- rehearse 0.1.0
```

### Contributor Onboarding Path

1. Review our [Contribution Guidelines](CONTRIBUTING.md) and [Developer Guide](docs/internal/DEVELOPER_GUIDE.md).
2. Check the authoritative [Quick Reference (Invariants)](docs/internal/QUICK_REFERENCE.md), [Architecture](docs/internal/ARCHITECTURE.md), and [Security Model](docs/internal/SECURITY_MODEL.md).
3. Review the [Testing Strategy](docs/internal/TESTING.md) and [Governance Standards](docs/internal/GOVERNANCE.md).
4. AI-assisted coding agents must strictly follow [`AGENTS.md`](AGENTS.md) and [`AI_REVIEW.md`](AI_REVIEW.md).

---

## 🤝 Contributing

There are many ways you can contribute to ISLAMU Release Engineering:

**Non-Technical:**
- 🐛 [Report bugs][github-issues-link]
- 💡 [Suggest improvements needed by ISLAMU repositories][github-discussions-link]
- 📖 [Improve release verification and onboarding guides](docs/public/README.md)

**Technical:**
- 💻 Build and harden `ISLAMU.Release` (`islamu-release`) commands and contract differs
- 🧪 Author adversarial invariant-breaker tests (`TUnit`) for sealing, signature verification, and publishing
- 🔒 Audit Composite Actions and reusable workflows with `actionlint` and `zizmor`
- 📦 Strengthen artifact sealing and packaging support required by `islamu-ngo/*` repositories

---

## 📚 Documentation: Public Guides vs. Internal Specifications

ISLAMU Release Engineering maintains a deliberate separation between **Public Adopter & Consumer Documentation** (`docs/public/`) and **Internal Engineering Specifications** (`docs/internal/`):

### 🌐 1. Public Consumer & Adopter Documentation (`docs/public/`)

* **[Public Documentation Overview](docs/public/README.md)** — Entry point for repository maintainers and self-hosters.
* **[End-to-End Release Lifecycle](docs/public/release-lifecycle.md)** — How ISLAMU repositories use `ISLAMU.Release` day-to-day vs. signed tag releases, the 6-job pipeline, and Dependabot fleet upgrades.
* **[Getting Started (ISLAMU Repo Onboarding)](docs/public/getting-started.md)** — Onboard an `islamu-ngo/*` repository in under an hour.
* **[Configuration Reference](docs/public/configuration-reference.md)** — Complete `release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and `nfpm.yaml` reference with side-by-side Event & Configurator examples.
* **[Composite Actions & Reusable Workflows](docs/public/actions-and-workflows.md)** — Inputs, outputs, permissions, SHA pinning, and variable-driven container registry configuration.
* **[Verification & Trust Guide](docs/public/verification-and-trust.md)** — Online Cosign/SLSA verification and air-gapped offline OpenSSH `SHA256SUMS.sig` verification.
* **[Changelog](docs/public/changelog/README.md)** — Entries-only chronological release ledger.

---

### 🛠️ 2. Internal Engineering Specifications (`docs/internal/`)

For contributors, security reviewers, and AI coding agents, use the authoritative in-repository specifications in [`docs/internal/`](docs/internal/index.md):

| Engineering Concern | Authoritative In-Repository Markdown File | What You Will Learn |
|---|---|---|
| **Developer Mental Model** | [`docs/internal/DEVELOPER_GUIDE.md`](docs/internal/DEVELOPER_GUIDE.md) | 5-minute onboarding, repository layout, local loop, and self-dogfooding. |
| **Global Project Invariants** | [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md) | Non-negotiable supply-chain, build, style, and verification constraints. |
| **Platform Architecture** | [`docs/internal/ARCHITECTURE.md`](docs/internal/ARCHITECTURE.md) | 3-layer design, CLI module seams, manifest schemas, and OSS tool contracts. |
| **Security & Threat Model** | [`docs/internal/SECURITY_MODEL.md`](docs/internal/SECURITY_MODEL.md) | OIDC Fulcio SAN isolation, offline SSH namespaces, TOCTOU sealing, and workflow hardening. |
| **Testing Strategy** | [`docs/internal/TESTING.md`](docs/internal/TESTING.md) | TUnit conventions, adversarial invariant-breaker suites, real-binary parity, and workflow linting. |
| **Release Policy & Runbook** | [`docs/internal/RELEASE_POLICY.md`](docs/internal/RELEASE_POLICY.md), [`RELEASE_RUNBOOK.md`](docs/internal/RELEASE_RUNBOOK.md), [`RELEASE_CHECKLIST.md`](docs/internal/RELEASE_CHECKLIST.md) | Self-release procedure, NuGet Trusted Publishing, signing rotation, and consumer rollout. |
| **Governance & Conventions** | [`docs/internal/GOVERNANCE.md`](docs/internal/GOVERNANCE.md) & [`DOCUMENTATION_ARCHITECTURE.md`](docs/internal/DOCUMENTATION_ARCHITECTURE.md) | Coding conventions, dual-track documentation parity, and review standards. |
| **IP & Clean-Room Policy** | [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md) | MIT outbound compatibility, dependency license policy, and clean-room rules. |
| **Architecture Decisions** | [`docs/internal/adr/README.md`](docs/internal/adr/README.md) | Formal ADRs recording 3-layer architecture, OSS Build-vs-Buy, and OIDC identity isolation. |
| **AI Agent Contract** | [`AGENTS.md`](AGENTS.md) & [`AI_REVIEW.md`](AI_REVIEW.md) | Contribution constitution, prohibitions, and pre-PR self-review checklist. |
| **Full Internal Specs Index** | [`docs/internal/index.md`](docs/internal/index.md) | Master sitemap of all internal technical specifications. |

---

## 🏗️ Technology Stack

| Layer | Technology |
|---|---|
| CLI Runtime | .NET 10 (`global.json` pinned to `10.0.404`), `System.Text.Json`, `YamlDotNet`, `MinVer` |
| CI Orchestration | GitHub Composite Actions, GitHub Reusable Workflows, POSIX Bash |
| Changelog & Diffing | `git-cliff` (`2.14.2`), `oasdiff` |
| Packaging & SBOMs | Docker Buildx, `nFPM`, `Syft`, `Trivy` |
| Signing & Trust | OpenSSH Ed25519 / FIDO2 (`ssh-keygen -Y`), Sigstore `cosign`, GitHub `actions/attest`, NuGet Trusted Publishing |
| Workflow Security | `actionlint`, `zizmor`, `gitleaks` |
| Tests | TUnit (`Microsoft.Testing.Platform`), `Verify.TUnit` |

## Community

Join the ISLAMU community on [Discord][discord-link] and our [GitHub Discussions][github-discussions-link]. We follow a [Code of Conduct][code-of-conduct] in all our community channels.

Feel free to ask questions, report bugs, participate in discussions, share ideas, request features, or showcase your self-hosted release pipelines. We would love to hear from you.

> Give us a Star ⭐️

## 🛡️ Security Disclosure

If you discover a security vulnerability in ISLAMU Release Engineering, please report it responsibly instead of opening a public issue. We take all legitimate reports seriously and will investigate them promptly. See the [Security Policy][security-policy] for full details.

To disclose security issues privately, use [GitHub Security Advisories][security-advisories-link] or email us at [security@openislamu.org][security-email].

## Contributors

### Core Maintainer

| Amir Akrari |
| :---: |
| <img src="https://github.com/amirakrari.png" width="200px" alt="Amir Akrari" /> |
| <a href="https://github.com/amirakrari"><img src="https://api.iconify.design/devicon:github.svg" width="25px" alt="GitHub"></a> <a href="https://bsky.app/profile/amirakrari.dev"><img src="https://api.iconify.design/simple-icons:bluesky.svg" width="25px" alt="Bluesky"></a> |

I am deeply grateful to all contributors who help strengthen ISLAMU's open-source supply chain.

[![Contributors Image][contributors-image]][contributors-link]

## 💖 Sponsors

Support ISLAMU's ongoing open-source development, infrastructure, and mission by becoming a financial sponsor.

* **Monthly Support:** [👉 Support Monthly via Stripe][stripe-monthly-link]

* **One-Time Contribution:** [👉 Donate Once via Stripe][stripe-oneoff-link]

> 💼 To discuss corporate sponsorship, custom invoicing, or enterprise partnerships, email us at [contact@openislamu.org][contact-email].

## ISLAMU Solutions

- [ISLAMU Event][event-repo-link]: Self-hostable Event Discovery & Management Platform.
- [ISLAMU Configurator][configurator-repo-link]: Universal, Offline-first Software Configuration Assistant.
- [ISLAMU Release Engineering][github-repo-link]: Shared Cryptographic Release Automation & Supply-Chain Platform.
- [I-VSD][ivsd-repo-link]: Islamic Value Sensitive Design: A Framework for Provider-Mediated Software Solutions.
- [SecretKit][secretkit-repo-link]: Unified Secret Management SDK for .NET.
- [ISLAMU Control Plane][control-plane-repo-link]: Open-source operator platform and fleet orchestrator for the ISLAMU self-hosted software family (in development).
- [ISLAMU PaaSKit][paaskit-repo-link]: PaaS adapter library for ISLAMU Control Plane (in development).

## 🙏 Acknowledgement

ISLAMU Release Engineering builds on the shoulders of outstanding permissively licensed open-source projects:

- [git-cliff][git-cliff-link]: Highly customizable changelog generator written in Rust.
- [oasdiff][oasdiff-link]: OpenAPI 3.0 & 3.1 diff and breaking-change detection tool.
- [nFPM][nfpm-link]: Simple, zero-dependency Linux packager for `.deb`, `.rpm`, `.apk`, and Arch `.pkg.tar.zst`.
- [MinVer][minver-link]: Minimalistic SemVer versioning for `.NET` directly from Git tags.
- [Anchore Syft][syft-link]: Fast, offline SBOM generator for containers and filesystems.
- [Aqua Trivy][trivy-link]: Comprehensive vulnerability and misconfiguration scanner.
- [Sigstore Cosign][cosign-link]: Keyless OIDC container and blob signing with transparency logs.
- [OpenSSH][openssh-link]: Ubiquitous, offline-verifiable Ed25519 and FIDO2 SSH signing.
- [actionlint][actionlint-link] & [zizmor][zizmor-link]: Static correctness and security auditing for GitHub Actions.
- [.NET][dotnet-link], [TUnit][tunit-link], & [YamlDotNet][yamldotnet-link]: Core CLI runtime, test runner, and policy parsing.

*A heartfelt thank you to every open-source author and maintainer whose work (direct or transitive) makes verifiable software delivery accessible to everyone.*

## 🌱 Sustainability

ISLAMU is built by one person — **Amir Akrari** — entirely on personal free time and personal funds.

**ISLAMU (ASBL en formation)** (Association Sans But Lucratif — a non-profit association in formation in Belgium) is being established as the operational and legal steward of all ISLAMU open-source projects and charitable activities. Once formally registered with legal personality, ISLAMU ASBL will assume full legal stewardship.

### How ISLAMU sustains itself

ISLAMU does not lock its open-source software behind proprietary SaaS paywalls. Instead, sustainability is built on:

- **Fundraising & Grants:** Crowdfunding campaigns, foundation grants, and public-interest funding for open-source digital infrastructure.
- **Sponsorships:** Ranked sponsorship tiers — sponsors receive recognition and visibility; every euro goes back into the non-profit.
- **Official Partnerships:** Organizations offering ISLAMU software as a hosted service can become **Official ISLAMU Partners**, vetted and promoted by ISLAMU rather than competed against.
- **Consultation & Support:** Professional consulting around ISLAMU software deployment, customization, and integration.

If you are a company or institution that wants to support this work, reach out at [contact@openislamu.org][contact-email] or start a conversation in our [Discord][discord-link].

## 📞 Contact

For any question or problem reporting, please open a [new issue][github-issues-link], start a thread in [GitHub Discussions][github-discussions-link], send an email to [contact@openislamu.org][contact-email], or join our [Discord Server][discord-link].

## Privacy Policy

You can find details [here][privacy-policy].

## 📄 License

ISLAMU-authored source code, workflows, Composite Actions, and technical documentation in this repository are licensed under the **[MIT License][license-link]**.

The MIT license applies only to material that ISLAMU owns or is authorized to license. Third-party tools, libraries, brand assets, and adopted community texts (such as the Contributor Covenant 3.0 Code of Conduct under `CC BY-SA 4.0` and the draft ISLAMU logo assets under `CC BY 4.0`) retain their respective licenses and attribution notices. See [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) and [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md) for the complete inventory and license boundaries.

<div align="right">

[![][back-to-top]][back-to-top-link]

</div>

<!-- LINK GROUP -->

[back-to-top]: https://img.shields.io/badge/-BACK_TO_TOP-151515?style=flat-square
[back-to-top-link]: #readme-top
[docs-hub-link]: docs/README.md
[code-of-conduct]: CODE_OF_CONDUCT.md
[security-policy]: SECURITY.md
[privacy-policy]: https://openislamu.org/privacy
[license-link]: LICENSE
[contact-email]: mailto:contact@openislamu.org
[security-email]: mailto:security@openislamu.org

[github-repo-link]: https://github.com/islamu-ngo/Release-Engineering
[github-issues-link]: https://github.com/islamu-ngo/Release-Engineering/issues/new/choose
[github-discussions-link]: https://github.com/islamu-ngo/Release-Engineering/discussions
[github-contributors-link]: https://github.com/islamu-ngo/Release-Engineering/graphs/contributors
[security-advisories-link]: https://github.com/islamu-ngo/Release-Engineering/security/advisories/new

[github-license-shield]: https://img.shields.io/github/license/islamu-ngo/Release-Engineering?color=594ae2&logo=github&style=flat-square
[github-license-link]: https://github.com/islamu-ngo/Release-Engineering/blob/main/LICENSE
[github-stars-shield]: https://img.shields.io/github/stars/islamu-ngo/Release-Engineering?color=594ae2&style=flat-square&logo=github
[github-stars-link]: https://github.com/islamu-ngo/Release-Engineering/stargazers
[github-last-commit-shield]: https://img.shields.io/github/last-commit/islamu-ngo/Release-Engineering?color=594ae2&style=flat-square&logo=github
[github-last-commit-link]: https://github.com/islamu-ngo/Release-Engineering
[github-contributors-shield]: https://img.shields.io/github/contributors/islamu-ngo/Release-Engineering?color=594ae2&style=flat-square&logo=github
[github-discussions-shield]: https://img.shields.io/github/discussions/islamu-ngo/Release-Engineering?color=594ae2&style=flat-square&logo=github
[discord-shield]: https://img.shields.io/discord/1357505436479131668?color=%237289da&label=Discord&logo=discord&logoColor=%237289da&style=flat-square
[discord-link]: https://discord.gg/wrkY824Yv5
[docs-shield]: https://img.shields.io/badge/Docs-Repository_Hub-3884FF?style=flat-square&logo=readthedocs&logoColor=white
[stripe-shield]: https://img.shields.io/badge/Donate-Stripe-635BFF?style=flat-square&logo=stripe&logoColor=white

[contributors-image]: https://contrib.rocks/image?repo=islamu-ngo/Release-Engineering
[contributors-link]: https://github.com/islamu-ngo/Release-Engineering/graphs/contributors

[stripe-monthly-link]: https://donate.stripe.com/bJeeVeesc9kIdpCbMPaR201
[stripe-oneoff-link]: https://donate.stripe.com/14A6oIesc0Oc2KYg35aR200
[stripe-donation-link]: https://donate.stripe.com/bJeeVeesc9kIdpCbMPaR201

[event-repo-link]: https://github.com/islamu-ngo/Event
[configurator-repo-link]: https://github.com/islamu-ngo/Configurator
[ivsd-repo-link]: https://github.com/islamu-ngo/Islamic-Value-Sensitive-Design
[secretkit-repo-link]: https://github.com/islamu-ngo/SecretKit
[control-plane-repo-link]: https://github.com/islamu-ngo/Control-Plane
[paaskit-repo-link]: https://github.com/islamu-ngo/PaaSKit

[git-cliff-link]: https://git-cliff.org/
[oasdiff-link]: https://github.com/oasdiff/oasdiff
[nfpm-link]: https://nfpm.goreleaser.com/
[minver-link]: https://github.com/adamralph/minver
[syft-link]: https://github.com/anchore/syft
[trivy-link]: https://trivy.dev/
[cosign-link]: https://github.com/sigstore/cosign
[openssh-link]: https://www.openssh.com/
[actionlint-link]: https://github.com/rhysd/actionlint
[zizmor-link]: https://github.com/zizmorcore/zizmor
[dotnet-link]: https://dotnet.microsoft.com/
[tunit-link]: https://tunit.dev/
[yamldotnet-link]: https://github.com/aaubry/YamlDotNet
