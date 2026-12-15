#!/usr/bin/env bash

release() {
  "${release_cli[@]}" "$@"
}

resolve_cli() {
  case "$CLI_MODE" in
    tool)
      dotnet tool restore --tool-manifest .config/dotnet-tools.json --disable-parallel
      release_cli=(dotnet tool run islamu-release --)
      ;;
    source)
      local project=src/Release.Cli/Release.Cli.csproj
      dotnet build "$project" --configuration Release -m:1 -nr:false --verbosity quiet
      release_cli=(dotnet src/Release.Cli/bin/Release/net10.0/Release.Cli.dll)
      ;;
    standalone)
      if [[ ! $CLI_SHA256 =~ ^[0-9a-f]{64}$ || ! -f $CLI_PATH || -L $CLI_PATH || ! -x $CLI_PATH ]]; then
        echo 'A standalone CLI requires a regular executable and its lowercase SHA-256.' >&2
        return 1
      fi
      local binary
      binary=$(realpath -e -- "$CLI_PATH")
      if [[ $(sha256sum < "$binary") != "$CLI_SHA256  -" ]]; then
        echo 'CLI digest mismatch.' >&2
        return 1
      fi
      release_cli=("$binary")
      ;;
    *) echo 'cli-mode must be tool, source or standalone.' >&2; return 1 ;;
  esac
}
