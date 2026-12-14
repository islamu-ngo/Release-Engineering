# I-VSD Planning Report: ISLAMU Shared Release Platform (`shared-release-platform`)

Last Updated: 2026-12-14

## Review Metadata
- Mode: planning
- Subject: islamu-ngo/Release-Engineering shared release platform (`ISLAMU.Release` CLI, Composite Actions, reusable workflows, and self-release pipeline)
- Workstream: shared-release-platform
- Report kind: planning-intake
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-14
- Reviewed input: `dev/active/shared-release-platform/shared-release-platform-plan.md`, `dev/active/shared-release-platform/shared-release-platform-tasks.md`, `dev/active/shared-release-platform/shared-release-platform-context.md`, `dev/report/islamu-configurator-and-org-release-engineering-report.md`, `islamu-ngo/Release-Engineering@9d15888`, `islamu-ngo/Event@9d10089ef7`, `islamu-ngo/Configurator@633e80bb`
- Supersedes: none

## Executive Summary

ISLAMU is consolidating its release engineering into one open-source (MIT), strictly ISLAMU-internal three-layer platform (`islamu-ngo/Release-Engineering`) serving all `islamu-ngo/*` repositories (`Release-Engineering`, `Event`, `Configurator`, and future projects). From a provider-responsibility perspective, centralizing release tooling removes a proven maintenance and trust failure mode (28,843 LOC of stale, diverged release code and quarantined broken tests in `Configurator`), while introducing **amplified shared-supply-chain responsibility**: a flaw in `Release-Engineering` now affects every downstream ISLAMU product.

This planning review identifies five material responsibility findings (`IVSD-F001` through `IVSD-F005`) spanning cryptographic non-deception (*Amanah*), per-repository identity isolation, contributor privacy (*Satr*), sovereignty/offline anti-lock-in, and honest scope stewardship. Every finding maps cleanly to an explicit behavioral scenario, architectural invariant, and verification task in `shared-release-platform-plan.md` and `shared-release-platform-tasks.md`.

**What `plan-aligned` permits and does not permit:** `plan-aligned` confirms that the planned architecture, scenarios, gates, and tasks account for all identified provider-responsibility risks. It is **not** proof of implementation correctness, third-party security audit clearance, or runtime operational assurance — those require executing the planned adversarial tests, `actionlint`/`zizmor` gates, and live `v0.1.0` self-release verification.

## Scope

- **Evaluated:** The full Wave 1 delivery inside `islamu-ngo/Release-Engineering` (`PR-CLI-CORE` and `PR-ACTIONS-AND-RELEASE`): `ISLAMU.Release` `.NET 10` CLI (`islamu-release`), SHA-256 verified OSS binary toolchain (`git-cliff`, `oasdiff`, `nFPM`, `Syft`), 5 SHA-pinned Composite Actions, 2 reusable workflows (`_container-build.yml`, `_workflow-security.yml`), NuGet Trusted Publishing OIDC, standalone single-file binary distribution, and self-dogfooded `v0.1.0` release workflow.
- **Boundary:** Downstream repository migrations inside `islamu-ngo/Configurator` (Wave 2) and `islamu-ngo/Event` (Wave 3) are tracked as downstream consumer contracts and will run their own execution-time verification in those repositories.
- **Explicit Scope Constraint:** Open-source under MIT for radical public auditability and trust, strictly scoped as internal tooling for `islamu-ngo/*` repositories (no external-organization support SLAs or non-GitHub CI backends).

## Claim Boundary

This report evaluates provider-mediated software engineering responsibility under Islamic Value Sensitive Design (trustworthiness, transparency, privacy, proportionality, sovereignty, and honest stewardship). It is **not** a religious ruling (*fatwa*), legal opinion, or formal cryptographic audit certification. No contested religious-legal (*fiqh*) questions arise in this infrastructure workstream.

## Findings

### IVSD-F001 — Shared Supply-Chain Amplification and Per-Repo Identity Collapse

- **Lifecycle:** accepted
- **Severity:** High | **Claim type:** Architectural / Cryptographic responsibility
- **Principle & Domain:** *Amanah* (Trustworthiness & Non-Deception) · Security & Architecture
- **Affected Stakeholders:** Self-hosters, community administrators, security auditors, downstream ISLAMU maintainers
- **Provider-Controlled Decision:** Choosing how shared CI workflows execute signing (`cosign`, `actions/attest`) and how external actions/binaries are pinned.
- **Analysis:** Centralizing release signing across all ISLAMU repositories creates a real risk of identity confusion if signing is placed inside a cross-repo reusable workflow: Sigstore Fulcio binds the X.509 certificate SAN to the reusable workflow URI instead of the calling product repository's workflow, weakening adopter verification. Separately, letting consumer workflows float on `@main` or mutable tool versions would expose every downstream ISLAMU product to silent supply-chain drift.
- **Evidence Reviewed:** `docs/internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md`; `Event/.github/workflows/_container-build.yml:62-67` (which currently requests `id-token: write` and `attestations: write` inside the reusable build workflow); Sigstore Fulcio `job_workflow_ref` documentation.
- **Linked Mitigation (`IVSD-M001`):** Execute all signing and attestation exclusively inside SHA-pinned **Composite Actions** (`actions/sign-and-attest`) running in the caller repository's own job; strip `id-token: write` and `attestations: write` out of `_container-build.yml`; enforce 40-char Action SHA pinning and SHA-256 binary pinning (`toolchain.lock.json`) via `_workflow-security.yml` and `zizmor`.
- **Owner / Next Validation:** `PR-ACTIONS-AND-RELEASE` (Phases 6–7); verified by `zizmor`, 40-char pin audit, and `cosign verify-blob --certificate-identity` check on `v0.1.0`.
- **Escalation Boundary:** None (purely technical supply-chain integrity).

### IVSD-F002 — Cross-Repository Replay of Offline Human Release Signatures

- **Lifecycle:** accepted
- **Severity:** High | **Claim type:** Cryptographic trust boundary
- **Principle & Domain:** *Amanah* (Trustworthiness) & Accountability · Cryptography & Operations
- **Affected Stakeholders:** Air-gapped self-hosters, Project Steward / release operators
- **Provider-Controlled Decision:** Using one dedicated offline Ed25519 operator SSH key across multiple ISLAMU repositories.
- **Analysis:** Using one operator hardware/passphrase key across multiple repositories is operationally sound only if every repository enforces a distinct OpenSSH signing namespace. If a shared verifier reused one global namespace across repositories, an attacker could replay a legitimate `SHA256SUMS.sig` from one repository against another.
- **Evidence Reviewed:** `Event/eng/release/src/ISLAMU.ReleaseEngineering/SshBlobSignatureVerifier.cs:18` (hardcoded `islamu.event.release-checksums`); `Release-Engineering/eng/release/trust/allowed-signers` (`islamu.release-engineering.release-checksums`).
- **Linked Mitigation (`IVSD-M002`):** Parameterize `trust.checksumNamespace` in `eng/release/release.config.yaml` with strict `\Aislamu\.[a-z0-9-]+\.release-checksums\z` validation, forbid any default or hardcoded repository namespace inside `ISLAMU.Release`, and enforce adversarial cross-repo replay rejection tests (`TUnit` + real `ssh-keygen -Y verify`).
- **Owner / Next Validation:** `PR-CLI-CORE` (Phases 1 & 4); verified by adversarial replay test in `SshBlobSignatureVerifierTests`.
- **Escalation Boundary:** None.

### IVSD-F003 — Contributor Privacy Leakage (*Satr* / Zero-PII) and Embargo Exposure

- **Lifecycle:** accepted
- **Severity:** High | **Claim type:** Privacy & harm-prevention responsibility
- **Principle & Domain:** *Satr* (Privacy & Minimal Disclosure) & Harm Prevention (*La Darar*) · Privacy & Governance
- **Affected Stakeholders:** Open-source contributors, security reporters, community operators
- **Provider-Controlled Decision:** Projecting Git commit metadata and optional fragments into public release notes and immutable `SHA256SUMS`-sealed artifacts.
- **Analysis:** Raw Git commits contain contributor personal email addresses, and pre-release worktrees can contain embargoed vulnerability notes or internal diagnostic metadata. Once published into a cryptographically sealed release archive and public changelog, leaked emails or premature vulnerability details cannot be cleanly retracted without invalidating release hashes.
- **Evidence Reviewed:** `Event/eng/release/src/ISLAMU.ReleaseEngineering/ReleaseInputPolicy.cs`, `GitCliffContextEnricher.cs`, `cliff.toml`, and `docs/internal/SECURITY_MODEL.md`.
- **Linked Mitigation (`IVSD-M003`):** Enforce strict allowlisted JSON projection (`release-rendering-context.v1.json`) that strips all email addresses, invoke `git-cliff` strictly offline with `--no-exec`, fail closed on embargo markers (`EMBARGOED`, `DO-NOT-PUBLISH`), and isolate mutable contributor handle credits to best-effort post-publish `actions/append-contributors` (Model 2) outside sealed `SHA256SUMS`.
- **Owner / Next Validation:** `PR-CLI-CORE` (Phase 2) and `PR-ACTIONS-AND-RELEASE` (Phase 7); verified by adversarial zero-email and embargo-rejection `TUnit` tests.
- **Escalation Boundary:** None.

### IVSD-F004 — Offline Sovereignty, Anti-Lock-In, and Honest Code-Signing Disclosures

- **Lifecycle:** accepted
- **Severity:** Medium | **Claim type:** Sovereignty & truthful disclosure
- **Principle & Domain:** Sovereignty / Anti-Lock-In & Non-Deception (*Sidq*) · Portability & Operations
- **Affected Stakeholders:** Self-hosters in restricted/air-gapped environments, non-profit operators, Configurator/Event adopters
- **Provider-Controlled Decision:** Dependency selection (OSS tools vs. commercial Pro tiers), NuGet registry choice, container registry defaults, and honest documentation of signing coverage.
- **Analysis:** Adopting commercial-Pro-gated tools (GoReleaser Pro), authentication-gated registries (GitHub Packages NuGet requiring PATs even for public repos), or SaaS-coupled release bots (`release-please`) would lock ISLAMU and its adopters into external platforms and break offline verification. Likewise, claiming OS-native code signing (macOS Gatekeeper / Windows SmartScreen) before Stage 2 certificates exist would mislead adopters.
- **Evidence Reviewed:** `dev/report/islamu-configurator-and-org-release-engineering-report.md` §3.3, §3.4, §5.3; `docs/internal/adr/ADR-002-build-vs-buy-oss-tooling-stack.md`; `docs/public/verification-and-trust.md`.
- **Linked Mitigation (`IVSD-M004`):** Restrict runtime/toolchain dependencies strictly to permissive MIT/Apache-2.0/BSD/ISC tools (`git-cliff`, `oasdiff`, `nFPM`, `MinVer`, `Syft`, `Trivy`, `cosign`, `actionlint`, `zizmor`); publish `ISLAMU.Release` to NuGet.org via OIDC Trusted Publishing (anonymous `dotnet tool restore`) plus standalone binaries on GitHub Releases; keep every local verification and preparation command 100% offline; keep container registries variable-driven (GHCR default + optional mirror); document `SHA256SUMS.sig` availability and Stage 1 vs. Stage 2 OS code-signing boundaries honestly.
- **Owner / Next Validation:** `PR-CLI-CORE` (Phases 1, 5) and `PR-ACTIONS-AND-RELEASE` (Phases 6–8).
- **Escalation Boundary:** None.

### IVSD-F005 — Maintainer Sustainability and Honest Scope Boundaries

- **Lifecycle:** accepted
- **Severity:** Medium | **Claim type:** Stewardship & sustainable governance
- **Principle & Domain:** *Ihsan* (Excellence with Proportionality) & Honest Stewardship · Governance & Support
- **Affected Stakeholders:** Single primary maintainer (Amir Akrari), contributors, external readers
- **Provider-Controlled Decision:** Publicly positioning an open-source internal tool without creating implied support obligations to outside organizations.
- **Analysis:** Publishing internal infrastructure openly under MIT serves transparency and trust, but framing it as a general-purpose release SaaS for external teams invites unbounded feature requests (GitLab CI, CircleCI, unrelated ecosystems) that drain single-maintainer capacity away from ISLAMU's core community mission.
- **Evidence Reviewed:** User scope directive (2026-12-13); committed `README.md`, `CONTRIBUTING.md`, `AGENTS.md`, `ADR-001`.
- **Linked Mitigation (`IVSD-M005`):** Enforce the strict ISLAMU-internal scope boundary across architecture, anti-goals (`plan.md §5.G6`), PR templates, and issue forms: build only capabilities directly required by `islamu-ngo/*` repositories while preserving full public auditability and clean MIT forking rights.
- **Owner / Next Validation:** Already enforced in repository governance (`9d15888`); preserved in `plan.md §5.G6` and `AI_REVIEW.md`.
- **Escalation Boundary:** None.

## Recommendations

1. **Proceed with the 2-PR (`PR-CLI-CORE` → `PR-ACTIONS-AND-RELEASE`) implementation plan** enforcing `IVSD-M001` through `IVSD-M005` with red-first adversarial tests and mechanical `actionlint`/`zizmor` gates.
2. **Rejected Alternatives:**
   - *Copy-and-adjust per repo:* Rejected — demonstrated 28.8k LOC drift and broken security tests in `Configurator`.
   - *Cross-repo reusable workflow for signing:* Rejected — collapses Fulcio OIDC `job_workflow_ref` identity (`IVSD-F001`).
   - *GitHub Packages for NuGet tool distribution:* Rejected — forces PAT authentication even for public repos, harming offline/anonymous contributor sovereignty (`IVSD-F004`).
   - *GoReleaser OSS/Pro or `release-please`:* Rejected — commercial Pro lock-in or GitHub-API/Node coupling violating offline verification (`IVSD-F004`).

## Stakeholders

- **Self-hosters & Community Operators:** Rely on transparent, independently verifiable container digests, binary archives, SBOMs, and air-gapped `SHA256SUMS.sig` checks.
- **ISLAMU Maintainers (`Event`, `Configurator`, future `islamu-ngo/*`):** Need low-friction, zero-duplication release pipelines with safe Dependabot rollouts.
- **Open-Source Contributors & Security Reporters:** Rely on zero-email release note sanitization and embargo enforcement.
- **Single Primary Maintainer / Steward (Amir Akrari):** Needs bounded internal scope and offline-protected signing authority.

## I-VSD Principles And Domains

| Principle | Domain | Concrete Mapping |
|---|---|---|
| *Amanah* (Trustworthiness & Non-Deception) | Security, Cryptography, Verification | `IVSD-F001`/`M001`, `IVSD-F002`/`M002`, `IVSD-F004`/`M004` |
| *Satr* (Privacy & Minimal Disclosure) | Privacy, Release Metadata | `IVSD-F003`/`M003` |
| *La Darar* (Harm Prevention) | Supply Chain, Embargo Protection | `IVSD-F001`/`M001`, `IVSD-F003`/`M003` |
| Sovereignty & Anti-Lock-In | Portability, Licensing, Offline Operations | `IVSD-F004`/`M004` |
| *Ihsan* & Proportional Stewardship | Governance, Scope Sustainability | `IVSD-F005`/`M005` |

## Validation Gaps

- Live end-to-end verification of `NuGet/login` OIDC Trusted Publishing (`v1.2.0`), Fulcio certificate SAN inspection on `v0.1.0`, and real-binary parity with pinned `oasdiff`, `git-cliff`, `nFPM`, and `Syft` cannot be claimed until executed during `PR-CLI-CORE` and `PR-ACTIONS-AND-RELEASE`.

## Escalation Needed

None. All findings concern technical supply-chain integrity, privacy hygiene, licensing compatibility, and operational stewardship — no religious-legal (*fiqh*) or scholarly escalation is triggered.

## Evidence Reviewed

- `islamu-ngo/Release-Engineering@9d15888` (`README.md`, `SECURITY.md`, `CONTRIBUTING.md`, `AGENTS.md`, `docs/internal/SECURITY_MODEL.md`, `docs/internal/adr/ADR-001`–`ADR-003`, `eng/release/trust/allowed-signers`)
- `dev/report/islamu-configurator-and-org-release-engineering-report.md` (Revision 2, 2026-12-13)
- `islamu-ngo/Event@9d10089ef7` (`eng/release/src/ISLAMU.ReleaseEngineering/*`, `.github/workflows/{release.yml,_container-build.yml,workflow-security.yml}`)
- `islamu-ngo/Configurator@633e80bb` (`eng/configurator/*`, `.github/workflows/*`)

## Missing Evidence

- Exact NuGet.org account/organization name to bind into `vars.NUGET_USER` (non-blocking for code because `NUGET_USER` is parameterized via repository variable; required only when activating NuGet Trusted Publishing before tagging `v0.1.0`).
- Live SHA-256 archive and executable digests for all 4 pinned external tools (`git-cliff 2.14.2`, `oasdiff 1.44.0`, `nFPM 2.49.2`, `Syft 1.57.2` across `linux-x64`, `linux-arm64`, `osx-arm64`, `win-x64`) were verified and locked into `eng/release/toolchain.lock.json` v2 and embedded `src/Release.Cli/Resources/toolchain.lock.json` during `PR-CLI-CORE` Phase 1. Live `NuGet/login` OIDC publishing and Fulcio SAN inspection remain pending `PR-ACTIONS-AND-RELEASE` (`v0.1.0`).

## Context Inventory

- Target repository: `islamu-ngo/Release-Engineering` (`main` branch, MIT license, strictly ISLAMU-internal open-source tooling).
- Enrolled operator SSH public key: `amirakrari@openislamu.org`, `SHA256:/+dDHXg2xUiZlIZgYV2gC6/UzxcrdCxC6b5egPbfJEw`, scoped to `git,islamu.release-engineering.release-checksums`.

## Planning Handoff

| I-VSD ID | Finding / Mitigation Status | Plan Section 3 Scenario & Task Mapping | Disposition |
|---|---|---|---|
| `IVSD-F001` / `IVSD-M001` | Accepted | Scenarios 3.6.A, 3.6.B, 3.7.A, 3.7.B; `PR-ACTIONS-AND-RELEASE` Tasks 6.1–6.4, 7.1–7.5 | Implement |
| `IVSD-F002` / `IVSD-M002` | Accepted | Scenarios 3.1.B, 3.5.A, 3.5.B; `PR-CLI-CORE` Tasks 1.2, 4.5, 4.6 | Implement |
| `IVSD-F003` / `IVSD-M003` | Accepted | Scenarios 3.2.A, 3.2.B, 3.2.C, 3.7.C; `PR-CLI-CORE` Tasks 2.1–2.4; `PR-ACTIONS-AND-RELEASE` Task 7.5 | Implement |
| `IVSD-F004` / `IVSD-M004` | Accepted | Scenarios 3.1.C, 3.3.A, 3.4.A, 3.8.A; `PR-CLI-CORE` Tasks 1.3, 3.1–3.4, 5.1–5.4; `PR-ACTIONS-AND-RELEASE` Tasks 6.2, 7.2, 8.1–8.3 | Implement |
| `IVSD-F005` / `IVSD-M005` | Accepted | Plan §5.G6 Anti-Goals; `PR-CLI-CORE` Task 1.1; `PR-ACTIONS-AND-RELEASE` Task 8.3 | Enforced / Maintain |

**Refresh Triggers:** Any change to signing/OIDC topology, addition of non-permissive dependencies, storage of long-lived CI secrets, expansion beyond `islamu-ngo/*` scope, or relaxation of offline verification guarantees invalidates this report and requires re-evaluation.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-14 | none | current (plan-aligned) | Planning intake and triad alignment for `shared-release-platform` | `dev/active/shared-release-platform/*` at `Release-Engineering@9d15888` |
