# Release Runbook (Self-Dogfooding Operator Guide)

Step-by-step operator procedure for releasing **`islamu-ngo/Release-Engineering`** itself.

**Pre-release hold:** This describes the current direct-push design, not an authorization or a successful hosted exercise. Keep NuGet local-only during qualification. Resolve the publication contract, qualify recovery and obtain separate steward approval before a real release.

---

## 1. Prerequisites

### Provision preparation independently

The runner steward publishes Release.Build from an independently reviewed checkout on a **build**
machine with the pinned SDK. Use a fresh private output directory and keep the RID restore lock
outside the checkout. For Linux x64:

```bash
dotnet publish eng/automation/Release.Build/Release.Build.csproj -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -m:1 -nr:false --artifacts-path "$PRIVATE/artifacts" \
  -p:NuGetLockFilePath="$PRIVATE/trusted.lock.json" --output "$PRIVATE/publish"
```

Compare the resolved dependencies and runtime packs with the reviewed Build lock and standalone
closure. Record the producer revision, SDK, RID and executable digest outside the release checkout.
Before an untrusted job can run, install the independently approved `Release.Build` executable as
`$RUNNER_TOOL_CACHE/islamu/release-build`. Protect the file, the tool-cache binding and all parent
directories from job writes. Start from a clean runner image on each run. Ordinary hosted images do
not provide this host. Self-release targets the dedicated `islamu-release-preparation` runner group.
Use only single-use, freshly provisioned Linux x64 runners. Do not reuse runners or writable caches
across jobs. A group name does not prove isolation: the auditor-level `self-hosted-runner` warning
requires steward verification of the runner lifecycle. Restrict group access to the authorized
release workflow, never pull-request jobs. Confirm actual access with the steward before activation.
The host validates the CLI inputs, then checks the event and checkout before a source build or identity probe. It checks the checkout again before sealing.
Without an eligible group member, preparation cannot run. There is no stock-runner fallback.
If the host is missing, incompatible or has changed, halt and restore the reviewed image. Never
bootstrap it from the candidate or use the caller checkout as a fallback.

- Clean checkout of `main` at the exact release commit (`git status` clean, all CI checks green).
- Your dedicated offline release SSH private key (`~/.ssh/islamu_release_ed25519` or hardware-backed FIDO2 key) corresponding to the public key enrolled in [`eng/release/trust/allowed-signers`](../../eng/release/trust/allowed-signers) (`SHA256:/+dDHXg2xUiZlIZgYV2gC6/UzxcrdCxC6b5egPbfJEw`).
- Linux x64 with Bash, `jq`, `tar`, `cosign` 3.1.6, `gh`, `sha256sum`, and `ssh-keygen`. Use the linter versions from the [developer guide](DEVELOPER_GUIDE.md).
- Protect `main` and `v*` tags, require CI and Workflow security, and enable immutable releases in repository settings **before** the first release. Restrict the `release` environment to release tags and configure reviewers.
- Set repository variable `NUGET_USER` to the NuGet account name. Configure NuGet Trusted Publishing for `islamu-ngo/Release-Engineering`, workflow `release.yml`, environment `release`. Never store an API key. Set `APPEND_CONTRIBUTORS=true` only to enable public handle credits.
- After review of the exact green commit, the release steward sets repository variable `RELEASE_ENGINEERING_SHA` to its full lowercase SHA. Do not derive approval from the tag event. Keep it fixed until that run has finished. The two read-only source launches require pristine checkouts of that commit, the same workflow revision and the same Action repository. This works before the first published tool. Do not run setup scripts that write inside the checkout before either launch.
- Commit `eng/release/inputs/<VERSION>/{release.yaml,summary.md}` before signing. Confirm the intended publication date and baseline in the [first-release example](../../eng/release/inputs/0.1.0/release.yaml). For later releases set `previousPublishedTag` to the previous published tag; remove the initial `baseCommitOid` unless pinning the same target explicitly. Keep author inputs out of the verified archive.

---

## 2. Pre-Tag Verification

If local tool verification fails, preserve the suspect cache and inspect the failing entry and permissions. Do not overwrite a mismatch or follow a link. Set `HOME` to a fresh private directory for `ensure-tools`, `verify-tools`, `prepare`, and `diff-contracts`. Use the same `HOME` and pins for all four commands so they share the default `$HOME/.cache/islamu-release/tools` cache. Run verification offline after provisioning. `--cache-dir` affects only `ensure-tools` and `verify-tools`; it does not redirect preparation or comparison.

After provisioning, run `src/Release.Cli/bin/Release/net10.0/Release.Cli prepare --version 0.1.0 --output-dir preview` with `preview` absent. Inspect [visibility, both contexts, Markdown and comparison coverage](../public/configuration-reference.md#preview-visibility). Verify the selected version's `changes/` entries correspond one-to-one with visible `Change-Id:` trailers. Correct conflicting IDs or missing guidance at the source. Never write author inputs into the countersigned archive.

For validation without review files, replace `--output-dir preview` with `--dry-run`. Only the status line survives. Both options together, neither option or a blank directory return `64` before repository discovery. Rehearsal needs retained output for sealing, so it uses `--output-dir` alone in its private workspace. Retention does not authorize signing or publication.

Reject build metadata before self-tagging. Independently verify the predecessor tag and its selection, or audit the initial base. `ReleaseRange` resolves one base; it does not establish a cumulative stable baseline across multiple candidates.

For retained output, create only a private parent. Pass its absent `prepared` child to `prepare --output-dir` and then to `seal-artifacts --prepared-dir`. Keep packages and their catalogs in the separate `--directory` stage. Use the absent `sealed` child for `seal-artifacts --output-dir` and verify that child before transfer. A failed operation can retry an absent destination; never remove a competing producer's output to retry.

Complete every item in [`RELEASE_CHECKLIST.md`](RELEASE_CHECKLIST.md), then confirm the target commit on `main`:

```bash
git checkout main
git pull --ff-only origin main
git log -n 5 --oneline
```

Provision the four runtime targets per [consumer conformance](TESTING.md#consumer-conformance). Verify local tests, workflow linting, and offline release preparation dry-run:

```bash
actionlint
zizmor --offline --pedantic .github/workflows actions
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
src/Release.Cli/bin/Release/net10.0/Release.Cli ensure-tools --json
dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity quiet
RELEASE_CONFORMANCE=full dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build
dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll validate .
dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- rehearse 0.1.0
```

Substitute the intended version. The first run may need to restore runtime packs for all four RIDs. With warm caches, prefix the `dotnet run` command with `unshare --user --map-root-user --net --` to test offline operation on Linux hosts allowing user namespaces. The rehearsal confines the MinVer override to rehearsal subprocesses. It verifies the SDK and restored package digest in an isolated consumer, checks five packages and four paired SBOMs, validates all five signing subjects without requesting OIDC and removes its temporary workspace. It never tags or publishes.

The local rehearsal uses the just-built Linux archive and a pre-archive executable digest. This checks packaging, **not** independent hosted approval. Consumers must obtain the reviewed revision and both digests separately from the transfer being verified.

Keep native rebuild results separate from [transferred-member qualification](DEVELOPER_GUIDE.md#dual-packaging-verification-nuget-tool--trimmed-single-file-binary). Inspect required SBOMs against known payload components, versions and targets before accepting them. Both historical macOS arm64 rehearsal reports matched their checksums but lacked `components`. An earlier manifest paired with a later executable also produced a plausible wrong-version inventory. Hold on missing or mismatched evidence.

Check the Git archive budget during rehearsal and again when sealing the real candidate. Each member must fit **100 MiB (104,857,600 bytes)** or any smaller repository limit. The binary safety ceiling of 1 GiB is not an archive allowance. Stop before tagging or publishing on failure; reduce the candidate and rehearse again. Do not omit files, force-add ignored output or substitute LFS pointers.

Record cumulative archive growth, fresh clone and offline replay time. Each signing leg downloads the full seal. Measure transfer volume and retention, and verify that the original bundle ID, digest and signed seal survive both matrix completion orders and interruption. Hold if required outputs are unavailable. Do not rediscover artifacts by name.

---

## 3. Cut and Push the Offline-Signed Annotated Tag

Replace `<VERSION>` (e.g., `0.1.0`):

```bash
git -c gpg.format=ssh -c user.signingKey="$HOME/.ssh/islamu_release_ed25519" \
  tag -s "v<VERSION>" "$(git rev-parse HEAD^{commit})" -m "Release v<VERSION>"

# Verify locally BEFORE pushing (both native git and islamu-release)
git -c gpg.format=ssh \
  -c gpg.ssh.allowedSignersFile=eng/release/trust/allowed-signers \
  verify-tag "v<VERSION>"

dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- \
  verify-release-tag --tag "v<VERSION>" --event-sha "$(git rev-parse HEAD^{commit})"

# Push the immutable signed tag to trigger .github/workflows/release.yml
git push origin "v<VERSION>"
```

---

## 4. Monitor the Release Pipeline

Watch `.github/workflows/release.yml` execute:
1. `preflight` — runs `islamu-release verify-release-tag` against `eng/release/trust/allowed-signers` and confirms no published release already exists for `v<VERSION>`.
2. `build` — packs `ISLAMU.Release` NuGet tool (version stamped by `MinVer`) and publishes trimmed self-contained single-file binaries (`linux-x64`, `linux-arm64`, `osx-arm64`, `win-x64`).
3. `prepare-and-seal` consumes the four **publish-derived** Syft reports from the pack job. Do not request a second scan over those files. The package builder scans each archive and the SDK publish manifest from the same attempt, binds the archive, member, manifest, producer and RID, and retains the manifest as evidence. This is not exhaustive binary discovery. Preparation runs `build-package-manifest`, `git-cliff --no-exec --offline` and `seal-artifacts` to emit `release-packages.v1.json`, `release-artifact-manifest.v1.json` and `SHA256SUMS`.
4. `sign-and-attest` — the `files` matrix leg signs and verifies `SHA256SUMS` with keyless Cosign OIDC under `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>` and attests file provenance. Four package legs use `actions/attest` v4 with their paired CycloneDX predicates.
5. `registry-ready` — a read-only job binds the original sealed package identity and upload ID/digest to the bundle ID/digest from the `files` leg. All five signing legs must succeed. Both readiness and acceptance compare the exact four SBOM-backed filenames and `files` against the original catalog; a matching count alone is insufficient.
6. `publish-nuget` — rechecks the tag and staged package. Only the original attempt authenticates via NuGet Trusted Publishing and pushes `ISLAMU.Release.<VERSION>.nupkg`. Only a successful push acknowledges the exact receipt.
7. `verify-acceptance` — independently rebuilds the receipt from the original job outputs and requires an exact match and successful dependencies. This read-only job does not query NuGet.
8. `publish-release` — downloads the seal and bundle by their original artifact IDs, verifies the tag, draft and uploaded bytes, then promotes once. Optional credits follow.

### If publication stops

NuGet and GitHub are not one transaction. **Push accepted** means the original command succeeded, not that the package is indexed, available or byte-identical after registry signing. A first-attempt job guard does not limit the client to one HTTP request. The push job does not select the repository SDK. Before any authorized external drill, independently verify the client and observe attempted requests at an isolated receiver. Staging is not the current receipt.

- If the reply was lost, a duplicate was reported, a job failed or evidence expired, **hold publication**. Do not retry the push, rebuild the same version, infer acceptance from a registry listing or create a release by hand.
- Reconcile read-only: record the run ID, original attempt, workflow revision, annotated tag object and commit. Check the original job results, package ID/version/length/SHA-256 and checksum-file SHA-256, seal and bundle artifact IDs and transport digests. Inspect NuGet status and any GitHub draft, body and assets without writing. Escalate unresolved differences to the release steward. Never replace a tag or asset.
- Only after confirmed original acceptance may a GitHub-only retry reuse the original outputs in the same run. Rerun only the failed verification or GitHub publication job and its downstream jobs. A fresh release can be created once; a complete matching draft can resume without uploading again. Stop on partial, changed or published state, or if any required job output is unavailable.
- An ambiguous upload acknowledgement stops promotion. A credit lookup or body update is optional: inspect the public release independently, never repeat publication to recover contributor credits. Rehearse locally with the `PublicationTests` and `PublicationRegistryTests` [Action suites](DEVELOPER_GUIDE.md#workflow--action-linting); they substitute disposable stores, not the receipt decision.

---

## 5. Post-Release Verification, Offline Countersigning & Changelog Sync

After the GitHub Release is live:

1. **Download and verify `SHA256SUMS` online with Cosign:**
   ```bash
   mkdir -p "docs/internal/releases/<VERSION>"
   gh release download "v<VERSION>" --repo islamu-ngo/Release-Engineering \
     --dir "docs/internal/releases/<VERSION>"

   cosign verify-blob \
     --bundle "docs/internal/releases/<VERSION>/SHA256SUMS.sigstore.json" \
     --certificate-identity "https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>" \
     --certificate-oidc-issuer "https://token.actions.githubusercontent.com" \
     "docs/internal/releases/<VERSION>/SHA256SUMS"
   (cd "docs/internal/releases/<VERSION>" && sha256sum --strict --check SHA256SUMS)
   ```

   Verify file provenance and each of the four archives' CycloneDX predicates using the [verification guide](../public/verification-and-trust.md) before countersigning. Keep all sealed files locally. The initial assets do not include the offline signature.

2. **Countersign `SHA256SUMS` offline under the hierarchical repository namespace:**
   ```bash
   ssh-keygen -Y sign \
     -f ~/.ssh/islamu_release_ed25519 \
     -n "islamu.release-engineering.release-checksums" \
     "docs/internal/releases/<VERSION>/SHA256SUMS"

   # Verify offline signature immediately via islamu-release verify-checksums
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- \
     verify-checksums --directory "docs/internal/releases/<VERSION>" --require-signature \
       --version "<VERSION>" --tag "v<VERSION>" --commit "$(git rev-parse 'refs/tags/v<VERSION>^{commit}')"
   ```

3. **Sync the public changelog ledger offline and open the post-release sync PR:**

   Use one writer in a private checkout. Compare every old version and member digest with the independently retained prior inventory. Stop on removal or change, even if both generated files agree. Record an explicit empty baseline for the first release.

   The CLI refuses to empty a populated ledger, but `--check` verifies only discovered archives. It cannot infer that an individual version is missing from a nonempty snapshot. An override only changes the verification location, not the public link root.

   Use matching trusted Build and CLI binaries. `ledger-update` requests `sync-public-changelog --check --json` separately for the reviewed baseline and export. Each private v1 receipt must report `checked: true` and identify an unlinked manifest beneath its own root. Build hashes one bounded capture before parsing those bytes and matching the release count. A changed byte invalidates the check even if every JSON value is identical. Stop on mismatch, inspect the checkout and repeat verification from trusted inputs. Never forward receipt paths to logs or retained reports.

   Each replacement is atomic, not the pair. `public_changelog_changed` means a destination no longer matched its snapshot. On `public_changelog_partial` or interruption, do not stage either output. Run the read-only check below, inspect both destinations and preserve any competing edit. Restore both reviewed files together or regenerate from unchanged, independently verified archives, then require a fresh successful check. Stop and involve the archive steward if history cannot be recovered.

   Resolve both ledger files under a checkout path without control characters. This is checked before any update. Even in `--json` mode a partial write reports recovery instructions on stderr and emits no success document.

   ```bash
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog --check
   ```
   - Stage `docs/internal/releases/<VERSION>/**` (including the `.nupkg` and `SHA256SUMS.sig`), [`docs/public/changelog/README.md`](../public/changelog/README.md), and `docs/public/changelog/publication-manifest.v1.json` normally. Never stage a private key.
   - Export the index with `git checkout-index --all --prefix="<absolute-empty-directory>/"`. In that directory rerun `sync-public-changelog --check` with the already built CLI. Compare the exported file list and digests with the verified **local archive after countersigning**, including `SHA256SUMS.sig` and the downloaded Sigstore bundle. Stop on any difference. Submit the archive and ledger together in a PR targeting `main` (`chore(release): record v<VERSION> sealed archive and changelog`).
   - Before approving the archive PR, compare that export to the previously reviewed checkout. A regenerated, internally consistent ledger alone cannot detect deletion. From the root of an independently trusted Release Engineering checkout run:

     ```text
     dotnet eng/automation/Release.Build/bin/Release/net10.0/Release.Build.dll ledger-update --baseline BASELINE_ROOT --candidate EXPORT --version VERSION --commit OID --cli CLI --history-signers HISTORY_SIGNERS --current-signers CURRENT_SIGNERS
     ```

     Use absolute paths. Keep the baseline separate from the export and the trusted CLI and signer files outside the export. Select the intended version and full peeled commit from the release decision. `HISTORY_SIGNERS` covers previously enrolled and current keys; `CURRENT_SIGNERS` authorizes only the new archive. Supply each named pair once in any order. Add `--bootstrap` exactly once for a reviewed empty first ledger, never to bypass missing or populated history.

     Require exit `0`. On `64`, correct the invocation; positional arguments are no longer accepted. On `1`, stop and investigate verification failure, including unavailable inputs, replaced prior evidence or an unexpected addition. Never regenerate the baseline from the candidate. This is a separate operator check, not automatic branch protection.

---

## 6. Consumer Rollout

After the archive PR merges, verify the ledger from a clean checkout and confirm availability of the intended distribution separately. Record the signed tag's exact target (`git rev-parse "v<VERSION>^{commit}"`). For each caller follow the [upgrade review](../public/getting-started.md#step-5-review-each-upgrade), including separate approval of protected settings. Measure first setup and upgrade effort separately.
