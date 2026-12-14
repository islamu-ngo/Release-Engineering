# Release Runbook (Self-Dogfooding Operator Guide)

Step-by-step operator procedure for releasing **`islamu-ngo/Release-Engineering`** itself.

---

## 1. Prerequisites

- Clean checkout of `main` at the exact release commit (`git status` clean, all CI checks green).
- Your dedicated offline release SSH private key (`~/.ssh/islamu_release_ed25519` or hardware-backed FIDO2 key) corresponding to the public key enrolled in [`eng/release/trust/allowed-signers`](../../eng/release/trust/allowed-signers) (`SHA256:/+dDHXg2xUiZlIZgYV2gC6/UzxcrdCxC6b5egPbfJEw`).
- `cosign`, `gh`, `sha256sum`, and `ssh-keygen` installed locally.
- NuGet Trusted Publishing policy configured on `nuget.org` for package `ISLAMU.Release`, repository `islamu-ngo/Release-Engineering`, workflow `release.yml`, and environment `nuget-release`.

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
actionlint
zizmor --offline --pedantic .github/workflows
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet build tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build
dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- \
  prepare --version "<VERSION>" --tag "v<VERSION>" --commit "$(git rev-parse HEAD)" --output-dir "/tmp/release-dry-run-<VERSION>"
```

---

## 3. Cut and Push the Offline-Signed Annotated Tag

Replace `<VERSION>` (e.g., `0.1.0`):

```bash
git -c gpg.format=ssh -c user.signingKey=~/.ssh/islamu_release_ed25519 \
  tag -s "v<VERSION>" "$(git rev-parse HEAD^{commit})" -m "Release v<VERSION>"

# Verify locally BEFORE pushing (both native git and islamu-release)
git -c gpg.format=ssh \
  -c gpg.ssh.allowedSignersFile=eng/release/trust/allowed-signers \
  verify-tag "v<VERSION>"

dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- \
  verify-release-tag --tag "v<VERSION>" --expected-commit "$(git rev-parse HEAD^{commit})"

# Push the immutable signed tag to trigger .github/workflows/release.yml
git push origin "v<VERSION>"
```

---

## 4. Monitor the Release Pipeline

Watch `.github/workflows/release.yml` execute:
1. `preflight` — runs `islamu-release verify-release-tag` against `eng/release/trust/allowed-signers` and confirms no published release already exists for `v<VERSION>`.
2. `build` — packs `ISLAMU.Release` NuGet tool (version stamped by `MinVer`) and publishes trimmed self-contained single-file binaries (`linux-x64`, `linux-arm64`, `osx-arm64`, `win-x64`).
3. `prepare-and-seal` — runs `git-cliff --no-exec --offline`, generates `Syft` CycloneDX SBOMs, runs `build-package-manifest`, and executes two-tier streaming `seal-artifacts` to emit `release-packages.v1.json`, `release-artifact-manifest.v1.json`, and `SHA256SUMS`.
4. `sign-and-attest` — signs `SHA256SUMS` with keyless Cosign OIDC under `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>` and emits `actions/attest` SLSA attestations.
5. `publish-nuget` — authenticates via NuGet Trusted Publishing OIDC (`NuGet/login`) and pushes `ISLAMU.Release.<VERSION>.nupkg` to `nuget.org`.
6. `publish-release` — verifies uploaded asset round-trip SHA-256 digests and publishes the GitHub Release atomically.

---

## 5. Post-Release Verification, Offline Countersigning & Changelog Sync

After the GitHub Release is live:

1. **Download and verify `SHA256SUMS` online with Cosign:**
   ```bash
   mkdir -p "docs/internal/releases/<VERSION>"
   gh release download "v<VERSION>" --repo islamu-ngo/Release-Engineering \
     --pattern "SHA256SUMS" --pattern "SHA256SUMS.sigstore.json" \
     --pattern "release-artifact-manifest.v1.json" --pattern "release-packages.v1.json" \
     --dir "docs/internal/releases/<VERSION>"

   cosign verify-blob \
     --bundle "docs/internal/releases/<VERSION>/SHA256SUMS.sigstore.json" \
     --certificate-identity "https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>" \
     --certificate-oidc-issuer "https://token.actions.githubusercontent.com" \
     "docs/internal/releases/<VERSION>/SHA256SUMS"
   ```

2. **Countersign `SHA256SUMS` offline under the hierarchical repository namespace:**
   ```bash
   ssh-keygen -Y sign \
     -f ~/.ssh/islamu_release_ed25519 \
     -n "islamu.release-engineering.release-checksums" \
     "docs/internal/releases/<VERSION>/SHA256SUMS"

   # Verify offline signature immediately via islamu-release verify-checksums
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- \
     verify-checksums --directory "docs/internal/releases/<VERSION>" --require-signature
   ```

3. **Sync the public changelog ledger offline and open the post-release sync PR:**
   ```bash
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog
   dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- sync-public-changelog --check
   ```
   - Commit `docs/internal/releases/<VERSION>/**` (including `SHA256SUMS.sig`), [`docs/public/changelog/README.md`](../public/changelog/README.md), and `docs/public/changelog/publication-manifest.v1.json` in a PR targeting `main` (`chore(release): record v<VERSION> sealed archive and changelog`).

---

## 6. Consumer Rollout

Once `v<VERSION>` is live on NuGet.org and GitHub Releases:
- Note the exact 40-character commit SHA of `v<VERSION>` (`git rev-parse "v<VERSION>^{commit}"`).
- Allow Dependabot to open bump PRs across `islamu-ngo/Event`, `islamu-ngo/Configurator`, and other ISLAMU repos — or open immediate bump PRs for urgent security releases.
