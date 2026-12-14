## Changes
<!-- Describe what changes were made and why in your own words. This "Changes" section must be human-written and not AI-generated. -->
-

## Issues
<!-- Link related GitHub issues or discussions. -->
- Fixes #

## Category
- [ ] Bug fix
- [ ] Improvement
- [ ] New CLI capability or contract differ
- [ ] Composite Action or reusable workflow update
- [ ] Toolchain / digest pin update
- [ ] Documentation
- [ ] Security hardening / supply-chain invariant

## Pre-Flight Self-Check
- [ ] One logical change (focused diff, no unrelated refactors or whitespace churn)
- [ ] No consumer repository names, image lists, or namespaces hardcoded in shared code/Actions
- [ ] All third-party GitHub Actions, container base images, and external binaries pinned by 40-char SHA or SHA-256 digest
- [ ] No untrusted `${{ ... }}` interpolation inside GitHub Actions `run:` blocks
- [ ] No warning suppressions (`#pragma warning disable`, `[SuppressMessage]`) introduced
- [ ] No hardcoded secrets, private keys, tokens, or PII committed
- [ ] Pre-submission check completed against [`AI_REVIEW.md`](https://github.com/islamu-ngo/Release-Engineering/blob/main/AI_REVIEW.md)

## AI Assistance
<!-- AI-assisted PRs that are human reviewed are welcome; please disclose so maintainers can review appropriately. -->
- [ ] AI was NOT used to create this PR
- [ ] AI was used (please describe below)

**If AI was used:**
- Tools used:
- How extensively:

## Testing & Verification
<!-- Record exact commands run and their outcomes. Target affected projects individually; never claim unexecuted checks. -->
- [ ] `.NET` build / TUnit tests (if `src/` or `tests/` changed):
- [ ] Workflow & Action lint (`actionlint` + `zizmor .github/workflows actions`, if `.github/` or `actions/` changed):
- [ ] Docs link & hygiene check (`git diff --check`, dual-track parity, if docs changed):

## Documentation Impact
Choose one and explain:
- [ ] Updated — both `docs/public/` and `docs/internal/` updated in this PR where external contracts, commands, configuration, or verification flows changed.
- [ ] Not needed — internal change that does not alter documented behavior.
- [ ] Deferred — docs impact exists and is intentionally split (include owner and follow-up issue below).

Details:

## Release & Downstream Consumer Impact
- [ ] Not applicable — no breaking change to CLI flags, `release.config.yaml`, manifest schemas, Composite Action inputs/outputs, or verification commands.
- [ ] Breaking change to CLI / config / manifest schema (documented in `docs/public/` and `docs/internal/`)
- [ ] Composite Action or reusable workflow contract / permission change (requires consumer SHA-pin rollout)
- [ ] Toolchain lockfile (`git-cliff`, `oasdiff`, `nFPM`, `Syft`, `Trivy`, `cosign`) digest update
- [ ] Trust root (`eng/release/trust/allowed-signers` / `rotation-history.md`) update

Details:

## IP / Clean-Room / Dependency Provenance
- [ ] Not externally informed and no third-party dependency or binary added/changed
- [ ] All added or updated dependencies/binaries are permissively licensed (MIT, Apache-2.0, BSD, ISC) and recorded in `THIRD-PARTY-NOTICES.md`
- [ ] No third-party proprietary or copyleft source code, snippets, scripts, or assets were copied into this MIT-licensed repository

Evidence:

## Contributor Agreement
<!-- Do not remove this section. PRs without the contributor agreement will be closed. -->
> [!IMPORTANT]
>
> - [ ] I have read and understood the [Contribution Guidelines](https://github.com/islamu-ngo/Release-Engineering/blob/main/CONTRIBUTING.md) and submit my contribution under this repository's [MIT License](https://github.com/islamu-ngo/Release-Engineering/blob/main/LICENSE).
> - [ ] I have searched [existing issues](https://github.com/islamu-ngo/Release-Engineering/issues) and [pull requests](https://github.com/islamu-ngo/Release-Engineering/pulls) to ensure this is not a duplicate.
> - [ ] I have verified all changes locally and recorded exact verification evidence above.
