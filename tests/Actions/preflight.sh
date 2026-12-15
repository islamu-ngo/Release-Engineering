#!/usr/bin/env bash
set -euo pipefail

root=$(git rev-parse --show-toplevel)
export GITHUB_ACTION_PATH="$root/actions/preflight-tag"
export CLI_MODE=standalone CLI_PATH="$root/src/Release.Cli/bin/Release/net10.0/Release.Cli"
export CLI_SHA256
CLI_SHA256=$(sha256sum < "$CLI_PATH" | cut -d' ' -f1)
tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export GITHUB_OUTPUT="$tmp/output" GITHUB_REPOSITORY=example/fixture GITHUB_REF=refs/tags/v1.0.0
export GITHUB_SHA
GITHUB_SHA=$(git rev-parse HEAD)
git init -q "$tmp/repo"
cd "$tmp/repo"
git fetch -q "$root" HEAD
git checkout -q --detach FETCH_HEAD
ssh-keygen -q -t ed25519 -N '' -f "$tmp/test"
git config user.name Fixture
git config user.email fixture@example.invalid
git config gpg.format ssh
git config user.signingkey "$tmp/test"
printf 'fixture@example.invalid namespaces="git" %s\n' "$(<"$tmp/test.pub")" > eng/release/trust/allowed-signers
git tag -s v1.0.0 -m fixture
git tag v1.0.1
git tag -a v1.0.2 -m unsigned
export REMOTE_TAG RELEASES='[[]]'
REMOTE_TAG=$(git rev-parse refs/tags/v1.0.0)
gh() {
  case "$*" in
    *git/ref/tags/*) printf '{"object":{"type":"tag","sha":"%s"}}\n' "$REMOTE_TAG" ;;
    *releases*) printf '%s\n' "$RELEASES" ;;
    *) return 1 ;;
  esac
}
export -f gh
run() { bash "$GITHUB_ACTION_PATH/preflight.sh"; }
reject() {
  : > "$GITHUB_OUTPUT"
  if run || [[ -s $GITHUB_OUTPUT ]]; then
    echo "Expected rejection before emitting any outputs: $1" >&2
    exit 1
  fi
}
run
grep -Fx "tag-object=$REMOTE_TAG" "$GITHUB_OUTPUT"
grep -Fx "commit=$GITHUB_SHA" "$GITHUB_OUTPUT"
GITHUB_REF=refs/tags/v1.0.1 reject lightweight
GITHUB_REF=refs/tags/v1.0.2 reject unsigned
REMOTE_TAG="$GITHUB_SHA" reject moved
RELEASES='[[],[{"tag_name":"v1.0.0","draft":false}]]' reject published
RELEASES='[{"message":"unexpected"}]' reject malformed
CLI_SHA256="$GITHUB_SHA" reject unverified
REGISTRY=docker.io REGISTRY_USER='' reject partial-mirror
REGISTRY=docker.io REGISTRY_USER=example run
grep -Fx 'mirror=true' "$GITHUB_OUTPUT"
