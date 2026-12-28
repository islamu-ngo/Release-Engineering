# Dev Journal — Durable Findings

Chronological record of verified, non-obvious engineering findings for **`islamu-ngo/Release-Engineering`**. Append new entries at the top using [`FINDING_TEMPLATE.md`](FINDING_TEMPLATE.md).

See [`README.md`](README.md) for policy and [`PROMOTION_RULES.md`](PROMOTION_RULES.md) for when findings graduate to primary docs.

---

[2026-12-27 Europe/Brussels] Two valid destinations can name one file

**Context**: The publication inventory and public page are projections of the same signed archives.

**Symptom / Observation**: On `a8be43c` with the separate YAML prerequisite, setting both paths to `page.md` gave update exit 0 followed by `--check` exit 2. Only Markdown remained.

**Root Cause**: Containment was checked separately for each file. The second atomic replacement overwrote the first. Neither check established ownership of the pair.

**Resolution**: Resolve the complete layout before archive discovery. Preserve the observed manual sections, refuse conflicting changes and report partial completion without rolling back another writer. Exercise `PublicChangelogSynchronizerTests` with the Release test project's `--treenode-filter "/*/*/*PublicChangelogSynchronizerTests/*"`.

**Why This Matters for Future Work**: A successful rename establishes nothing about the other projection. Check both records and independently compare prior history.

**References**: `src/Release.Infrastructure/FileSystem/LedgerPaths.cs`, `docs/internal/RELEASE_RUNBOOK.md`.

**Promotion Consideration**: Operator guidance is in the runbook and configuration reference.

---

[2026-12-15 Europe/Brussels] — A successful restore is not a consumer check

**Context**: Rehearsal and CI both exercise the tool outside this checkout.

**Symptom / Observation**: At `6867b3d`, the checkout selected `10.0.404` and the external temporary parent selected `11.0.100`. The old rehearsal reported `Restore was successful.` then `Run "dotnet tool restore" to make the "islamu-release" command available.` and exited 1. Separately, `--add-source` with an empty candidate feed installed `0.0.0-alpha.0.16` from another configured local source and exited 0.

**Root Cause**: Neither consumer controlled every input to resolution. The checkout SDK pin did not apply to the temporary directory, and an additive source left other candidates eligible. The SDK observation alone does not establish a universal SDK defect.

**Resolution**: Pin the external SDK before invoking it, use a fresh manifest, CLI home, NuGet caches and sole local feed, compare package digests and invoke the tool. Run `dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/*RehearsalConsumerTests/*"` after building.

**Why This Matters for Future Work**: A version match alone cannot distinguish two builds of the same version.

**References**:
- `eng/automation/Release.Build/Operations/ConsumerSmoke.cs`
- `docs/internal/RELEASE_RUNBOOK.md`

**Promotion Consideration**:
- [x] Stays in journal only; the verification procedure is in the runbook.

---

[2026-12-15 Europe/Brussels] — Verify archived bytes from the Git index

**Context**: An operator needs to verify the complete countersigned bundle from a different checkout.

**Symptom / Observation**: Ordinary staging omitted `Sample.0.1.0.nupkg`. After restoring package inclusion alone, `release-context.v1.json` shrank from 4 to 3 bytes and `release-notes.md` from 22 to 19. Both SHA-256 digests changed.

**Root Cause**: `.gitignore:89` overrode the earlier archive inclusion. The global LF attributes also normalized text after sealing. Checking the original directory concealed both problems.

**Resolution**: Exempt only flat archived tool packages and disable conversion under the archive root. Run `dotnet test --project tests/Release.Cli.Tests/Release.Cli.Tests.csproj --configuration Release --no-build -- --treenode-filter "/*/*/*ArchiveRoundTripTests/*"` after building. Test the 100 MiB Git budget separately from historical verification.

**Why This Matters for Future Work**: A working directory is not evidence that a different checkout can recover every signed byte.

**References**:
- `tests/Release.Cli.Tests/Trust/ArchiveRoundTripTests.cs`
- `docs/internal/RELEASE_RUNBOOK.md`

**Promotion Consideration**:
- [x] Stays in journal only; operational guidance is in the runbook.

---

[2026-12-15 Europe/Brussels] — Match both workflow linters to GitHub self references

**Context**: The reusable gate and caller-owned signing jobs need same-commit references without floating branches.

**Symptom / Observation**: `zizmor` 1.33.1 reported `self-repository` on `./.github/workflows/_workflow-security.yml` (exit 12); rhysd/actionlint 1.7.12 did not accept the recommended `$/` form.

**Root Cause**: The two releases recognize different generations of GitHub.com workflow syntax.

**Resolution**: Pin the MIT kjanat/actionlint 1.17.1 archive by SHA-256, accept `$/` only for local paths and run `actionlint` plus `zizmor --offline --pedantic .github/workflows actions`. Both passed without exclusions.

**Why This Matters for Future Work**: Verify new versions against both nested reusable calls and same-commit Composite Actions before changing the pins.

**References**: `.github/workflows/_workflow-security.yml`, `eng/ci/validate-action-pins.sh`, `tests/Actions/validators.sh`.

**Promotion Consideration**: Stays in the journal and developer setup instructions.

---

[2026-12-13 Europe/Brussels] — Copy-and-adjust release code caused 28.8k LOC drift in ISLAMU Configurator

**Context**: Audited `/home/amir/ISLAMU/Github/Configurator` right after completing ISLAMU Event's release-engineering modernization (`PR #93`) to decide whether to copy Event's updated release tooling per repo or centralize it.

**Symptom / Observation**: Configurator still carried 28,843 LOC of stale pre-PR1 C# release theater, 179 orphaned `CHG-*.yaml` fragments, hardcoded `<Version>0.0.1</Version>`, an Arch-host-bound `makepkg` script, and zero automated release workflow — demonstrating how fast per-repo copies diverge and rot.

**Root Cause**: Duplicating release machinery into every product repository forces every cryptographic hardening fix, tool pin upgrade, and workflow audit to be ported manually $N$ times across repositories with different artifact shapes.

**Resolution**: Initialized `islamu-ngo/Release-Engineering` (MIT) as a dedicated three-layer shared release platform (`ADR-001`) backed by a permissive Build-vs-Buy OSS toolchain (`ADR-002`) and SHA-pinned Composite Actions for per-repo Fulcio OIDC identity isolation (`ADR-003`).

**Why This Matters for Future Work**: Never copy `ISLAMU.Release` code or duplicate release workflows into consumer repositories (`Event`, `Configurator`, `SecretKit`, etc.). Keep product repos strictly to Layer 3 thin declarative configuration (`eng/release/release.config.yaml`) and their own build job.

**References**:
- `docs/internal/adr/ADR-001-three-layer-shared-release-platform.md`
- `docs/internal/adr/ADR-002-build-vs-buy-oss-tooling-stack.md`
- `docs/internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md`

**Promotion Consideration**:
- [x] Promoted -> `docs/internal/adr/ADR-001-three-layer-shared-release-platform.md`, `ADR-002`, and `ADR-003` (2026-12-13)
