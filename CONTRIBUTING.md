# Contributing to ISLAMU Release Engineering

We're glad you are interested in contributing to **ISLAMU Release Engineering** (`islamu-ngo/Release-Engineering`)!

There are many ways to help:
- Answer questions and share release-engineering ideas in [GitHub Discussions](https://github.com/islamu-ngo/Release-Engineering/discussions) or [Discord](https://discord.gg/wrkY824Yv5)
- Report reproducible bugs in `ISLAMU.Release` (`islamu-release`), Composite Actions, or reusable workflows
- Submit focused pull requests for CLI capabilities, contract differs, workflow security hardening, or tests
- Improve public consumer onboarding guides and offline/online verification runbooks

> [!NOTE]
> **ISLAMU-Internal Open-Source Scope:**
> This repository is public and **MIT-licensed** so adopters and security auditors can inspect and verify every step of ISLAMU's release supply chain (and fork freely under MIT). However, **it is strictly internal tooling built for ISLAMU (`islamu-ngo/*`) repositories.** We will not expand scope to support arbitrary external CI providers, external organization workflows, or features outside what ISLAMU's own projects require.

ISLAMU Release Engineering is built and maintained by **Amir Akrari** on personal free time and funds, with **ISLAMU (ASBL en formation)** (a Belgian non-profit association in formation) being established as the operational and legal steward. Contributions are welcome — and **security discipline and alignment matter more than volume**.

> [!IMPORTANT]
> Because this repository sits in the trusted supply chain of every ISLAMU project, these guidelines are intentionally strict. Clear cryptographic boundaries, SHA-pinning discipline, and clean-room IP hygiene protect every downstream adopter.

---

## Table of Contents

- [Code of Conduct](#code-of-conduct)
- [Security Vulnerabilities & Disclosure](#security-vulnerabilities--disclosure)
- [High-Level Expectations](#high-level-expectations)
- [State of the Project](#state-of-the-project)
- [What Makes a Strong Contribution](#what-makes-a-strong-contribution)
  - [Security & Architecture Compliance](#security--architecture-compliance)
  - [Atomic Changes](#atomic-changes)
- [Discussion Is Required for Larger Changes](#discussion-is-required-for-larger-changes)
  - [How to Propose an Enhancement](#how-to-propose-an-enhancement)
- [Maintainer Bandwidth & Expectations](#maintainer-bandwidth--expectations)
- [AI Contribution Policy](#ai-contribution-policy)
- [Contributor Legal Status & Licensing](#contributor-legal-status--licensing)
  - [Clean-Room & IP Protection](#clean-room--ip-protection)
- [Ways to Contribute](#ways-to-contribute)
  - [1. Support Contributions](#1-support-contributions)
  - [2. Bug Report Contributions](#2-bug-report-contributions)
  - [3. Documentation Contributions](#3-documentation-contributions)
  - [4. Code & Workflow Contributions](#4-code--workflow-contributions)
- [Required Verification Before Submitting](#required-verification-before-submitting)
- [Submitting a Pull Request](#submitting-a-pull-request)
- [Development Guides & Resources](#development-guides--resources)

---

## Code of Conduct

This project and everyone participating in it is governed by the [Contributor Covenant 3.0 Code of Conduct](CODE_OF_CONDUCT.md). By participating, you are expected to uphold this code.

Please report unacceptable behavior to [contact@openislamu.org](mailto:contact@openislamu.org). All reports are investigated promptly, fairly, and with strict confidentiality.

---

## Security Vulnerabilities & Disclosure

> [!CAUTION]
> **Never report security vulnerabilities, workflow script-injection flaws, signature bypasses, or supply-chain weaknesses in public GitHub issues, discussions, or PRs.**

Follow our [Security Policy](SECURITY.md):
1. Submit a private report via [GitHub Security Advisories](https://github.com/islamu-ngo/Release-Engineering/security/advisories/new) or email **[security@openislamu.org](mailto:security@openislamu.org)**.
2. Include the affected commit SHA, Action/workflow path, or CLI command, plus complete reproduction steps.
3. Allow the maintainer time to coordinate fixes and downstream SHA-pin updates before public disclosure.

---

## High-Level Expectations

- **Strict ISLAMU-Internal Scope:** Every feature, contract differ, Action, and packaging format must directly serve an active or planned `islamu-ngo/*` repository (`Release-Engineering`, `Event`, `Configurator`, `SecretKit`, `Control-Plane`, `PaaSKit`, etc.). We intentionally decline unbounded generic features, alternative CI-provider backends (GitLab CI, CircleCI, Jenkins), and external-org customization requests — external teams are welcome to fork under MIT.
- **Clear Architectural Separation:** Layer 1 (`ISLAMU.Release` CLI) owns offline governance, sealing, verification, and repo-specific differs; Layer 2 (Composite Actions & Reusable Workflows) owns CI orchestration and OIDC identity isolation; Layer 3 lives in each ISLAMU consumer repo as thin declarative config.
- **Build vs. Buy Discipline:** Do not re-implement capabilities already solved cleanly by adopted permissively licensed binaries (`git-cliff`, `oasdiff`, `nFPM`, `MinVer`, `Syft`, `Trivy`, `cosign`, `actionlint`, `zizmor`).
- **Centralized Ownership & Finite Review Bandwidth:** Single primary maintainer; quality, security, and maintainability always take precedence over feature volume.

---

## State of the Project

ISLAMU Release Engineering is in **pre-1.0 greenfield development** on the **`main`** branch.

- Breaking changes that simplify schemas, CLI contracts, or Composite Action inputs are preferred over compatibility shims during pre-1.0 development.
- Small bug fixes and documentation corrections may be submitted directly as pull requests targeting `main`.
- New CLI commands, manifest schema changes, Composite Action contract changes, or new third-party tool dependencies require prior discussion.

---

## What Makes a Strong Contribution

### Security & Architecture Compliance

All contributions must uphold the invariants in [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md) and [`docs/internal/SECURITY_MODEL.md`](docs/internal/SECURITY_MODEL.md):

- **Offline-First Core:** Local release preparation, contract diffing, manifest sealing, signature verification, and changelog sync must never require GitHub API calls or network access once binaries are cached.
- **Per-Repo OIDC Isolation:** Signing and attestation steps must run in Composite Actions inside the caller's job — never collapsed into a cross-repo reusable workflow that obscures Fulcio `job_workflow_ref`.
- **Cryptographic Pinning Everywhere:** Full 40-character commit SHAs for all GitHub Actions and reusable workflows; SHA-256 digests for all container base images and external binaries (`toolchain.lock.json`).
- **Zero Untrusted Shell Interpolation:** Every GitHub Actions `run:` block receives inputs strictly via `env:` and double-quoted POSIX Bash expansions, audited clean by `actionlint` and `zizmor`.
- **Zero Product Hardcoding:** No consumer repository names, image lists, namespaces, or repository-specific scopes hardcoded inside `ISLAMU.Release` or shared Actions.
- **Adversarial Invariant Tests:** Security-critical sealing, verification, regex validation, and publishing logic requires red-first `TUnit` invariant-breaker tests with independent expected literals.

### Atomic Changes

**One pull request = one logical change.**

When fixing a bug or adding a targeted feature, do not reformat unrelated files, refactor untouched subsystems, or bundle unrelated workflow bumps.

---

## Discussion Is Required for Larger Changes

Discuss before opening a pull request for:
- New CLI subcommands or breaking changes to `release.config.yaml` / `release-images.v1.json` / `release-packages.v1.json`
- New Composite Actions, reusable workflows, or permission expansions (`id-token`, `contents`, `packages`, `attestations`)
- Adding, removing, or replacing an adopted OSS binary in `toolchain.lock.json`
- Structural refactors touching multiple layers

Discussion happens in:
- **GitHub Discussions:** https://github.com/islamu-ngo/Release-Engineering/discussions
- **Discord:** https://discord.gg/wrkY824Yv5

### How to Propose an Enhancement

Structure enhancement proposals in GitHub Discussions with:
1. **Concrete ISLAMU Need:** Which specific `islamu-ngo/*` repository (`Event`, `Configurator`, `SecretKit`, `Control-Plane`, `PaaSKit`, etc.) requires this capability, and what concrete problem does it solve?
2. **Build vs. Buy Evaluation:** Does a mature MIT/Apache-2.0 single-binary tool already solve this cleanly?
3. **Security & Trust Impact:** How does this interact with offline verification, OIDC identity isolation, SHA pinning, and zero-PII guarantees?
4. **Proposed Contract:** Exact config keys, Action inputs/outputs, or manifest fields.

---

## Maintainer Bandwidth & Expectations

- ISLAMU Release Engineering is maintained by a single maintainer on personal time.
- Unsolicited major rewrites, unverified AI code dumps, or speculative third-party dependency additions will be closed without review.
- Focused, well-tested, security-hardened contributions aligned with the roadmap are warmly welcomed.

---

## AI Contribution Policy

AI-assisted contributions are **permitted and welcomed**, provided they follow strict standards:

1. **Mandatory Disclosure:** Disclose AI tool usage in the pull request template (tools used and scope).
2. **Human Understanding & Ownership:** You are responsible for every line submitted — including every shell quoting detail, regex anchor, permission scope, and test assertion.
3. **Human-Authored Summary:** Write the PR "Changes" section in your own words.
4. **Automated Spam Closure:** Unreviewed automated submissions disconnected from repository invariants will be closed.

AI coding agents contributing to this repository must follow [`AGENTS.md`](AGENTS.md) and [`AI_REVIEW.md`](AI_REVIEW.md).

---

## Contributor Legal Status & Licensing

ISLAMU-authored material in this repository is distributed under the **[MIT License](LICENSE)**. Contributors retain copyright in their contributions and submit them under the project's MIT license (inbound = outbound).

Unlike ISLAMU Event (`AGPL-3.0-or-later` + CLA), `islamu-ngo/Release-Engineering` is MIT-licensed and does **not** use an AGPLv3 CLA bot. Third-party assets and community texts (such as `CODE_OF_CONDUCT.md` under `CC BY-SA 4.0` and draft ISLAMU logos under `CC BY 4.0`) retain their respective licenses; see [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).

### Clean-Room & IP Protection

Never copy third-party proprietary, copyleft-incompatible, or unverified source code, snippets, schemas, scripts, tests, or assets into this repository. Every runtime dependency or adopted external binary must use a permissive license (MIT, Apache-2.0, BSD, ISC) compatible with MIT distribution. See [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md).

---

## Ways to Contribute

### 1. Support Contributions
- Search [GitHub Discussions](https://github.com/islamu-ngo/Release-Engineering/discussions) and the [Documentation Hub](docs/README.md) before opening a new question.
- Share sanitized logs, CLI versions, Action SHAs, and OS/runner details.

### 2. Bug Report Contributions
Use the [Bug Report form](.github/ISSUE_TEMPLATE/01_BUG_REPORT.yaml) for reproducible issues on `main` that are **not** security vulnerabilities. Redact all secrets, tokens, private keys, and PII.

### 3. Documentation Contributions
Follow the Dual-Documentation Parity Protocol in [`docs/README.md`](docs/README.md) and [`docs/internal/DOCUMENTATION_ARCHITECTURE.md`](docs/internal/DOCUMENTATION_ARCHITECTURE.md):
- Any change to CLI commands, `release.config.yaml`, Composite Action inputs/outputs, or verification steps must update both `docs/public/` (adopter/consumer guide) and `docs/internal/` (engineering specification) in the same PR.

### 4. Code & Workflow Contributions

All commits and PR titles must follow **Conventional Commits**:

```text
type(scope): description
```

**Types:** `feat`, `fix`, `perf`, `revert`, `docs` (visible) and `test`, `refactor`, `style`, `build`, `ci`, `chore` (internal). Use `build(dependencies)` for dependency updates.

**Approved Scopes:**
- *Public platform scopes:* `cli`, `differs`, `manifests`, `trust`, `actions`, `workflows`, `security`
- *Engineering scopes:* `ci`, `dependencies`, `architecture`, `documentation`, `release`, `testing`, `build`

Nonbreaking internal types and engineering scopes are omitted automatically. Breaking commits require both `!` and a nonempty `BREAKING CHANGE:` footer and are never skipped. For an explicit omission use both `Changelog: skip` and `Changelog-Reason: <reason>`. A visible commit may link one versioned fragment with `Change-Id: CHG-YYYY-NNNN`.

**Examples:**
- `feat(cli): add release-packages.v1.json manifest sealer`
- `fix(actions): verify draft asset digest parity before publish`
- `ci(workflows): pin syft binary digest in toolchain lockfile`
- `docs(trust): clarify offline SHA256SUMS.sig verification namespace`

---

## Required Verification Before Submitting

Target the affected projects and surfaces individually; never run parallel builds/tests under constrained execution:

```bash
export TMPDIR="$HOME/.cache/agent-tmp" ISLAMU_EXECUTION_PROFILE=constrained \
  DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5

# Build affected project in Release
dotnet build <Project.csproj> --configuration Release -m:1 -nr:false --verbosity quiet

# Run affected TUnit test project
dotnet test --project <TestProject.csproj> --configuration Release --no-build --verbosity quiet

# Lint workflows and Composite Actions (whenever .github/ or actions/ change)
actionlint
zizmor .github/workflows actions
```

Pure documentation PRs verify links, formatting, and whitespace (`git diff --check`) without needing a product build.

---

## Submitting a Pull Request

1. Branch from and target **`main`**.
2. Complete every required section in [`.github/PULL_REQUEST_TEMPLATE.md`](.github/PULL_REQUEST_TEMPLATE.md).
3. Run the self-review checklist in [`AI_REVIEW.md`](AI_REVIEW.md).
4. Record exact verification commands run and their outcomes honestly.

---

## Development Guides & Resources

- **Code of Conduct:** [`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md)
- **Security Policy:** [`SECURITY.md`](SECURITY.md)
- **MIT License:** [`LICENSE`](LICENSE)
- **Third-Party Notices:** [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md)
- **Documentation Hub:** [`docs/README.md`](docs/README.md)
- **Developer Guide:** [`docs/internal/DEVELOPER_GUIDE.md`](docs/internal/DEVELOPER_GUIDE.md)
- **Quick Reference (Invariants):** [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md)
- **Architecture:** [`docs/internal/ARCHITECTURE.md`](docs/internal/ARCHITECTURE.md)
- **Security Model:** [`docs/internal/SECURITY_MODEL.md`](docs/internal/SECURITY_MODEL.md)
- **Testing Strategy:** [`docs/internal/TESTING.md`](docs/internal/TESTING.md)
- **IP & Clean-Room Governance:** [`docs/internal/IP_GOVERNANCE.md`](docs/internal/IP_GOVERNANCE.md)
- **Project Map:** [`PROJECTS.md`](PROJECTS.md)
