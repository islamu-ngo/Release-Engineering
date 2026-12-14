# Internal Engineering Documentation Index

Master sitemap of all internal technical specifications for **`islamu-ngo/Release-Engineering`**. For consumer repository onboarding and adopter verification guides, see [`docs/public/README.md`](../public/README.md).

---

## Core Architecture & Security

| Document | Scope & Purpose |
|---|---|
| [`QUICK_REFERENCE.md`](QUICK_REFERENCE.md) | Non-negotiable supply-chain, architecture, build, testing, and style invariants. |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Three-layer shared release platform design, lean `ISLAMU.Release` CLI boundaries, manifest schemas, and OSS binary seams. |
| [`SECURITY_MODEL.md`](SECURITY_MODEL.md) | Threat model, split-trust cryptography, per-repo Fulcio OIDC SAN isolation, hierarchical OpenSSH namespaces, `TOCTOU`-free sealing, and workflow hardening. |
| [`adr/README.md`](adr/README.md) | Architecture Decision Records (`ADR-001` through `ADR-003`). |

## Developer Workflow & Verification

| Document | Scope & Purpose |
|---|---|
| [`DEVELOPER_GUIDE.md`](DEVELOPER_GUIDE.md) | 5-minute mental model, repository layout, local constrained build/test loop, and self-dogfooding. |
| [`TESTING.md`](TESTING.md) | TUnit conventions, 3-ring verification model, adversarial invariant-breaker tests, real-binary parity, and `actionlint`/`zizmor` auditing. |
| [`GOVERNANCE.md`](GOVERNANCE.md) | Coding conventions, PR sizing, branching (`main`), conventional commits, and change review rules. |
| [`DOCUMENTATION_ARCHITECTURE.md`](DOCUMENTATION_ARCHITECTURE.md) | Dual-track documentation rules and Public ↔ Internal Twin Parity Matrix. |
| [`IP_GOVERNANCE.md`](IP_GOVERNANCE.md) | MIT outbound licensing boundary, permissive dependency policy, third-party asset notices, and clean-room rules. |

## Self-Release Operations

| Document | Scope & Purpose |
|---|---|
| [`RELEASE_POLICY.md`](RELEASE_POLICY.md) | SemVer policy, compatibility expectations, pre-1.0 posture, and multi-repo rollout cadence. |
| [`RELEASE_RUNBOOK.md`](RELEASE_RUNBOOK.md) | Step-by-step operator runbook for tagging, NuGet Trusted Publishing, self-dogfooding, offline `SHA256SUMS.sig` signing, and consumer Dependabot rollout. |
| [`RELEASE_CHECKLIST.md`](RELEASE_CHECKLIST.md) | Pre-tag and post-tag verification gate checklist for cutting a `Release-Engineering` release. |

## Root Anchors

- [`AGENTS.md`](../../AGENTS.md) — Contribution constitution for AI agents and contributors.
- [`AI_REVIEW.md`](../../AI_REVIEW.md) — Pre-PR self-review checklist.
- [`PROJECTS.md`](../../PROJECTS.md) — Project layout and per-surface verification commands.
- [`CONTRIBUTING.md`](../../CONTRIBUTING.md) — Public contributor workflow and standards.
- [`SECURITY.md`](../../SECURITY.md) — Vulnerability disclosure and supply-chain invariants.
- [`THIRD-PARTY-NOTICES.md`](../../THIRD-PARTY-NOTICES.md) — Third-party asset, OSS binary, and managed dependency notices.
