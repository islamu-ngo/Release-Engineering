#!/usr/bin/env bash

release() {
  "${release_cli[@]}" "$@"
}

resolve_cli() {
  [[ ${CLI_REVISION:-} =~ ^[0-9a-f]{40}$ ]] ||
    { echo 'A reviewed CLI commit SHA is required.' >&2; return 1; }
  case "$CLI_MODE" in
    source)
      [[ -n ${GITHUB_REPOSITORY:-} && ${CLI_ACTION_REPOSITORY:-} == "$GITHUB_REPOSITORY" &&
         $CLI_REVISION == "${GITHUB_WORKFLOW_SHA:-}" && $CLI_REVISION == "$(git rev-parse --verify HEAD)" ]] ||
        { echo 'The approved source, workflow and checkout revisions must match.' >&2; return 1; }
      local changes
      changes=$(git status --porcelain --ignored)
      [[ -z $changes ]] || { echo 'Expected a fresh source checkout.' >&2; return 1; }
      local project=src/Release.Cli/Release.Cli.csproj
      dotnet build "$project" --configuration Release -m:1 -nr:false --verbosity quiet -p:RestoreLockedMode=true
      release_cli=(dotnet src/Release.Cli/bin/Release/net10.0/Release.Cli.dll)
      ;;
    standalone)
      if [[ ${CLI_REVISION} != "${CLI_ACTION_REF:-}" || ! ${CLI_SHA256:-} =~ ^[0-9a-f]{64}$ ||
            ! ${CLI_ARCHIVE_SHA256:-} =~ ^[0-9a-f]{64}$ || ! -f ${CLI_ARCHIVE:-} || -L $CLI_ARCHIVE ]]; then
        echo 'Pin the Action revision, CLI archive and executable independently.' >&2
        return 1
      fi
      local work digest
      work=$(mktemp -d "${RUNNER_TEMP:?}/cli.XXXXXXXX")
      digest=$(tee "$work/cli.tar.gz" < "$CLI_ARCHIVE" | sha256sum)
      [[ $digest == "$CLI_ARCHIVE_SHA256  -" ]] ||
        { echo 'CLI archive digest mismatch.' >&2; return 1; }
      local members mode
      members=$(tar -tzf "$work/cli.tar.gz")
      mode=$(tar -tvzf "$work/cli.tar.gz")
      [[ $members == islamu-release && $mode == -??x* ]] ||
        { echo 'Expected a single executable islamu-release archive member.' >&2; return 1; }
      digest=$(tar -xOzf "$work/cli.tar.gz" -- islamu-release | tee "$work/islamu-release" | sha256sum)
      [[ $digest == "$CLI_SHA256  -" ]] ||
        { echo 'CLI executable digest mismatch.' >&2; return 1; }
      chmod 500 "$work/islamu-release"
      release_cli=("$work/islamu-release")
      ;;
    *) echo 'cli-mode must be source or standalone.' >&2; return 1 ;;
  esac
  local identity
  identity=$(release --version)
  [[ $identity == *"+$CLI_REVISION" ]] ||
    { echo 'CLI producer revision mismatch.' >&2; return 1; }
}
