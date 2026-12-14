# Backlog (`dev/backlog/`)

`dev/backlog/` holds durable local work that a workstream deliberately did not absorb: quarantined pre-existing failures, deferred delivery contracts, and required follow-on waves.

An entry here is **not** implementation approval. Picking one up still goes through planning and explicit scope confirmation.

## Gitignore Policy

- Individual backlog entries under `dev/backlog/` are **gitignored** (`dev/backlog/*`).
- Only `dev/backlog/README.md` is tracked in Git to anchor the directory structure and priority conventions.

## Planned Platform Delivery Waves

High-level waves tracked for initial platform delivery (see [`docs/internal/ARCHITECTURE.md`](../../docs/internal/ARCHITECTURE.md#4-delivery-roadmap-waves-14)):

| Priority | Wave | Scope |
|---|---|---|
| **Wave 1** | Core `ISLAMU.Release` CLI | Extract and lean down `ISLAMU.Release` (~4,000–5,000 LOC), wire `oasdiff` / `git-cliff` / `Syft` via `toolchain.lock.json`, add `release-packages.v1.json`, and build `TUnit` adversarial + real-binary test suites. |
| **Wave 2** | Shared Actions, Workflows & `v0.1.0` | Author the 5 SHA-pinned Composite Actions, `_container-build.yml`, `_workflow-security.yml`, NuGet Trusted Publishing (`NuGet/login`), and self-release `v0.1.0`. |
| **Wave 3** | `ISLAMU Configurator` Adoption | Delete ~28.8k LOC legacy pre-PR1 release code & 179 stale fragments in `Configurator`; adopt `ISLAMU.Release`, `MinVer`, `nFPM`, `Syft`, and a thin ~160-line `release.yml`. |
| **Wave 4** | `ISLAMU Event` Cutover & Org Rollout | Cut `ISLAMU Event` over to `.config/dotnet-tools.json` + SHA-pinned Actions, then onboard `SecretKit`, `Control-Plane`, `PaaSKit`, and future repos. |
