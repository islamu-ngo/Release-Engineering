# Getting Started: Onboarding an ISLAMU Repository

This guide walks ISLAMU repository maintainers through onboarding an **`islamu-ngo/*`** repository onto **ISLAMU Release Engineering** — without copying release tooling code or bloated workflow scripts.

> **Scope Note:** ISLAMU Release Engineering is open-source (MIT) for full public auditability and trust, and is maintained strictly as internal tooling for ISLAMU repositories. Outside teams are welcome to fork and adapt it under MIT, without upstream support guarantees.

> **Pre-release:** `<40-char-sha>` and `0.1.0` are examples. A tag does not establish package availability or approval. Use a local folder only for candidate packages.

## Prerequisites

Standalone builds target `linux-x64`, `linux-arm64`, `osx-arm64`, and `win-x64`. The Windows toolchain lock uses `windows-x64` for external tools. A standalone executable does not require the .NET SDK at runtime; building from source still requires the repository SDK.

- A Git repository with Conventional Commits enforced on `main` or `develop`.
- An offline maintainer SSH key (`ssh-ed25519` or hardware-backed `ed25519-sk`) kept exclusively on your workstation or FIDO2 hardware key — **never** stored in the repository or GitHub Secrets.
- For `.NET` repositories: `.NET 10` SDK and `MinVer` (`PrivateAssets="all"`) in `Directory.Build.props` so assembly/package versions derive automatically from signed `v*` tags.

## Step 1: Install `ISLAMU.Release` (`islamu-release`)

### Option A: Local .NET tool manifest

Pin the developer tool version in `.config/dotnet-tools.json`. This is not how hosted preflight or preparation starts:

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

Only after the approved version is available from your configured source, restore locally:

```bash
dotnet tool restore
dotnet tool run islamu-release -- --version
```

For an unpublished transfer, obtain the approved identity separately from the package and its adjacent checksum. Supply `ISLAMU_TOOL_APPROVAL` in the form `ISLAMU.Release:<version>:<40-character-revision>:<length-in-bytes>:<lowercase-sha256>` to the last command below. Run from a trusted Release Engineering checkout. The build host verifies that identity before restore, uses only a temporary folder feed, checks restored packages and executable files before launch, then compares the full version including the producer revision. Without the approval variable this is only a smoke test of a local build at HEAD.

```bash
dotnet build src/Release.Cli/Release.Cli.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet run --project src/Release.Cli/Release.Cli.csproj --configuration Release --no-build -- ensure-tools --tools git-cliff,oasdiff
dotnet build eng/automation/Release.Build/Release.Build.csproj --configuration Release -m:1 -nr:false --verbosity quiet
dotnet run --project eng/automation/Release.Build/Release.Build.csproj --configuration Release --no-build -- consumer-smoke /path/to/ISLAMU.Release.0.1.0.nupkg
```

Both `consumer-smoke` and `binary-smoke /absolute/path/to/Release.Cli` run in a temporary Git repository, verify cached tools against embedded pins, render release notes with the bundled template and check that an invalid option returns 64. Neither publishes anything.

External commands have independent stdout and stderr limits (8 MiB each by default). A timeout or overflow stops the command; cleanup has its own five-second deadline. If the diagnostic includes `process_cleanup_incomplete`, check for remaining processes before retrying. The original failure is still reported.

### Option B: Non-`.NET` ISLAMU Repositories (Docs, Static Sites, or Future Non-`.NET` Tools)

The release workflow packages all four targets on Linux. Native CI builds and runs its own executable on each matching host. To qualify a transferred archive, verify its digest, single member, mode where applicable and executable digest against independent expectations before running that member unprivileged on its target. For Linux CI use the intact archive and [approved pins](actions-and-workflows.md#1-composite-actions-actions).

The producer's optional CI transfer drill uses rehearsal packages and a synthetic witness, not a signed release. Never use a rehearsal artifact as a download source or transfer its result to a later build with different bytes.

## Step 2: Wire the Local Commit-Message Hook

First check `git config --show-origin --get core.hooksPath` and the existing `commit-msg` in the active hooks directory (normally `.git/hooks`). **Do not overwrite or bypass user hooks.** If hooks are already managed, have their owner add the preflight call to the existing chain and preserve its failures. Otherwise create `.githooks/commit-msg` (mode `0755`):

```sh
#!/usr/bin/env sh
set -eu
exec dotnet tool run islamu-release -- preflight-commit "$1"
```

Only when no existing hook setup would be displaced, activate it locally:

```bash
git config core.hooksPath .githooks
```

This validates every local commit message offline against your repository's `scope-registry.yaml` and `release-policy.yaml` before it ever reaches CI.

## Step 3: Declare Your Repository Release Configuration

Set up the following under `eng/release/`:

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

The [self-release workflow](../../.github/workflows/release.yml) illustrates job boundaries. Its five-subject checks, registry receipt and NuGet jobs are specific to this tool. Supply your own build, subject expectations and publication gates. Pin external Actions to full commit SHAs with version comments. For both preflight and preparation, replace self-only `source` with the default `standalone` inputs below. Have the steward set `RELEASE_ENGINEERING_SHA` to that same pin, `RELEASE_CLI_URL` to the approved HTTPS archive and both digest variables from the reviewed producer evidence. Repeat the download in each clean job, outside the payload directory.

The stock runner in the example is for preflight only. Before tagging, have the runner steward
provision a fresh, isolated Linux runner for `prepare-and-seal` with the independently reviewed
`Release.Build` executable at `$RUNNER_TOOL_CACHE/islamu/release-build`. Confirm the caller
workflow can use that runner and the job cannot replace the host or its tool-cache binding. See the
[preparation Action contract](actions-and-workflows.md#actionsprepare-and-seal).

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
      - name: Fetch the approved Linux CLI archive
        env:
          CLI_URL: ${{ vars.RELEASE_CLI_URL }}
        run: curl --fail --silent --show-error --location --proto '=https' --max-time 120 --output "$RUNNER_TEMP/cli.tar.gz" -- "$CLI_URL"
      - id: tag
        uses: islamu-ngo/Release-Engineering/actions/preflight-tag@<40-char-sha> # v0.1.0
        with:
          token: ${{ github.token }}
          cli-revision: ${{ vars.RELEASE_ENGINEERING_SHA }}
          cli-archive: ${{ runner.temp }}/cli.tar.gz
          cli-archive-sha256: ${{ vars.RELEASE_CLI_ARCHIVE_SHA256 }}
          cli-sha256: ${{ vars.RELEASE_CLI_SHA256 }}
```

Commit `release.yaml` and `summary.md` under `eng/release/inputs/<version>/` before tagging. The Action and CLI use this directory by default. Keep the post-release archive separate. Transfer outputs between jobs using immutable artifact IDs with digest checking. Pass `fromJSON(needs.prepare-and-seal.outputs.subjects)` to the signing matrix and require the entire matrix before publishing. See [the action contracts](actions-and-workflows.md) for registry credentials and permissions.

For a change needing additional guidance, run `islamu-release create-change --version 0.1.0 --type fix --scope cli --title "Settings revised" --summary "Read the migration guide"`. Use a release-visible type and a scope listed in `publicScopes`; substitute them if `fix` and `cli` are not configured that way. Commit the generated YAML under `eng/release/inputs/0.1.0/changes/` with the matching change and add the printed ID as a `Change-Id: CHG-YYYY-NNNN` trailer. With `preview` absent, run `islamu-release prepare --version 0.1.0 --output-dir preview` and inspect `preview/release-notes.md`. Use `--dry-run` instead of `--output-dir preview` only to validate without retaining files.

> **Why Composite Actions instead of one giant reusable workflow?** Because Composite Actions run inside your repository's own job, Sigstore Fulcio binds the OIDC signing certificate directly to `https://github.com/islamu-ngo/<YOUR-REPO>/.github/workflows/release.yml@refs/tags/v<version>` instead of a generic shared URL.

## Step 5: Review each upgrade

1. Treat Dependabot or manual changes as proposals. Review the local tool version, Action SHA, matching CLI producer revision, archive URL, archive SHA-256, executable SHA-256 and any tool lock changes together with the preparation host revision and executable digest.
2. Have the steward verify the producer evidence and approve protected settings separately. A PR cannot authorize those settings. Confirm runner access and rehearse both clean job launches, including preparation with the reviewed host, and the caller's build and verification before switching pins.
3. Keep the prior reviewed combination for rollback of unpublished changes. Record attended time, files, settings and failed launches for first setup and upgrade separately.

## Next Steps

- Read the [End-to-End Release Lifecycle](release-lifecycle.md) for the full everyday vs. signed-tag release chain across ISLAMU repositories.
- Read the [Configuration Reference](configuration-reference.md) for every field in `release.config.yaml`.
- Review [Actions & Reusable Workflows](actions-and-workflows.md) for container registry mirroring (`CONTAINER_REGISTRY`) and workflow security linting.
- Walk through the [Verification & Trust Guide](verification-and-trust.md) before cutting your first signed tag.
