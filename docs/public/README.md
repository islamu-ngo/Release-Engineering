# Public Documentation

Welcome to the public guides for **ISLAMU Release Engineering**. This repository is open-source (MIT) for full supply-chain transparency and is scoped strictly as **internal release infrastructure for ISLAMU (`islamu-ngo/*`) repositories**.

These guides serve two concrete purposes:
1. Helping **self-hosters, adopters, and security auditors** cryptographically verify published ISLAMU releases both online and offline.
2. Providing **ISLAMU repository maintainers** (and anyone inspecting or forking under MIT) with clean onboarding and configuration references.

## Guide Map

| Guide | Who It Is For | What You Will Accomplish |
|---|---|---|
| **[End-to-End Release Lifecycle](release-lifecycle.md)** | ISLAMU maintainers, operators & auditors | Understand everyday commit/PR governance vs. signed tag-driven releases, the 6-job release chain, Event vs. Configurator differences, and Dependabot fleet upgrades. |
| **[Verification & Trust](verification-and-trust.md)** | Self-hosters, security auditors & operators | Independently verify signed Git tags, keyless Cosign signatures, GitHub SLSA attestations, Syft/Buildx SBOMs, and air-gapped `SHA256SUMS.sig` countersignatures across ISLAMU releases. |
| **[Getting Started](getting-started.md)** | ISLAMU repository maintainers | Onboard an `islamu-ngo/*` repository onto `ISLAMU.Release` (`islamu-release`) and the SHA-pinned Composite Actions in under an hour. |
| **[Configuration Reference](configuration-reference.md)** | ISLAMU repository maintainers | Write and validate `eng/release/release.config.yaml`, `release-policy.yaml`, `scope-registry.yaml`, and optional Linux `nfpm.yaml` descriptors. |
| **[Actions & Reusable Workflows](actions-and-workflows.md)** | ISLAMU CI authors & operators | Configure `preflight-tag`, `prepare-and-seal`, `sign-and-attest`, `publish-release`, `append-contributors`, `_container-build.yml`, and `_workflow-security.yml`. |
| **[Changelog](changelog/README.md)** | Maintainers & auditors | Review chronological release entries once `v0.1.0` and subsequent versions are published. |

## Core Promises for Adopters

1. **Zero copy-pasted release code:** Consumer repositories declare *what* they release in `eng/release/release.config.yaml` and keep their own build steps; all governance, sealing, signing, and publishing live in versioned, SHA-pinned releases of `islamu-ngo/Release-Engineering`.
2. **Offline-first verification:** Neither preparing a release locally nor verifying a downloaded release requires proprietary SaaS services or vendor lock-in.
3. **Exact per-repository cryptographic identity:** Every consumer repository retains its own Sigstore Fulcio certificate identity and its own hierarchical OpenSSH signing namespace (`islamu.<repo>.release-checksums`).
4. **Zero static signing secrets:** Human signing happens offline on the maintainer's workstation or hardware FIDO2 key; CI signing uses ephemeral GitHub Actions OIDC credentials.

Looking for architecture internals, threat-model proofs, or contributor testing rules? Head to [`docs/internal/index.md`](../internal/index.md).
