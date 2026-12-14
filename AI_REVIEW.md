# AI_REVIEW.md — Code Change & Pull Request Review Checklist

> **Audience:** Contributors | Reviewers | AI Agents
> **Status:** Authoritative
> **Source Anchors:** [`AGENTS.md`](AGENTS.md), [`PROJECTS.md`](PROJECTS.md), [`docs/internal/QUICK_REFERENCE.md`](docs/internal/QUICK_REFERENCE.md), [`docs/internal/SECURITY_MODEL.md`](docs/internal/SECURITY_MODEL.md)

Use this checklist before proposing, authoring, or accepting changes to `islamu-ngo/Release-Engineering`.

---

## 1. Scope & Layer Boundaries

- [ ] **Focused & Strictly ISLAMU-Scoped**: One logical change directly serving an `islamu-ngo/*` repository; no unrelated refactoring, speculative generic abstractions, external CI backends, or whitespace churn.
- [ ] **Zero Product Hardcoding**: No consumer repo names, image lists, scopes, or OpenSSH namespaces (`islamu.event.*`, `islamu.configurator.*`) hardcoded in `ISLAMU.Release`, Composite Actions, or reusable workflows.
- [ ] **Layer Respect**: Layer 1 (`src/ISLAMU.Release`) stays strictly offline-first and provider-neutral; Layer 2 (`actions/`, `.github/workflows/`) orchestrates CI cleanly without duplicating CLI business rules.
- [ ] **Build vs. Buy Respected**: No custom re-implementation of OpenAPI diffing (`oasdiff`), Linux packaging (`nFPM`), Git-tag `.NET` versioning (`MinVer`), binary SBOMs (`Syft`), or changelog rendering (`git-cliff`).

---

## 2. Cryptographic & Supply-Chain Security

- [ ] **Per-Repo OIDC Identity Intact**: Cosign keyless signing and `actions/attest` execute inside Composite Actions in the caller repo's job — never collapsed into a cross-repo reusable workflow.
- [ ] **Zero Static Secrets**: No private SSH keys, API tokens, passwords, or long-lived registry credentials in source, tests, fixtures, docs, or CI workflows.
- [ ] **Full Pinning**: Every third-party Action and reusable workflow is pinned to a 40-char commit SHA with a version comment; every container base image and downloaded binary (`toolchain.lock.json`) is pinned by SHA-256 digest.
- [ ] **Single-Read TOCTOU-Free Sealing**: Files are hashed and staged in one verified read pass; `SHA256SUMS` and manifest round-trip bytes are verified before publication.
- [ ] **Fail-Closed Tag & Release Guards**: Annotated tag verification, exact `refs/tags/v*` object matching, existing-release non-clobber checks, and draft `.tag_name`/`.prerelease`/asset-identity verification fail closed.
- [ ] **Strict Regex Anchors**: Security validation regexes use `\z` (never multiline/trailing-newline-vulnerable `$`).
- [ ] **Zero-PII Release Projection**: Allowlisted JSON context excludes contributor emails, private keys, tokens, and embargoed security drafts.

---

## 3. GitHub Actions & Shell Safety

- [ ] **No Untrusted `${{ ... }}` in `run:`**: All inputs, git refs, tags, and external values pass strictly through `env:` with double-quoted POSIX Bash expansions (`"$VAR"`).
- [ ] **Minimal Token Permissions**: Every workflow and job declares explicit least-privilege `permissions:` (`contents: read` by default; `id-token: write`, `attestations: write`, `packages: write`, `contents: write` scoped strictly to the single job that requires them).
- [ ] **Verified with Linters**: `actionlint` and `zizmor .github/workflows actions` pass with zero errors and zero unreviewed security findings.

---

## 4. Testing & Adversarial Invariants

- [ ] **Behavioral & Adversarial Coverage**: Security and sealing paths include negative / invariant-breaker tests (tampered byte, wrong namespace, lightweight tag, moved tag, non-draft collision, trailing newline injection, untrusted binary SHA mismatch).
- [ ] **Independent Expected Values**: Test assertions compare against independent literal specifications, never by repeating production formulas.
- [ ] **Real-Binary Parity**: Binary-backed integrations (`git-cliff --no-exec`, `oasdiff`, `ssh-keygen -Y`, `nfpm`, `syft`) are verified against real pinned binaries where applicable, not only mocked process runners.
- [ ] **Test Naming**: TUnit test method names clearly state scenario and outcome without trailing `Test`/`Async` noise.

---

## 5. Code Quality, Licensing & Documentation

- [ ] **No Warning Suppressions**: Zero `#pragma warning disable`, `[SuppressMessage]`, or widened `NoWarn` introduced to silence warnings.
- [ ] **Clean-Room & MIT Compatibility**: All new dependencies and binaries use permissive licenses (MIT / Apache-2.0 / BSD / ISC) and update `THIRD-PARTY-NOTICES.md` when applicable.
- [ ] **No Ad-Hoc Python / JS**: Tooling is strictly C# (`.NET 10`) or POSIX Bash.
- [ ] **Code Formatting & Style**: Complies with `.editorconfig` (file-scoped namespaces, LF endings, explicit types where non-obvious, zero `ABOUTME:` headers).
- [ ] **Dual-Track Docs Parity**: External contract, config, CLI, Action, or verification changes updated both `docs/public/` and `docs/internal/` in the same PR.

---

## 6. Verification Evidence Reporting

- [ ] **Exact Commands & Exit Codes**: Every executed build, test, linter, and link-check command is reported with exact pass/fail evidence.
- [ ] **Honest Omissions**: Any check not run is explicitly noted with technical justification; zero fictitious pass claims.
