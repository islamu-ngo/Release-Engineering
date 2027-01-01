# Verification & Trust Guide

Check each claim separately. A verified tag is available before the build. The offline signature over the resulting files is not.

Release-Engineering CI checks its own commit history with `preflight-range --target 5250ba3f965849cbb1713418206dfcfd2a3672da --head HEAD`. This fixed target is a commit-policy boundary for this repository, not a baseline for consumer releases or proof that a release was authorized.

Build failures identify the operation and distinguish a child exit from a timeout or output limit.
For ledger checks, `public_changelog_out_of_sync` means the checked projection needs reconciliation.
`checksum_signature_invalid` means the proposed addition failed signature verification. Stop and
check the approved signer policy rather than retrying with a broader key set.

| Proof | Signer | Mechanism | What It Proves |
|---|---|---|---|
| Source authorization | Enrolled maintainer | SSH-signed annotated Git tag (`git`) | Authorization of the tagged commit, not later build outputs. |
| CI evidence | Caller release job | Cosign signatures and GitHub attestations | The verified workflow identity signed the named checksum file or image, or attested the indicated predicate for a subject digest. This does not establish reproducibility, builder isolation or a SLSA level. |
| Offline asset approval | Enrolled maintainer after publication and online checks | `SHA256SUMS.sig` (`islamu.<repo>.release-checksums`) | Approval of the exact checksum bytes. Verify all listed files separately. |

Because the maintainer's private SSH key never touches GitHub Actions, even a compromised CI runner cannot forge a release tag or an offline `SHA256SUMS.sig` countersignature.

The architecture checks use embedded debug information to match authored files and namespaces to the four shipping assemblies. Reviewers check the one-type-per-file rule manually for nonshipping build and test code. Neither check authenticates a downloaded asset.

---

If a writer reports `output_exists_no_clobber`, inspect the existing destination and choose a fresh
one. An interrupted writer does not own another process's output. Storage failures require checking
permissions and available space, not changing the release content.

## Check the tools used to prepare a release

`ensure-tools`, `verify-tools`, `prepare` and `diff-contracts` each read the selected toolchain lock
once. A lock update applies to the next invocation. An explicitly configured lock must be readable
and valid even when comparisons are disabled. The CLI never substitutes embedded pins for a broken
override.

The CLI checks the executable SHA-256 immediately before each `git-cliff` or `oasdiff` launch,
including each shared OpenAPI specification. If the bytes change, stop and inspect the cache.
Provision a fresh cache rather than replacing the suspect file. For `oasdiff_spec_parse_failed`,
check both input specifications. For `oasdiff_execution_failed`, check the pinned tool and its
output privately. Neither error publishes partial findings or raw tool diagnostics.

## Provisioning the release tools

`ensure-tools` checks the downloaded archive against its SHA-256 pin before extraction. A ZIP,
`.tar.gz` or `.tgz` must contain exactly one file whose final name matches the pinned executable
case-sensitively. A second match in another directory is ambiguous. Unsafe paths or forbidden
links anywhere in the archive disqualify it, even after a match.

The download and the extracted executable each have a separate 256 MiB limit. The selected
bytes must match the declared member length and the executable SHA-256 pin before installation.
If extraction reports `toolchain_archive_invalid`, `toolchain_archive_unsafe_entry` or
`toolchain_archive_ambiguous`, check the upstream archive and reviewed pin together.
Do not manually install the first matching file.

## Step 1: Establish an Independent Trust Root

Use the exact release version and its lowercase `v` tag. For example, `1.2.3+one` must match `v1.2.3+one`, not `v1.2.3+two`, even though both have equal version precedence. Do not normalize these values through a package manager. Prerelease text is case-sensitive, and each of the three core numbers must fit in the range `0..2147483647`.

For the `ISLAMU.Release` tool package, check a narrower rule before tagging: the version without `v` must be at most 128 ASCII characters and cannot include `+` build metadata. Use `1.2.3` or a preview such as `1.2.3-rc.1`. Reject leading zeros in numbers (`01.2.3`, `1.2.3-rc.01`) and empty identifiers (`1.2.3-rc..1`). A valid general release tag such as `v1.2.3+one` is not eligible for this package. Do not drop the suffix to force a match.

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
3. The signed name, annotated object ID and target commit agree with the independently approved release. Use that commit when checking the release manifest.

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

For `SHA256SUMS` and every listed file, require SLSA provenance (`https://slsa.dev/provenance/v1`). Match the verified subject name and SHA-256 to the local bytes, not just the repository. For example, for the illustrative tag `v0.1.0` check `islamu-release-cli-0.1.0-linux-x64.tar.gz` against `islamu-ngo/Release-Engineering/.github/workflows/release.yml` at `refs/tags/v0.1.0`. Reject a different tag or a shared provider workflow in place of the caller.

```bash
gh attestation verify "<downloaded-artifact>" \
  --repo "islamu-ngo/<REPO>" \
  --source-ref "refs/tags/v<VERSION>" \
  --signer-workflow "islamu-ngo/<REPO>/.github/workflows/release.yml" \
  --predicate-type https://slsa.dev/provenance/v1
```

For each package paired with a `.cdx.json` in `release-packages.v1.json`, check the **package** again with the CycloneDX predicate. Compare its contents with the paired report. Checking the downloaded SBOM digest alone does not establish that pairing.

For staged CycloneDX JSON, the sealer requires `bomFormat: CycloneDX`, a nonblank `specVersion` and `metadata.component` with `type: file`, the exact package filename in `name`, and `sha256:<package digest>` in `version`. A report for another archive is rejected even when the catalog correctly hashes the report itself. This checks ownership, not whether the scanner found every runtime component.

```bash
gh attestation verify "<downloaded-package>" \
  --repo "islamu-ngo/<REPO>" \
  --source-ref "refs/tags/v<VERSION>" \
  --signer-workflow "islamu-ngo/<REPO>/.github/workflows/release.yml" \
  --predicate-type https://cyclonedx.org/bom
```

### D. Verify OCI Container Images by Digest

Check every expected image name, registry path and digest against `release-images.v1.json`, including any mirror. For each canonical reference verify the signature below and separately require image provenance under the same caller workflow, tag and SLSA predicate as in C, with that image name and digest as subject. Neither proof is a scan result.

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
> Until that PR merges, the repository does not supply the new countersigned archive and verified ledger. Online checks on a connected station do not substitute for required offline approval. Wait for the complete countersigned set.

Use a fresh checkout of the post-release archive, not the signed tag. Keep every member under `docs/internal/releases/<version>/` byte-for-byte, including NuGet packages, JSON and Markdown. A missing package, LFS pointer or line-ending conversion invalidates replay. New candidates are limited to 100 MiB (104,857,600 bytes) per Git archive member or a stricter repository limit. This storage policy does not change historical verification.

Prepared metadata, the generated `release-artifact-manifest.v1.json` and `SHA256SUMS` must each fit the metadata limit (16 MiB by default). Limits count encoded bytes, including the final newline, not characters or the combined size of the files. A file exactly at its limit is accepted. If a generated file exceeds its limit, the command refuses to publish the output directory. Historical verification uses the metadata and binary safety limits (16 MiB and 1 GiB by default), not the new-member Git limit.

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

### Read the offline ledger receipt

Use `islamu-release sync-public-changelog --check --json` for a read-only check. Require exit zero and one complete UTF-8 JSON object followed by LF. The six fields are `schemaVersion` (1), `command` (`"sync-public-changelog"`), `checked` (`true`), `releaseCount` (a nonnegative integer), `manifestPath` (an absolute local path) and `manifestSha256` (64 lowercase hexadecimal characters). Keep the receipt private. Never publish its path or parse the human summary.

Both ledger destinations must resolve to paths without control characters, including the checkout directory. The CLI rejects invalid paths before replacing either file. A `public_changelog_partial` error still explains how to recover; no receipt is emitted.

Without `--check`, `--json` reports an update with `checked: false`, even when no file changed. Reject failed commands and missing or incomplete receipts. Before relying on the inventory, match the digest against the exact manifest bytes, then parse those same bytes and compare the release count. A successful check alone cannot prove that a previously reviewed version was retained.

---

## Step 5: Inspect SBOMs

The producer's `conformance-census.txt` records local replay measurements, not release authorization.
For qualification, require the matching successful, unfiltered full suite and six distinct rows:
`0.1.0` and `0.1.1` for each of `ContainerPlatform`, `HybridApplication` and `ToolDistribution`.
The full suite builds the packaging host in each independently tagged ToolDistribution clone before
using it to package that version. Compact or filtered runs do not publish a census. Do not substitute
a pending file or a report from another invocation.

- **Container images:** Inspect Buildx SBOMs with `docker buildx imagetools inspect`. The caller signs the image digest and attests provenance separately.
- **Binary / WASM / Linux packages:** Inspect the published `*.cdx.json` CycloneDX SBOMs generated by `Syft` and listed in `release-packages.v1.json` and `SHA256SUMS`.

Compare required components, versions and target against independent expectations for the exact payload. Two historical macOS arm64 rehearsal reports matched their checksums but lacked `components`. A nonempty report can also describe the wrong version. Hold required evidence on either discrepancy. The self tool `.nupkg` declares `sbom: none`; its file provenance is not a CycloneDX claim.

For a Release Engineering self-release, expect `ISLAMU.Release.<version>.nupkg` without a predicate. The other four packages start with `islamu-release-cli-<version>-` and end in `linux-arm64.tar.gz`, `linux-x64.tar.gz`, `osx-arm64.tar.gz`, and `win-x64.zip`, one of each. Each archive owns `<archive-name>.cdx.json`. The five signing subjects are `files` and the four archive filenames. Five packages and four SBOMs alone do not establish that the right targets were released.

Before reporting a candidate, the read-only preparation job compares its actual signing subjects with the reviewed catalog. Replacing a matrix subject while retaining five subjects is refused without candidate output. The later signing-evidence and retry checks remain required.

For the self tool, the NuGet package is `ISLAMU.Release`, the command is `islamu-release`, and the entry assembly is `Release.Cli`. Producer tests compare the six neutral DLLs in the package with the corresponding publish files. They also check the four product assembly identities, entry point roles, first-party references and test-only friend grants. `Release.Infrastructure` contains the embedded lock and template under the logical names `Release.Cli.Resources.toolchain.lock.json` and `Release.Cli.Resources.cliff.base.toml`. These checks cover untrimmed assemblies from that build. They do not authenticate a downloaded package or replace verification of the signed checksums.

Producer builds declare central package versions in `Directory.Packages.props` and check dependency resolution through the existing lock files and CI restore policy. The `Async` suffix convention for explicitly `async` methods under `src/` and `eng/automation/` is a source naming rule, not evidence about the package's dependencies or contents.

For standalone archives, producer tests compare the designated dependency manifest inside the executable with the SDK's captured publish manifest. They check the runtime configuration and bundled assembly inventory separately from the SBOM. Finding the same bytes elsewhere in an executable does not count. Static inspection does not prove which code a native host executed or that a release was authorized.

Producer CI checks standalone dependencies in disposable caches with `runtime-closure`. After an ordinary CLI build on Linux x64, `warm-runtime-packs` provisions and verifies the reviewed packs for `linux-x64`, `linux-arm64`, `osx-arm64` and `win-x64` in the same NuGet cache. It uses the standalone publish settings without replacing the ordinary build's assets or lock files. Provisioning can require network access. It is not part of offline checksum verification and does not replace running each executable on its matching native runner.

## Check archive continuity before accepting an update

A consistent changelog can still omit a prior release. From the root of a trusted Release Engineering checkout, compare the proposed export with a separately retained, reviewed checkout:

```text
dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll ledger-update --baseline BASELINE_ROOT --candidate EXPORT --version VERSION --commit OID --cli CLI --history-signers HISTORY_SIGNERS --current-signers CURRENT_SIGNERS
```

Use absolute paths. Keep the two checkouts separate and the trusted CLI and signer files outside the export. Take the exact version and full peeled commit ID from the independently verified tag. `--history-signers` covers both historical and current keys for replay. `--current-signers` must authorize the new archive without relying on retired keys.

Supply each named pair once, in any order. Add `--bootstrap` only for the first release, with a reviewed empty ledger. A missing baseline is not an empty ledger. Exit `64` means invalid syntax, including positional inputs. Exit `1` means verification failed or evidence was unavailable. Require exit `0`: all prior releases and detached evidence must remain intact, with exactly the intended addition.
