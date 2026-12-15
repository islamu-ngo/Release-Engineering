#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
root=$(git rev-parse --show-toplevel)
export root
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export state="$tmp/api" DIRECTORY="$tmp/sealed files" BUNDLE="$tmp/SHA256SUMS.sigstore.json"
export GITHUB_REPOSITORY=example/project GITHUB_OUTPUT="$tmp/out" GITHUB_STEP_SUMMARY="$tmp/summary"
export TAG=v1.0.0-rc.1 TAG_OBJECT=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
export COMMIT=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb RELEASE_ID=42 scenario=create
export GH_TOKEN=offline
curl() { bash "$root/tests/Actions/fixtures/publication/github.sh" "$@"; }
export -f curl
mkdir "$DIRECTORY" "$state"
touch "$state/assets"
printf 'bundle' > "$BUNDLE"
printf 'Notes\n' > "$DIRECTORY/release-notes.md"
printf 'binary\0bytes' > "$DIRECTORY/package.zip"
printf '{}\n' | tee "$DIRECTORY/contract-diff.v1.json" "$DIRECTORY/release-context.v1.json" \
    "$DIRECTORY/package.zip.cdx.json" > "$DIRECTORY/release-packages.v1.json"
jq -n '[{version:env.TAG,extra:{repositorySlug:env.GITHUB_REPOSITORY},
    commits:(["a","b","c","d"]|map({id:(.*40)}))}]' > "$DIRECTORY/release-rendering-context.v1.json"
(
    cd "$DIRECTORY"
    for file in *; do
        jq -nc --arg name "$file" --arg sha "$(sha256sum < "$file" | cut -d' ' -f1)" \
            --argjson size "$(stat -c %s "$file")" '{fileName:$name,sha256:$sha,sizeBytes:$size}'
    done > "$tmp/entries"
    jq -s '{schemaVersion:1,tagName:env.TAG,version:"1.0.0-rc.1",commitOid:env.COMMIT,
        repositorySlug:env.GITHUB_REPOSITORY,artifacts:.}' "$tmp/entries" > release-artifact-manifest.v1.json
    sha256sum -- * > SHA256SUMS
)
publish() { bash "$root/actions/publish-release/publish.sh"; }
credit() { bash "$root/actions/append-contributors/append.sh"; }

publish
jq -e '.draft==false and .prerelease==true and .body=="Notes\n"' "$state/release"
jq -e '.=={draft:false}' "$state/patch"
grep -Fx 'release-id=42' "$GITHUB_OUTPUT"
grep -Fx 'url=https://github.com/example/project/releases/tag/v1.0.0-rc.1' "$GITHUB_OUTPUT"
grep -F 'package.zip' "$GITHUB_STEP_SUMMARY"
for file in "$DIRECTORY"/* "$BUNDLE"; do
    cmp "$file" "$state/${file##*/}"
    grep -Fx "${file##*/}" "$state/downloads"
done

jq '.draft=true' "$state/release" > "$tmp/draft"
cp "$tmp/draft" "$state/release"
for scenario in unavailable collision wrong-tag wrong-flag missing extra moved replaced \
    tamper-package.zip tamper-SHA256SUMS tamper-SHA256SUMS.sigstore.json; do
    : > "$state/writes"
    : > "$state/downloads"
    : > "$GITHUB_OUTPUT"
    echo "Reject $scenario"
    if publish > "$tmp/log" 2>&1 || [[ -s $state/writes || -s $GITHUB_OUTPUT ]]; then
        cat "$tmp/log" >&2
        exit 1
    fi
done
scenario=resume
publish
[[ $(< "$state/writes") == 'PATCH releases/42' ]]
: > "$state/writes"
scenario=outage credit
[[ ! -s $state/writes ]]
credit
jq -e 'keys==["body"] and (.body|startswith("Notes\n") and endswith("\n@Sample-Dev\n")
    and (contains("example.invalid")|not) and (contains("injected")|not))' "$state/patch"
credit
[[ $(< "$state/writes") == 'PATCH releases/42' ]]
(cd "$DIRECTORY" && sha256sum --check SHA256SUMS)

state="$tmp/stable"
mkdir "$state"
touch "$state/assets"
TAG=v1.0.0+build-2
manifest=release-artifact-manifest.v1.json
jq '.tagName=env.TAG | .version="1.0.0+build-2"' "$DIRECTORY/$manifest" > "$tmp/stable-manifest"
mv "$tmp/stable-manifest" "$DIRECTORY/$manifest"
(cd "$DIRECTORY" && rm SHA256SUMS && sha256sum -- * > SHA256SUMS)
mv "$DIRECTORY/package.zip" "$tmp/package"
ln -s "$tmp/package" "$DIRECTORY/package.zip"
if publish 2> "$tmp/log" || [[ -s $state/writes ]]; then exit 1; fi
rm "$DIRECTORY/package.zip"
printf 'changed' > "$DIRECTORY/package.zip"
if publish > "$tmp/log" 2>&1 || [[ -s $state/writes ]]; then exit 1; fi
mv "$tmp/package" "$DIRECTORY/package.zip"
publish
jq -e '.draft==false and .prerelease==false' "$state/release"
echo 'Publication checks passed'
