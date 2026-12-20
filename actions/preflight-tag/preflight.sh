#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
source "$GITHUB_ACTION_PATH/../lib/cli.sh"

[[ $GITHUB_REF == refs/tags/v* ]] || { echo 'A release tag is required.' >&2; exit 1; }
tag=${GITHUB_REF#refs/tags/}
commit=$(git rev-parse --verify 'HEAD^{commit}')
[[ $commit == "$GITHUB_SHA" ]] || { echo 'Checkout does not match the event commit.' >&2; exit 1; }
object=$(git rev-parse --verify "$GITHUB_REF")
(
  unset GH_TOKEN
  resolve_cli
  release verify-release-tag --tag "$tag" --event-sha "$commit" >/dev/null
)
[[ $(git rev-parse --verify "$GITHUB_REF") == "$object" &&
   $(git for-each-ref --format='%(tag)' "$GITHUB_REF") == "$tag" ]] ||
  { echo 'Signed tag name differs from the pushed ref.' >&2; exit 1; }
api="repos/$GITHUB_REPOSITORY"
gh api "$api/git/ref/tags/$tag" |
  jq -es --arg sha "$object" 'length == 1 and .[0].object.type == "tag" and .[0].object.sha == $sha' >/dev/null ||
  { echo 'Could not confirm the remote tag object.' >&2; exit 1; }

version=${tag#v}
prerelease=false
if [[ ${version%%+*} == *-* ]]; then prerelease=true; fi
gh api --paginate --slurp "$api/releases?per_page=100" |
  jq -es --arg tag "$tag" --argjson pre "$prerelease" '
    select(length == 1) | .[0] |
    type == "array" and length > 0 and all(.[]; type == "array") and
    all(.[][]; (.tag_name | type) == "string") and
    ([.[][] | select(.tag_name == $tag)] |
     length == 0 or (length == 1 and .[0].draft == true and .[0].prerelease == $pre))' >/dev/null ||
  { echo 'Release already published, incompatible draft or release lookup failed.' >&2; exit 1; }

mirror=false
if [[ -n ${REGISTRY:-} || -n ${REGISTRY_USER:-} ]]; then
  [[ ${REGISTRY:-} =~ ^[a-z0-9]+(-[a-z0-9]+)*(\.[a-z0-9]+(-[a-z0-9]+)*)+$ && $REGISTRY != ghcr.io &&
     ${REGISTRY_USER:-} =~ ^[a-z0-9]+([._-][a-z0-9]+)*$ ]] ||
    { echo 'Provide a valid secondary registry host and account together.' >&2; exit 1; }
  mirror=true
fi
printf 'version=%s\nprerelease=%s\ntag-object=%s\ncommit=%s\nmirror=%s\n' \
  "$version" "$prerelease" "$object" "$commit" "$mirror" >> "$GITHUB_OUTPUT"
