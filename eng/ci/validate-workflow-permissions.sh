#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

find .github/workflows -type f \( -name '*.yml' -o -name '*.yaml' \) -exec awk '
  function reject(reason) {
    printf "%s:%d: %s\n", FILENAME, FNR, reason
    failed = 1
  }
  function checkGrant(grant) {
    if (grant !~ /^(contents:(read|none)|packages:(read|write|none))$/)
      reject("container builds may only read contents and read/write packages (ADR-003)")
  }
  FNR == 1 {
    container = FILENAME ~ /\/_container-build\.ya?ml$/
    block = -1
    if (container) declared[FILENAME] = 0
  }
  /^[[:space:]]*(#|$)/ { next }
  {
    line = tolower($0)
    sub(/[[:space:]]+#.*/, "", line)
    if (line ~ /(^|[^a-z0-9_])(pip|python)([0-9]+([.][0-9]+)*)?([^a-z0-9_]|$)/)
      reject("workflow must not use Python or pip")
    if (!container) next

    indent = match(line, /[^[:space:]]/) - 1
    gsub(/[[:space:]"\047]/, "", line)
    if (indent <= block) block = -1
    if (block >= 0) {
      checkGrant(line)
    } else if (sub(/^permissions:/, "", line)) {
      declared[FILENAME] = 1
      if (line == "") {
        block = indent
      } else if (line ~ /^\{[^}{]*\}$/) {
        count = split(substr(line, 2, length(line)-2), grants, ",")
        for (i = 1; i <= count; i++) checkGrant(grants[i])
      } else {
        reject("use explicit container permissions, not inherited or blanket grants")
      }
    } else if (line ~ /[,{]permissions:/ || line ~ /^<<:/) {
      reject("declare container permissions directly in the workflow or job")
    }
  }
  END {
    for (file in declared) if (!declared[file]) {
      printf "%s: missing explicit container permissions\n", file
      failed = 1
    }
    if (failed) exit 1
  }
' {} + >&2
