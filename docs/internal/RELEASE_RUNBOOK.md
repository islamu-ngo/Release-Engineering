# Release Runbook (Self-Dogfooding Operator Guide)

Step-by-step operator procedure for releasing **`islamu-ngo/Release-Engineering`** itself.

---

## 1. Prerequisites

- Clean checkout of `main` at the exact release commit (`git status` clean, all CI checks green).
- Your dedicated offline release SSH private key (`~/.ssh/islamu_release_ed25519` or hardware-backed FIDO2 key) corresponding to the public key enrolled in [`eng/release/trust/allowed-signers`](../../eng/release/trust/allowed-signers) (`SHA256:/+dDHXg2xUiZlIZgYV2gC6/UzxcrdCxC6b5egPbfJEw`).
- Linux with Bash, `jq`, `tar`, `zip`, `cosign` 3.1.6, `gh`, `sha256sum`, and `ssh-keygen`. Use the linter versions from the [developer guide](DEVELOPER_GUIDE.md).
- Protect `main` and `v*` tags, require CI and Workflow security, and enable immutable releases in repository settings **before** the first release. Restrict the `release` environment to release tags and configure reviewers.
- Set repository variable `NUGET_USER` to the NuGet account name. Configure NuGet Trusted Publishing for `islamu-ngo/Release-Engineering`, workflow `release.yml`, environment `release`. Never store an API key. Set `APPEND_CONTRIBUTORS=true` only to enable public handle credits.
- Commit `eng/release/inputs/<VERSION>/{release.yaml,summary.md}` before signing. Confirm the intended publication date and baseline in the [first-release example](../../eng/release/inputs/0.1.0/release.yaml). For later releases set `previousPublishedTag` to the previous published tag; remove the initial `baseCommitOid` unless pinning the same target explicitly. Keep author inputs out of the verified archive.

---

## 2. Pre-Tag Verification

Complete every item in [`RELEASE_CHECKLIST.md`](RELEASE_CHECKLIST.md), then confirm the target commit on `main`:

```bash
git checkout main
git pull --ff-only origin main
git log -n 5 --oneline
```

Verify local tests, workflow linting, and offline release preparation dry-run:

```bash
for gate in eng/ci/validate-*.sh; do "$gate" || exit 1; done
actionlint
zizmor --offline --pedantic .github/workflows actions
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
src/Release.Cli/bin/Release/net10.0/Release.Cli ensure-tools --print-paths
dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build
for suite in tests/Actions/*.sh; do bash "$suite" || exit 1; done
dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- rehearse 0.1.0
```

Substitute the intended version. The first run may need to restore runtime packs for all four RIDs. With warm caches, prefix the `dotnet run` command with `unshare --user --map-root-user --net --` to test offline operation on Linux hosts allowing user namespaces. The rehearsal confines the MinVer override to rehearsal subprocesses. It verifies the SDK and restored package digest in an isolated consumer, checks five packages and four paired SBOMs, validates all five signing subjects without requesting OIDC and removes its temporary workspace. It never tags or publishes.

Check the Git archive budget during rehearsal and again when sealing the real candidate. Each member must fit **100 MiB (104,857,600 bytes)** or any smaller repository limit. The binary safety ceiling of 1 GiB is not an archive allowance. Stop before tagging or publishing on failure; reduce the candidate and rehearse again. Do not omit files, force-add ignored output or substitute LFS pointers.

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
3. `prepare-and-seal` — runs `git-cliff --no-exec --offline`, generates `Syft` CycloneDX SBOMs, runs `build-package-manifest`, and executes two-tier streaming `seal-artifacts` to emit `release-packages.v1.json`, `release-artifact-manifest.v1.json`, and `SHA256SUMS`.
4. `sign-and-attest` — the `files` matrix leg signs and verifies `SHA256SUMS` with keyless Cosign OIDC under `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>` and attests file provenance. Four package legs use `actions/attest` v4 with their paired CycloneDX predicates.
5. `publish-nuget` — authenticates via NuGet Trusted Publishing OIDC (`NuGet/login`) and pushes `ISLAMU.Release.<VERSION>.nupkg` to `nuget.org`.
6. `publish-release` — verifies uploaded asset round-trip SHA-256 digests and publishes the GitHub Release atomically, followed by optional contributor enrichment.

NuGet and GitHub are not one transaction. If GitHub publication fails after NuGet succeeds, verify the existing package and rerun only failed jobs with the original sealed artifact and bundle. NuGet uses `--skip-duplicate`; this is not a content comparison. A complete matching draft can resume. Investigate partial drafts, moved tags and mismatched assets manually: never overwrite a release, replace assets or recreate a tag.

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

   Verify SLSA and each package's CycloneDX attestation using the [verification guide](../public/verification-and-trust.md) before countersigning. Keep all sealed files locally: `sync-public-changelog` checks the entire archive, not just its JSON manifests.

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
   ```bash
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog --check
   ```
   - Stage `docs/internal/releases/<VERSION>/**` (including the `.nupkg` and `SHA256SUMS.sig`), [`docs/public/changelog/README.md`](../public/changelog/README.md), and `docs/public/changelog/publication-manifest.v1.json` normally. Never stage a private key.
   - Export the index with `git checkout-index --all --prefix="<absolute-empty-directory>/"`. In that directory rerun `sync-public-changelog --check` with the already built CLI. Compare the exported file list and digests with the verified download, including detached evidence. Stop on any difference. Submit the archive and ledger together in a PR targeting `main` (`chore(release): record v<VERSION> sealed archive and changelog`).

---

## 6. Consumer Rollout

Once `v<VERSION>` is live on NuGet.org and GitHub Releases:
- Note the exact 40-character commit SHA of `v<VERSION>` (`git rev-parse "v<VERSION>^{commit}"`).
- Allow Dependabot to open bump PRs across `islamu-ngo/Event`, `islamu-ngo/Configurator`, and other ISLAMU repos — or open immediate bump PRs for urgent security releases.
