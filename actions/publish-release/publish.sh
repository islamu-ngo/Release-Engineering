#!/usr/bin/env bash
set -euo pipefail
shopt -s inherit_errexit
export LC_ALL=C
umask 077
trap 'echo "::error::Release verification or publication failed at line $LINENO" >&2' ERR
: "${GH_TOKEN:?}" "${GITHUB_OUTPUT:?}" "${GITHUB_STEP_SUMMARY:?}" "${BUNDLE:?}"
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
stage="$work/files"
mkdir "$stage"
manifest=release-artifact-manifest.v1.json
bundle=SHA256SUMS.sigstore.json
api="https://api.github.com/repos/$GITHUB_REPOSITORY"

# Match the sealer's SemVer grammar. A hyphen in build metadata is not a prerelease.
number='(0|[1-9][0-9]*)'
part="($number|[0-9]*[A-Za-z-][A-Za-z0-9-]*)"
jq -en --arg tag "$TAG" --arg oid "$TAG_OBJECT" --arg commit "$COMMIT" \
    --arg pattern "\\Av$number\\.$number\\.$number(-$part(\\.$part)*)?(\\+[A-Za-z0-9-]+(\\.[A-Za-z0-9-]+)*)?\\z" '
    ($tag | test($pattern)) and all($oid, $commit; test("\\A[0-9a-f]{40}\\z"))
    and (env.GITHUB_REPOSITORY | test("\\A[A-Za-z0-9-]+/[A-Za-z0-9_.-]+\\z"))' >/dev/null
prerelease=false
if [[ ${TAG%%+*} == *-* ]]; then prerelease=true; fi

# Snapshot each input once, hashing the very stream staged for upload. Reconstruct
# canonical SHA256SUMS from the flat inventory; never use its text as paths.
shopt -s dotglob nullglob
[[ -d $DIRECTORY && ! -L $DIRECTORY && ${BUNDLE##*/} == "$bundle" && ! -e $DIRECTORY/$bundle ]]
for path in "$DIRECTORY"/* "$BUNDLE"; do
    name=${path##*/}
    [[ -f $path && ! -L $path && ! -e $stage/$name ]]
    [[ $name != *[!A-Za-z0-9._+-]* && $name != .* && $name != *. ]]
    digest=$(dd if="$path" iflag=nofollow bs=1M status=none | tee -- "$stage/$name" | sha256sum)
    size=$(stat -c %s -- "$stage/$name")
    printf '%s\t%s\t%s\n' "$name" "${digest%% *}" "$size" >> "$work/index"
    if [[ $name != SHA256SUMS && $name != "$bundle" ]]; then
        printf '%s  %s\n' "${digest%% *}" "$name" >> "$work/canonical"
    fi
done
[[ -s $stage/$bundle && -s $stage/release-notes.md ]]
cmp "$work/canonical" "$stage/SHA256SUMS"
jq -Rn '[inputs | split("\t") | {name:.[0],sha:.[1],size:(.[2]|tonumber)}]' \
    < "$work/index" > "$work/expected"
jq -es --arg tag "$TAG" --arg commit "$COMMIT" --arg repo "$GITHUB_REPOSITORY" \
    --arg manifest "$manifest" --arg bundle "$bundle" --slurpfile inventory "$work/expected" '
    length == 1 and (.[0] | .schemaVersion == 1 and .repositorySlug == $repo
      and .tagName == $tag and .version == $tag[1:] and .commitOid == $commit
      and ([.artifacts[] | {name:.fileName,sha:.sha256,size:.sizeBytes}] | sort_by(.name))
        == ($inventory[0] | map(select(.name != $manifest and .name != $bundle and .name != "SHA256SUMS"))))' \
    "$stage/$manifest" >/dev/null

{
    printf '## Verified release %s\n\nTag object %s · commit %s\n\n~~~text\n' "$TAG" "$TAG_OBJECT" "$COMMIT"
    awk '{print $2 "  " $1}' "$work/index"
    if [[ -f $stage/release-images.v1.json ]]; then
        jq -r '.images[].canonicalReferences[] | select(test("\\A[A-Za-z0-9._:/-]+@sha256:[a-f0-9]{64}\\z"))' \
            "$stage/release-images.v1.json"
    fi
    printf '~~~\n\nAfter downloading the assets:\n\n~~~bash\n'
    printf 'cosign verify-blob --bundle SHA256SUMS.sigstore.json --certificate-identity https://github.com/%s/.github/workflows/release.yml@refs/tags/%s --certificate-oidc-issuer https://token.actions.githubusercontent.com SHA256SUMS\n' "$GITHUB_REPOSITORY" "$TAG"
    printf 'sha256sum --strict --check SHA256SUMS\n~~~\n'
} > "$work/summary"

request() {
    curl -q --silent --show-error --fail --proto '=https' --connect-timeout 15 --max-time 1800 \
        -H @<(printf 'Authorization: Bearer %s\n' "$GH_TOKEN") -H 'X-GitHub-Api-Version: 2022-11-28' "$@"
}

verify_tag() {
    request "$api/git/ref/tags/$TAG" | jq -es --arg tag "$TAG" --arg oid "$TAG_OBJECT" '
        select(length==1) | .[0] |
        .ref == ("refs/tags/"+$tag) and .object.type == "tag" and .object.sha == $oid' >/dev/null
    request "$api/git/tags/$TAG_OBJECT" | jq -es --arg tag "$TAG" --arg oid "$TAG_OBJECT" --arg commit "$COMMIT" '
        select(length==1) | .[0] |
        .sha == $oid and .tag == $tag and .object.type == "commit" and .object.sha == $commit' >/dev/null
}

pages() {
    local page=1 count
    while :; do
        request "$api/$1?per_page=100&page=$page" > "$work/page"
        count=$(jq -es 'select(length == 1 and (.[0]|type == "array")) | .[0] | length' "$work/page")
        jq -c '.[]' "$work/page"
        if (( count < 100 )); then break; fi
        ((++page))
    done
}

find_release() {
    pages releases | jq -es --arg tag "$TAG" --argjson pre "$prerelease" '
        select(all(.[]; .tag_name | type == "string")) |
        map(select(.tag_name == $tag)) |
        if length == 0 then 0
        elif length == 1 and .[0].draft == true and .[0].prerelease == $pre
        then .[0].id | select(type=="number" and .>0 and floor==.)
        else error("Published or ambiguous release") end'
}

release_id() {
    jq -es --arg tag "$TAG" --argjson pre "$prerelease" --argjson draft "$1" \
        --rawfile notes "$stage/release-notes.md" '
        select(length==1) | .[0] |
        select(.tag_name == $tag and .draft == $draft and .prerelease == $pre and .body == $notes)
        | .id | select(type=="number" and .>0 and floor==.)'
}

inventory() {
    pages "releases/$id/assets" | jq -ces --slurpfile expected "$work/expected" '
        sort_by(.name) | select(
          (map({name,size}) == ($expected[0] | map({name,size}) | sort_by(.name)))
          and all(.[]; .state == "uploaded" and (.id | type=="number" and .>0 and floor==.))
          and (unique_by(.id)|length) == length)
        | map({id,name,size,digest})'
}

verify_tag
id=$(find_release)
if [[ $id == 0 ]]; then
    jq -n --arg tag "$TAG" --arg commit "$COMMIT" --argjson pre "$prerelease" \
        --rawfile notes "$stage/release-notes.md" \
        '{tag_name:$tag,target_commitish:$commit,name:$tag,body:$notes,draft:true,prerelease:$pre}' > "$work/create"
    id=$(request -X POST -H 'Content-Type: application/json' --data-binary "@$work/create" \
        "$api/releases" | release_id true)
    current=$(request "$api/releases/$id" | release_id true)
    [[ $current == "$id" ]]
    pages "releases/$id/assets" | jq -es 'length == 0' >/dev/null
    while IFS=$'\t' read -r name sha size; do
        # Feed curl and the verifier from one read, without buffering a GiB in memory.
        exec 3> >(sha256sum > "$work/sent")
        hasher=$!
        tee /dev/fd/3 < "$stage/$name" | request -X POST -T - \
            -H 'Transfer-Encoding:' -H "Content-Length: $size" -H 'Content-Type: application/octet-stream' \
            "https://uploads.github.com/repos/$GITHUB_REPOSITORY/releases/$id/assets?name=${name//+/%2B}" |
            jq -es --arg name "$name" 'length==1 and .[0].name == $name and .[0].state == "uploaded"' >/dev/null
        exec 3>&-
        wait "$hasher"
        [[ $(< "$work/sent") == "$sha  -" ]]
    done < "$work/index"
else
    current=$(request "$api/releases/$id" | release_id true)
    [[ $current == "$id" ]]
fi

inventory > "$work/before"
jq -r --slurpfile expected "$work/expected" '
    .[] as $a | $expected[0][] | select(.name==$a.name) |
    if $a.digest != null and $a.digest != ("sha256:"+.sha) then error("Asset digest mismatch")
    else [$a.id,.sha] | @tsv end' "$work/before" > "$work/downloads"
while IFS=$'\t' read -r asset sha; do
    actual=$(request -L -H 'Accept: application/octet-stream' "$api/releases/assets/$asset" | sha256sum)
    [[ $actual == "$sha  -" ]]
done < "$work/downloads"

current=$(find_release)
[[ $current == "$id" ]]
inventory > "$work/after"
cmp "$work/before" "$work/after"
current=$(request "$api/releases/$id" | release_id true)
[[ $current == "$id" ]]
verify_tag
published=$(request -X PATCH -H 'Content-Type: application/json' --data-binary '{"draft":false}' \
    "$api/releases/$id" | release_id false)
[[ $published == "$id" ]]
url="https://github.com/$GITHUB_REPOSITORY/releases/tag/$TAG"
printf 'release-id=%s\nurl=%s\n' "$id" "$url" >> "$GITHUB_OUTPUT"
cat "$work/summary" >> "$GITHUB_STEP_SUMMARY"
