#!/usr/bin/env bash
set -euo pipefail
umask 077

# Failures here must never invalidate a published release. Keep API bodies
# (especially raw commit metadata) out of diagnostics and runner commands.
finish() {
    if (( $? != 0 )); then echo '::warning::Contributor credits skipped; release remains published.'; fi
    if [[ -n $work ]]; then rm -rf -- "$work"; fi
    exit 0
}
work=
trap finish EXIT
work=$(mktemp -d)
context="${DIRECTORY:?}/release-rendering-context.v1.json"
[[ -n ${GH_TOKEN:-} && -f $context && ! -L $context && ! -L $DIRECTORY ]]
jq -en 'env.RELEASE_ID | test("\\A[1-9][0-9]*\\z")' >/dev/null
api="https://api.github.com/repos/$GITHUB_REPOSITORY"
release="$api/releases/$RELEASE_ID"
request() {
    curl -q --silent --fail --connect-timeout 5 --max-time 20 \
        -H @<(printf 'Authorization: Bearer %s\n' "$GH_TOKEN") -H 'X-GitHub-Api-Version: 2022-11-28' "$@"
}

# Use only the public projection, not rangeDisplayIds (includes omitted commits).
jq -es 'select(length==1 and (.[0]|length)==1) | .[0][0] |
    select(.extra.repositorySlug == env.GITHUB_REPOSITORY and (.version|type=="string")) |
    {tag:.version, ids:([.commits[].id | strings | select(test("\\A[0-9a-f]{40}\\z"))] | unique)}' \
    "$context" > "$work/context"
jq -r '.ids[]' "$work/context" > "$work/ids"
while read -r oid; do
    request "$api/commits/$oid" | jq -rs --arg oid "$oid" '
      select(length==1) | .[0] |
      select(.sha==$oid and .author.type=="User") | .author.login | strings |
      select(length<=39 and test("\\A[A-Za-z0-9]+(-[A-Za-z0-9]+)*\\z"))' >> "$work/logins"
done < "$work/ids"
[[ -s $work/logins ]] || exit 0

# Fetch the mutable body last. Preserve edits and skip reruns rather than
# rebuilding the body from the immutable notes.
request "$release" | jq -cs --slurpfile ctx "$work/context" --rawfile handles "$work/logins" '
    select(length==1) | .[0] |
    select(.draft==false and (.id|tostring)==env.RELEASE_ID and .tag_name==$ctx[0].tag) |
    select(has("body") and (.body==null or (.body|type=="string"))) |
    (.body // "") | select(contains("<!-- islamu:contributors -->")|not) |
    {body:(. + "\n\n<!-- islamu:contributors -->\n## Contributors\n\n" +
      ($handles | split("\n") | map(select(length>0)) | unique_by(ascii_downcase) |
       map("@"+.) | join(", ")) + "\n")}' > "$work/patch"
[[ -s $work/patch ]] || exit 0
request -X PATCH -H 'Content-Type: application/json' --data-binary "@$work/patch" "$release" >/dev/null
