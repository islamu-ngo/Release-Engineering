#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C SYFT_CHECK_FOR_APP_UPDATE=false
source "$GITHUB_ACTION_PATH/../lib/cli.sh"

fail() { echo "$1" >&2; exit 1; }
[[ $(git rev-parse HEAD) == "$RELEASE_COMMIT" ]] || fail 'Checkout differs from verified release commit.'
[[ -d $STAGE && ! -L ${STAGE%/} ]] || fail 'A regular staging directory is required.'
STAGE=$(realpath -e -- "$STAGE")
shopt -s nullglob dotglob
for file in "$STAGE"/*; do
  [[ -f $file && ! -L $file && ${file##*/} =~ ^[a-zA-Z0-9][a-zA-Z0-9._+~-]*$ ]] ||
    fail 'Use flat regular package files with portable filenames.'
done

resolve_cli
tools=git-cliff,oasdiff,nfpm,syft
paths=$(release ensure-tools --tools "$tools" --print-paths)
while IFS='=' read -r key value; do
  case "$key" in
    NFPM_PATH) nfpm=$value ;;
    SYFT_PATH) syft=$value ;;
    GIT_CLIFF_PATH|OASDIFF_PATH) ;;
    *) fail 'Unexpected ensure-tools output.' ;;
  esac
done <<< "$paths"
[[ -x ${nfpm:-} && -x ${syft:-} ]] || fail 'Missing verified nFPM or Syft.'

if [[ -n ${NFPM_FORMATS:-} || -n ${NFPM_CONFIG:-} ]]; then
  [[ -f ${NFPM_CONFIG:-} && ! -L $NFPM_CONFIG && -n ${NFPM_FORMATS:-} ]] ||
    fail 'Provide both nFPM config and packagers.'
  IFS=, read -ra formats <<< "$NFPM_FORMATS"
  for format in "${formats[@]}"; do
    case "$format" in
      deb|rpm|apk|archlinux) "$nfpm" package --config "$NFPM_CONFIG" --packager "$format" --target "$STAGE/" ;;
      *) fail 'Unsupported nFPM packager.' ;;
    esac
  done
fi

while IFS= read -r name; do
  [[ -n $name ]] || continue
  [[ $name =~ ^[a-zA-Z0-9][a-zA-Z0-9._+~-]*$ && -f $STAGE/$name && ! -L $STAGE/$name ]] ||
    fail 'Invalid or missing SBOM subject.'
  [[ ! -e $STAGE/$name.cdx.json && ! -L $STAGE/$name.cdx.json ]] || fail 'SBOM already exists.'
  "$syft" scan "file:$STAGE/$name" -o "cyclonedx-json=$STAGE/$name.cdx.json"
  jq -e '.bomFormat == "CycloneDX" and (.specVersion | type == "string")' "$STAGE/$name.cdx.json" >/dev/null
done <<< "${SBOM_FILES:-}"

packages="$STAGE/release-packages.v1.json"
images="$STAGE/release-images.v1.json"
identity=(--version "$RELEASE_VERSION" --commit "$RELEASE_COMMIT")
release build-package-manifest --directory "$STAGE" "${identity[@]}" --output "$packages"
workspace=$(mktemp -d "$RUNNER_TEMP/release.XXXXXXXX")
prepared="$workspace/prepared"
sealed="$workspace/sealed"
prepare=(--version "$RELEASE_VERSION" --package-manifest "$packages" --output-dir "$prepared")
if [[ -n ${RELEASE_DIR:-} ]]; then prepare+=(--release-dir "$RELEASE_DIR"); fi
if [[ -f $images ]]; then prepare+=(--image-manifest "$images"); fi
if [[ ${DRY_RUN:-false} == true ]]; then prepare+=(--dry-run); fi
# prepare runs the contract diff pipeline with the same resolved base and head as the notes.
release prepare "${prepare[@]}"
[[ $(git rev-parse HEAD) == "$RELEASE_COMMIT" ]] || fail 'Checkout changed during preparation.'
identity+=(--tag "v$RELEASE_VERSION")
release seal-artifacts --directory "$STAGE" --prepared-dir "$prepared" "${identity[@]}" --output-dir "$sealed"
release verify-checksums --directory "$sealed" "${identity[@]}"
manifests=("$sealed/release-packages.v1.json")
if [[ -f $images ]]; then manifests+=("$sealed/release-images.v1.json"); fi
subjects=$(jq -cs '["files", (.[0].packages[] | select(.sbomFileName) | .fileName),
  (.[1].images[]? | .canonicalReferences[])]' "${manifests[@]}")
printf 'directory=%s\nsubjects=%s\n' "$sealed" "$subjects" >> "$GITHUB_OUTPUT"
