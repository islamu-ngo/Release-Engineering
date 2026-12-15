# Verification & Trust Guide

Every release produced with **ISLAMU Release Engineering** uses a **split-trust security model** so adopters and operators can independently verify **two separate cryptographic proofs**:

| Proof | Signer | Mechanism | What It Proves |
|---|---|---|---|
| **Human Maintainer Authorization** | Enrolled Project Steward (offline Ed25519 or hardware FIDO2 SSH key) | Signed annotated Git tag (`git`) + post-release offline `SHA256SUMS.sig` (`islamu.<repo>.release-checksums`) | A human maintainer authorized this exact release commit and countersigned the exact sealed checksum manifest. |
| **Reproducible CI Build Provenance** | GitHub Actions Runner (ephemeral OIDC, zero static secrets) | Sigstore Cosign keyless bundles (`*.sigstore.json`) + GitHub SLSA attestations (`actions/attest`) | GitHub's hosted runner built these exact files and container digests directly from `<repo>/.github/workflows/release.yml@refs/tags/v<version>`. |

Because the maintainer's private SSH key never touches GitHub Actions, even a compromised CI runner cannot forge a release tag or an offline `SHA256SUMS.sig` countersignature.

---

## Step 1: Establish an Independent Trust Root

Use the exact release version and its lowercase `v` tag. For example, `1.2.3+one` must match `v1.2.3+one`, not `v1.2.3+two`, even though both have equal version precedence. Do not normalize these values through a package manager. Prerelease text is case-sensitive, and each of the three core numbers must fit in the range `0..2147483647`.

Never blindly trust an `allowed-signers` file bundled inside the same untrusted download you are verifying. Fetch `eng/release/trust/allowed-signers` from a known-good checkout or pinned commit of the target repository and compare the key fingerprint against `eng/release/trust/rotation-history.md`:

```bash
# Inspect enrolled keys and verify fingerprints against rotation-history.md
ssh-keygen -lf eng/release/trust/allowed-signers
```

Verify that the namespace on each line matches the target repository's hierarchical namespace:
- `islamu.release-engineering.release-checksums` for `islamu-ngo/Release-Engineering`
- `islamu.event.release-checksums` for `islamu-ngo/Event`
- `islamu.configurator.release-checksums` for `islamu-ngo/Configurator`

---

## Step 2: Verify the Signed Annotated Release Tag (Offline)

```bash
git -c gpg.format=ssh \
  -c gpg.ssh.allowedSignersFile=eng/release/trust/allowed-signers \
  verify-tag "v0.1.0"
```

Confirm that:
1. The tag is an **annotated** tag (`git cat-file -t v0.1.0` returns `tag`).
2. OpenSSH reports `Good "git" signature` from an enrolled principal in `allowed-signers`.

---

## Step 3: Verify Published Release Assets Online (Cosign + SLSA)

Download all published assets (including notes, contexts, manifests, packages, SBOMs, `SHA256SUMS` and `SHA256SUMS.sigstore.json`) into a new directory. Exclude GitHub's automatic source archives. Run steps A–C inside it. Use Cosign `3.1.6` for the keyless bundle and a current GitHub CLI for attestations.

### A. Verify `SHA256SUMS` with Keyless Sigstore Cosign

Replace `<REPO>` (`Release-Engineering`, `Event`, `Configurator`, etc.) and `<VERSION>` (`0.1.0`):

```bash
cosign verify-blob \
  --bundle "SHA256SUMS.sigstore.json" \
  --certificate-identity "https://github.com/islamu-ngo/<REPO>/.github/workflows/release.yml@refs/tags/v<VERSION>" \
  --certificate-oidc-issuer "https://token.actions.githubusercontent.com" \
  "SHA256SUMS"
```

### B. Verify Every Downloaded File Against `SHA256SUMS`

```bash
sha256sum --strict --check SHA256SUMS
```

### C. Verify GitHub SLSA Build Provenance Attestation

For any downloaded binary archive, Linux native package, or manifest:

```bash
gh attestation verify "<downloaded-artifact>" \
  --repo "islamu-ngo/<REPO>" \
  --source-ref "refs/tags/v<VERSION>" \
  --signer-workflow "islamu-ngo/<REPO>/.github/workflows/release.yml"
```

For each package paired with a `.cdx.json` in `release-packages.v1.json`, check the **package** again with the CycloneDX predicate. This is separate from checking the digest of the downloaded SBOM.

```bash
gh attestation verify "<downloaded-package>" \
  --repo "islamu-ngo/<REPO>" \
  --source-ref "refs/tags/v<VERSION>" \
  --signer-workflow "islamu-ngo/<REPO>/.github/workflows/release.yml" \
  --predicate-type https://cyclonedx.org/bom
```

### D. Verify OCI Container Images by Digest

Always pull and verify container images by the immutable `@sha256:...` digest recorded in `release-images.v1.json`, never by mutable tag alone:

```bash
cosign verify \
  --certificate-identity "https://github.com/islamu-ngo/<REPO>/.github/workflows/release.yml@refs/tags/v<VERSION>" \
  --certificate-oidc-issuer "https://token.actions.githubusercontent.com" \
  "ghcr.io/islamu-ngo/<image>@sha256:<digest>"
```

---

## Step 4: Air-Gapped Offline Verification (`SHA256SUMS.sig`)

Run `islamu-release verify-checksums --directory <bundle> --version <version> --tag <tag> --commit <oid> --require-signature` from the configured repository to check the complete bundle against the expected release. Use the full commit ID from the independently verified tag. A missing signature fails in required mode. Without `--require-signature`, only an absent signature can yield `signer=unsigned`; a present but invalid or foreign signature always fails. An unsigned result confirms consistency, not authorization.

> **Important Availability Note:** `SHA256SUMS.sig` is **not** created by GitHub Actions CI and is **not** included in the initial GitHub Release assets — because CI never holds the maintainer's private SSH key. After the GitHub Release publishes, the operator independently verifies `SHA256SUMS` via Cosign, signs it locally offline with `ssh-keygen -Y sign`, and commits it to the repository at `docs/internal/releases/<version>/SHA256SUMS.sig` alongside the post-release changelog sync PR.
>
> Until that post-release PR is merged, air-gapped environments should run Step 3A (`cosign verify-blob`) on an online verification station before transferring the verified assets.

Use a fresh checkout of the post-release archive, not the signed tag. Keep every member under `docs/internal/releases/<version>/` byte-for-byte, including NuGet packages, JSON and Markdown. A missing package, LFS pointer or line-ending conversion invalidates replay. New candidates are limited to 100 MiB (104,857,600 bytes) per Git archive member or a stricter repository limit. This storage policy does not change historical verification.

Once `docs/internal/releases/<version>/SHA256SUMS.sig` is present in the repository, verify completely offline with zero network access:

```bash
# Replace <repo-slug> with the repository slug (e.g. release-engineering, event, configurator)
ssh-keygen -Y verify \
  -f eng/release/trust/allowed-signers \
  -I "amirakrari@openislamu.org" \
  -n "islamu.<repo-slug>.release-checksums" \
  -s "docs/internal/releases/<version>/SHA256SUMS.sig" \
  < "docs/internal/releases/<version>/SHA256SUMS"
```

Then verify your transferred packages or archives against that countersigned `SHA256SUMS`:

```bash
(cd "docs/internal/releases/<version>" && sha256sum --strict --check SHA256SUMS)
```

Because each repository uses its own distinct hierarchical namespace (`islamu.<repo-slug>.release-checksums`), a signature generated for one ISLAMU repository will fail verification if replayed against any other repository.

---

## Step 5: Inspect SBOMs

- **Container images:** Inspect Buildx SBOMs with `docker buildx imagetools inspect`. The caller signs the image digest and attests provenance separately.
- **Binary / WASM / Linux packages:** Inspect the published `*.cdx.json` CycloneDX SBOMs generated by `Syft` and listed in `release-packages.v1.json` and `SHA256SUMS`.
