# Documentation Hub

Welcome to the **ISLAMU Release Engineering** documentation hub. Following ISLAMU's dual-track documentation convention, documentation is separated cleanly into two audience-specific tracks:

```text
docs/
├── README.md               <-- You are here (The Documentation Router)
├── public/                 <-- Public Guides (For Consumer Repo Maintainers & Adopters Verifying Releases)
└── internal/               <-- Engineering Brain (For Core Contributors, Security Reviewers & AI Agents)
```

---

## 🧭 Choose Your Path

| I am a... | Goal | Go To |
|---|---|---|
| **Repository Maintainer** | Onboarding `Event`, `Configurator`, or another repository onto `ISLAMU.Release` and SHA-pinned Actions | 📖 **[End-to-End Release Lifecycle](public/release-lifecycle.md)**, **[Consumer Quick Start](public/getting-started.md)** & **[Configuration Reference](public/configuration-reference.md)** |
| **CI / Workflow Author** | Wiring `preflight-tag`, `prepare-and-seal`, `sign-and-attest`, `publish-release`, or `_container-build.yml` | ⚙️ **[Actions & Reusable Workflows](public/actions-and-workflows.md)** |
| **Self-Hoster / Adopter** | Verifying an ISLAMU release online (Cosign + SLSA) or air-gapped offline (`allowed-signers` + `SHA256SUMS.sig`) | 🔐 **[Verification & Trust Guide](public/verification-and-trust.md)** |
| **Core Contributor** | Building `ISLAMU.Release`, hardening Composite Actions, or writing `TUnit` invariant-breaker tests | 💻 **[Internal Developer Guide](internal/DEVELOPER_GUIDE.md)** & **[Architecture](internal/ARCHITECTURE.md)** |
| **Security Reviewer / AI Agent** | Auditing threat boundaries, OIDC identity isolation, or contribution invariants | 🤖 **[`AGENTS.md`](../AGENTS.md)**, **[Security Model](internal/SECURITY_MODEL.md)** & **[Internal Index](internal/index.md)** |

---

## 1. Public Documentation (`docs/public/`)

Curated for downstream repository maintainers, release operators, and adopters verifying ISLAMU software. Plain Markdown, actionable examples, and zero internal C# implementation noise.

- **[Public Documentation Overview](public/README.md)**: Guided map of all consumer and adopter guides.
- **[End-to-End Release Lifecycle](public/release-lifecycle.md)**: How `islamu-ngo/*` repositories use `ISLAMU.Release` day-to-day vs. tag-driven releases, the 6-job release chain, repo topology comparison, and Dependabot fleet rollouts.
- **[Getting Started](public/getting-started.md)**: Step-by-step onboarding for `islamu-ngo/*` repositories in under an hour.
- **[Configuration Reference](public/configuration-reference.md)**: Full specification of `eng/release/release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and `nfpm.yaml` with side-by-side Event and Configurator examples.
- **[Actions & Reusable Workflows](public/actions-and-workflows.md)**: Complete contract for all five SHA-pinned Composite Actions, `_container-build.yml`, `_workflow-security.yml`, and variable-driven container registry mirroring.
- **[Verification & Trust](public/verification-and-trust.md)**: Online Cosign/SLSA attestation verification and air-gapped offline OpenSSH `SHA256SUMS.sig` verification.
- **[Changelog](public/changelog/README.md)**: Chronological entries-only release ledger.

---

## 2. Internal Engineering Documentation (`docs/internal/`)

Exhaustive engineering specifications, architectural invariants, security threat models, ADRs, and self-release runbooks for maintainers and AI coding agents.

- **[Internal Documentation Index](internal/index.md)**: Master catalog of every internal engineering specification.
- **[Quick Reference](internal/QUICK_REFERENCE.md)**: Non-negotiable supply-chain, architecture, build, and style invariants.
- **[Architecture](internal/ARCHITECTURE.md)**: Three-layer platform design, `ISLAMU.Release` boundaries, manifest schemas, and OSS binary seams.
- **[Security Model](internal/SECURITY_MODEL.md)**: Split-trust cryptography, per-repo Fulcio OIDC identity isolation, single-read `TOCTOU`-free sealing, and workflow hardening.
- **[Developer Guide](internal/DEVELOPER_GUIDE.md)**: 5-minute mental model, local loop, and self-dogfooding.
- **[Testing Strategy](internal/TESTING.md)**: TUnit testing standards, adversarial invariant-breaker suites, real-binary parity, and `actionlint`/`zizmor` auditing.
- **[Release Policy](internal/RELEASE_POLICY.md)**, **[Release Runbook](internal/RELEASE_RUNBOOK.md)**, & **[Release Checklist](internal/RELEASE_CHECKLIST.md)**: How `Release-Engineering` releases itself and rolls out across ISLAMU repositories.
- **[Governance](internal/GOVERNANCE.md)**, **[Documentation Architecture](internal/DOCUMENTATION_ARCHITECTURE.md)**, & **[IP Governance](internal/IP_GOVERNANCE.md)**: Coding standards, dual-track parity matrix, and MIT clean-room rules.
- **[Architecture Decision Records (ADRs)](internal/adr/README.md)**: Formal architectural decisions (`ADR-001` through `ADR-003`).

---

## 🔄 Dual-Documentation Parity & Separation Protocol

To prevent public consumer guides and internal technical specifications from drifting apart, every pull request that changes external behavior (CLI commands, `release.config.yaml` schema, manifest schemas, Composite Action inputs/outputs, verification commands, or trust namespaces) **must update both tracks in the same PR**:

1. Update the **Public Guide** in `docs/public/` (adopter-friendly instructions and copy-pasteable configuration, no internal C# details).
2. Update the **Technical Anchor** in `docs/internal/` (exhaustive invariants, threat-model impact, and exact schemas).

See [`docs/internal/DOCUMENTATION_ARCHITECTURE.md`](internal/DOCUMENTATION_ARCHITECTURE.md) for the complete parity matrix.
