# ADR-001: Three-Layer Shared Release Platform

- **Status:** Accepted
- **Date:** 2026-12-13
- **Owners:** Amir Akrari (`@amirakrari`)

## Context

ISLAMU maintains multiple repositories with heterogeneous artifact topologies:
- **ISLAMU Event:** 4 multi-arch OCI container images (`api`, `blazor`, `standalone`, `migration`), OpenAPI 3.x specs, `.env.example`, and EF Core migrations.
- **ISLAMU Configurator:** 14 cross-platform CLI/Terminal/Desktop/WASM packages (including Linux native packages) plus 1 OCI container image (`browser`), JSON Schemas, and a Definition Store.
- **Future ISLAMU Repositories:** `.NET` libraries (`SecretKit`, `PaaSKit`), orchestrators (`Control-Plane`), and any future ISLAMU documentation or web repositories.

Copying ISLAMU Event's release tooling verbatim into ISLAMU Configurator previously resulted in **28,843 LOC of stale, diverged pre-PR1 release code**, 179 orphaned `CHG-*.yaml` fragments, zero working release workflow, and high ongoing security maintenance drift whenever a cryptographic or publishing invariant was hardened in one repo.

## Decision

Establish **`islamu-ngo/Release-Engineering`** (MIT-licensed, strictly scoped as **ISLAMU-internal open-source infrastructure** rather than a general-purpose release product for outside organizations) as a **three-layer shared release platform**:

1. **Layer 1 (`ISLAMU.Release` / `islamu-release`):** A single `.NET 10` CLI (free of single-repo hardcoding, scoped strictly to ISLAMU's release needs) distributed both via **NuGet.org** (anonymous `dotnet tool restore`, published via NuGet Trusted Publishing OIDC) and as **self-contained single-file binaries** on GitHub Releases (for any future non-`.NET` ISLAMU repositories).
2. **Layer 2 (SHA-Pinned Composite Actions & Reusable Workflows):** Five Composite Actions (`preflight-tag`, `prepare-and-seal`, `sign-and-attest`, `publish-release`, `append-contributors`) plus two reusable workflows (`_container-build.yml`, `_workflow-security.yml`).
3. **Layer 3 (Thin Consumer Configuration):** Each product repository holds only `.config/dotnet-tools.json`, a 3-line `.githooks/commit-msg`, `eng/release/release.config.yaml`, `eng/release/policy/{release-policy,scope-registry}.yaml`, `eng/release/trust/allowed-signers`, and a ~120–180-line `.github/workflows/release.yml` owning only its product build job.

## Alternatives Rejected

- **Copy-and-adjust per repository:** Proven failure mode (28.8k LOC drift in `Configurator`); multiplies every security fix, tool bump, and workflow audit by $N$ repositories.
- **GitHub Packages NuGet feed:** Requires an authenticated PAT even for public repositories, breaking frictionless anonymous `dotnet tool restore` for contributors and CI.
- **Monolithic single reusable release workflow:** Forces all repos into one rigid build matrix and collapses Sigstore Fulcio OIDC identities into the shared repository's URL (rejected further in [`ADR-003`](ADR-003-composite-actions-oidc-identity-isolation.md)).

## Consequences

- **Positive:** Onboarding new `islamu-ngo/*` repositories drops from weeks of porting to under an hour; every security hardening fix rolls out across ISLAMU via reviewed Dependabot SHA-pin PRs; zero silent `@main` drift; strict ISLAMU-internal scope prevents unbounded feature bloat while MIT openness maximizes adopter trust.
- **Trade-off:** `Release-Engineering` sits in the shared supply chain and therefore carries strict CODEOWNERS, `actionlint`/`zizmor`, real-binary parity, and adversarial test requirements.
