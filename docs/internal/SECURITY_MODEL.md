# Security & Threat Model

Because **`islamu-ngo/Release-Engineering`** is consumed by every ISLAMU repository during release builds, a single vulnerability here would amplify across the entire organization. Every design decision below assumes hostile inputs, fallible CI runners, and strict cryptographic verification.

---

## 1. Threat Actors & Trust Boundaries

| Boundary | Assumed Risk | Control |
|---|---|---|
| **GitHub Actions CI Runner** | Ephemeral compromise, dependency confusion, workflow script injection, or stolen `GITHUB_TOKEN` | Split-trust model: human SSH key stays strictly offline; CI has zero long-lived signing secrets; `zizmor` + `actionlint` + 40-char SHA pinning + least-privilege per-job `permissions:`. |
| **Shared Multi-Repo Orchestration** | Cross-repo OIDC identity collapse allowing one repo's workflow to sign artifacts masquerading as another repo | Signing and attestation run exclusively in **Composite Actions** inside the caller repo's job (`ADR-003`), preserving exact per-repo Fulcio `job_workflow_ref` identity. |
| **Cross-Repo Replay of Offline Signatures** | Replaying a valid operator `SHA256SUMS.sig` from Repo A against Repo B | Domain-separated hierarchical OpenSSH namespaces (`islamu.<repo>.release-checksums`) enforced in `allowed-signers` and `release.config.yaml`. |
| **Mixed verification evidence** | Replacing a checksum or manifest path between signature verification and ledger projection | `CapturedMetadata` bounds reads on the opened handle. One verified bundle supplies the exact checksum text to SSH and its digest to the ledger. The manifest digest covers the bytes parsed for release identity. Each new verification captures again. |
| **Filesystem / Staging Race (`TOCTOU`)** | Artifact modified between hashing and upload or sealing | Single-read streaming hash & stage pass in `ISLAMU.Release`, followed by post-upload round-trip SHA-256 verification before flipping `draft: false`. |
| **Tag Tampering / Release Clobbering** | Lightweight tag spoofing, moved/re-pushed tag, or overwriting an already-published release | `preflight-tag` validates annotated tag object type, OpenSSH signature under `git`, exact tag-object SHA vs. `refs/tags/v*`, and fails closed if a non-draft release exists. |
| **Untrusted External Binaries** | Upstream download mirror compromise or MITM during CLI execution | `toolchain.lock.json` enforces exact SHA-256 verification before executing `git-cliff`, `oasdiff`, `nfpm`, or `syft`; `git-cliff` runs offline with `--no-exec`. |
| **Interrupted tool transfers** | A server returns headers but withholds or truncates the archive | One deadline covers headers and body through the final flush. Verify both the archive and extracted executable against independent pins before cache promotion. An unavailable verifier is not proof of an invalid signature. |
| **PII & Embargo Leakage** | Contributor addresses, private tokens or restricted prose entering public files | Reject unsafe authored guidance before evaluation. Check decoded JSON strings and final rendered Markdown before writing. Never echo the matching marker or renderer stderr. Exclude contributor trailers; optional public handle credits remain outside sealed evidence. |

---

## 2. Per-Repo OIDC Identity Isolation (`ADR-003`)

Sigstore Fulcio issues short-lived X.509 signing certificates containing the GitHub Actions OIDC `job_workflow_ref` claim as the certificate Subject Alternative Name (SAN).

- **Unsafe pattern (rejected):** Placing `cosign sign-blob` inside a cross-repo reusable workflow (`uses: islamu-ngo/Release-Engineering/.github/workflows/_release.yml@...`) causes Fulcio to emit `job_workflow_ref = islamu-ngo/Release-Engineering/.github/workflows/_release.yml@...` rather than the consumer repository's workflow. Verifiers checking `--certificate-identity` can no longer distinguish an `Event` release from a `Configurator` release without complex custom claim checks.
- **Required pattern (enforced):** `actions/sign-and-attest` is a **Composite Action** executed directly inside the calling repository's job. Fulcio binds the certificate directly to:
  ```text
  https://github.com/islamu-ngo/<CONSUMER-REPO>/.github/workflows/release.yml@refs/tags/v<VERSION>
  ```

---

## 3. Offline SSH Key Management Rules

1. **Dedicated Release Key:** Operators maintain a dedicated passphrase-hardened Ed25519 key (`ssh-keygen -t ed25519 -a 100`) or FIDO2 hardware key (`ssh-keygen -t ed25519-sk -O resident -O verify-required`) solely for release signing — separate from everyday Git login keys.
2. **Storage Prohibition:** Private signing keys **never** exist inside any Git working tree, `.env`, Infisical runtime vault, or GitHub Actions secret.
3. **Public Key Enrollment:** Only the public key enters `eng/release/trust/allowed-signers`, accompanied by an auditable entry (including verified SHA-256 fingerprint and effective date) in `eng/release/trust/rotation-history.md`.
4. **Namespace Contract:** Every repository's `allowed-signers` entry scopes keys strictly to:
   ```text
   <principal> namespaces="git,islamu.<repo-slug>.release-checksums" <key-type> <public-key> <comment>
   ```

---

## 4. Workflow Hardening Checklist

Every workflow under `.github/workflows/` and every Composite Action under `actions/` must satisfy:

- Default to `permissions: {}` or `contents: read`. Only the caller's signing job gets `id-token: write` and `attestations: write` together. The separate NuGet job exchanges OIDC for a temporary key. Only the publisher gets `contents: write`. All three privileged jobs use the protected `release` environment.
- Self-release runs `Release.Build` evidence operations only in read-only jobs. The candidate binds the verified tag, commit, workflow revision, run and producing attempt to the original package length and SHA-256, checksum-file digest and seal upload identity. All matrix legs must pass; only `files` supplies the bundle upload identity. Transport digests are not package hashes. A successful original push acknowledges the exact signed receipt; verification recomputes it before authorizing a GitHub-only continuation. Missing, stale or conflicting evidence stops publication. Never treat a duplicate as acknowledgement.
- `concurrency:` guard preventing overlapping release runs on the same tag (`cancel-in-progress: false` for release pipelines so mid-publish jobs are never abruptly severed).
- Every external Action or reusable workflow pinned to a 40-character lowercase hex commit SHA with an inline version comment. GitHub.com `$/` calls resolve at the defining workflow's commit. The reusable audit checks out `job.workflow_repository` at `job.workflow_sha` separately from the caller.
- Zero `${{ ... }}` expressions referencing inputs, branch/tag names, PR titles, or commit messages inside `run:` scripts; bind through `env:` and expand strictly as `"$VAR"`.
- Zero `continue-on-error: true` on security, verification, linting, or attestation steps.
- Clean pass of `actionlint` and `zizmor .github/workflows actions`.

The [self-release workflow](../../.github/workflows/release.yml) transfers package and sealed artifacts by immutable ID with digest mismatch treated as an error. The `files` matrix leg creates a verified Cosign v3 bundle named separately by sealed artifact ID; the remaining legs attest CycloneDX SBOMs for their specific packages. A new draft receives streamed uploads. A resumed draft must already have exactly the expected assets and bytes. Immediately before publishing, the action rechecks draft identity, inventory and the remote annotated tag. Restrict other writers: GitHub's draft update cannot lock the other resources in the same transaction. Enable immutable releases before the first tag.

The public changelog verifies the OpenSSH principal locally. Neither its Markdown nor its JSON projection includes that principal. Optional contributor enrichment uses public GitHub handles from visible commits only and is the sole best-effort publication step.

---

## 5. Regular-Expression & Parsing Hardening

- Anchor all strict identifier, SemVer, tag, digest, and namespace regexes with `\A...\z` (never `^...$` where `.NET` `$` matches before a trailing `\n`).
- Set explicit regex match timeouts on every compiled/generated regex to prevent catastrophic backtracking (`ReDoS`).
- Treat the complete immutable image reference as the signing identity, not merely its digest. `ImmutableImageReference` enforces the supported lowercase host and segmented repository grammar before preparation or sealing. Require the exact declared digest, one owner per reference and uniform registry coverage. Keep the caller's `subjects.sh` independent: exercise its image leg with literal valid and invalid names and a complete offline inventory, never with signing credentials.
- Reject relative path traversal (`..`), symlinks escaping staging directories, and non-normalized path separators when hashing or unpacking artifacts.
