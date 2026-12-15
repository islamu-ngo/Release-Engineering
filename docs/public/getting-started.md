# Getting Started: Onboarding an ISLAMU Repository

This guide walks ISLAMU repository maintainers through onboarding an **`islamu-ngo/*`** repository onto **ISLAMU Release Engineering** — without copying release tooling code or bloated workflow scripts.

> **Scope Note:** ISLAMU Release Engineering is open-source (MIT) for full public auditability and trust, and is maintained strictly as internal tooling for ISLAMU repositories. Outside teams are welcome to fork and adapt it under MIT, without upstream support guarantees.

> **Pre-Release Note:** Examples below use `<40-char-sha>` and `0.1.0` as target coordinates. Replace them with the actual published release version and 40-character commit SHA once `v0.1.0` of `islamu-ngo/Release-Engineering` is tagged.

## Prerequisites

Standalone builds target `linux-x64`, `linux-arm64`, `osx-arm64`, and `win-x64`. The Windows toolchain lock uses `windows-x64` for external tools. A standalone executable does not require the .NET SDK at runtime; building from source still requires the repository SDK.

- A Git repository with Conventional Commits enforced on `main` or `develop`.
- An offline maintainer SSH key (`ssh-ed25519` or hardware-backed `ed25519-sk`) kept exclusively on your workstation or FIDO2 hardware key — **never** stored in the repository or GitHub Secrets.
- For `.NET` repositories: `.NET 10` SDK and `MinVer` (`PrivateAssets="all"`) in `Directory.Build.props` so assembly/package versions derive automatically from signed `v*` tags.

## Step 1: Install `ISLAMU.Release` (`islamu-release`)

### Option A: `.NET` Repositories (NuGet.org Local Tool Manifest)

Create or update `.config/dotnet-tools.json` so every developer and CI runner restores the exact pinned tool version anonymously from `nuget.org` (no PAT required):

```json
{
  "version": 1,
  "isRoot": true,
  "tools": {
    "islamu.release": {
      "version": "0.1.0",
      "commands": [
        "islamu-release"
      ]
    }
  }
}
```

Restore locally:

```bash
dotnet tool restore
dotnet tool run islamu-release -- --version
```

For an unpublished candidate, run the following from the Release Engineering checkout instead of adding a feed to your normal restore. Use the exact package path. The build host copies the SDK pin, uses an isolated CLI home and local-only feed, compares the restored package SHA-256 with the candidate and checks the invoked version.

```bash
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- ensure-tools --tools git-cliff,oasdiff
dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- consumer-smoke /path/to/ISLAMU.Release.0.1.0.nupkg
```

Both `consumer-smoke` and `binary-smoke /absolute/path/to/Release.Cli` run in a temporary Git repository, verify cached tools against embedded pins, render release notes with the bundled template and check that an invalid option returns 64. Neither publishes anything.

External commands have independent stdout and stderr limits (8 MiB each by default). A timeout or overflow stops the command; cleanup has its own five-second deadline. If the diagnostic includes `process_cleanup_incomplete`, check for remaining processes before retrying. The original failure is still reported.

### Option B: Non-`.NET` ISLAMU Repositories (Docs, Static Sites, or Future Non-`.NET` Tools)

The release workflow packages self-contained binaries for Linux (`x64`/`arm64`), macOS (`arm64`), and Windows (`x64`). [Verify the archive](verification-and-trust.md) before extracting it. For Linux CI, pin the extracted executable's SHA-256 independently and pass `cli-mode: standalone`, `cli-path` and `cli-sha256` to preflight and preparation. The actions never fall back to an arbitrary executable on `PATH`.

## Step 2: Wire the Local Commit-Message Hook

Create `.githooks/commit-msg` (mode `0755`):

```sh
#!/usr/bin/env sh
set -eu
exec dotnet tool run islamu-release -- preflight-commit "$1"
```

Activate it locally:

```bash
git config core.hooksPath .githooks
```

This validates every local commit message offline against your repository's `scope-registry.yaml` and `release-policy.yaml` before it ever reaches CI.

## Step 3: Declare Your Repository Release Configuration

Create four small files under `eng/release/`:

1. **`eng/release/release.config.yaml`** — declares your repo's OpenSSH namespace, artifact catalog (containers, binary packages, or NuGet packages), enabled contract differs, and changelog target path.
2. **`eng/release/policy/release-policy.yaml`** — defines commit types, breaking signals, omission trailers and embargo markers.
3. **`eng/release/policy/scope-registry.yaml`** — defines approved `publicScopes` and `engineeringScopes`. Nonbreaking internal types or engineering scopes are omitted automatically, not routed to another section. Breaking changes are always visible.
4. **`eng/release/trust/allowed-signers`** + **`eng/release/trust/rotation-history.md`** — enrolls your maintainer public SSH key(s) scoped strictly to `git` and your repo's unique hierarchical namespace `islamu.<repo>.release-checksums`.

Example `eng/release/trust/allowed-signers`:

```text
maintainer@example.org namespaces="git,islamu.my-repo.release-checksums" ssh-ed25519 AAAAC3NzaC1lZDI1NTE5...
```

See the [Configuration Reference](configuration-reference.md) for complete examples covering both container-based services (`ISLAMU Event`) and cross-platform binary/WASM tools (`ISLAMU Configurator`).

## Step 4: Add a Thin `.github/workflows/release.yml`

Use the [complete release workflow](../../.github/workflows/release.yml) as the job graph. Replace `$/actions/...` references with `islamu-ngo/Release-Engineering/actions/...@<40-char-sha>` and a version comment. Use your own build steps and omit NuGet publication if not applicable. The following **preflight job** illustrates the consumer interface. Install the matching SDK before restoring a local tool.

```yaml
name: Release

on:
  push:
    tags:
      - "v*"

permissions:
  contents: read

concurrency:
  group: release-${{ github.ref }}
  cancel-in-progress: false

jobs:
  preflight:
    runs-on: ubuntu-24.04
    outputs:
      version: ${{ steps.tag.outputs.version }}
      prerelease: ${{ steps.tag.outputs.prerelease }}
      tag-object: ${{ steps.tag.outputs.tag-object }}
      commit: ${{ steps.tag.outputs.commit }}
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with:
          fetch-depth: 0
          persist-credentials: false
      - uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0
        with:
          global-json-file: global.json
      - id: tag
        uses: islamu-ngo/Release-Engineering/actions/preflight-tag@<40-char-sha> # v0.1.0
        with:
          token: ${{ github.token }}
```

Commit `release.yaml` and `summary.md` under `eng/release/inputs/<version>/` before tagging. The Action and CLI use this directory by default. Keep the post-release archive separate. Transfer outputs between jobs using immutable artifact IDs with digest checking. Pass `fromJSON(needs.prepare-and-seal.outputs.subjects)` to the signing matrix and require the entire matrix before publishing. See [the action contracts](actions-and-workflows.md) for registry credentials and permissions.

For a change needing additional guidance, run `islamu-release create-change --version 0.1.0 --type fix --scope cli --title "Settings revised" --summary "Read the migration guide"` with a registered scope. Commit the generated YAML under `eng/release/inputs/0.1.0/changes/` with the matching change and add the printed ID as a `Change-Id: CHG-YYYY-NNNN` trailer. Run `islamu-release prepare --version 0.1.0 --dry-run` to preview it.

> **Why Composite Actions instead of one giant reusable workflow?** Because Composite Actions run inside your repository's own job, Sigstore Fulcio binds the OIDC signing certificate directly to `https://github.com/islamu-ngo/<YOUR-REPO>/.github/workflows/release.yml@refs/tags/v<version>` instead of a generic shared URL.

## Step 5: Enable Dependabot for Zero-Friction Upgrades

Add `github-actions` and `nuget` ecosystems to `.github/dependabot.yml` (grouping updates weekly). Whenever `islamu-ngo/Release-Engineering` cuts a new release:

1. Dependabot opens a small PR updating `.config/dotnet-tools.json` and the 40-character commit SHAs in `.github/workflows/release.yml`.
2. CI validates the bump PR via `_workflow-security.yml` and your test suite.
3. You review and merge — staying cryptographically pinned with zero manual copy-pasting and zero silent upstream drift.

## Next Steps

- Read the [End-to-End Release Lifecycle](release-lifecycle.md) for the full everyday vs. signed-tag release chain across ISLAMU repositories.
- Read the [Configuration Reference](configuration-reference.md) for every field in `release.config.yaml`.
- Review [Actions & Reusable Workflows](actions-and-workflows.md) for container registry mirroring (`CONTAINER_REGISTRY`) and workflow security linting.
- Walk through the [Verification & Trust Guide](verification-and-trust.md) before cutting your first signed tag.
