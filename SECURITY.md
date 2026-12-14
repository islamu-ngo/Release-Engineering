# Security Policy

This document outlines the security protocols, supply-chain invariants, and vulnerability reporting guidelines for the **ISLAMU Release Engineering** project (`islamu-ngo/Release-Engineering`). Because this repository publishes the shared release CLI (`ISLAMU.Release` / `islamu-release`), SHA-pinned GitHub Composite Actions, and reusable build/security workflows consumed across all ISLAMU repositories, its security boundary directly protects downstream software integrity.

## Reporting a Vulnerability

If you have identified a security vulnerability — including supply-chain tampering, GitHub Actions script injection, OIDC identity confusion, signature/checksum verification bypass, TOCTOU manifest forgery, path traversal, or PII leakage into published release artifacts — please report it privately instead of opening a public issue:

- **GitHub Security Advisories (preferred):** [Report a vulnerability privately](https://github.com/islamu-ngo/Release-Engineering/security/advisories/new)
- **Email:** [security@openislamu.org](mailto:security@openislamu.org) or [contact@openislamu.org](mailto:contact@openislamu.org)

Ensure your report includes reproduction steps, the affected commit SHA, release tag, CLI version, or Action path, and any sanitized logs or proof-of-concept inputs needed to verify the issue.

To ensure a responsible and effective disclosure process, please adhere to the following:

- Maintain confidentiality and refrain from publicly disclosing the vulnerability until we have had the opportunity to investigate, remediate, and publish a patched release.
- Refrain from running automated vulnerability scans or triggering unauthorized workflow runs against ISLAMU infrastructure without prior consent.
- Do not exploit any discovered vulnerabilities to publish forged artifacts, modify releases, or access private credentials.
- Do not engage in physical security attacks, social engineering, denial-of-service attacks, or attacks on third-party services as part of your testing.

## Out of Scope

While we appreciate all efforts to improve security, the following categories are generally out of scope unless paired with a concrete exploit path in this repository:

- Vulnerabilities requiring physical access to an operator's workstation or hardware security key.
- Compromised upstream GitHub Actions runner hosts or Sigstore/Fulcio infrastructure outside this repository's control.
- Theoretical weaknesses in third-party OSS binaries (`git-cliff`, `oasdiff`, `nFPM`, `Syft`, `Trivy`, `cosign`) that should be reported upstream to their respective security teams (though we welcome private heads-up reports for urgent lockfile pin upgrades).
- Missing web-application headers (CSP, cookies) that do not apply to CLI tools and GitHub Actions workflows.

## Supply-Chain & Cryptographic Invariants

ISLAMU Release Engineering enforces fail-closed security invariants at every stage of the release pipeline:

### Offline Human Trust Root & Namespace Isolation

- Release tags are annotated Git tags signed offline by an enrolled maintainer SSH key (`ssh-ed25519` or hardware-backed `sk-ssh-ed25519@openssh.com`) listed in each consumer repository's `eng/release/trust/allowed-signers`.
- Operator private signing keys **never** enter Git repositories, `.env` files, or GitHub Actions secrets.
- Every consumer repository uses a distinct hierarchical OpenSSH blob-signing namespace (`islamu.<repo>.release-checksums`, for example `islamu.release-engineering.release-checksums`, `islamu.event.release-checksums`, `islamu.configurator.release-checksums`) so an offline `SHA256SUMS.sig` countersignature from one repository can never be replayed against another.
- Tag verification enforces annotated tag objects, exact tag-object identity matching against the `refs/tags/v*` ref, and immutability checks; re-tagging or moving a published tag fails closed.

### Keyless CI Provenance & Per-Repo OIDC Identity Isolation

- CI signing uses ephemeral GitHub Actions OIDC credentials with Sigstore Cosign keyless signing and GitHub SLSA attestations (`actions/attest`), plus NuGet Trusted Publishing (`NuGet/login`) for `.NET` tool releases — zero long-lived signing or registry keys stored in repository secrets.
- Signing and attestation execute inside **Composite Actions** invoked directly by the calling repository's release workflow job, never inside a cross-repo reusable workflow that would collapse Fulcio's `job_workflow_ref` identity into a shared URL. Each consumer repository retains its exact per-repo Fulcio certificate identity (`https://github.com/islamu-ngo/<REPO>/.github/workflows/release.yml@refs/tags/v<version>`).
- Every third-party GitHub Action, reusable workflow, container base image, and downloaded external binary is cryptographically pinned by full 40-character commit SHA or SHA-256 digest (`toolchain.lock.json` / `@sha256:...`). Mutable tags (`@main`, `@v1`, `:latest`) are prohibited.

### Deterministic Sealing, Publishing & Zero-PII Guarantees

- Artifact sealing (`SHA256SUMS`, `release-artifact-manifest.v1.json`, `release-images.v1.json`, `release-packages.v1.json`) hashes every file in a single verified read pass (`TOCTOU`-free) and verifies round-trip bytes before publishing.
- Release publication fails closed on existing non-draft releases, validates `.tag_name`, `.prerelease`, and exact asset identities on draft reuse, and publishes atomically once verification succeeds.
- External binaries (`git-cliff`, `oasdiff`, `nFPM`, `Syft`) are verified against SHA-256 lockfiles before invocation; `git-cliff` executes strictly offline with `--no-exec` and allowlisted, zero-email/zero-PII JSON context inputs.
- All workflow shell steps pass untrusted inputs strictly through environment variables (`env:`) with double-quoted parameter expansions; untrusted `${{ ... }}` interpolation inside `run:` blocks is forbidden and audited by `actionlint` and `zizmor`.
- Regular-expression security anchors use `\z` (never `$` under default/multiline semantics where trailing newlines can bypass strict validation).

## Our Commitment

At ISLAMU Release Engineering, we are committed to transparent and collaborative communication throughout vulnerability resolution:

- **Response Time:** We will acknowledge receipt of your report as quickly as single-maintainer capacity permits and share an investigation status and remediation plan.
- **Legal Protection:** We will not initiate legal action against good-faith security researchers who adhere to these responsible disclosure guidelines.
- **Confidentiality:** Your report will be handled confidentially; we will not share personal details with third parties without your consent.
- **Recognition:** With your permission, we are happy to credit your discovery in the security advisory and release notes once a fix is published.
- **Coordinated Remediation:** Because a fix in this repository can affect every downstream ISLAMU project, we coordinate lockfile and SHA-pin updates across affected repositories before public disclosure.

Thank you for helping protect the integrity of ISLAMU's open-source release supply chain.
