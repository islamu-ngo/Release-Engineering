# Release reliability: what an operator can responsibly claim

Last Updated: 2026-12-20

## Review Metadata

- Mode: implementation traceability and planning consistency
- Subject: Release Engineering evidence, offline operation and trusted automation
- Workstream: release-reliability
- Report kind: implementation-traceability
- Report status: current
- Disposition: local evidence only; hosted acceptance open
- Evidence cutoff: 2026-12-20
- Reviewed input: RR2 local automation candidate based on `a8be43cf96919776b9889989310cb03fff894728`; historical RR1 review at `2630485bf560e3f29b5fc32ec21d3fd32d273e63`
- Supersedes: none; complements [the original shared platform assessment](i-vsd-shared-release-platform.md)

## Executive Summary

An operator needs to know which bytes were checked, which comparisons actually ran, and whether a previous publication can be resumed. A successful command is misleading if it verified another configuration or never compared anything. Contributors also need the same disclosure policy wherever their words enter the release. The provider controls these choices; a downstream user cannot reconstruct omitted evidence.

Prioritize complete archive recovery, reproducible tool execution, deliberate source selection, safe publication text and conservative recovery before the first tag. Keep the offline tool separate from the C# job host. A runner may start the verified host with one command; that is not permission to move policy into the launcher. The review assesses the design, not operational assurance.

## Scope

Self-release, consumer configuration, offline verification, notes, package and image evidence, automation delivery, failure reporting and maintenance. Downstream migrations, production release actions, legal advice and religious rulings are outside this review.

## Claim Boundary

Level 2: design analysis. Level 3: implementation traceability to this baseline, including local observations. No independent stakeholder study, hosted operational validation, scholarly determination or certification. The provider is responsible for clear limitations even where GitHub and NuGet control remote behavior.

## RR2 implementation assessment

This update evaluates the local implementation, not a deployment. No finding is closed by a passing fixture. RR2 retains the earlier obligations below but does not require migrating every launcher to C#. The [required checks](../../docs/internal/TESTING.md#required-check-inventory) and [operating procedure](../../docs/internal/RELEASE_RUNBOOK.md) identify who can establish the remaining evidence.

The [local conformance cases](../../docs/internal/TESTING.md#consumer-conformance) now exercise three two-version histories. The offline suite passed 484 cases without skips against the local patch on `a8be43c`. This includes the signed notes control, not an additional release shape. A separately reviewed baseline detects loss of an archive even when both public projections were regenerated. A valid checksum alone did not establish the right SBOM or a meaningful inventory. The sealer now checks the embedded subject, while the tests check actual payloads and publish-derived components, including the macOS inventory. These checks do not establish native macOS behavior or independent builder provenance.

| Obligation | Evidence at the local boundary | Remaining responsibility |
|---|---|---|
| F101 / M101 | Real local-feed installation and signed archive replay in fresh workspaces; changed notes rejected without changing the public ledger. | CLI maintainer checks the final candidate and archive capacity. |
| F102 / M102 | Public projection tests and handle-only credits; malformed and ambiguous responses cannot replace a body. Successful tag verification does not print the signer in hosted preflight. | Policy owner reviews disclosure and actual hosted logs. |
| F103 / M103 | Independent expectations distinguish disabled, compared and changed inputs; narrowing and version controls remain in the offline CLI. | Consumers validate their actual sources before enabling comparisons. |
| F104 / M104 | Reviewed producer identity and archive/executable checks; exact caller signing subjects. A lost response and same-size replacement produce no GitHub write in the disposable store. | Steward verifies protected settings, hosted caller certificates, original-attempt recovery and authority over independent pins. |
| F105 / M105 | Serial SDK builds, native Linux execution, four-target dependency closure, bounded job entry points and disposable hook checks. No new helper or library. | Build owner verifies native runs on remaining targets and operator burden before adoption. |

## Findings

### IVSD-F101 · A checkout must be as useful as the original workspace

An air-gapped operator cannot verify an incomplete archive. The repository's ignore rules and the temporary SDK selection both affect whether evidence can be reproduced by someone else. The maintainer controls what is staged, how the exact tool is exercised and which configuration was honored.

**Open · high · reproducibility gap · Amanah and promise-keeping · technical/operations.** E1/E2, level 3. **IVSD-M101:** materialize an independent tree, verify every archived member and signature, pin the temporary consumer SDK, reject erroneous explicit selections and distinguish partial evidence from a complete verification. The CLI maintainer owns tests before tagging. Escalate missing bytes or an exceeded storage budget to the release steward; do not silently shrink the evidence.

### IVSD-F102 · Disclosure must not depend on where someone wrote the text

A contributor can reasonably expect the same publication controls for a summary and a fragment. A later credit update is not a reason to expose private author metadata in durable files. The provider controls the projection into both machine and human outputs, not the contents of all Git history.

**Open · high · privacy design gap · Satr and non-harm · design/governance.** E1/E3, level 3; no observed real disclosure. **IVSD-M102:** validate one public projection before writing, avoid rejected content in diagnostics and keep optional public handles separate from sealed files. The policy owner checks symmetric fixtures and output bytes. Refer any real exposure to the private disclosure process, not a public test case.

### IVSD-F103 · “No changes” requires an actual comparison

An operator may skip necessary upgrade work if an unevaluated contract reads as unchanged. The actual configured input and decision direction matter, especially when restricting valid inputs. The maintainer chooses the language, coverage state and version gate; consumers choose their declared targets.

**Open · high · inaccurate evidence risk · Sidq and non-deception · design/evaluation.** E1/E3, levels 2–3. **IVSD-M103:** identify unevaluated and unsupported cases, retain actual endpoints, test semantic witnesses, and reconcile human and machine outcomes. The contract owner must obtain consumer confirmation before enabling an unsupported source or claiming broader compatibility.

### IVSD-F104 · Release identity must survive retries and a change of implementation language

An operator cannot treat a registry conflict as proof of the original build. Likewise, a shared job helper is useful only when its origin is independently established and the authority to sign remains with the consumer. Replacing Bash with C# alone proves neither.

**Open · high · operational and authority risk · Amanah and accountability · technical/governance.** E2/E4, levels 2–3; no observed inconsistent production release. **IVSD-M104:** require original attempt evidence, reconcile uncertain writes without replacement, preserve independently checked transfers and caller-owned signing, and reject an unverified helper before privileged execution. The release steward owns the hosted acceptance decision. Stop for missing origin, uncertain publication or changed job authority.

### IVSD-F105 · Sustainable operation is part of keeping the offline promise

Unbounded waits, incomplete outputs, dependence on a developer's shell or a verification gate that no longer inspects moved code shift the maintenance cost onto downstream operators. Single-maintainer capacity is a constraint, not a reason to claim support beyond demonstrated fixtures.

**Open · medium · sustainability risk · Ihsan, Adl and sovereignty · strategic/technical/evaluation.** E1/E4, levels 2–3. **IVSD-M105:** bound resources and child lifetimes, maintain separate offline and CI capabilities, test the packaged tool across supported targets and review each non-C# exception. The build owner must surface missing platform proof before rollout; broader platform commitments require owner review.

## Recommendations

Use the smallest delivery boundaries that protect independent verification. Reject a local-only archive check, treating all empty comparisons alike, unconditional duplicate acceptance, signing in a shared workflow and bootstrapping from the payload being published. A compiled job host costs another delivery step, but keeps CI-specific authority out of local governance. Keep specialist tooling and declarative contracts rather than reproducing those systems in C#.

## Stakeholders

Contributors and reporters entrust unpublished prose; operators and auditors rely on truthful evidence; self-hosters need offline access; downstream maintainers select supported inputs. The steward owns publication authorization and exception review. Neither a consumer nor a build service substitutes for independent checks.

## I-VSD Principles And Domains

Trust and promise-keeping govern archive availability and authorization. Truthfulness governs the distinction between clean, skipped and failed comparisons. Privacy limits data collection and persistence. Excellence and fairness require a supportable tool for operators without a particular developer machine. These apply across strategy, defaults, implementation, support, governance and ongoing evaluation. No monetization, ranking, moderation or religious content decision is introduced.

## Common Overlooked Failures And Outcomes

Local success with ignored files; a different SDK after changing directories; an apparently empty comparison; a mutation after sealing; a lost acknowledgment; a helper built by the wrong checkout; an incomplete ledger presented as a verified release. Measure the effect on the recipient, not merely the originating step.

## Validation Gaps

Local tests do not establish native execution on every target, hosted job identity, operator comprehension, registry behavior or long-term archive availability. Rehearsal does not count as a production signature.

## Escalation Needed

No disputed religious-legal issue identified. Qualified authorities, not this document, decide any such question. New disclosure policy, trust boundary, inaccessible archive or unsupported consumer format requires steward review before activation. Never infer authorization to publish from plan approval.

## Evidence Reviewed

- E1: RR1 baseline; local review `dev/report/release-engineering-review.md` R01–R16 and `dev/report/release-engineering-verification.md` §4. Local files, not public evidence.
- E2: [runbook](../../docs/internal/RELEASE_RUNBOOK.md), [ignore rules](../../.gitignore), [workflow](../../.github/workflows/release.yml), [release requirements](../../docs/internal/RELEASE_CHECKLIST.md).
- E3: [public configuration](../../docs/public/configuration-reference.md), [input policy](../../src/Release.Infrastructure/Yaml/ReleaseInputValidator.cs), projection (`GitCliffContextEnricher.cs`) and [comparison pipeline](../../src/Release.Application/Strategies/ContractDiffPipeline.cs) at the RR2 baseline based on `a8be43cf96919776b9889989310cb03fff894728`. The [current projection location](../../src/Release.Application/Operations/PublicationProjector.cs) is a navigation aid only, not a revalidation.
- E4: [security model](../../docs/internal/SECURITY_MODEL.md), [caller identity decision](../../docs/internal/adr/ADR-003-composite-actions-oidc-identity-isolation.md), architecture review and maintainer choice of one-command CI launch.

## Missing Evidence

No real credentials, production archive, remote publication experiment, consumer cutover or stakeholder interview was requested or used. Require appropriate operational evidence separately.

## Context Inventory

Internal open-source CLI, contributor inputs, release metadata and policy, local Git and SSH, immutable release assets, hosted Actions and optional public handles. The work does not introduce customer accounts or long-lived signing secrets.

## Historical RR1 planning handoff

RR1 consistency check covers the local `release-reliability` triad at the named revision. All five mitigations have owners and evidence requirements. They are **planned**, not delivered. The local ledger is not required to interpret the obligations here.

| Finding and mitigation | Planned obligation | RR1 trace and expected proof |
|---|---|---|
| IVSD-F101 / IVSD-M101 | Reproduce release evidence on another machine | S01–04, S12 · tasks 1.1–3.3, 10.1–10.3: fresh checkout, exact tool, deliberate configuration and signature modes |
| IVSD-F102 / IVSD-M102 | Prevent unreviewed content or identities entering durable outputs | S05, S16, S21 · tasks 4.1–4.3, 6.3, 20.3: both impact sources, negative prose fixtures, independent credit checks |
| IVSD-F103 / IVSD-M103 | Report only comparisons supported by actual inputs | S07–10, S16 · tasks 6.1–8.3: linked fragments, disabled vs compared, compatibility witnesses and isolated version rejection |
| IVSD-F104 / IVSD-M104 | Retain caller authority and a recoverable publication record | S06, S19–21 · tasks 5.1–5.3, 17.1–20.3: ambiguous results stop writes, producer proof, controlled caller signing |
| IVSD-F105 / IVSD-M105 | Sustain offline use across implementation changes | S11–15, S17–19, S22 · tasks 9.1–16.3, 17.1–17.3, 21.1–21.3: complete inventory, bounded execution, classified assemblies and verified delivery shapes |

The early evidence PR handles immediate risks without waiting for the engine reorganization. The job-host PR cannot activate before a steward-approved delivery adapter proves the executable's origin and mode. No identified finding is silently dropped. A change to authority, helper provenance, privacy, retention, release semantics, consumer support or mapped acceptance invalidates this review.

## Review Lifecycle

| Date | Previous status | New status | Trigger | Evidence/replacement |
|---|---|---|---|---|
| 2026-12-15 | none | draft | Planning intake and launch decision | E1–E4 |
| 2026-12-15 | draft | current | RR1 consistency check against plan, ledger and handoff | E1–E4 and mapping above; plan-aligned, implementation open |
| 2026-12-15 | RR1 | RR2 | Reassess retained automation and revised S18/S19 | Local evidence above; steward authorization and hosted outcomes still required |
| 2026-12-20 | RR2 | RR2 local conformance | Signed history, component coverage and public guidance checks | Local traceability only; all five operational duties remain open |
