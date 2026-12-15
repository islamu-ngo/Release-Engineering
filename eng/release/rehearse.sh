#!/usr/bin/env bash
set -euo pipefail

cd "$(git rev-parse --show-toplevel)"
export RELEASE_VERSION=${1:?Usage: bash eng/release/rehearse.sh VERSION}
export RELEASE_COMMIT RUNNER_TEMP GITHUB_OUTPUT CLI_MODE=source DRY_RUN=true
RELEASE_COMMIT=$(git rev-parse HEAD)
RUNNER_TEMP=$(mktemp -d)
trap 'rm -rf -- "$RUNNER_TEMP"' EXIT
GITHUB_OUTPUT="$RUNNER_TEMP/outputs"
export GITHUB_ACTION_PATH="$PWD/actions/prepare-and-seal"
export STAGE="$RUNNER_TEMP/stage" RELEASE_DIR="eng/release/inputs/$RELEASE_VERSION"
export ISLAMU_EXECUTION_PROFILE=constrained DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1
export MSBUILDDISABLENODEREUSE=1 DOTNET_GCConserveMemory=5

# Simulate the pending tag only in this process, never in the publishing workflow.
export MinVerVersionOverride="$RELEASE_VERSION"
bash eng/release/package-cli.sh
(
  mkdir -p "$RUNNER_TEMP/consumer/.config"
  cd "$RUNNER_TEMP/consumer"
  export CLI_MODE=tool NUGET_PACKAGES="$RUNNER_TEMP/consumer/packages"
  jq -n --arg version "$RELEASE_VERSION" \
    '{version:1,isRoot:true,tools:{"islamu.release":{version:$version,commands:["islamu-release"]}}}' \
    > .config/dotnet-tools.json
  printf '<configuration><packageSources><clear/><add key="local" value="../stage"/></packageSources></configuration>\n' > NuGet.Config
  source "$GITHUB_ACTION_PATH/../lib/cli.sh"
  resolve_cli
  version=$(release --version)
  [[ ${version%%+*} == "$RELEASE_VERSION" ]]
  printf 'Restored tool version: %s\n' "$version"
)
export SBOM_FILES
SBOM_FILES=$(<"$RUNNER_TEMP/sbom-files")
bash "$GITHUB_ACTION_PATH/prepare.sh"
sealed=$(awk -F= '$1=="directory" {print $2}' "$GITHUB_OUTPUT")
[[ -d $sealed ]]
(
  cd "$sealed"
  sha256sum --strict -c SHA256SUMS
  jq -e '(.packages | length) == 5 and ([.packages[] | select(.sbomFileName)] | length) == 4' \
    release-packages.v1.json
  jq -e '.baselineStatus and .version' release-context.v1.json
  test -s release-notes.md
)
src/Release.Cli/bin/Release/net10.0/Release.Cli verify-checksums --directory "$sealed" \
  --version "$RELEASE_VERSION" --tag "v$RELEASE_VERSION" --commit "$RELEASE_COMMIT"

export GITHUB_REPOSITORY GITHUB_SHA="$RELEASE_COMMIT" GITHUB_REF_TYPE=tag
GITHUB_REPOSITORY=$(jq -er .repositorySlug "$sealed/release-artifact-manifest.v1.json")
export GITHUB_REF_NAME="v$RELEASE_VERSION" GITHUB_REF="refs/tags/v$RELEASE_VERSION"
export GITHUB_WORKFLOW_REF="$GITHUB_REPOSITORY/.github/workflows/release.yml@$GITHUB_REF"
subjects=$(awk -F= '$1=="subjects" {print $2}' "$GITHUB_OUTPUT")
jq -er 'select(length == 5 and .[0] == "files" and (unique | length) == 5) | .[]' \
  <<< "$subjects" > "$RUNNER_TEMP/subjects"
while read -r subject; do
  DIRECTORY="$sealed" SUBJECT="$subject" bash actions/sign-and-attest/subjects.sh
  printf 'Validated signing subject: %s\n' "$subject"
done < "$RUNNER_TEMP/subjects"
