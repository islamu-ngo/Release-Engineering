# Hosted acceptance: evidence for the release steward

**Adoption on hold.** The maintainer reviews evidence for one identified candidate. Complete the [local laboratory](TESTING.md#consumer-conformance) before configuring the existing `islamu-ngo/release-acceptance` caller. This is a review procedure, not authorization to change settings, run jobs, sign, publish or roll out software.

Use the least expensive environment that can prove the claim. Local tests observe files and attempted writes. Release Engineering's CI observes native execution, artifact transfers and runner behavior. Only a **different caller** can expose a signature incorrectly issued to the provider: in a self-release the two identities coincide.

## Who decides

`amirakrari` is the sole human release steward. The steward reviews the final change, decides whether to merge, explicitly authorizes each consequential operation and signs offline with the dedicated key. The implementation agent supplies the change and verification evidence. Three other AI reviewers assess the same revisions independently:

1. Architecture, maintainability and .NET conventions.
2. Security, supply chain and trust boundaries.
3. Tests, regression risk and operational reliability.

Record each scope, reviewed revisions, findings and their resolution alongside deterministic CI results. Recheck affected evidence after changes. AI reviews are technical assessments, not separate GitHub approvers. CI checks the candidate; it does not authorize release. The initiating and approving human may be the same person.

## Caller controls before activation

- Inspect the effective `release` environment. Require `amirakrari` as the only reviewer, **Prevent self-review disabled** and **administrator bypass disabled**. Allow only explicitly authorized tag names, not branches or a wildcard. Self-review permits the steward to approve a run they initiated; it does not waive approval. Record the human decision and the exact run, attempt and tag before accepting signing evidence.
- Keep the organization-wide Codecov integration. `CODECOV_TOKEN` availability alone is not a failure. Never pass it to audit or release jobs. Inspect the exact workflows and pinned dependencies for direct or indirect secret references, context exports, inputs and environment bindings. Prohibit `secrets: inherit`. Review effective permissions separately: a read-only token does not demonstrate secret isolation.
- Protect workflow changes because a new trusted workflow could request an available secret. Inspect who can change workflows, pins, rules and environment settings. Verify the approved caller revision and required CI checks before tagging. Recheck after changes. Do not fetch a secret value or print secret contexts as evidence.
- Require no production deployment or signing credentials and no production cloud access. Check external trust policies as well as repository settings. Missing evidence is a hold. Keep private keys offline and out of Git and Actions.

## What to authorize, in order

Before activating or tagging a caller, confirm its authorized release workflow can use a fresh,
single-use, isolated Linux preparation runner. Independently review the `Release.Build` host at
`$RUNNER_TOOL_CACHE/islamu/release-build`, its protection from job writes, and the runner lifecycle.
Record the host producer revision, executable digest and effective runner access. Do not tag if
any of this evidence is missing. The stock preflight runner does not supply the preparation host.

1. **Local evidence.** Require the three tracked shapes at both versions, independently authored expectations, local installation, signed archive replay and negative controls. Historical temporary exercises alone are insufficient.
2. **Producer review.** Record the reviewed full SHA, exact-head CI and security results, four native executions and independently verified Linux archive and executable SHA-256 values. Rehearse transfers and interruption without a publishing path. Do not push a producer release tag for testing.
3. **Persistent caller.** Reuse the same isolated caller across candidates. Confirm its actual visibility, workflow access, reviewer controls, artifact retention, runner budget and support for attestations before enabling runs. Stop if unavailable rather than weakening a protection. Verify absence of production credentials, production cloud grants, webhooks and deployments. Use only disclosure-safe inputs: identities, digests and transparency records may be public and permanent.
4. **Protected run.** Before setting `ACCEPTANCE_CALLER_SHA` or creating `v0.1.0`, verify that the reviewed caller revision includes the complete protected signing job and its evidence transfer. A preparation-only workflow would consume the one-time tag without proving caller identity. Never move or recreate it. Separately approve the caller revision, sandbox-only signed test tag, allowed writes and spend limit. Use a dedicated offline signing identity enrolled only for the sandbox. Never transfer a private key, production publishing policy or application history. No NuGet login or push, production tag or downstream product change.

## Nonpublishing producer drill

This is an opt-in path in [CI](../../.github/workflows/ci.yml), **not** the tag-driven Release workflow. Normal pushes, PRs and dispatches with `drill: disabled` do not run it. Obtain explicit authority for runner minutes and temporary artifact storage. Select a reviewed **branch**, not a tag, and confirm the independent 40-character `revision` and existing `version` input directory. Use one dispatch per order, `files-first` and `files-last`. Do not overlap dispatches or change the branch between attempts.

1. Require the unfiltered suite and all four native rebuilds. `drill-pack` checks the approved checkout and workflow revision, runs the existing packager and isolated consumer, then exercises the source bootstrap in a pristine clone. Preparation uses a simulated tag context and dry run; no real release tag, registry, release environment, signing token or certificate is involved.
2. Save `drill_producer` independently of the artifact: repository, revision, run, attempt, version, order, checksum-list hash and every archive and executable hash. Each of five serial legs downloads the same seal by ID with transport digest checking. Confirm actual start and finish order from the job timestamps, not the matrix declaration. Require four `transferred_ok` results on matching hosts and five `drill_leg_ok` entries. The `files` leg alone uploads a **synthetic** witness binding the seal. It is not a signature.
3. Preserve `drill_recorded` and compare the IDs, digests and seal binding with upload results. Expect only the continuation job to fail with `Intentional interruption after verified transfers`. Any other failure, missing output, unexpected ordering or unavailable original means hold. Do not recover by artifact name or rerun successful jobs.
4. With authorization, choose **Re-run failed jobs** in the same run. The continuation must retrieve both original artifacts and match the original record before `drill_resumed`. Both uploads request seven days, not a guarantee of lifetime. Record actual expiration and retrieval, remaining approval time, transfer sizes and native minutes. Keep the two attempts and first failure visible. No receipt here authorizes a registry or GitHub publication.

## Boundaries for the run

- Keep the candidate SHA and the **sandbox** workflow SHA separate. Pin Release Engineering Actions to the candidate commit and third-party Actions to their own reviewed commits. The sandbox uses `standalone`, not self-build mode. Supply its approved hashes separately from the transfer. Keep the Git tag's **object ID** distinct from its peeled commit.
- Use the [consumer contract](../public/actions-and-workflows.md). Keep only two small workflows (`workflow-security.yml` and `release.yml`), the necessary configuration, policy inputs, author inputs, public trust records and README alongside repository housekeeping. Confirm required `eng/release/` sources survive a clean clone. No copied laboratory, independent policy library, build host, release engine, publisher or test scripts.
- Declare permissions on each caller job. Audit and prepare with `contents: read` only. No signing rights in build, audit or reusable jobs. Only the sandbox's protected signing job gets `id-token: write` and `attestations: write` alongside `contents: read`. Start with a file subject. Add a real image and package write permission only for an explicitly authorized registry-identity test. Verify effective grants, not just YAML. No application deployments.
- A developer may test a local `.nupkg` copy under ignored `artifacts/local-feed/<producer-sha>/<version>/` after producer conformance. Use a fresh cache, explicit folder-only source and reviewed digest. Never commit the package, persist credentials or let a local install serve as proof of hosted bootstrap. No remote NuGet service is required for this step.

## Evidence from separate environments

1. **Producer CI.** Verify native builds, trusted policy checkout, `source` first launch and the read-only transfer of artifacts by ID and digest. Separately run the actual transferred archive members unprivileged on all four matching hosts. Check the name, member count, applicable mode, archive and executable hashes before launch. Substitute another executable and observe zero launches. Require the exact version, verified tools, preparation and usage exit 64. Exercise the `files` leg finishing first and last, interrupt before continuation, then compare the original seal and synthetic witness IDs, digests and binding on a same-run retry. The witness is not a signature. Record actual transfer bytes, native minutes and shortest effective retention. Missing originals mean hold, not lookup by name. Do not use the [production workflow](../../.github/workflows/release.yml) as a rehearsal driver.
2. **Caller identity.** Run the pinned audit first. Verify Action resolution and relative paths, the caller's independent checkout, standalone first launch without relying on an installed CLI or SDK, preflight outputs, seal and exact subject list. Require caller-owned [Composite Action signing](adr/ADR-003-composite-actions-oidc-identity-isolation.md), verify the resulting certificate and provenance, and reject provider and wrong-tag identities. This caller does not rehearse the producer's NuGet publication.
3. **External acknowledgement, deferred.** The producer's [receipt verifier](../../eng/automation/Release.Build/Operations/RegistryRecovery.cs) expects `ISLAMU.Release.<version>.nupkg`, [five packages and four SBOM pairs](../../eng/automation/Release.Build/Operations/SigningSubjects.cs). When the steward schedules this separate exercise, evaluate isolated destinations and authorize the precise registry and GitHub writes first. Do not build a permanent service or expose production repositories to a trial package. Until then, keep this proof **not run**.

Before any remote registry exercise the steward chooses a writer and qualifies the exact client in isolation. Evaluate stage-only automation with human promotion separately. Staging is a remote write, not a direct acceptance receipt. Stay local unless the steward has explicitly approved the contract, destination, credentials, dispatch count, retention and recovery controls. Count actual requests, not command invocations, including possible retries, redirects and symbol uploads.

For a future **direct** exercise only, record the `registry-ready` receipt **before** the push. Readiness is not acceptance. Only a successful first-attempt push may produce `publish-nuget.accepted`. Stop after that acknowledgement but before GitHub publication. Preserve the original outputs and rerun only the failed continuation and its dependents in the same run. Require `verify-acceptance` to reproduce the original receipt. If the acknowledgement is unavailable, **hold**. Do not retry the push or infer acceptance from a listing. Never use a simulated acknowledgement for a live write.

## Pass/fail checklist

Copy this table into the review record for the exact candidate. Replace each **not run** with **pass** or **fail** and a link to the sanitized evidence. Prior local results are supporting evidence, not hosted passes. A missing line blocks adoption. The reviewer should be able to recompute the comparisons without trusting a workflow summary.

| Check | Evidence to inspect | Pass only if | Result / evidence |
|---|---|---|---|
| Candidate | Reviewed SHA, CI run IDs, branch protections, native runner logs | Required gates ran on the reviewed head, including Linux x64/arm64, macOS arm64 and Windows x64. Cross-publishing alone does not count. | Not run |
| Technical review | Three scoped AI assessments, revisions, dispositions and CI results | Evidence covers the proposed change; outstanding failures block acceptance. No automated result counts as human approval. | Not run |
| Human approval | Environment settings, allowed tags and approval event | The single steward explicitly approved the matching run. Self-review allowed, administrator bypass forbidden, no branch access. | Not run |
| Secret isolation | Redacted grant inventory, reviewed workflow chain, effective permissions and external trust policies | No Codecov token reaches release jobs, no unrestricted inheritance and no production signing or deployment access. | Not run |
| Trusted audit | Effective permissions, checkout order, valid and malformed caller logs | The pinned validator builds before caller checkout. It rejects bad pins without executing caller build targets or using signing or publishing credentials. | Not run |
| Bootstrap | Approval record, Action SHA, transfer ID and digest, archive and executable hashes, mode and CLI version, preparation host revision and digest, runner access and lifecycle | All identities match. Preparation uses the reviewed host on a fresh isolated runner accessible to the authorized workflow. Missing or substituted evidence stops before a privileged operation. | Not run |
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
