# Honest release evidence and safe operator recovery

Last Updated: 2026-12-30

## Review Metadata

- Mode: planning
- Subject: Release Engineering maintainability and operator contracts
- Workstream: release-maintainability
- Report kind: workstream provider-responsibility assessment
- Report status: current
- Disposition: plan-aligned
- Evidence cutoff: 2026-12-27 for planning; see the separately dated implementation evidence below.
- Reviewed input: release-maintainability r2, working tree based on `59c3e7ca9df8c5741c4baaa9cdecdb71d57a90d0`; E7 identifies the incoming revision and E10 the completed planning documents.
- Supersedes: none

## Executive Summary

A release steward needs to know what was checked, whether an earlier release disappeared and whether the file used next is still the one that passed. **The revised plan addresses all five duties at design level.** Keep the independent history comparison, require evidence of the exact bytes used, and treat machine results as private messages between processes. Never accept a successful update as a read-only check or a verification receipt as permission to publish.

A maintainer can receive a success message even though the release index they just wrote fails its own check. Other users can receive duplicated migration guidance, or discover only in a privileged job that a reference was unsuitable. The provider controls these decisions. It should reject contradictions early and preserve evidence that lets a different person check the result without trusting the producer's word.

The five local observations below do not demonstrate a bad public release. **Current / plan-aligned** means that each duty has a proposed control, an owner and a way to challenge the result. All five high-severity findings remain open. The next decision is technical alignment with the revised inputs, followed by user approval. Neither decision is granted here.

## Scope

CLI authors, offline verifiers, build maintainers and operators of ISLAMU repositories. Includes automation contracts, error reporting, test obligations and recovery. No change of release authority, signing identity, distribution channel, audience or commercial model.

## Claim Boundary

These are engineering duties under the [repository's value framework](../README.md). Local experiments support limited behavioral claims; source inspection supports design risks. Neither establishes stakeholder consent, hosted guarantees, religious rulings, compliance or certification.

## Findings

### IVSD-F001: Success must mean both public records can be checked

**Open, high, observed behavior.** A release steward entrusts the provider with a page and a machine inventory. An aliased destination left only the page while reporting success (E1, case 01). Amanah, responsible stewardship in operations, requires a truthful result even if the second write fails. The provider controls validation and messaging, not the availability of the operator's disk.

**IVSD-M001:** The filesystem and application owners reject conflicting destinations before writing, diagnose partial progress and prove repair by a read-only check. Preserve independent historical verification. Stop and involve the archive steward if previous evidence cannot be recovered; do not generate a new baseline to conceal the discrepancy.

**r2 revalidation (E2, E8, E10).** A first ledger may legitimately be empty. A missing explicit archive, inaccessible storage or disappearance of previously recorded history is different. The planned writer preserves the prior pair on refusal. If it has replaced one file, it reports partial progress and leaves repair to the operator rather than overwriting a competing edit. This assumes a private, single-writer checkout, not a transaction across files.

The CLI attests only to the selected snapshot. Build must require `checked: true`, verify the location under the correct independent root, and hash and parse the same captured bytes. A file can retain its path, length and release count while changing its contents. Task 17.1 challenges that case. Even a matching digest cannot establish continuity: compare each older record and detached file with separately retained evidence, then verify the one new release under the current signing policy. The ledger owner must demonstrate both the substitution refusal and the valid key-rotation case.

### IVSD-F002: An operator needs actionable errors without someone else's data

**Open, high, observed failure and prospective privacy risk.** The null-entry case exposed an exception trace, not evidence of leaked contributor secrets (E1, case 02). Raw child output and input fragments can contain private text. Satr, minimal disclosure, applies to stderr, receipts and test reports as well as changelogs. The provider controls which fields cross these boundaries.

**IVSD-M002:** CLI, Build and adapter maintainers return bounded category, operation and safe location, omit rejected content and preserve diagnostic distinctions. Prove with independently planted benign markers in both output streams. Any new publication of personal data or raw diagnostics needs steward privacy review before implementation.

**r2 revalidation (E1, E8, E9, E10).** A valid local path can contain a person's name. The requesting process needs the exact path to open a file; shared logs and published release notes do not. For both machine results, the test must show that a marked path reaches only its intended reader intact, without reproducing the marker in failure reports. A malformed receipt must not be echoed. Suppressing all errors would also harm operators: preserve the distinction between an out-of-sync ledger and an invalid signature using known diagnostic codes, not a child's arbitrary text. These are planned disclosure controls, not evidence that a leak occurred.

### IVSD-F003: Visible changes need one defensible interpretation

**Open, high, observed behavior.** Ambiguous trailers and nested roots changed the apparent meaning or number of changes (E1, cases 04 and 05). Release authors and downstream operators cannot reconstruct omitted guidance from a short summary. Amanah and fairness in information presentation require the same rules regardless of which supported command the author chose.

**IVSD-M003:** Policy and comparison owners require distinct trailer roles, unambiguous supported syntax, exact range membership and separate coverage states. Compare distinct targets, not deduplicated prose. Verify from real revisions and public projections. Hold if a new rule rejects previously reviewed history; no silent skip or history rewrite.

**r2 revalidation (E1, E4, E10).** Authors and consumers should see one finding for one migration selected twice, but two distinct files or independent findings must survive. One selection feeds coverage and comparison. Disabled, absent-baseline and failed comparisons cannot support an “unchanged” claim. The authoring and rendering controls also preserve range membership while withholding omitted prose. Rejecting ambiguous input costs authors a correction, but guessing which migration instruction counts would transfer that cost to downstream operators. Verify both the real Git range and rendered guidance.

### IVSD-F004: Verification must remain independent of provisioning

**Open, high, source-derived operational risk.** A cache error and a missing binary are distinct. Treating every error as a reason to provision removes the operator's opportunity to inspect unexpected changes (E3). Sovereignty means a cached offline verification remains usable without the network. Non-harm means the provider should not silently replace evidence.

**IVSD-M004:** Tooling owners separate absence, invalidity and inability to read, preserve verified pin identity per operation and check bytes again at use. Prove request counts and unchanged cache content in refusal cases. Any new online dependency of local verification or automatic repair needs a new review.

**r2 revalidation (E3, E9, E10).** An explicit provisioning request may transfer on a genuine miss. Verification never may. A conflicting race winner stays intact for inspection. One invocation uses one reviewed set of pins, but every launch still needs a fresh check, including the second scan of a different input with the same Syft path. Require zero requests for an initially rejected entry, no replacement of a competing installation, and no subsequent launch after substitution. A receipt is useful only from an independently trusted CLI. If the SDK-free adapter cannot enforce the handoff, the steward must hold it rather than allow a text fallback. Rechecking bytes is not a guarantee against a hostile host.

### IVSD-F005: A producer cannot grant itself publication authority

**Open, high, observed boundary mismatch plus source-derived assurance risk.** The signing check refused a reference accepted by sealing (E1, case 03). Independent refusal is valuable; late discovery wastes a protected run. A receipt proves only the transition it witnessed, not operator approval. Accountability requires keeping those distinctions visible to stewards and consumers.

**IVSD-M005:** Manifest, Build and assurance owners reject unsuitable identities before handoff while retaining independent checks, caller identity, original-attempt acknowledgement and no-replacement rules. Test invalid catalogs, substituted evidence, skipped obligations and unrelated failures. Escalate any proposed privilege, retry, live signing, registry or ownership change to the steward before action.

**r2 revalidation (E1, E4, E5, E8, E10).** Early image rejection saves a protected run but does not confer signing rights. A local transfer witness, a successful check and a registry acknowledgement serve different purposes. A lost response, duplicate or same-length substitute leaves recovery on hold. Only the exact acknowledged original permits the planned GitHub-only continuation, with no second registry push. The assurance owner must show the write transcript, intact caller-side checks and six distinct history observations from the selected revision. A synthetic drill cannot establish hosted identity, reviewer availability or external protection.

## Recommendations

Prefer early rejection with a named repair over silent normalization. Accept the cost of independent expectations rather than importing a producer's policy into its verifier. Reject automatic overwrite, copying arbitrary diagnostics into receipts, broadening a privileged job to run the CLI, or treating a passing synthetic test as authorization. The trade-off is more explicit input preparation and occasional manual recovery.

## Stakeholders

Authors need predictable validation. Contributors need their private data excluded. Operators need usable errors, preserving old evidence when a new candidate fails. Consumers and independent reviewers need replayable evidence. The repository owner controls permissions and adoption; a local maintainer cannot attest to external policy by changing a test.

## I-VSD Principles And Domains

Trust, privacy, fairness, sovereignty and accountability apply to interface defaults, technical design, evaluation, support, governance and portability. The project remains an internal open-source tool. Payments, ranking, moderation, AI-generated guidance, religious content and tenant administration have no changed provider decision.

## Common Overlooked Failures And Outcomes

A process crash can satisfy a loose nonzero assertion. A zero exit can hide a ledger overwrite. One valid reference cannot stand in for all subjects. A no-baseline comparison is not an unchanged result. Check status, observable bytes or side effects, and retained evidence together.

## Validation Gaps

The audit exercised disposable local data, not a live publication. Cross-platform path behavior, tool-request counts under new policy, independent receipt replay, CI selection and human recovery remain unproved for the proposed change.

Revalidation checked the mapping from each failure to its planned test and acceptance gate. It did not rerun the original audit, execute candidate code or observe operators recovering a partial update. Keep the two PR gates and integrated replay open. An unchecked path, a skipped case or an unrelated crash is not proof of safe refusal.

## Escalation Needed

No religious-legal issue identified. Any contested religious claim belongs to qualified Sunni scholarly authority. Technical review does not authorize changing protected environments, selecting a backup owner, disclosing data, replacing trusted evidence, publishing or deleting anything. Stop at the relevant owner if those boundaries change.

## Evidence Reviewed

- E1: Local `dev/report/release-engineering-maintainability.md`, SHA-256 `225feb63c039390c7c487bee01b51b5ed74344412685e30cca2a8f17be95c249`, five paired observations and source traces. Not a public attestation.
- E2: [Ledger](../../src/Release.Application/Operations/SyncLedger.cs), [writer](../../src/Release.Infrastructure/FileSystem/PublicChangelogSynchronizer.cs), [configuration](../../docs/public/configuration-reference.md).
- E3: [Cache](../../src/Release.Infrastructure/Tools/ToolchainStore.cs), [provisioning](../../src/Release.Infrastructure/Tools/ToolchainDownloader.cs), [security model](../../docs/internal/SECURITY_MODEL.md).
- E4: [Comparison](../../src/Release.Application/Strategies/ContractDiffPipeline.cs), [commit rules](../../src/Release.Core/Rules/CommitPolicyEvaluator.cs), [signing boundary](../../actions/sign-and-attest/subjects.sh).
- E5: [Test obligations](../../docs/internal/TESTING.md), [architecture](../../docs/internal/ARCHITECTURE.md), local reliability and migration handoff records. Source review, not rerun results.
- E6: Local canonical triad under `dev/active/release-maintainability/`, r1. SHA-256 of plan `e89853bb30a3c8bf1b84b0f1edc8e34d993a0df88510e47b27d0055c9729b643`, tasks `45715b4f15117683163d1d8783b6ec849aad54ff72bbf6d41cfe57b91a3a1dc9`, context `f05c1ed628f6a316fb8f76c5f0a4245af4e2dea720fd6c36cb80f3e5e3c85404`. These are review bindings, not release digests.
- E7: Incoming r2 files matched the stale handoff before revision. SHA-256 of the incoming assessment: `9a4cacb9cc30f618f1f8f023a5b352260867a25074b5082a8125a0ed0f67cce9`. E1 and the recorded working-tree diff matched the prior review. No fresh runtime evidence.
- E8: [Ledger result](../../src/Release.Application/Outputs/PublicChangelogSyncResult.cs), [command](../../src/Release.Cli/Commands/SyncPublicChangelogCommand.cs), [Build reader](../../eng/automation/Release.Build/Operations/LedgerUpdate.cs) and [rotation fixture](../../tests/Release.Cli.Tests/Conformance/LedgerUpdateTests.cs). The inspected command prints a count and path. The reader opens that path after the check. It already compares prior history; the new mode and byte binding are proposed, not implemented.
- E9: [Package producer](../../eng/automation/Release.Build/Operations/CliPackages.cs), [scanner calls](../../eng/automation/Release.Build/Operations/CliPackages.Inventory.cs), [preparation adapter](../../actions/prepare-and-seal/prepare.sh) and [Build runner](../../eng/automation/Release.Build/Program.cs). Source traces show why selection, later use and diagnostic disclosure need separate controls.
- E10: Completed r2 in `dev/active/release-maintainability/`. Reviewed plan §§3, 5, 7, 9 and 10, both PR ledgers including tasks 17.1 to 17.3, and the context handoff. The final column includes the privacy assertion and synchronized review state. These local SHA-256 values identify the files, not a release or approval.

| Planning artifact | E7: incoming r2 | E10: revalidated r2 |
|---|---|---|
| `release-maintainability-plan.md` | `756b65e5bd6846b0f7b37cb81ec39414bbbefd221525dbb6587a5e9b8f65f1ab` | `f62dac7b589249cdd29ac6011171f502d4ec9c15cd9854fa8f9e7014e70ac389` |
| `release-maintainability-tasks.md` | `b81918c6c8117baf9e88e14a50fe9096ffc36d4524ba5b613a7e12245e5c21f6` | `99ac701bc3fbf95f29951d4193aedb35a5045a7cd1b702bef23a93f5e241044a` |
| `release-maintainability-context.md` | `5fbc030f8a680c8ca907baf554e0c17e5217b888bdaa79cd7f01379f2599bb37` | `c39f1a174863192fbad03b78973a8ba7018b8b44ed9f63a9311c93d0d2cdddac` |

## Missing Evidence

No operator study, new release rehearsal, hosted identity observation, remote approval record or execution results for this programme. Absence of such evidence is not evidence of safety.

## Context Inventory

Scope supplied by the maintainer's refactoring request and audit. Current branch differs from the integration target. The provider owns parser behavior, evidence contracts, error channels and CI requirements; operators own historical source selection, approval, activation and remediation.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-27 | None | draft | Planning intake | E1 to E5 |
| 2026-12-27 | draft | current | Rechecked responsibilities against the two scopes, failure cases, controls and retained obligations | E6, plan §9. All five mitigations assigned; operational validation remains open. |
| 2026-12-27 | current | stale | CTO plan review changed the empty-history refusal and the evidence required at the ledger and tool handoffs. | r2 extends IVSD-M001 and IVSD-M004 to S17. Revalidate all five pairs against plan §9 in planning mode. E6 still identifies r1 only. |
| 2026-12-27 | stale | current | Revalidated all five pairs, including continuity, local path disclosure, launch identity and original-only recovery. | E7 to E10, plan §9 and both acceptance gates. Plan-aligned for r2; findings remain open. |

## Planning Handoff

- Workstream: release-maintainability
- Status: current / plan-aligned.
- Reviewed input: release-maintainability r2, E10. All five findings are open; no mitigation is certified as implemented.
- Escalations required before: fresh technical alignment and explicit user approval before implementation. Obtain steward review before any expansion of authority, new disclosure, runner exception or activation. No release approval inferred.
- Refresh triggers: material changes to responsibilities, evidence semantics, caller identity, disclosure, fallback, recovery, ownership, acceptance or mapped tasks. Check changed inputs against E10; status-only changes do not by themselves change the assessment.

Required plan mappings, checked against §9:

| Finding and mitigation | Scenarios | Tasks | Required evidence at implementation |
|---|---|---|---|
| IVSD-F001 / IVSD-M001 | S01, S15, S16, S17 | 1.1 to 1.3, 15.2, 16.2, 17.1 to 17.3 | Partial repair, signed replay, lost history and substituted bytes |
| IVSD-F002 / IVSD-M002 | S02, S06 to S08, S17 | 2.2, 6.2, 7.2, 8.2, 17.1 to 17.3 | Safe diagnostics, private marker confined to the intended reader |
| IVSD-F003 / IVSD-M003 | S04, S05, S11 to S14 | 4.2, 5.2, 11.2 through 14.3 | Real Git range, exact coverage, unambiguous public guidance |
| IVSD-F004 / IVSD-M004 | S09, S10, S17 | 9.1 to 10.3 and 17.1 to 17.3 | Request counts, retained winner, no launch after substitution |
| IVSD-F005 / IVSD-M005 | S03, S16 to S20 | 3.2, 16.2, 17.3, 18.2, 19.2, 20.3 | Independent subject, recovery, six histories and review routing |

## Local implementation evidence (2026-12-30)

These observations supplement the planning review. They do not amend its original evidence cutoff or confer release authority. The implementation uses a separately provisioned preparation host on an isolated runner. The caller still signs in its own protected job. A runner image or workflow change requires separate steward review.

| Duty | Reviewed local evidence | Decision still required |
|---|---|---|
| IVSD-M001 | Integrated consistency changes and d347e99: signed snapshots, page-only repair, private check receipts and same-length substitutions in both roots. ea1bfcb rejects invalid receipt paths before changing either file. | Check retained history on the integrated revision. |
| IVSD-M002 | f75506f, a82e3a4 and d347e99: bounded child diagnostics, typed failure propagation and private path markers checked through the CLI and Build. | Inspect retained hosted logs and access. |
| IVSD-M003 | 5a73e57 through faedbc0: shared comparison selection, explicit origins, validated author links and separate preview or retention. | Review the public rendering for the actual release. |
| IVSD-M004 | 35ff82a, 52f5724, 1d93ffc and faedbc0: missing-only provisioning, pinned selection and pre-launch checks. No transport pooling change: both measured runs made eight connection attempts. | Verify host provenance and job isolation before activation. |
| IVSD-M005 | 2221d2d, 1998b49, 7392f40, 0957337 and 9a4b284: independent archive checks, exact original acknowledgement and explicit assurance routing. | Confirm effective reviewer routing, full suite and the transferred release on all target runners before closure. |

All five findings remain open for integrated and operational evidence. No private machine paths, tool receipts or independent signing decisions belong in this record.
