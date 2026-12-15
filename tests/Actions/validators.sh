#!/usr/bin/env bash
set -euo pipefail
tools="$(git rev-parse --show-toplevel)/eng/ci"
root=$(mktemp -d)
trap 'rm -rf -- "$root"' EXIT

check() {
  local expected=$1 validator=$2 path=$3 text=$4 actual=0 fixture
  fixture=$(mktemp -d "$root/case.XXXXXXXX")
  mkdir -p "$fixture/$(dirname "$path")" "$fixture/.github/workflows"
  printf '%s\n' "$text" > "$fixture/$path"
  (cd "$fixture" && "$tools/validate-$validator.sh") 2>"$fixture/log" || actual=$?
  if [[ $actual != "$expected" ]]; then
    cat "$fixture/log" >&2
    printf 'FAIL %s: expected %s got %s: %s\n' "$path" "$expected" "$actual" "$text" >&2
    exit 1
  fi
}

wf=.github/workflows/ci.yml
build=.github/workflows/_container-build.yml
digest=sha256:4cf58f1dfa57c73bc66db3e23b2890582243f1eb234a5621487d659225f1614f
check 0 action-pins "$wf" '  - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1'
check 0 action-pins "$wf" '    uses: ./.github/workflows/_workflow-security.yml'
check 0 action-pins "$wf" '    uses: $/.github/workflows/_workflow-security.yml'
check 1 action-pins "$wf" '    uses: $/../foreign'
check 1 action-pins actions/test/action.yml '  - uses: actions/checkout@v4'
check 1 action-pins actions/test/nested/action.yaml '  - "uses": "actions/checkout@main"'
check 1 action-pins "$wf" '    uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b10'
check 1 action-pins "$wf" '  - {uses: actions/checkout@v4}'
check 1 action-pins "$wf" '    uses: docker://ubuntu:latest'
check 0 dockerfile-pins Dockerfile "FROM --platform=linux/amd64 ubuntu@$digest AS build
FROM build AS final"
check 0 dockerfile-pins Dockerfile 'FROM scratch'
check 1 dockerfile-pins Dockerfile 'FROM ubuntu:latest'
check 1 dockerfile-pins 'folder with spaces/app.Dockerfile' 'from alpine@sha256:abc'
check 1 dockerfile-pins src/Dockerfile.dev 'FROM --platform=linux/amd64 ubuntu:24.04'
check 0 workflow-permissions "$build" 'permissions: { contents: read, packages: write }'
check 0 workflow-permissions .github/workflows/release.yml 'permissions: { id-token: write }'
for permission in id-token attestations artifact-metadata contents; do
  check 1 workflow-permissions "$build" "permissions:
    $permission: write"
done
check 1 workflow-permissions "$build" 'permissions: { "id-token": "write" }'
check 1 workflow-permissions "$build" 'permissions: write-all'
check 1 workflow-permissions "$wf" '  - run: pip install zizmor'
check 1 workflow-permissions "$wf" '  - shell: python3'
check 1 workflow-permissions "$wf" '  - run: python3 -m pip install example'
echo 'Validator checks passed'
