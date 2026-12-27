#!/usr/bin/env bash
# Usage: e2e-shard.sh <part, from 0> <parts> — the dotnet test filter of one part of the browser tests with the fake BlueID.
# The tests with a real BlueID need the dev machine; the two that open every page at every size have jobs of their own.
set -euo pipefail
cd "$(dirname "$0")/../.."
awk '
  FNR == 1 { class = FILENAME; sub(/.*\//, "", class); sub(/\.cs$/, "", class) }
  match($0, /public async Task [A-Za-z0-9_]+\(/) {
    name = substr($0, RSTART + 18, RLENGTH - 19)
    if (name !~ /^(InitializeAsync|DisposeAsync|No_page_scrolls_sideways_or_fails_axe|Every_page_fits_the_screen)$/) print class "." name
  }' $(ls tests/BlueAdmin.IntegrationTests/E2E/*E2ETests.cs | grep -v RealBlueId) |
  awk -v part="$1" -v parts="$2" 'NR % parts == part { printf "%sFullyQualifiedName~%s", sep, $0; sep = "|" } END { if (!sep) exit 1 }'
