# What the compiled architecture checks can promise

Last Updated: 2026-12-26 Europe/Brussels

## Review Metadata

- Mode: planning
- Subject: Release Engineering maintainers' responsibility for dependency evidence
- Workstream: asmresolver-migration
- Report kind: workstream provider-responsibility assessment
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-26
- Reviewed input: asmresolver-migration r2, `main` at `a8be43cf96919776b9889989310cb03fff894728` and separate qualification candidate `59c3e7ca9df8c5741c4baaa9cdecdb71d57a90d0`
- Supersedes: none

## Executive Summary

ISLAMU maintainers rely on two different promises: the build catches forbidden dependencies, and the delivered tool does not include the software used to test it. A reader that returns an incomplete list can make the first promise look true. A check that only counts our own assemblies can miss a violation of the second.

Require positive evidence for each promise. Reject incomplete inspection, check the actual package, and disclose that coverage and trimming tools still carry their own copies of Cecil. The qualification candidate checks package names and the runtime graph. Its existence is not proof of merge or of the contents behind a correct filename. A separate trial must establish what the standalone bundle reader can actually identify. Alignment with this plan is a technical assessment only, not implementation evidence, a release decision or authorization to publish.

## Scope

Test-time architecture and friend access, provenance of the test dependency, embedded resource bytes, packaged assemblies, SDK-generated standalone executables and privacy of diagnostics. No change to authorizations to publish, operator keys, network access for consumers or user-facing workflows.

## Claim Boundary

This is engineering stewardship, not a religious ruling, legal opinion, certification, upstream support guarantee or audit of every dependency. No claim is made about arbitrary third-party assemblies, all possible indirect calls or the behavior of unobserved releases.

## Findings

### IVSD-F001: A successful test must mean the relevant evidence was read

A reviewer may approve a dependency across layers if the only reference occurs in a generated method or in a signature with no executable body. Treating an unreadable method as absent has the same effect. ISLAMU controls how the test distinguishes valid omissions from missing evidence. Amanah requires withholding a clean result when the input needed to justify it is missing, even if this stops a build.

- **Lifecycle / severity / claim:** accepted for mitigation, high, prospective assurance risk rather than an observed false pass.
- **Domain / stakeholders / evidence:** technical governance; contributors, reviewers and maintainers relying on the CLI. E1 and E3, source and documentation review.
- **IVSD-M001:** retain independent known-positive and forbidden cases, compare identical inputs, reject incomplete traversal, and keep diagnostic output limited to the failed relation and reason. Release test owner to demonstrate a late read failure and a clean control. Escalate undiagnosed evidence loss to the maintainer before merge.

### IVSD-F002: Removing a declared dependency does not establish that it is absent

Operators need to know what they install. Coverage and trimming separately carry a library also used by the current tests. Neither a package list nor a successful install proves what files are in a release. ISLAMU controls its direct references, packaging and public statements, not the contents of future upstream tools. Transparent stewardship means reporting these differences instead of declaring the entire build free of Cecil.

- **Lifecycle / severity / claim:** accepted for mitigation, high, observed inventory distinction and prospective distribution risk, not evidence that a shipped package was contaminated.
- **Domain / stakeholders / evidence:** supply chain, commons and disclosure; downstream engineers, auditors and upstream authors. E1, E2 and E4, source and local artifact inspection.
- **IVSD-M002:** keep inspection private to tests, require a negative package control plus clean consumer evidence, reconcile licenses and runtime selection, and record bundled copies under their owners. Release test owner and dependency reviewer verify before merge. Escalate a shipping change, unknown provenance or unsupported rights to the steward before acceptance.

### IVSD-F003: Matching bytes somewhere in an executable are not a selected manifest

Auditors may mistake a byte-presence test for evidence about which dependency manifest an application uses. The provider controls both the strength of the comparison and its description. An embedded copy elsewhere could satisfy a search without being the designated file. Static bundle discovery also has limits. It does not authenticate a host or replace execution on that platform.

- **Lifecycle / severity / claim:** accepted for mitigation, high, prospective overstatement risk. No observed corrupt release.
- **Domain / stakeholders / evidence:** Amanah and transparent stewardship; release engineers and operators, E6 and E7, source and API review only.
- **IVSD-M003:** require a clean and negative trial on each supported target, including an unrelated copy of the expected bytes. Retain independent producer, inventory, integrity and native evidence. The qualification owner records any unsupported case before adoption. Keep the existing narrower check and describe its limits if the trial is conclusively unsuitable. Missing evidence is not a negative result.

### IVSD-F004: An architecture failure should not disclose the offending data

The current user-string assertion interpolates a whole literal. Broadening inspection to constants, attributes and embedded data could expose more than a contributor needs to diagnose the defect. ISLAMU controls what reaches public CI. Satr calls for identifying the rule and location without echoing the data or the developer's local paths.

- **Lifecycle / severity / claim:** accepted for mitigation, medium, observed diagnostic behavior and prospective disclosure risk; no claim that real data leaked.
- **Domain / stakeholders / evidence:** privacy and governance; contributors, reviewers, E1 and E6, source review.
- **IVSD-M004:** test owner verifies a synthetic sensitive marker never reaches assertion output, exceptions or retained summaries. Keep only bounded identifiers, origins, counts and diagnostic categories. Stop for steward review before broadening retention or exposing raw artifacts.

## Recommendations

Keep these obligations independently testable. Reject a blanket ban on Cecil anywhere in the cache: it would conflate build inputs with what operators receive. Trusting only the new library's own output would also leave the reviewer without an independent check. Use independently produced fixtures, compare both readers on the same captured bytes, and never silently downgrade a rejected structured check to a substring match.

## Stakeholders

Contributors need actionable failures. Reviewers need evidence tied to the exact candidate. Operators deserve accurate statements about their installations. Upstream maintainers retain authorship and control of their own releases; ISLAMU owns dependency selection and attribution.

## I-VSD Principles And Domains

[Repository principles](../README.md): Amanah links the green check to actual inspection. Transparent stewardship protects the right to assess third-party code. Sovereignty keeps local inspection independent of a new source or service. Minimal disclosure limits what an incident log exposes.

## Common Overlooked Failures And Outcomes

A coverage-provided assembly can keep stale references compiling. A working CLI can carry an unused test DLL. A corrupt body can be read only after module creation. Each case needs evidence distinct from a normal successful build.

## Validation Gaps

No candidate has been built or tested for this assessment. Runtime selection after removal, edge differences, malformed-input handling, actual package contents, coverage output, diagnostic privacy and bundle qualification on all four targets require execution evidence.

## Escalation Needed

No scholarly question arises from the stated internal change. Reopen review before expanding data collection, distribution, licensing obligations or trust. Seek qualified advice on rights disputes, and qualified scholarly authority for religious-legal questions. Do not waive failed technical evidence by reference to this report.

## Evidence Reviewed

- E1: `tests/Release.Cli.Tests/Architecture/` including `CompiledReferences.cs`, `AssemblyIlInspector.cs`, `ArchitectureBoundaryTests.cs` and `DependencyGraph.cs`; [testing contract](../../docs/internal/TESTING.md).
- E2: [central packages](../../Directory.Packages.props), [test lock](../../tests/Release.Cli.Tests/packages.lock.json), local restored asset inventories, DLL digests and CLI runtime manifest. Local observations are not a fresh build.
- E3: [AsmResolver module reading](https://docs.washi.dev/asmresolver/guides/dotnet/advanced-module-reading.html) and version 6.1.0 documentation on operand representations and lazy reading.
- E4: [notices](../../THIRD-PARTY-NOTICES.md), [IP policy](../../docs/internal/IP_GOVERNANCE.md), [offline project boundaries](../../docs/internal/adr/ADR-004-offline-project-boundaries.md), NuGet 6.1.0 manifests for the four AsmResolver components.
- E5: local `dev/active/asmresolver-migration/`, revision r1: `asmresolver-migration-plan.md` §§3, 5, 7 and 9; `asmresolver-migration-tasks.md` fixtures, supplier and review gates; `asmresolver-migration-context.md` ownership and evidence boundaries. These are review inputs, not public evidence of execution.
- E6: candidate `59c3e7c`, `tests/Release.Cli.Tests/Architecture/{ArchitectureBoundaryTests,PackageCensus}.cs` and `tests/Release.Cli.Tests/Conformance/{ToolInstall,StandaloneInventory,ReleaseHistoryTests,ToolPayload}.cs`. The resource test loads by name; the string assertion echoes the literal; the standalone check searches for bytes. Qualification scope is distinct from `main`.
- E7: [bundle reader and discovery limits](https://docs.washi.dev/asmresolver/guides/dotnet/bundles.html), [managed resources](https://docs.washi.dev/asmresolver/guides/dotnet/managed-resources.html), version 6.1.0 package API documentation. Capability evidence, not proof against ISLAMU binaries.
- E8: `asmresolver-migration` r2 plan §§3, 5, 6, 7 and 9, both ledger scopes and the context's separate branch baselines. Assessed trial outcomes, diagnostic controls and the requirement to check the producer revision.

## Missing Evidence

No newly packed release, production run, stakeholder interviews or independent operational audit. The proposed controls reduce specific risks, not all supply-chain risk.

## Context Inventory

ISLAMU operates an MIT-licensed internal release tool. The scope is controlled CI and local repository builds, without a new service, tenant model, personal-data store, AI decision, payment, moderation, ranking, consent flow or user interface.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-15 | None | draft | Selected a replacement for the archived reader | E1 to E4 |
| 2026-12-15 | draft | current | Revalidated the completed r1 triad against both accepted findings | E5 maps both mitigations to negative controls, clean controls and release evidence; implementation still unverified |
| 2026-12-26 | current | stale | Expanded inspection, disclosure and bundle trial scope | E6 and E7 invalidate the original mappings |
| 2026-12-26 | stale | draft | Reassessed evidence boundaries and affected stakeholders | Retained F001/F002, added F003/F004 |
| 2026-12-26 | draft | current | Revalidated both r2 scopes against all four mitigation obligations | E8 maps each to an independent control and a blocking decision; execution remains unverified |

## Planning Handoff

- Workstream: asmresolver-migration
- Status: current / plan-aligned
- Reviewed input: asmresolver-migration r2
- Findings and mitigations: IVSD-F001 → IVSD-M001; IVSD-F002 → IVSD-M002; IVSD-F003 → IVSD-M003; IVSD-F004 → IVSD-M004.
- IVSD-F001 / IVSD-M001: S2 to S6, S8, S11; tasks 1.1 to 1.4 and 2.1 to 2.3; D1 and R.
- IVSD-F002 / IVSD-M002: S1, S7, S9; tasks 1.2, 1.4, 2.2, 3.1 to 3.2; R and P.
- IVSD-F003 / IVSD-M003: S12; tasks 3.3 and 3.4; B and P. A failed trial must not be presented as a verified structured manifest.
- IVSD-F004 / IVSD-M004: S10; tasks 2.1 to 2.3 and 3.2; G2 and P. Both scopes retain their obligations through merged reconciliation.
- Escalations required before: merge if any named obligation is unproved; before implementation if responsibilities change.
- Refresh triggers: a different reader, release scope, trust source, diagnostic retention, test boundary or material change to mapped tasks or controls.
