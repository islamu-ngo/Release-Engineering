#!/usr/bin/env bash
set -euo pipefail
project=src/Release.Cli/Release.Cli.csproj
[[ $RELEASE_VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[A-Za-z0-9.-]+)?$ ]] ||
  { echo 'NuGet release versions cannot include build metadata.' >&2; exit 1; }
mkdir -- "$STAGE"
work=$(mktemp -d "$RUNNER_TEMP/publish.XXXXXXXX")
trap 'rm -rf -- "$work"' EXIT
options=(--configuration Release -m:1 -nr:false --verbosity minimal)
dotnet pack "$project" "${options[@]}" --output "$STAGE"
[[ -f $STAGE/ISLAMU.Release.$RELEASE_VERSION.nupkg ]] ||
  { echo 'MinVer package version does not match the release.' >&2; exit 1; }
for rid in linux-x64 linux-arm64 osx-arm64 win-x64; do
  dotnet publish "$project" "${options[@]}" -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:PackAsTool=false --output "$work/$rid"
  name="islamu-release-cli-$RELEASE_VERSION-$rid"
  if [[ $rid == win-x64 ]]; then
    mv "$work/$rid/Release.Cli.exe" "$work/$rid/islamu-release.exe"
    zip -qj "$STAGE/$name.zip" "$work/$rid/islamu-release.exe"
    printf '%s.zip\n' "$name"
  else
    mv "$work/$rid/Release.Cli" "$work/$rid/islamu-release"
    if [[ $rid == linux-x64 ]]; then "$work/$rid/islamu-release" --version >&2; fi
    tar -C "$work/$rid" -czf "$STAGE/$name.tar.gz" islamu-release
    printf '%s.tar.gz\n' "$name"
  fi >> "$RUNNER_TEMP/sbom-files"
done
