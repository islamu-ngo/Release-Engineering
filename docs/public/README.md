# Public Documentation

Welcome to the public guides for **ISLAMU Release Engineering**. This repository is open-source (MIT) for full supply-chain transparency and is scoped strictly as **internal release infrastructure for ISLAMU (`islamu-ngo/*`) repositories**.

These guides serve two concrete purposes:
1. Helping **self-hosters, adopters, and security auditors** cryptographically verify published ISLAMU releases both online and offline.
2. Providing **ISLAMU repository maintainers** (and anyone inspecting or forking under MIT) with clean onboarding and configuration references.

## Guide Map

| Guide | Who It Is For | What You Will Accomplish |
|---|---|---|
| **[End-to-End Release Lifecycle](release-lifecycle.md)** | ISLAMU maintainers, operators & auditors | Distinguish everyday checks, caller release stages, post-publication review and per-repository upgrades. |
| **[Verification & Trust](verification-and-trust.md)** | Self-hosters, security auditors & operators | Independently verify signed Git tags, keyless Cosign signatures, GitHub SLSA attestations, Syft/Buildx SBOMs, and air-gapped `SHA256SUMS.sig` countersignatures across ISLAMU releases. |
| **[Getting Started](getting-started.md)** | ISLAMU repository maintainers | Configure a local tool, approved hosted CLI and SHA-pinned Actions. |
| **[Configuration Reference](configuration-reference.md)** | ISLAMU repository maintainers | Write and validate `eng/release/release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and optional Linux `nfpm.yaml` descriptors. |
| **[Actions & Reusable Workflows](actions-and-workflows.md)** | ISLAMU CI authors & operators | Configure `preflight-tag`, `prepare-and-seal`, `sign-and-attest`, `publish-release`, `append-contributors`, `_container-build.yml`, and `_workflow-security.yml`. |
| **[Changelog](changelog/README.md)** | Maintainers & auditors | Review entries after the countersigned archive and verified ledger merge. |

## Core Promises for Adopters

1. **Shared tooling:** Consumers declare deliverables in `eng/release/release.config.yaml` and own the build, workflow, permissions and approvals.
2. **Offline-first verification:** Prepare locally after provisioning tools. Verify the signed tag offline, then check CI evidence online after publication. Offline asset authorization requires the later countersigned archive.
3. **Exact per-repository cryptographic identity:** Every consumer repository retains its own Sigstore Fulcio certificate identity and its own hierarchical OpenSSH signing namespace (`islamu.<repo>.release-checksums`).
4. **Zero static signing secrets:** Human signing happens offline on the maintainer's workstation or hardware FIDO2 key; CI signing uses ephemeral GitHub Actions OIDC credentials.

Looking for architecture internals, threat-model proofs, or contributor testing rules? Head to [`docs/internal/index.md`](../internal/index.md).
