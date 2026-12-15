#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C

find . \( -name .git -o -name .worktrees \) -prune -o \
  -type f \( -name Dockerfile -o -name 'Dockerfile.*' -o -name '*.Dockerfile' \) \
  -exec awk '
    FNR == 1 { for (name in stages) delete stages[name] }
    tolower($1) == "from" {
      sub(/\r$/, "")
      field = ($2 ~ /^--platform=/) ? 3 : 2
      image = $field
      pinned = image ~ /^[^@]+@sha256:[0-9a-f]+$/ && length(image)-index(image, "@") == length("sha256:")+64
      if (!pinned && image != "scratch" && !(tolower(image) in stages)) {
        printf "%s:%d: external FROM requires a full @sha256 digest\n", FILENAME, FNR
        failed = 1
      }
      if (tolower($(field+1)) == "as" && NF == field+2) stages[tolower($(field+2))] = 1
    }
    END { if (failed) exit 1 }
  ' {} + >&2
