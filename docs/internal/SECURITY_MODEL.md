# Security & Threat Model

A shared release defect could affect every caller using the affected revision. Assume hostile inputs, fallible CI runners and independent review of trust settings.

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

Require the exact certificate identity below and issuer `https://token.actions.githubusercontent.com`. Inspect the actual certificate during caller qualification.

- **Rejected:** Moving signing into a cross-repository reusable workflow changes the executing workflow identity. Other caller context does not replace the exact caller workflow required by this policy.
- **Required pattern (enforced):** `actions/sign-and-attest` is a **Composite Action** executed directly inside the calling repository's job. Fulcio binds the certificate directly to:
  ```text
  https://github.com/islamu-ngo/<CONSUMER-REPO>/.github/workflows/release.yml@refs/tags/v<VERSION>
  ```

`files` signs `SHA256SUMS` and requests provenance for the listed files and the checksum file itself. Each image leg signs a canonical digest reference and requests image provenance. Require `https://slsa.dev/provenance/v1` for the expected name and digest. A package leg instead binds `https://cyclonedx.org/bom` to the **package** digest. Compare the paired predicate and expected components independently. The Action checks correspondence, not inventory completeness, reproducibility or a SLSA level. See the [verification procedure](../public/verification-and-trust.md).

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

Preparation trusts the independently provisioned [runner host](RELEASE_RUNBOOK.md#provision-preparation-independently),
not the archive it inspects. This is a separate trust root from the Action pin and the product pin.
Keep the runner image and tool-cache binding outside the caller's write authority. The C# host
checks captured archive bytes before extraction, the extracted executable before launch and the
reported revision before preparation. Build consumes the entire ordered v1 tool receipt, rejects
extra properties and duplicate keys, and verifies the selected tool's bytes again before each
nFPM or Syft launch. The host is not shipped in the CLI package and holds no signing authority.

The CLI must be trusted **before** it interprets a caller's policy. Preflight and preparation are read-only jobs. Self-release binds the steward's `RELEASE_ENGINEERING_SHA` to a pristine matching checkout, Action repository and workflow SHA, then builds with locked restore. Consumer Actions require a SHA-pinned producer and two independently approved hashes. Capture and verify the Linux archive before inspecting its single executable member; stream that member into private storage while verifying its own digest. Require the embedded revision to match. Never use an executable from the release stage, infer approval from a matching filename or restore a caller tool manifest as a trust root.

The authorization boundary is external: protect repository settings, required checks, tags, environments and workflow reviews independently. A workflow cannot prove its own review or stop an administrator from replacing both policy and expected values. In particular, do not grant publication or identity rights to jobs evaluating MSBuild, hooks or consumer configuration.

Treat `_container-build.yml` as a registry writer. Buildx pushes by digest to GHCR and any mirror **before** remote GHCR scans. Trivy blocks on HIGH or CRITICAL vulnerabilities or errors, checking `linux/amd64` then `linux/arm64`. A failure can leave a platform unchecked and writes at either destination despite missing outputs. Record destinations, digests, scanner version, policy, database freshness and each result or unknown. Hold unresolved digests and reconcile read-only. Do not infer rollback, mirror scanning or automatic collection of this evidence.

Every workflow under `.github/workflows/` and every Composite Action under `actions/` must satisfy:

- Default to `permissions: {}` or `contents: read`. Only the caller's signing job gets `id-token: write` and `attestations: write` together. The separate NuGet job exchanges OIDC for a temporary key. Only the publisher gets `contents: write`. All three privileged jobs use the protected `release` environment.
- Self-release runs `Release.Build` evidence operations only in read-only jobs. The candidate binds the verified tag, commit, workflow revision, run and producing attempt to the original package length and SHA-256, checksum-file digest and seal upload identity. All matrix legs must pass; only `files` supplies the bundle upload identity. Transport digests are not package hashes. A successful original push acknowledges the exact signed receipt; verification recomputes it before authorizing a GitHub-only continuation. Missing, stale or conflicting evidence stops publication. Never treat a duplicate as acknowledgement.
- `concurrency:` guard preventing overlapping release runs on the same tag (`cancel-in-progress: false` for release pipelines so mid-publish jobs are never abruptly severed).
- Every external Action or reusable workflow pinned to a 40-character lowercase hex commit SHA with an inline version comment. GitHub.com `$/` calls resolve at the defining workflow's commit. The reusable audit checks out `job.workflow_repository` at `job.workflow_sha` separately from the caller.
- Zero `${{ ... }}` expressions referencing inputs, branch/tag names, PR titles, or commit messages inside `run:` scripts; bind through `env:` and expand strictly as `"$VAR"`.
- Zero `continue-on-error: true` on security, verification, linting, or attestation steps.
- Clean pass of `actionlint` and `zizmor .github/workflows actions`.

The [self-release workflow](../../.github/workflows/release.yml) transfers package and sealed artifacts by immutable ID with digest mismatch treated as an error. The `files` matrix leg creates a verified Cosign v3 bundle named separately by sealed artifact ID; the remaining legs attest CycloneDX SBOMs for their specific packages. A new draft receives streamed uploads. A resumed draft must already have exactly the expected assets and bytes. Immediately before publishing, the action rechecks draft identity, inventory and the remote annotated tag. Restrict other writers: GitHub's draft update cannot lock the other resources in the same transaction. Enable immutable releases before the first tag.

On retry, `registry-confirm` reconstructs the signed receipt for attempt 1 of the same run. Both the original `registry-ready` output and the successful `publish-nuget` acknowledgement must match that receipt exactly. A lost response means hold, not push again. In the separate transfer drill, `witness.json` binds the producer proof to the seal; the original drill record also binds the bundle ID and digest. Neither is a registry acknowledgement, even when the artifact IDs match.

The public changelog verifies the OpenSSH principal locally. Neither its Markdown nor its JSON projection includes that principal. Optional contributor enrichment uses public GitHub handles from visible commits only and is the sole best-effort publication step.

---

## 5. Regular-Expression & Parsing Hardening

Read text from a single opened stream. Check the byte ceiling before allocation, require the
advertised bytes and probe for growth. Reject invalid UTF-8, count author inputs before trimming,
and distinguish missing optional files from unavailable storage. Checksum evidence covers the
original bytes, including any BOM. See [input budgets](../public/configuration-reference.md#input-size-and-encoding).

Preparation forwards validation failures to stderr. Report the diagnostic code and the expected
format or YAML location, not the rejected scalar, unknown key, fragment filename or parser exception
text. Apply the same rule after parsing: a missing tag or inconsistent baseline must not expose
the requested revision, raw Git stderr or rejected versions. Quote generated type and scope strings just like public prose so a registered identifier
cannot become a YAML null between authoring and preparation.

The v2 lock reader accepts only `schemaVersion` and `tools` at the root, `tool`, `version` and
`platforms` per tool, then `platform`, `executable`, `executableSha256`, `archive`, `archiveSha256`
and `source`. Reject duplicate decoded keys and null collection elements before selecting any tool.

- Anchor all strict identifier, SemVer, tag, digest, and namespace regexes with `\A...\z` (never `^...$` where `.NET` `$` matches before a trailing `\n`).
- Set explicit regex match timeouts on every compiled/generated regex to prevent catastrophic backtracking (`ReDoS`).
- Treat the complete immutable image reference as the signing identity, not merely its digest. `ImmutableImageReference` enforces the supported lowercase host and segmented repository grammar before preparation or sealing. Require the exact declared digest, one owner per reference and uniform registry coverage. Keep the caller's `subjects.sh` independent: exercise its image leg with literal valid and invalid names and a complete offline inventory, never with signing credentials.
- Reject relative path traversal (`..`), symlinks escaping staging directories, and non-normalized path separators when hashing or unpacking artifacts.
