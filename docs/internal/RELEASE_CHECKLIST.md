# Release Checklist

Mandatory pre-tag and post-tag verification gates for cutting any release of **`islamu-ngo/Release-Engineering`**.

---

## Pre-Tag Gates

- [ ] **Branch Clean:** `main` is up to date with `origin/main` and working tree is clean (`git status`).
- [ ] **Build & Tests Green:** `src/Release.Cli/Release.Cli.csproj` builds cleanly in `Release` mode (`TreatWarningsAsErrors=true`, Trim/SingleFile/AOT analyzers enabled, zero suppressions) and `tests/Release.Cli.Tests/Release.Cli.Tests.csproj` (including IL/PDB boundary gates, `Verify.TUnit` snapshots, real-binary parity, and Worst Break adversarial suites) passes completely.
- [ ] **Formatting Clean:** `dotnet format whitespace Release.slnx --verify-no-changes --no-restore` reports zero diffs.
- [ ] **Workflow Security Clean:** `actionlint` and `zizmor --offline --pedantic .github/workflows` *(plus `actions` once Wave 2 lands)* pass with zero errors and zero unreviewed security findings.
- [ ] **Pinning Audited:** Every `uses:` in `.github/workflows/` and `actions/` uses a 40-character commit SHA; every external binary in `eng/release/toolchain.lock.json` v2 (`git-cliff`, `oasdiff`, `nfpm`, `syft`) has verified archive and executable SHA-256 digests.
- [ ] **Zero Product Hardcoding:** Verified via `ArchitectureBoundaryTests` IL UserString scan that no consumer repo names, image lists, or foreign namespaces (`islamu.event.*`, `islamu.configurator.*`) exist in `src/Release.Cli` or `actions/`.
- [ ] **Docs Parity:** `docs/public/` and `docs/internal/` match every CLI command, schema field, Action input/output, and verification command shipping in this tag.
- [ ] **Third-Party Notices Current:** `THIRD-PARTY-NOTICES.md` reflects all pinned OSS binaries and managed `.NET` packages.
- [ ] **Trust Root Verified:** `eng/release/trust/allowed-signers` matches active entries in `eng/release/trust/rotation-history.md` with namespace `git,islamu.release-engineering.release-checksums`.

## Post-Tag Verification Gates

- [ ] **CI Pipeline Complete:** `.github/workflows/release.yml` succeeded across `preflight`, `build`, `prepare-and-seal`, `sign-and-attest`, `publish-nuget`, and `publish-release`.
- [ ] **NuGet.org Verified:** `ISLAMU.Release` `<VERSION>` installs cleanly anonymously via `dotnet tool restore` in a clean temp directory and runs `dotnet tool run islamu-release -- --version`.
- [ ] **Cosign & SLSA Verified:** `cosign verify-blob` passed against `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>` and `gh attestation verify` passed on standalone binaries.
- [ ] **Offline Countersignature Committed:** `docs/internal/releases/<VERSION>/SHA256SUMS.sig` signed locally under `islamu.release-engineering.release-checksums`, verified offline with `islamu-release verify-checksums --require-signature`, and merged alongside `docs/public/changelog/README.md` via `sync-public-changelog --check`.
- [ ] **Downstream Rollout Tracked:** Confirmed Dependabot (or manual bump PRs for security fixes) updates `.config/dotnet-tools.json` and 40-char Action SHAs across consumer repos.
