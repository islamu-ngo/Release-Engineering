#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
action=$(realpath "$(dirname "$0")/../../actions/sign-and-attest/subjects.sh")
root=$(mktemp -d)
trap 'rm -rf -- "$root"' EXIT
export RUNNER_TEMP="$root" DIRECTORY="$root/sealed files" GITHUB_OUTPUT="$root/output"
export GITHUB_REPOSITORY=islamu-ngo/sample GITHUB_REF_TYPE=tag GITHUB_REF_NAME=v0.1.0
export GITHUB_REF=refs/tags/v0.1.0 GITHUB_SHA=9d1588801234567890abcdef1234567890abcdef
export GITHUB_WORKFLOW_REF="$GITHUB_REPOSITORY/.github/workflows/release.yml@$GITHUB_REF"
mkdir "$DIRECTORY"
cd "$DIRECTORY"
manifest=release-artifact-manifest.v1.json
image=ghcr.io/islamu-ngo/sample
digest=sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef
for file in contract-diff.v1.json release-context.v1.json release-notes.md release-rendering-context.v1.json; do
    printf '{}' > "$file"
done
printf hello > cli.zip
printf '{"bomFormat":"CycloneDX"}' > cli.zip.cdx.json
printf '{"schemaVersion":1,"version":"0.1.0","commitOid":"%s","images":[{"imageName":"sample","digest":"%s","canonicalReferences":["%s@%s"]}]}' \
    "$GITHUB_SHA" "$digest" "$image" "$digest" > release-images.v1.json
printf '{"schemaVersion":1,"version":"0.1.0","commitOid":"%s","packages":[{
    "fileName":"cli.zip","sizeBytes":5,"sha256":"2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824",
    "sbomFileName":"cli.zip.cdx.json","sbomSizeBytes":25,"sbomSha256":"%s"}]}' \
    "$GITHUB_SHA" "$(sha256sum cli.zip.cdx.json | cut -d' ' -f1)" > release-packages.v1.json

seal() {
    rm -f SHA256SUMS "$manifest"
    for file in *; do
        jq -n --arg name "$file" --arg hash "$(sha256sum "$file" | cut -d' ' -f1)" \
            --argjson size "$(stat -c %s "$file")" \
            '{fileName:$name,sha256:$hash,sizeBytes:$size,tier:(if $name=="cli.zip" then "binary" else "metadata" end)}'
    done | jq -s '{schemaVersion:1,repositorySlug:env.GITHUB_REPOSITORY,version:"0.1.0",
        tagName:"v0.1.0",commitOid:env.GITHUB_SHA,artifacts:.}' > "$root/manifest"
    mv "$root/manifest" "$manifest"
    sha256sum -- * > SHA256SUMS
}

run() {
    : > "$GITHUB_OUTPUT"
    SUBJECT=$1 bash "$action"
}
field() { awk -v key="$1=" 'index($0,key)==1 {print substr($0,length(key)+1)}' "$GITHUB_OUTPUT"; }
reject() {
    if run "$1" > "$root/log" 2>&1 || [[ -s $GITHUB_OUTPUT ]]; then
        printf 'Expected rejection without outputs: %s\n' "$2" >&2
        exit 1
    fi
}

seal
run files
[[ $(field mode) == files && $(field work) != "$DIRECTORY/"* ]]
cmp SHA256SUMS "$(field work)/SHA256SUMS"
diff -u <(sha256sum -- *) <(sort -k2 "$(field checksums)")
run "$image@$digest"
[[ $(field mode) == image && $(field name) == "$image" && $(field digest) == "$digest" ]]
run cli.zip
[[ $(field mode) == package && $(field name) == cli.zip && $(field digest) == "sha256:$(sha256sum cli.zip | cut -d' ' -f1)" ]]
predicate=$(field sbom)
cmp "$predicate" cli.zip.cdx.json

GITHUB_WORKFLOW_REF="other/repo/.github/workflows/release.yml@$GITHUB_REF" reject files 'foreign workflow'
GITHUB_REF_TYPE=branch reject files 'branch'
GITHUB_SHA=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa reject files 'different commit'
reject "$image:latest@$digest" 'mutable tag'
reject "ghcr.io/other/sample@$digest" 'same digest at another registry path'
reject $'cli.zip\nmode=image' 'multiline input'
reject release-notes.md 'not a package'
ln -s cli.zip .hidden
reject files 'hidden symlink'
unlink .hidden
printf 'jello' > cli.zip
reject files 'same-length tamper'
sha256sum -- *zip *json *md | sort -k2 > SHA256SUMS
reject files 'updated checksums but stale manifest'
printf hello > cli.zip
printf ' ' >> cli.zip.cdx.json
[[ $(stat -c %s "$predicate") == 25 ]]
seal
reject cli.zip 'resealed metadata but stale SBOM pairing'
printf 'sign-and-attest: offline subject checks passed\n'
