# Architecture Decision Records (ADRs)

Permanent record of foundational architectural choices for **`islamu-ngo/Release-Engineering`**, including context, options rejected, and consequences.

| ID | Title | Status | Summary |
|---|---|---|---|
| [`ADR-005`](ADR-005-comparison-evidence.md) | One selection for coverage and comparison | Proposed | Use the same endpoint evidence to count targets and produce findings. |
| [`ADR-004`](ADR-004-offline-project-boundaries.md) | Offline project boundaries | Accepted | Compile policy, orchestration, adapters and host separately while shipping one tool. |
| [`ADR-001`](ADR-001-three-layer-shared-release-platform.md) | Three-Layer Shared Release Platform | Accepted | Centralize release engine once (`ISLAMU.Release` + SHA-pinned Actions + thin consumer `release.config.yaml`) instead of copying release tooling across ISLAMU repositories. |
| [`ADR-002`](ADR-002-build-vs-buy-oss-tooling-stack.md) | Build-vs-Buy Permissive OSS Tooling Stack | Accepted | Delegate commodity parsing, packaging, SBOMs, and tag versioning to SHA-256-pinned MIT/Apache-2.0 tools (`git-cliff`, `oasdiff`, `nFPM`, `MinVer`, `Syft`, `Trivy`, `cosign`, `actionlint`, `zizmor`); reject GoReleaser Pro, Cocogitto, `release-please`, and `GitVersion`. |
| [`ADR-003`](ADR-003-composite-actions-oidc-identity-isolation.md) | Composite Actions for Per-Repo OIDC Identity Isolation | Accepted | Execute Cosign keyless signing and GitHub SLSA attestation inside Composite Actions in the caller's job rather than a cross-repo reusable workflow so Fulcio binds certificates to each consumer repository's exact workflow identity. |
