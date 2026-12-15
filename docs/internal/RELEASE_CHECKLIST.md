# Release Checklist

Mandatory pre-tag and post-tag verification gates for cutting any release of **`islamu-ngo/Release-Engineering`**.

---

## Pre-Tag Gates

- [ ] Verify `runtime-closure` on Linux x64 and a successful `native-smoke` on each matching runner (`linux-x64`, `linux-arm64`, `osx-arm64`, `win-x64`). A cross-restore is not evidence that the trimmed tool runs. Check no ordinary project lock changed.

- [ ] **Distribution closure:** Run `ArchitectureBoundaryTests` on the candidate and reconcile `architecture-census.txt` with its commit, repository projects and packed first-party DLLs. No unclassified root, missing assembly, duplicate subject or CI-only executable may ship.

- [ ] **Branch Clean:** `main` is up to date with `origin/main` and working tree is clean (`git status`).
- [ ] **Build & Tests Green:** `src/Release.Cli/Release.Cli.csproj` builds cleanly in `Release` mode (`TreatWarningsAsErrors=true`, Trim/SingleFile/AOT analyzers enabled, zero suppressions) and `tests/Release.Cli.Tests/Release.Cli.Tests.csproj` (including IL/PDB boundary gates, `Verify.TUnit` snapshots, real-binary parity, and Worst Break adversarial suites) passes completely.
- [ ] **Formatting Clean:** `dotnet format whitespace Release.slnx --verify-no-changes --no-restore` reports zero diffs.
- [ ] **Publication Ledger:** Run `src/Release.Cli/bin/Release/net10.0/Release.Cli sync-public-changelog --check` from a fresh checkout after building. Even before the first release, require the generated page and empty manifest. Verify the CI `Check publication ledger` step ran and that the containing job is required on `main`.
- [ ] **Workflow Security Clean:** `actionlint` and `zizmor --offline --pedantic .github/workflows actions` pass with zero errors and zero unreviewed security findings. Run each `eng/ci/validate-*.sh` and `bash tests/Actions/*.sh` individually as in the [runbook](RELEASE_RUNBOOK.md).
- [ ] **Pinning Audited:** Every external GitHub Action and workflow uses a full commit SHA. `$/` references resolve within the defining commit. Verify all four tools with `islamu-release verify-tools --tools git-cliff,oasdiff,nfpm,syft`.
- [ ] **Release Intent:** Check the date, version, previous tag or initial base in `eng/release/inputs/<VERSION>/release.yaml`. Build `Release.Build` and run `dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- rehearse <VERSION>` after warming the caches. Confirm the reported SDK, package digest, tool version and five validated subjects.
- [ ] **Hosted Controls:** Verify immutable releases, `main` and `v*` protections, environment `release`, repository variable `NUGET_USER` and the matching NuGet Trusted Publishing policy for `release.yml`.
- [ ] **Zero Product Hardcoding:** Verified via `ArchitectureBoundaryTests` IL UserString scan that no consumer repo names, image lists, or foreign namespaces (`islamu.event.*`, `islamu.configurator.*`) exist in `src/Release.Cli` or `actions/`.
- [ ] **Docs Parity:** `docs/public/` and `docs/internal/` match every CLI command, schema field, Action input/output, and verification command shipping in this tag.
- [ ] **Third-Party Notices Current:** `THIRD-PARTY-NOTICES.md` reflects all pinned OSS binaries and managed `.NET` packages.
- [ ] **Trust Root Verified:** `eng/release/trust/allowed-signers` matches active entries in `eng/release/trust/rotation-history.md` with namespace `git,islamu.release-engineering.release-checksums`.

## Post-Tag Verification Gates

- [ ] **CI Pipeline Complete:** `.github/workflows/release.yml` succeeded across `preflight`, `build`, `prepare-and-seal`, all `sign-and-attest` legs, `registry-ready`, `publish-nuget`, `verify-acceptance` and `publish-release`. Confirm the receipt matches the original package, seal and bundle. On any uncertain write, follow the [read-only reconciliation procedure](RELEASE_RUNBOOK.md#if-publication-stops).
- [ ] **NuGet.org Verified:** `ISLAMU.Release` `<VERSION>` installs cleanly anonymously via `dotnet tool restore` in a clean temp directory and runs `dotnet tool run islamu-release -- --version`.
- [ ] **Cosign & SLSA Verified:** `cosign verify-blob` passed against `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>` and `gh attestation verify` passed for provenance and each archive's `--predicate-type https://cyclonedx.org/bom`.
- [ ] **Offline Countersignature Committed:** Sign `docs/internal/releases/<VERSION>/SHA256SUMS` locally under `islamu.release-engineering.release-checksums`. Verify with `islamu-release verify-checksums --require-signature`. Check the staged archive, including `.nupkg` and `SHA256SUMS.sig`, from a separate index export per the [runbook](RELEASE_RUNBOOK.md). Merge all members with both generated ledger files only after `sync-public-changelog --check` succeeds.
- [ ] **Downstream Rollout Tracked:** Confirmed Dependabot (or manual bump PRs for security fixes) updates `.config/dotnet-tools.json` and 40-char Action SHAs across consumer repos.
