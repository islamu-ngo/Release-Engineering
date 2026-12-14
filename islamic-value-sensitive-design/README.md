# Islamic Value Sensitive Design (I-VSD) Alignment

**ISLAMU Release Engineering** is aligned with the [**Islamic Value Sensitive Design (I-VSD)**](https://github.com/islamu-ngo/Islamic-Value-Sensitive-Design) framework for responsible, provider-mediated open-source software.

## How I-VSD Shapes This Repository

| Value & Principle | Concrete Engineering Expression Here |
|---|---|
| **Amanah (Trustworthiness & Non-Deception)** | Every published artifact carries verifiable cryptographic proof — offline human maintainer signature (`allowed-signers`), keyless CI OIDC provenance (`cosign` + `actions/attest`), SBOMs (`Syft` / Buildx), and single-read `SHA256SUMS`. No release claim is made without verifiable evidence. |
| **Sovereignty & Anti-Lock-In** | All core release preparation, contract diffing, manifest sealing, changelog sync, and signature verification operate **100% offline** with zero proprietary SaaS dependency; container publishing defaults to GHCR with variable-driven mirroring to alternative registries. |
| **Privacy & Minimal Disclosure (Satr / Zero-PII)** | Allowlisted JSON projection prevents contributor personal emails, secrets, and embargoed security drafts from ever leaking into public changelogs or release artifacts. |
| **Transparent Stewardship & Commons Parity** | Licensed permissively under **MIT** with strictly permissive (MIT / Apache-2.0 / BSD / ISC) runtime dependencies and explicit third-party attribution in [`THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md), avoiding commercial feature lock-in (such as GoReleaser Pro paywalls). |
| **Accountability & Least Privilege** | Private release keys stay offline with the Project Steward; CI pipelines use zero static signing secrets, explicit per-job permissions, and immutable 40-character SHA pins audited by `actionlint` and `zizmor`. |
