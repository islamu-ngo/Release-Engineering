#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

roots=(.github/workflows)
if [[ -d actions ]]; then
  roots+=(actions)
fi

# Accept one literal uses scalar per line; leave full YAML validation to actionlint and zizmor.
find "${roots[@]}" -type f \( -name '*.yml' -o -name '*.yaml' \) -exec awk '
  /^[[:space:]]*#/ { next }
  {
    line = $0
    sub(/[[:space:]]+#.*/, "", line)
    if (!match(tolower(line), /(^|[[:space:]{,[])["\047]?uses["\047]?[[:space:]]*:[[:space:]]*/)) next
    ref = substr(line, RSTART + RLENGTH)
    sub(/[[:space:]]+$/, "", ref)
    if (ref ~ /^"[^"]*"$/ || ref ~ /^\047[^\047]*\047$/) ref = substr(ref, 2, length(ref)-2)
    if (ref ~ /^[.$]\/[a-zA-Z0-9_.\/-]+$/ && ref !~ /\/\.\.(\/|$)/) next
    if (ref ~ /^docker:\/\/[^@[:space:]]+@sha256:[0-9a-f]+$/ && length(ref)-index(ref, "@") == length("sha256:")+64) next
    if (ref ~ /^[a-zA-Z0-9_.-]+\/[a-zA-Z0-9_.\/-]+@[0-9a-f]+$/ && length(ref)-index(ref, "@") == 40) next
    printf "%s:%d: expected a local action, full commit SHA or image digest\n", FILENAME, FNR
    failed = 1
  }
  END { if (failed) exit 1 }
' {} + >&2
