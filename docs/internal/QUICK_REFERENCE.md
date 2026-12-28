# Quick Reference — Non-Negotiable Invariants

Fast, authoritative index of hard invariants for **`islamu-ngo/Release-Engineering`**. Every contributor and AI agent must uphold these rules without exception.

---

## 1. Platform Architecture & Layer Boundaries

- **Strict ISLAMU-Internal Scope:** Open-source (MIT) for transparency and trust, but strictly built and maintained for **`islamu-ngo/*` repositories only**. Never add multi-CI abstractions (GitLab/Jenkins/CircleCI), generic plugin ecosystems, or features not directly needed by an ISLAMU repository.
- **Zero Single-Product Hardcoding:** Even within ISLAMU scope, `ISLAMU.Release`, Composite Actions, and reusable workflows never hardcode one consumer repository's name (`Event`, `Configurator`), container image list, commit scopes, or OpenSSH namespace (`islamu.event.*`, `islamu.configurator.*`). Every per-repo input lives in the consumer's `eng/release/release.config.yaml` or explicit Action input.
- **Offline-First Layer 1:** Every local `islamu-release` subcommand (`preflight-commit`, `diff-contracts`, `prepare`, `seal-artifacts`, `verify-release-tag`, `verify-checksums`, `sync-public-changelog`) runs 100% offline with zero GitHub API calls once binaries are cached.
- **Build vs. Buy Discipline (`ADR-002`):** Delegate OpenAPI 3.0/3.1 diffing to **`oasdiff`**, Linux packaging (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk`) to **`nFPM`**, `.NET` tag versioning to **`MinVer`**, binary/directory SBOM generation to **`Syft`**, container CVE scanning to **`Trivy`**, and 3-persona changelog rendering to **`git-cliff`**. Never re-implement these subsystems in custom C#.

## 2. Cryptographic & Supply-Chain Invariants

- **Per-Repo Fulcio OIDC Isolation (`ADR-003`):** Cosign keyless signing and `actions/attest` execute **only** inside Composite Actions in the caller repository's job — never inside a cross-repo reusable workflow.
- **Evidence boundaries:** Verify issuer, exact caller workflow and tag, subject digest and predicate. Do not infer reproducibility, a SLSA level or inventory completeness. The offline tag authorizes source; post-publication countersigning authorizes checksums. Compare the verified archive with prior history before accepting the ledger.
- **Policy parity:** Follow the [visibility examples](../public/configuration-reference.md#preview-visibility). Omission removes prose, not range IDs. Only a compared family with no findings earns “unchanged”. Disabled, missing baseline, unsupported and failed comparisons do not.
- **Offline Human Trust Root:** Operator SSH private keys never enter Git repositories, `.env` files, or GitHub Secrets. Every consumer repository uses its own hierarchical namespace (`islamu.<repo>.release-checksums`) in `eng/release/trust/allowed-signers`.
- **No static signing secrets:** CI uses ephemeral OIDC (`id-token: write`) for Sigstore Cosign, GitHub SLSA attestations and NuGet Trusted Publishing (`NuGet/login`), plus built-in `GITHUB_TOKEN` for GHCR. Optional mirror settings (`CONTAINER_REGISTRY`, `CONTAINER_REGISTRY_USER`, `CONTAINER_REGISTRY_PASSWORD`) are separate. Never store long-lived API tokens.
- **Cryptographic Pinning Everywhere:** Pin all third-party GitHub Actions and reusable workflows to full 40-character commit SHAs (`# vX.Y.Z`), all Dockerfile `FROM` lines to `@sha256:...`, and all downloaded external binaries (`git-cliff`, `oasdiff`, `nFPM`, `Syft`) to SHA-256 digests in `toolchain.lock.json`.
- **Single-Read `TOCTOU`-Free Sealing:** Hash and stage files in one verified read pass; validate round-trip bytes before publishing a GitHub Release.
- **Fail-Closed Publishing & Tagging:** Reject lightweight tags, tag-object mismatches, non-draft existing releases, draft `.tag_name`/`.prerelease`/asset-identity mismatches, and moved tags.
- **Strict Regex Anchoring:** Anchor all security validation regexes with `\z` (never `$` where a trailing `\n` can bypass validation).
- **Zero-PII Release Context:** Invoke `git-cliff` strictly with `--no-exec` over an allowlisted JSON context containing zero email addresses, zero tokens, and zero embargoed drafts.

## 3. Workflow & Shell Safety

- **No Untrusted `${{ ... }}` in `run:`:** Pass all workflow inputs, git refs, tags, and outputs via `env:` and double-quoted POSIX Bash variables (`"$VAR"`).
- **Least-Privilege Permissions:** Declare top-level `permissions: { contents: read }` and elevate (`id-token: write`, `attestations: write`, `packages: write`, `contents: write`) strictly per job.
- **Static Audits Required:** Every `.github/` or `actions/` edit must pass `actionlint` and `zizmor .github/workflows actions`.

## 4. Build, Tooling, Testing & Style

- **Strict `.NET 10` Compiler Baseline:** `TreatWarningsAsErrors=true`, `EnableNETAnalyzers=true`, `AnalysisMode=Recommended`, `AllowUnsafeBlocks=false`, `RestorePackagesWithLockFile=true`. Never suppress warnings (`#pragma warning disable`, `[SuppressMessage]`, widened `NoWarn`) to force a green build.
- **Single-Project Serial Verification:** Run `.NET` builds and `TUnit` test projects one at a time in `Release` mode under the constrained profile (`ISLAMU_EXECUTION_PROFILE=constrained`, `-m:1 -nr:false`).
- **Tooling Languages:** Prefer direct commands, then C# (`.NET 10`) for automation. Keep Bash minimal and only for a documented [runtime constraint](GOVERNANCE.md#shell-exceptions-actions-githubworkflows-githooks). Never use ad-hoc Python or JavaScript/Node.js.
- **Adversarial Tests:** Security, verification, and sealing changes require negative invariant-breaker tests with independent literal expectations.
- **MIT Clean-Room IP:** Permissive runtime dependencies only (MIT, Apache-2.0, BSD, ISC); preserve third-party asset notices in `THIRD-PARTY-NOTICES.md`.
- **No `ABOUTME:` Headers & Dual-Track Docs:** Never generate `ABOUTME:` comments; update both `docs/public/` and `docs/internal/` when external contracts change.
