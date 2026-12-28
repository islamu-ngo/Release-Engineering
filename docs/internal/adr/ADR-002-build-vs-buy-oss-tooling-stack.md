# ADR-002: Build-vs-Buy Permissive OSS Tooling Stack

- **Status:** Accepted
- **Date:** 2026-12-13
- **Owners:** Amir Akrari (`@amirakrari`)

## Context

Extracting `ISLAMU Event`'s full custom release codebase verbatim would have carried **~15,378 LOC of custom C#**, including ~1,700 LOC of custom OpenAPI diffing (`OpenApiContractDiffer`, `OpenApiReferenceResolver`, `OpenApiSecurityPolicy`), while `ISLAMU Configurator` additionally required Linux distro packaging (`package-desktop-arch.sh` pinned to an Arch host with `makepkg`), binary SBOMs, and dynamic `.NET` versioning beyond hardcoded `<Version>0.0.1</Version>`.

## Decision

Use permissively licensed specialists for commodity mechanisms. Pin downloaded tools by SHA-256 in `toolchain.lock.json` and managed dependencies by central version and per-project NuGet content hash. The original 4,000–5,000 line estimate was a planning assumption, not a measured result or acceptance target.

| Capability | Adopted Tool | License | Replaces |
|---|---|---|---|
| Changelog & 3-persona rendering | **`git-cliff`** (`2.14.2`) | MIT / Apache-2.0 | Custom git log parsers & Markdown renderers |
| OpenAPI 3.0 / 3.1 breaking-change diffing | **`oasdiff`** | Apache-2.0 | ~1,700 LOC of custom C# OpenAPI diffing & JSON Schema 2020-12 resolution |
| Linux native packaging (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk`) | **`nFPM`** | MIT | Arch-host-bound `makepkg` & distro-specific packaging shell scripts; runs natively on `ubuntu-24.04` |
| `.NET` assembly & package versioning from `v*` Git tags | **`MinVer`** (`8.0.0`) | Apache-2.0 | Hardcoded `<Version>` properties across `.NET` repos |
| Binary & directory CycloneDX/SPDX SBOMs | **`Syft`** | Apache-2.0 | Missing SBOM coverage for CLI, TUI, Desktop, and WASM archives |
| Container CVE scanning | **`Trivy`** | Apache-2.0 | Ad-hoc scanner wiring |
| Keyless signing & SLSA provenance | **`cosign`** & **`actions/attest`** | Apache-2.0 / MIT | Custom signing/provenance plumbing |
| Workflow linting & security auditing | **`actionlint`** & **`zizmor`** | MIT | Manual YAML review |
| Compiled reference inspection (tests only) | **`AsmResolver.DotNet`** (`6.1.0`) | MIT | Decodes IL and typed signatures without loading the inspected assembly. Platform metadata, string and PDB evidence stay independent. |

`ISLAMU.Release` retains **only** what no third-party tool provides: SHA-256 binary verification (`toolchain.lock.json`), ISLAMU commit/scope/embargo/fragment policy & zero-PII projection, narrow repo-specific differs (`.env.example`, JSON Schema, EF migrations, Configurator Definition Store), single-read `TOCTOU`-free sealing (`SHA256SUMS`, `release-images.v1.json`, `release-packages.v1.json`), offline OpenSSH namespace verification, and offline changelog sync.

## Popular Alternatives Explicitly Skipped

- **GoReleaser (OSS):** Has no `.NET` builder, and its `builder: prebuilt` capability (required to package `dotnet publish` artifacts from matrix builds) is gated behind paid commercial **GoReleaser Pro**. Using **`nFPM`** standalone (100% MIT, maintained by the GoReleaser team) plus `dotnet publish` + `Syft` + `cosign` + `actions/attest` provides superior `.NET` integration at zero license cost.
- **Cocogitto (`cog`):** Overlaps heavily with `git-cliff` (with weaker templating), does not understand ISLAMU's `publicScopes`/`engineeringScopes` or embargo rules, and attempts to own tag creation (conflicting with offline human SSH tag signing).
- **`release-please` / `semantic-release`:** Coupled to GitHub PR APIs and Node.js runtimes, violating offline provider neutrality and creating long-lived bot-token risks.
- **`GitVersion`:** Heavy GitFlow branch-calculation heuristics unnecessary when offline-signed `v*` Git tags + `MinVer` are the single source of truth.

## Consequences

- **Reader ownership:** AsmResolver replaces the archived direct Cecil dependency. The test project privately references `AsmResolver.DotNet` and locks `AsmResolver.PE`, `AsmResolver.PE.File` and `AsmResolver` at the same version. Coverage and ILLink can still supply Cecil as a tool file. Verify the compiled test references and packed CLI separately. Do not recover from a parser error by falling back to another reader.

- **Automation ownership:** Use the SDK for restore, pack, publish and tool installation. Keep the existing read-only verifier for closure, consumer smoke and original-attempt receipts. The Linux smoke shares its trimmed executable with the Action rehearsal. Keep repository policy adapters for Dockerfile digests, local Action paths and unsigned audit/build lanes: syntax linting and general-purpose audits alone did not reject all three cases. No additional build framework, distributed helper or CI provider is needed.
- **Positive:** Maintainers can change release policy without maintaining the OpenAPI comparison algorithm, Linux package formats, IL decoder or SBOM generator. Compare the maintenance cost of each replacement, not line counts across unrelated repositories.
- **Release identity:** Keep the [strict version and tag contract](../RELEASE_POLICY.md) distinct from package-manager ordering. Reconsider a library when it preserves case, numeric width and exact build identity without a second grammar or disproportionate distribution cost.
- **Trade-off:** External binaries must be pinned and verified strictly via `toolchain.lock.json` SHA-256 hashes and tested with real-binary parity suites.
