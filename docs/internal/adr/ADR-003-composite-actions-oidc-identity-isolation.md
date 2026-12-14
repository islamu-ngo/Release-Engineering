# ADR-003: Composite Actions for Per-Repo OIDC Identity Isolation

- **Status:** Accepted
- **Date:** 2026-12-13
- **Owners:** Amir Akrari (`@amirakrari`)

## Context

When GitHub Actions issues an OIDC JWT for Sigstore Fulcio keyless signing (`cosign sign-blob` / `cosign sign`) or GitHub SLSA Build provenance (`actions/attest`), the `job_workflow_ref` claim embedded in the certificate's Subject Alternative Name (SAN) depends on **where the job is defined**:

- If a consumer repository (`islamu-ngo/Event`) delegates signing to a **cross-repo reusable workflow** (`uses: islamu-ngo/Release-Engineering/.github/workflows/_release.yml@<sha>`), GitHub sets `job_workflow_ref` to `islamu-ngo/Release-Engineering/.github/workflows/_release.yml@<sha>`.
- If a consumer repository delegates signing to a **Composite Action** (`uses: islamu-ngo/Release-Engineering/actions/sign-and-attest@<sha>`) inside a job defined in `islamu-ngo/Event/.github/workflows/release.yml`, GitHub sets `job_workflow_ref` directly to `islamu-ngo/Event/.github/workflows/release.yml@refs/tags/v0.1.0`.

Collapsing Fulcio's primary certificate identity across all ISLAMU repositories into one shared workflow URL weakens adopter verification: a naive `--certificate-identity` check could no longer distinguish a release built by `Event` from a release built by `Configurator` or any other repository calling the same reusable workflow.

## Decision

1. **Signing, attestation, tag preflight, sealing, and GitHub Release publication MUST be implemented as SHA-pinned Composite Actions** (`actions/preflight-tag`, `actions/prepare-and-seal`, `actions/sign-and-attest`, `actions/publish-release`, `actions/append-contributors`) executed inside jobs owned by the consumer repository's `.github/workflows/release.yml`.
2. **Reusable Workflows** (`.github/workflows/_container-build.yml`, `.github/workflows/_workflow-security.yml`) are permitted **only** for artifact building and static security linting — never for issuing the final release `cosign` signatures or `actions/attest` provenance attestations.
3. Combine per-repo Fulcio OIDC identity with hierarchical per-repo OpenSSH namespaces (`islamu.<repo>.release-checksums`) for offline `SHA256SUMS.sig` countersignatures, guaranteeing strict cryptographic domain separation across both online and air-gapped verification paths.

## Consequences

- **Positive:** Every ISLAMU repository produces clean, intuitive, non-overlapping Sigstore identities:
  - `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>`
  - `https://github.com/islamu-ngo/Event/.github/workflows/release.yml@refs/tags/v<VERSION>`
  - `https://github.com/islamu-ngo/Configurator/.github/workflows/release.yml@refs/tags/v<VERSION>`
  Adopters verify any product with one simple `--certificate-identity` flag proving both the exact repository and exact release tag.
- **Trade-off:** Consumer repositories declare a small ~120–180-line `.github/workflows/release.yml` wiring the 4–5 jobs rather than a 15-line single `uses:` call. This minimal boilerplate is an explicit, worthwhile investment for clean cryptographic identity isolation and full control over product-specific build jobs.
