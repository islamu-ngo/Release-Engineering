# Hosted acceptance: evidence for the release steward

**Adoption on hold.** The maintainer reviews evidence for one identified candidate. Complete the [local laboratory](TESTING.md#consumer-conformance) before configuring the existing `islamu-ngo/release-acceptance` caller. This is a review procedure, not authorization to change settings, run jobs, sign, publish or roll out software.

Use the least expensive environment that can prove the claim. Local tests observe files and attempted writes. Release Engineering's CI observes native execution, artifact transfers and runner behavior. Only a **different caller** can expose a signature incorrectly issued to the provider: in a self-release the two identities coincide.

## What to authorize, in order

1. **Local evidence.** Require the three tracked shapes at both versions, independently authored expectations, local installation, signed archive replay and negative controls. Historical temporary exercises alone are insufficient.
2. **Producer review.** Record the reviewed full SHA, exact-head CI and security results, four native executions and independently verified Linux archive and executable SHA-256 values. Rehearse transfers and interruption without a publishing path. Do not push a producer release tag for testing.
3. **Persistent caller.** Reuse the same isolated caller across candidates. Confirm its actual visibility, workflow access, reviewer controls, artifact retention, runner budget and support for attestations before enabling runs. Stop if unavailable rather than weakening a protection. Verify absence of inherited production credentials, cloud grants, webhooks and deployments. Use only disclosure-safe inputs: identities, digests and transparency records may be public and permanent.
4. **Protected run.** Separately approve the caller revision, sandbox-only signed test tag, allowed writes and spend limit. Use a dedicated offline signing identity enrolled only for the sandbox. Never transfer a private key, production publishing policy or application history. No NuGet login or push, production tag or downstream product change.

## Boundaries for the run

- Keep the candidate SHA and the **sandbox** workflow SHA separate. Pin Release Engineering Actions to the candidate commit and third-party Actions to their own reviewed commits. The sandbox uses `standalone`, not self-build mode. Supply its approved hashes separately from the transfer. Keep the Git tag's **object ID** distinct from its peeled commit.
- Use the [consumer contract](../public/actions-and-workflows.md). Keep only two small workflows (`workflow-security.yml` and `release.yml`), the necessary configuration, policy inputs, author inputs, public trust records and README alongside repository housekeeping. Confirm required `eng/release/` sources survive a clean clone. No copied laboratory, independent policy library, build host, release engine, publisher or test scripts.
- Audit and prepare with read-only permissions. No signing rights in build, audit or reusable jobs. The caller's protected signing job alone gets identity and attestation writes. Start with a file subject. Add a real image and package write permission only for an explicitly authorized registry-identity test. Verify effective grants, not just YAML. No application deployments.
- A developer may test a local `.nupkg` copy under ignored `artifacts/local-feed/<producer-sha>/<version>/` after producer conformance. Use a fresh cache, explicit folder-only source and reviewed digest. Never commit the package, persist credentials or let a local install serve as proof of hosted bootstrap. No remote NuGet service is required for this step.

## Evidence from separate environments

1. **Producer CI.** Verify native builds, trusted policy checkout, `source` first launch and the read-only transfer of artifacts by ID and digest. Separately run the actual transferred archive members unprivileged on all four matching hosts. Check the name, member count, applicable mode, archive and executable hashes before launch. Substitute another executable and observe zero launches. Require the exact version, verified tools, preparation and usage exit 64. Exercise the `files` leg finishing first and last, interrupt before continuation, then compare the retained seal ID and digest, signed-seal binding and bundle ID and digest on a same-run retry. Record actual transfer bytes, native minutes and shortest effective retention. Missing originals mean hold, not lookup by name. Do not use the [production workflow](../../.github/workflows/release.yml) as a rehearsal driver.
2. **Caller identity.** Run the pinned audit first. Verify Action resolution and relative paths, the caller's independent checkout, standalone first launch without relying on an installed CLI or SDK, preflight outputs, seal and exact subject list. Require caller-owned [Composite Action signing](adr/ADR-003-composite-actions-oidc-identity-isolation.md), verify the resulting certificate and provenance, and reject provider and wrong-tag identities. This caller does not rehearse the producer's NuGet publication.
3. **External acknowledgement, deferred.** The producer's [receipt verifier](../../eng/automation/Release.Build/Operations/RegistryRecovery.cs) expects `ISLAMU.Release.<version>.nupkg`, [five packages and four SBOM pairs](../../eng/automation/Release.Build/Operations/SigningSubjects.cs). When the steward schedules this separate exercise, evaluate isolated destinations and authorize the precise registry and GitHub writes first. Do not build a permanent service or expose production repositories to a trial package. Until then, keep this proof **not run**.

Before any remote exercise the steward chooses a writer and qualifies the exact client in isolation. Evaluate stage-only automation with human promotion separately. Staging is a remote write, not a direct acceptance receipt. Stay local unless the contract, destination, credentials, dispatch count, retention and recovery controls have been independently approved. Count actual requests, not command invocations, including possible retries, redirects and symbol uploads.

For a future **direct** exercise only, record the `registry-ready` receipt **before** the push. Readiness is not acceptance. Only a successful first-attempt push may produce `publish-nuget.accepted`. Stop after that acknowledgement but before GitHub publication. Preserve the original outputs and rerun only the failed continuation and its dependents in the same run. Require `verify-acceptance` to reproduce the original receipt. If the acknowledgement is unavailable, **hold**. Do not retry the push or infer acceptance from a listing. Never use a simulated acknowledgement for a live write.

## Pass/fail checklist

Copy this table into the review record for the exact candidate. Replace each **not run** with **pass** or **fail** and a link to the sanitized evidence. Prior local results are supporting evidence, not hosted passes. A missing line blocks adoption. The reviewer should be able to recompute the comparisons without trusting a workflow summary.

| Check | Evidence to inspect | Pass only if | Result / evidence |
|---|---|---|---|
| Candidate | Reviewed SHA, CI run IDs, branch protections, native runner logs | Required gates ran on the reviewed head, including Linux x64/arm64, macOS arm64 and Windows x64. Cross-publishing alone does not count. | Not run |
| Trusted audit | Effective permissions, checkout order, valid and malformed caller logs | The pinned validator builds before caller checkout. It rejects bad pins without executing caller build targets or using signing or publishing credentials. | Not run |
| Bootstrap | Approval record, Action SHA, transfer ID and digest, archive and executable hashes, mode and CLI version | All identities match. Missing or substituted evidence stops before a privileged operation. | Not run |
| Caller identity | Verified certificate, issuer, workflow ref, signed tag object and commit, job permissions | The issuer is `https://token.actions.githubusercontent.com`. Require `https://github.com/islamu-ngo/release-acceptance/.github/workflows/release.yml@refs/tags/<test-tag>`. The producer's identity or another tag must not verify. | Not run |
| Subjects | Independent expected inventory, seal, checksum bundle, attestations and registry digests | Every expected file, paired package predicate and immutable image has matching evidence exactly once. No missing or extra subject. | Not run |
| Unknown outcome | Disposable registry and GitHub write transcripts; original A and same-size B hashes | Lost response, duplicate and B substitution cannot trigger a second registry push or any GitHub publication. Label simulations explicitly. | Not run |
| Producer interruption | Run, attempt, failed job, original artifact IDs and digests, retained outputs | Original outputs are observed, not recreated. Missing or uncertain acceptance stops all publication. No registry or GitHub publication writes. | Not run |
| Confirmed recovery (deferred) | Isolated remote acknowledgement, original run and attempt, receipt, artifact IDs and digests, draft inventory, download hashes, write log | Only confirmed A resumes. No rebuild, re-sign or second push. A complete matching draft gets zero uploads and one authorized promotion; partial, conflicting and published states get no writes. | Not run |
| Archive and privacy | Fresh checkout verification, ledger comparison, tamper result, sanitized logs | Signed bytes verify offline, altered bytes fail, and optional credits cannot disclose private data or trigger republication. | Not run |
| Local conformance | Clean-clone results for `ToolDistribution`, `ContainerPlatform` and `HybridApplication` | All six cases match independent notes, comparisons, catalogs, subjects and archives. Exact local installation and negative controls pass without external repositories. | Not run |

## Review record and cleanup

Retain the sanitized packet outside disposable storage before expiry. Record producer and caller SHAs, run/attempt links, fixture version, hashes, expected versus actual writes, operator, reviewer, date, outstanding exceptions and decision. Never retain credentials or raw private history. For verification commands use the [trust guide](../public/verification-and-trust.md); for uncertain outcomes use the [recovery procedure](RELEASE_RUNBOOK.md#if-publication-stops).

After review, close the run window and remove temporary access under the approved cleanup scope. Preserve the persistent caller and inventory remaining artifacts. Do not delete repositories, tags, packages or releases without explicit authorization. Never replace published evidence. A failed trial freezes rollout; return to the last reviewed configuration for future trials, with new test identities where necessary. Each production consumer requires its own configuration review and owner approval before rollout.

**Steward decision:** ☐ Hold (default) · ☐ Accept this candidate's evidence only

**Reviewer / date / evidence location / unresolved items:** pending.
