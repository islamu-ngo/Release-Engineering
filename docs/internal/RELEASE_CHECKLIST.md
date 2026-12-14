# Release Checklist

Mandatory pre-tag and post-tag verification gates for cutting any release of **`islamu-ngo/Release-Engineering`**.

---

## Pre-Tag Gates

- [ ] **Branch Clean:** `main` is up to date with `origin/main` and working tree is clean (`git status`).
- [ ] **Build & Tests Green:** `src/ISLAMU.Release` builds cleanly in `Release` mode (`TreatWarningsAsErrors=true`, zero suppressions) and `tests/ISLAMU.Release.Tests` (including real-binary parity and adversarial invariant-breaker suites) passes completely.
- [ ] **Workflow Security Clean:** `actionlint` and `zizmor .github/workflows actions` pass with zero errors and zero unreviewed security findings.
- [ ] **Pinning Audited:** Every `uses:` in `.github/workflows/` and `actions/` uses a 40-character commit SHA; every external binary in `toolchain.lock.json` has a verified SHA-256 digest.
- [ ] **Zero Product Hardcoding:** Verified no consumer repo names, image lists, or foreign namespaces (`islamu.event.*`, `islamu.configurator.*`) leaked into `src/` or `actions/`.
- [ ] **Docs Parity:** `docs/public/` and `docs/internal/` match every CLI command, schema field, Action input/output, and verification command shipping in this tag.
- [ ] **Third-Party Notices Current:** `THIRD-PARTY-NOTICES.md` reflects any added or upgraded OSS binaries or managed packages.
- [ ] **Trust Root Verified:** `eng/release/trust/allowed-signers` matches active entries in `eng/release/trust/rotation-history.md` with namespace `git,islamu.release-engineering.release-checksums`.

## Post-Tag Verification Gates

- [ ] **CI Pipeline Complete:** `.github/workflows/release.yml` succeeded across `preflight`, `build`, `prepare-and-seal`, `sign-and-attest`, `publish-nuget`, and `publish-release`.
- [ ] **NuGet.org Verified:** `ISLAMU.Release` `<VERSION>` installs cleanly anonymously via `dotnet tool restore` in a clean temp directory.
- [ ] **Cosign & SLSA Verified:** `cosign verify-blob` passed against `https://github.com/islamu-ngo/Release-Engineering/.github/workflows/release.yml@refs/tags/v<VERSION>` and `gh attestation verify` passed on standalone binaries.
- [ ] **Offline Countersignature Committed:** `docs/internal/releases/<VERSION>/SHA256SUMS.sig` signed locally under `islamu.release-engineering.release-checksums`, verified offline with `ssh-keygen -Y verify`, and merged alongside `docs/public/changelog/README.md`.
- [ ] **Downstream Rollout Tracked:** Confirmed Dependabot (or manual bump PRs for security fixes) updates `.config/dotnet-tools.json` and 40-char Action SHAs across consumer repos.
