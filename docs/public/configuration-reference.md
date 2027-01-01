# Configuration Reference

Every consumer repository declares its release surface in **`eng/release/release.config.yaml`**, its commit governance in **`eng/release/policy/`** and its offline operator trust root in **`eng/release/trust/`**. Use the bundled SHA-256 tool lock or configure a repository override such as **`eng/release/toolchain.lock.json`**. The CLI contains no product-specific constants.

The `ISLAMU.Release` NuGet tool package runs `islamu-release` through `Release.Cli.dll`. The bundled lock and git-cliff template live in `Release.Infrastructure.dll` under the logical names `Release.Cli.Resources.toolchain.lock.json` and `Release.Cli.Resources.cliff.base.toml`. These names are not repository paths.

`ReleaseConfigLoader` parses YAML strictly: unknown keys, duplicate keys, YAML anchors/aliases, merge keys (`<<`), symlinks, and path traversal segments (`..`) fail closed immediately.

---

## Input size and encoding

Save inputs as UTF-8. Limits count bytes on disk, including any UTF-8 BOM, comments and whitespace.
The configuration, template, tool lock, release YAML, summary and each change fragment are limited to
1 MiB each. Policy and scope registry files are limited to 512 KiB each. A release may supply up to
4,096 fragments and 16 MiB total across release YAML, summary and fragments. Remove unused content
rather than splitting an oversized release into more fragments. An omitted summary is allowed;
an unreadable summary is not.

Use a version 2 tool lock with unique keys, known fields, nonempty tool and platform lists and SemVer
versions. Each cache component must be a single filename starting with an ASCII letter or digit,
followed only by ASCII letters, digits, periods, underscores, plus signs or hyphens, with no trailing
period. Do not rely on case alone to distinguish tools or platforms. A malformed explicit lock is a
refusal, never a request to use embedded pins.

## 1. `eng/release/release.config.yaml`

Top-level declarative manifest describing how `islamu-release` validates commits, diffs contracts, prepares 3-persona release notes, seals deliverables, and verifies offline trust roots for a single repository.

### Schema Overview (`schemaVersion: 1`)

| Key | Required | Type / Values | Description |
|---|---|---|---|
| `schemaVersion` | Yes | Integer (`1`) | Strict schema version accepted by `ReleaseConfigLoader`. |
| `repository.slug` | Yes | `<owner>/<repo>` | Canonical repository identifier (e.g., `islamu-ngo/Release-Engineering`, `islamu-ngo/Event`). |
| `repository.displayName` | Yes | Non-empty string | Human-readable display name rendered in release note headings and manifests (e.g., `ISLAMU Event`). |
| `repository.defaultBranch` | Yes | Non-empty string | Default integration branch name (e.g., `main` or `develop`). |
| `repository.publicationBase` | Yes | `https://...` URL | Base URL for the post-release archive. The ledger appends `defaultBranch` and the archived notes path because the notes are committed after tagging. |
| `trust.allowedSignersPath` | Yes | Safe relative path | Path to the OpenSSH `allowed-signers` file (typically `eng/release/trust/allowed-signers`). |
| `trust.checksumNamespace` | Yes | `\Aislamu\.[a-z0-9-]+\.release-checksums\z` | Domain-separated OpenSSH blob-signing namespace preventing cross-repository signature replay. |
| `policy.releasePolicyPath` | Yes | Safe relative path | Path to `release-policy.yaml` governing commit types, breaking signals, skip trailers, and embargo keywords. |
| `policy.scopeRegistryPath` | Yes | Safe relative path | Path to `scope-registry.yaml` partitioning allowed scopes into `publicScopes` and `engineeringScopes`. |
| `policy.toolchainLockPath` | No | Safe relative path or `null` | Repository override for `toolchain.lock.json` v2. Omit it or use `null` to select the bundled lock in `Release.Infrastructure.dll`. |
| `policy.cliffConfigPath` | No | Safe relative path or `null` | Custom UTF-8 `cliff.toml` (up to 1 MiB). Only omission or `null` selects the bundled template. An unreadable override stops preparation. |
| `deliverables.images` | No | List of lowercase IDs (`[a-z0-9][a-z0-9-]*`) | Container image identifiers validated in `release-images.v1.json` (e.g., `[api, blazor, standalone, migration]`). Leave `[]` for non-container repositories. |
| `deliverables.packages` | No | List of package mappings | Declared binary archives, Linux native packages (`.pkg.tar.zst`, `.deb`, `.rpm`, `.apk`), WASM bundles, or `.nupkg` tools sealed into `release-packages.v1.json`. Each item defines `id`, `surface`, `rid`, `format`, `sbom` (`cyclonedx-json` or `none`), and optional `filePattern`. |
| `contracts.differs` | No | List of mappings | Configure each `kind` at most once using the selectors below. Use `differs: []` to disable all comparisons. |
| `changelog.publicPage` | Yes | Safe relative path | Entries-only public changelog ledger containing bounded `<!-- BEGIN GENERATED RELEASES -->` ... `<!-- END GENERATED RELEASES -->` markers. |
| `changelog.manifestPath` | Yes | Safe relative path | Deterministic `publication-manifest.v1.json` path updated alongside `changelog.publicPage`. The CLI verifies the enrolled signer but publishes neither the principal nor an email address. |
| `changelog.archiveRoot` | Yes | Safe relative path | Directory containing immutable per-version sealed release archives (`docs/internal/releases/<version>/`). |

### Commit trailer roles

Give `requiredBreakingSignals.footer`, `skipTrailer`, `skipReasonTrailer` and the reserved `Change-Id` four distinct names, even ignoring case. Names and `skipValue` start with an ASCII letter followed by letters, digits or hyphens. Only the breaking footer can instead use the exact spelling `BREAKING CHANGE`. Do not include a colon in the configured key. Invalid vocabularies fail with `policy_invalid` even on an empty range.

Use the configured spelling exactly in commits. Include each instruction at most once. `Changelog: skip` requires a nonempty `Changelog-Reason:` under the default policy, and cannot hide a breaking change. Repeated instructions return `commit_trailer_duplicate` unless a specific change-ID, breaking-skip or missing-reason error applies.

### Contract selectors

The singular `path` key is no longer accepted. Replace it with a list, even for one file, for example `paths: [docs/openapi/v1.json]`. Use repository-relative paths. A `paths` list must be nonempty and contain no duplicates. Never combine `root` and `paths`, or supply a null or blank selector.

| YAML `kind` | Coverage family | Selection |
|---|---|---|
| `configuration` | `configuration` | `paths` to files. Omitting both selectors selects only `.env.example`. Explicit paths replace that default. |
| `oasdiff` | `openapi` | `paths` to committed OpenAPI specifications. |
| `ef-migrations` | `migrations` | One directory `root` or `paths` to directories. |
| `json-schemas` | `json-schemas` | One directory `root` for recursive JSON discovery or `paths` to specific files. |
| `definition-store` | `definition-store` | One store directory `root`. |

Use the exact case shown in the `kind` column. A coverage name such as `openapi` is not an alias for `oasdiff`.

### Configuration assignments

For `kind: configuration`, write one `KEY=value` assignment per line in each compared file. Use LF or CRLF. Blank lines and lines beginning with `#` after indentation are ignored. Comment out any other guidance. Keys match `[A-Za-z_][A-Za-z0-9_]*` and are case-sensitive. Assign each key only once per file, even if the values agree. An optional lowercase `export` followed by spaces or tabs does not change the key.

Only surrounding spaces and tabs are trimmed from keys and values. The first `=` separates the key from its value. `EMPTY=` is valid, and `export MODE=a=b #demo` sets the literal default `a=b #demo`. Quotes are part of the value. Nothing is evaluated or expanded.

A removed key is breaking, an added key is informational and a changed default is a warning. Findings name keys, not values. An invalid or duplicate assignment in either compared revision stops comparison with `contract_diff_failed` (exit 2), even for identical files. The diagnostic gives the category and one-based line number without showing the path, key or value.

### Migration coverage

For `ef-migrations`, overlapping directory selectors such as `paths: [db, db/Migrations]` count a migration only once. Every selector must contain a matching migration in at least one selected commit. `db/MigrationsOld` does not satisfy `db/Migrations`. Coverage counts distinct repository-relative source paths across both commits, including unchanged and removed files, not the number of findings. Equal filenames in different directories remain distinct. Without a baseline, discovery still validates the selectors but reports `no-baseline` and no comparisons.

### Image catalog

`release-images.v1.json` requires exactly `schemaVersion` (integer `1`), `version` and `commitOid` (strings matching the release), and `images` (array). Each image requires exactly `imageName`, `digest` and `canonicalReferences`, a nonempty array of strings. Supply one entry per configured image. An empty array is valid only when no images are configured.

Field names are case-sensitive. Missing, unknown, repeated, null or wrongly typed values are invalid, including null array elements and duplicate names expressed with JSON escapes. Both `prepare` and `seal-artifacts` reject malformed catalogs with `image_manifest_invalid` (exit 2) without promoting output.

Use `registry/repository@sha256:` followed by the same 64 lowercase hexadecimal digits as `digest`. Start the registry with a lowercase ASCII letter or digit and use only lowercase letters, digits, dots and hyphens. Each path segment consists of lowercase ASCII letters or digits separated by a period, one or two underscores, or one or more hyphens. No empty segments, ports, tags, whitespace or automatic case conversion. For example, `ghcr.io/sample/web__app` and `ghcr.io/sample/web--app` are supported names; `ghcr.io/sample/App` is not.

List each registry once per image and cover the same set of registries for every image. Different names may share a digest, but each full reference must occur exactly once across the catalog.

### Changelog destinations

Run `sync-public-changelog` in a private checkout with one writer. The page and inventory must be separate, unlinked files. Neither may contain the other or overlap the configured archive or `--sealed-artifacts-root`, even if only letter case differs. Siblings such as `docs/a` and `docs/ab` are valid. A relative override starts at the working directory, must exist and never changes published links. Only an absent default archive can bootstrap a new ledger without an archive directory.

An existing page needs exactly one ordered pair of release markers. Keep manual text outside that pair. Each file must be valid UTF-8 within 16 MiB. An update preserves surrounding text and skips identical files. `--check` compares both files without writing, including the inventory's exact bytes. A stale pair returns `public_changelog_out_of_sync` (2). Invalid layout or an attempt to clear previous releases returns `public_changelog_layout_invalid` (2); inaccessible storage returns `public_changelog_unavailable` (1).

If the command detects another edit, stop and inspect both files. `public_changelog_partial` means the inventory changed but the page did not complete. Run `sync-public-changelog --check`, reconcile with your last reviewed inventory, then restore the reviewed pair or regenerate from unchanged trusted archives and check again. Never clear a ledger to work around missing history.

---

### Example A: Self-Dogfooding CLI Repository (`islamu-ngo/Release-Engineering`)

```yaml
schemaVersion: 1
repository:
  slug: islamu-ngo/Release-Engineering
  displayName: ISLAMU Release Engineering
  defaultBranch: main
  publicationBase: https://github.com/islamu-ngo/Release-Engineering/blob/
trust:
  allowedSignersPath: eng/release/trust/allowed-signers
  checksumNamespace: islamu.release-engineering.release-checksums
policy:
  releasePolicyPath: eng/release/policy/release-policy.yaml
  scopeRegistryPath: eng/release/policy/scope-registry.yaml
  toolchainLockPath: eng/release/toolchain.lock.json
  cliffConfigPath: null
deliverables:
  images: []
  packages:
    - id: cli-linux-x64
      surface: cli
      rid: linux-x64
      format: tar.gz
      sbom: cyclonedx-json
    - id: cli-linux-arm64
      surface: cli
      rid: linux-arm64
      format: tar.gz
      sbom: cyclonedx-json
    - id: cli-osx-arm64
      surface: cli
      rid: osx-arm64
      format: tar.gz
      sbom: cyclonedx-json
    - id: cli-win-x64
      surface: cli
      rid: win-x64
      format: zip
      sbom: cyclonedx-json
    - id: nuget-tool
      surface: nuget
      rid: any
      format: nupkg
      sbom: none
contracts:
  differs: []
changelog:
  publicPage: docs/public/changelog/README.md
  manifestPath: docs/public/changelog/publication-manifest.v1.json
  archiveRoot: docs/internal/releases
```

---

### Example B: Container-First Multi-Service Platform (`ISLAMU Event`)

```yaml
schemaVersion: 1
repository:
  slug: islamu-ngo/Event
  displayName: ISLAMU Event
  defaultBranch: main
  publicationBase: https://github.com/islamu-ngo/Event/blob/
trust:
  allowedSignersPath: eng/release/trust/allowed-signers
  checksumNamespace: islamu.event.release-checksums
policy:
  releasePolicyPath: eng/release/policy/release-policy.yaml
  scopeRegistryPath: eng/release/policy/scope-registry.yaml
  toolchainLockPath: eng/release/toolchain.lock.json
  cliffConfigPath: null
deliverables:
  images:
    - api
    - blazor
    - standalone
    - migration
  packages: []
contracts:
  differs:
    - kind: oasdiff
      paths: [docs/openapi/v1.json]
    - kind: configuration
      paths: [.env.example]
    - kind: ef-migrations
      root: src
changelog:
  publicPage: docs/public/changelog/README.md
  manifestPath: docs/public/changelog/publication-manifest.v1.json
  archiveRoot: docs/internal/releases
```

---

### Example C: Multi-Target Binary, Desktop, Linux Package & Browser Utility (`ISLAMU Configurator`)

```yaml
schemaVersion: 1
repository:
  slug: islamu-ngo/Configurator
  displayName: ISLAMU Configurator
  defaultBranch: main
  publicationBase: https://github.com/islamu-ngo/Configurator/blob/
trust:
  allowedSignersPath: eng/release/trust/allowed-signers
  checksumNamespace: islamu.configurator.release-checksums
policy:
  releasePolicyPath: eng/release/policy/release-policy.yaml
  scopeRegistryPath: eng/release/policy/scope-registry.yaml
  toolchainLockPath: eng/release/toolchain.lock.json
  cliffConfigPath: null
deliverables:
  images:
    - browser
  packages:
    - id: cli-linux-x64
      surface: cli
      rid: linux-x64
      format: tar.gz
      sbom: cyclonedx-json
      filePattern: islamu-configurator-cli-linux-x64.tar.gz
    - id: desktop-linux-deb
      surface: desktop
      rid: linux-x64
      format: deb
      sbom: cyclonedx-json
      filePattern: islamu-configurator-desktop-linux-x64.deb
    - id: browser-wasm
      surface: browser
      rid: wasm
      format: tar.gz
      sbom: cyclonedx-json
      filePattern: islamu-configurator-browser-wasm.tar.gz
contracts:
  differs:
    - kind: json-schemas
      root: schemas
    - kind: definition-store
      root: store
changelog:
  publicPage: docs/public/changelog/README.md
  manifestPath: docs/public/changelog/publication-manifest.v1.json
  archiveRoot: docs/internal/releases
```

---

## 2. `eng/release/policy/scope-registry.yaml`

The registry controls which scopes preflight accepts and which nonbreaking commits preparation omits. It does not assign scopes to audiences.

```yaml
schemaVersion: 1
publicScopes:
  - cli
  - differs
  - manifests
  - trust
  - actions
  - workflows
  - security
engineeringScopes:
  - ci
  - dependencies
  - architecture
  - documentation
  - release
  - testing
  - build
```

- Commits with a scope outside both lists fail `preflight-commit` and `preflight-range` immediately.
- `publicScopes` and `engineeringScopes` must be disjoint.
- A nonbreaking commit needs a visible type, a public scope and no explicit skip to become a public entry. Breaking changes remain visible in either scope.

### Preview visibility

These are expected results with the policies shown here and the bundled template. Check each message with `islamu-release preflight-commit <message-file>`. Put trailers on separate lines after a blank line. For a committed range containing just these three messages, use a valid initial `0.1.0` input with an explicit base immediately before them, no fragments and no enabled differs.

| Message and trailers | Preflight | `release-rendering-context.v1.json` → `[0].commits` | `release-notes.md` |
|---|---|---|---|
| `fix(ci): repair cache` | `visibility=Omitted` | No entry | No subject in any audience |
| `fix(ci)!: remove legacy runner` with `BREAKING CHANGE: Switch to the new runner.` | `visibility=Breaking` | `scope: "ci"`, `breaking: true`, `group: "Breaking Changes"` | Community Admin lists the change. Operator and Developer breaking sections include the migration instruction. |
| `fix(cli): correct example` with `Changelog: skip` and `Changelog-Reason: Duplicate of earlier guidance` | `visibility=Omitted` | No entry or reason | Neither subject nor reason |

Run `islamu-release prepare --version 0.1.0 --output-dir preview` with `preview` absent. The console reports the range and coverage, not the notes. In `preview/release-context.v1.json` expect `publicCommitCount: 0`, `breakingCommitCount: 1` and `omittedCommitCount: 2`. All three short IDs still belong in `rangeDisplayIds` and Markdown's **Complete Commit Range**. Omission hides prose, not membership.

Custom templates must read `commit.extra.breakingDescription` for the sanitized migration instruction. The public `raw_message` is a header, not a copy of the contributor's body and footers. Do not reconstruct guidance from that header.

---

## 3. `eng/release/policy/release-policy.yaml`

Prerelease ordering is numeric even for identifiers wider than a machine integer: `1.0.0-rc.10` follows `1.0.0-rc.2`. Build metadata does not change precedence. For sealing and verification, `--version 1.0.0+one` still requires the exact tag `v1.0.0+one`.

History processing allows up to 256 MiB of Git log output and 1 MiB per framed record, including the commit ID and separator. Your configured `maximumCommitMessageBytes` still applies to each message. An incomplete history fails instead of producing a partial release.

Governs Conventional Commit types, breaking-change rules, skip trailers, message byte limits, and embargo keyword rejection:

```yaml
schemaVersion: 1
maximumCommitMessageBytes: 8192
releaseVisibleTypes:
  - feat
  - fix
  - perf
  - revert
  - docs
internalTypes:
  - test
  - refactor
  - style
  - build
  - ci
  - chore
requiredBreakingSignals:
  bang: true
  footer: BREAKING CHANGE
skipTrailer: Changelog
skipValue: skip
skipReasonTrailer: Changelog-Reason
embargoKeywords:
  - EMBARGOED
  - DO-NOT-PUBLISH
  - CONFIDENTIAL-ADVISORY
```

- `releaseVisibleTypes` and `internalTypes` must be disjoint. Type and scope identifiers match `[a-z][a-z0-9-]*` in both configuration and commit headers. A custom type such as `ship-v2` in a public scope renders under `Changes`, not `Breaking Changes`.
- Nonbreaking internal types and engineering scopes are omitted automatically. With `bang: true`, both the `!` and a nonempty breaking footer are mandatory for a breaking change. Breaking changes cannot be skipped.
- Skip keys and values start with an ASCII letter and contain only ASCII letters, digits or hyphens. Configure distinct skip and reason keys, neither named `Change-Id`. The reason itself is nonempty prose.
- `requiredBreakingImpacts` matches release and fragment categories after trimming surrounding whitespace on both sides. Matching remains case-sensitive.
- Any commit carrying `Changelog: skip` must also provide a non-empty `Changelog-Reason:` trailer.
- `preflight-commit`, `preflight-range`, and `prepare` reject commit messages containing configured embargo markers or detected secrets. They also reject email addresses in release-visible prose. Internal commits and `Co-authored-by:` lines are not published. Optional public handle credits stay separate from the sealed notes.
- `prepare` checks maintainer summaries, fragment headings and prose, and every impact category, disposition, detail and reference. Guidance from `release.yaml` and change fragments is normalized once for both required categories and rendering. Restricted text in public JSON or final Markdown, including text added by a custom template, rejects preparation before any public file is written. Correct the source rather than editing the generated notes.

### Choosing the release range for `prepare`

`json-schemas` checks a limited **input** contract, not general JSON Schema equivalence. Supported constraints are `type`, scalar `enum`, `required` and nested `properties`. `number` includes integers. Adding an enum to an unrestricted string narrows acceptance, removing it widens acceptance, and an empty enum accepts nothing. Equivalent escaped strings compare by value. Numeric enum values must be exactly representable as .NET decimals. Removed properties are breaking for generated clients even when a validator would accept extra fields. Boolean schemas, references, compositions, complex enum members and unsupported constraints fail comparison rather than silently reporting compatibility.

When an object schema does not declare a property, its value is unrestricted, even if `required` already names it. Adding `properties.mode.enum: ["prod"]` therefore rejects a previously valid `{"mode":"dev"}` and is breaking. Adding `properties.mode: {}` alone does not narrow accepted input.

Read a schema finding's `target` as a file followed by `#$` for the root and one segment per property. Simple names matching `[A-Za-z_][A-Za-z0-9_]*` keep dot notation, such as `input.json#$.mode`. **Do not split targets on dots.** `input.json#$.a.b` means `b` inside `a`, while `input.json#$["a.b"]` means one property named `a.b`.

Each bracket pair contains one JSON string. After decoding the outer document, `[""]`, `["a/b"]`, `["a\\b"]` and `["a\u0022b"]` identify an empty name, a slash, a backslash and a quote respectively. Compare decoded names exactly, including case. Several rules can report the same target. Unsupported constraints fail with `contract_diff_failed` even if both commits contain the same schema blob.

In `contract-diff.v1.json` and the rendering context's `extra.contractDiff`, `baselineStatus` is `explicit-oids` for direct comparison, `tag-anchored` for a resolved previous release tag, or `initial-release`. `baseCommitOid` is absent only for a direct `diff-contracts --initial-release` without a base. `headCommitOid` is always present.

Read `coverage` (`family`, `state`, `targetCount`) together with `changes` for that family. The count measures distinct targets across the selected commits, not findings.

| Result | Meaning |
|---|---|
| `disabled:0` | Not configured. No comparison. |
| `no-baseline:0` | Enabled, but direct initial comparison has no base. Not a clean result. Initial `prepare` with an explicit base does compare. |
| `compared:1`, no findings | One target compared, no supported changes reported. Only this kind of result earns “unchanged” in the bundled template. |
| `compared:1`, findings present | One target compared and changes found. Inspect severity and guidance even when the command succeeded. |
| Unsupported constraint | For example, an unsupported schema composition stops comparison. No successful coverage row. |
| Failed operation | Missing targets, unreadable revisions or a failed tool stop the command. Do not reuse stale output. |

Comparisons read committed Git objects, not generated staging files or an archived baseline. A required target must exist in at least one selected revision; an empty required root, unreadable revision or unsupported setting stops preparation.

`create-change` and `prepare` both require `--version` and use `eng/release/inputs/<version>` by default. Use the same `--release-dir` for both if overriding this location. Neither `create-change` nor `preflight-commit` accepts `--target`; `preflight-range` still requires its comparison target.

Each `changes/CHG-YYYY-NNNN.yaml` belongs to one matching visible commit through `Change-Id: CHG-YYYY-NNNN`. Type and scope must match. Duplicate IDs, missing files, unlinked fragments and repeated references stop preparation. The title, summary and impacts are read from this version only. The configured archive root is reserved for sealed releases.

`create-change` quotes the type and scope as YAML strings. Keep those quotes when editing a fragment: a registered `"null"` is a literal identifier, while an unquoted `null` means no value. If `prepare` reports `release_date_invalid`, check `releaseDate` in `release.yaml` for a valid `YYYY-MM-DD` date. The diagnostic does not print the rejected value.

On `change_allocation_busy`, wait for the other local writer to finish before retrying. On `change_allocation_failed`, inspect the input directory, permissions, available storage and any existing reservation with the repository owner. A leftover file alone does not establish that a writer is active. The command never removes an unowned reservation.

`--version` must exactly match `version` in `release.yaml`, even with an explicit `--release-dir`. For example, `1.2.0+linux` and `1.2.0+mac` are different identities, but neither advances the other in SemVer precedence. A mismatch returns `release_version_mismatch`; changing only build metadata since the previous tag returns `release_version_not_monotonic`.

For the first release, set `previousPublishedTag: null` and supply the full `baseCommitOid`. For later releases, supply the exact previous tag, including any build metadata. For example, `v1.1.0+published` selects that local tag, not `v1.1.0`. A supplied `baseCommitOid` must match the tag's target commit, not the annotated tag object's ID. It cannot replace a missing tag. A conflict returns `git_tag_target_mismatch`.

If tag resolution fails, check that the tag exists in the local checkout and compare its peeled commit with `baseCommitOid`. Preparation does not repeat the rejected tag, revision or version in its diagnostic.

`prepare` uses the same resolved base and head for history and comparison. In `release-context.v1.json`, `version` has no `v` prefix, `tagName` includes it, `releaseDate` uses `YYYY-MM-DD`, and `baseCommitOid` is always present. An initial release omits `previousPublishedTag`. In `release-rendering-context.v1.json`, `[0].version` is the tag, `[0].extra.version` is the unprefixed version and `[0].extra.previousPublishedTag` is the previous tag or `initial release`.

The range excludes the base commit and includes the commit at `HEAD`. A missing tag, conflicting base, or mismatched version stops preparation before it writes artifacts. Verify the predecessor's signature and selection independently. Resolving a tag does not establish that it is the right baseline. A range starting at an RC does not include earlier changes since the prior stable release.

---

## 4. `eng/release/toolchain.lock.json` (Schema v2)

Only an absent cache entry permits a download. Verification stays offline. A corrupt, linked,
misplaced or unreadable entry stops provisioning without repair. Preserve it for inspection and
select a fresh cache directory. If two installers compete, the first writer keeps the path and
the other must verify those exact bytes before returning success.

Omit `--platform` and `--cache-dir` to use host defaults. Passing an empty or whitespace-only override is a usage error (64) and produces no executable paths.

Pins every external permissive OSS binary (`git-cliff`, `oasdiff`, `nfpm`, `syft`) across `linux-x64`, `linux-arm64`, `osx-arm64`, and `windows-x64` with immutable HTTPS download URLs, exact archive SHA-256 digests, and exact extracted executable SHA-256 digests. Use `--platform windows-x64` for Windows tools, not the `win-x64` .NET publishing RID. The bundled lock is embedded directly from Release Engineering's `eng/release/toolchain.lock.json` at build time.

- `islamu-release ensure-tools --tools git-cliff,oasdiff` downloads archives over TLS, verifies archive SHA-256 before extraction, prevents Zip Slip / symlink archive escapes, verifies the extracted executable's SHA-256 before promoting it atomically into the tool cache, and fails closed on any mismatch.
- `islamu-release verify-tools` verifies all four cached binaries offline. Both commands select `git-cliff,oasdiff,nfpm,syft` when `--tools` is omitted. Request a subset explicitly; names are trimmed and de-duplicated in request order. Blank or comma-only selections return usage exit 64. Use `ensure-tools --json` instead of the removed path-line output.

Machine success is one compact UTF-8 object followed by LF. The root fields are `schemaVersion` (1),
`command` (`ensure-tools`) and `tools`. Each ordered entry contains `name`, an absolute `path` and
`executableSha256` (64 lowercase hexadecimal digits). Treat paths as private, never as shell text.
Require the exact requested names and order. No receipt is emitted on failure, even if an earlier
tool succeeded. Before each launch reject links and compare the executable with its digest again.
- Standalone provisioning and verification use embedded pins when the default configuration is absent. A valid configuration may also omit `policy.toolchainLockPath`. An explicit `--config` must be nonempty and readable. Invalid configuration, missing or invalid declared pins, or a symlink along the lock path stop the command, even with cached tools. `prepare` and `diff-contracts` require configuration and enforce the same override checks.

---

## 5. Linux Native Packaging via `nFPM` (`eng/packaging/nfpm.yaml`)

For Linux native packages, supply a declarative `nfpm.yaml` and the requested formats. The preparation Action accepts `archlinux`, `deb`, `rpm` and `apk`. Example descriptor:

```yaml
name: "islamu-configurator"
arch: "${NFPM_ARCH}"
platform: "linux"
version: "${RELEASE_VERSION}"
maintainer: "ISLAMU <contact@openislamu.org>"
description: "Offline-first software configuration assistant"
homepage: "https://github.com/islamu-ngo/Configurator"
license: "MIT"
contents:
  - src: "./publish/linux-x64/islamu-configurator-desktop"
    dst: "/usr/bin/islamu-configurator-desktop"
    file_info:
      mode: 0755
```

### Package filenames

Use one flat name per asset, up to 255 ASCII characters including any SBOM suffix. Start with a letter or digit. Only letters, digits, `.`, `_`, `-` and `+` are allowed. No trailing dot, Windows device name, release metadata name, checksum or detached signature name is allowed. Names must be unique even ignoring case.

The extension must match `format`. A case-sensitive `filePattern` (`*` or `?`) narrows that match. Without a pattern, the name must contain both surface and RID unless the RID is `any`. Use nonempty packages. For `cyclonedx-json`, supply a nonempty `<exact-package-filename>.cdx.json`; for `none`, omit all SBOM fields and files.

`build-package-manifest` records package and configured SBOM hashes in `release-packages.v1.json`. `seal-artifacts` checks them while streaming into the sealed set. The caller signs `SHA256SUMS` with Cosign and attests with `actions/attest`.

### Prepared and sealed directories

Explicit image and package manifests must be readable UTF-8 files of at most 16 MiB each. Omit `--image-manifest` or `--package-manifest` when unused. An empty or whitespace-only path is an unreadable selection (`manifest_unreadable`), not an omission. Unreadable inputs, unavailable programs and failed tool transfers return exit `1`; invalid content or a digest mismatch returns `2`. `ensure-tools` allows three minutes per download, including the response body. An interrupted download does not install a tool.

Choose exactly one destination for `prepare`:

- `--output-dir <prepared>` retains all four metadata files together in a fresh directory and reports `output_dir` on success. Use this for review or sealing.
- `--dry-run` renders and validates the same files in temporary storage, then discards them. The status line has no `output_dir`.

Passing both options, neither option or a blank directory returns exit `64` before repository discovery or tool selection.

For a package stage, run `seal-artifacts --directory <packages> --prepared-dir <prepared> --output-dir <sealed> --version <version> --tag <tag> --commit <oid>`. Omit `--prepared-dir` only when `--directory` already contains every required file. The command never seals in place.

Keep the input and destination directories separate, not nested or linked. Parent directories may exist; each output directory must be absent, even if it would otherwise be empty. A completed directory appears in a single move. If another producer wins, use a fresh destination.
