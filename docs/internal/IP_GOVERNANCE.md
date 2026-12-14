# Intellectual Property & Clean-Room Governance

**ISLAMU Release Engineering** (`islamu-ngo/Release-Engineering`) is distributed under the **[MIT License](../../LICENSE)** so every ISLAMU repository — whether AGPLv3 (`ISLAMU Event`) or MIT (`ISLAMU Configurator`, `SecretKit`, `Control-Plane`, `PaaSKit`) — can consume it without licensing friction, while keeping ISLAMU's entire release supply chain open for independent public inspection, auditing, and optional MIT forking.

---

## 1. License Boundaries

1. **ISLAMU-Authored Material (`MIT`):** All first-party C# source code, Composite Actions, GitHub workflows, schemas, scripts, and engineering documentation authored by ISLAMU or contributed via PR are licensed under MIT (`inbound = outbound`, no separate AGPLv3 CLA bot).
2. **First-Party Transfers from `ISLAMU Event`:** Core release-engineering modules extracted from `islamu-ngo/Event` (`eng/release/ISLAMU.ReleaseEngineering`) were authored by the Project Steward (Amir Akrari) and explicitly authorized for clean extraction under MIT into `islamu-ngo/Release-Engineering`. Event's AGPLv3 and Anti-SaaS license text are **not** carried into this repository.
3. **Third-Party Assets Retain Their Own Licenses:**
   - [`CODE_OF_CONDUCT.md`](../../CODE_OF_CONDUCT.md) is Contributor Covenant 3.0 under **`CC BY-SA 4.0`** with full attribution preserved.
   - [`assets/images/adopters/ISLAMU/`](../../assets/images/adopters/ISLAMU/LICENSE.md) are draft ISLAMU brand assets under **`CC BY 4.0`** (no trademark rights granted).
   - Complete notices live in [`THIRD-PARTY-NOTICES.md`](../../THIRD-PARTY-NOTICES.md).

---

## 2. Permissive Dependency & Toolchain Policy

Every runtime `.NET` package redistributed inside `ISLAMU.Release` and every external OSS binary pinned in `toolchain.lock.json` must satisfy:

- **Allowed Redistributed Runtime Licenses:** MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, Zlib, Unlicense, CC0-1.0.
- **Disallowed Redistributed Runtime Dependencies:** GPL, AGPL, LGPL (except build-time-only analyzers marked `PrivateAssets="all"` that never ship in build outputs), SSPL, BSL, Elastic License, or source-available / paid-Pro-gated tools (e.g., GoReleaser Pro features).
- **Zero Vendored Third-Party Source:** External binaries (`git-cliff`, `oasdiff`, `nFPM`, `Syft`, `Trivy`, `cosign`, `actionlint`, `zizmor`) are invoked as standalone SHA-256-verified executables — never copied into Git source.

---

## 3. Clean-Room Implementation Rules

- Never copy proprietary, copyleft, or unverified third-party code snippets, scripts, workflows, schemas, tests, or assets into this repository.
- When evaluating external open-source tools or competing release systems, document high-level functional behavior and architectural trade-offs only — never ingest external source code into implementation prompts or copy code into `src/` or `actions/`.
- Every PR adding or updating a NuGet package or external binary must verify its SPDX license and update [`THIRD-PARTY-NOTICES.md`](../../THIRD-PARTY-NOTICES.md).
