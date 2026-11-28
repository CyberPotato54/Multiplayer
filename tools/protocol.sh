#!/usr/bin/env bash
# Prints the wire protocol of a checkout: GameLine.ProtocolOffset (Source/Common/GameLine.cs) plus the fork number in
# MpVersion.Protocol (Source/Common/Version.cs, "public const int Protocol = GameLine.ProtocolOffset + <number>;").
# tools/package-mod.sh (BUILD.txt), tools/harness/build.sh (build.txt) and tools/server-smoke.sh (check 30) read it.
# GameLineTest keeps both source lines in the shape read here. Each must occur exactly once; anything else refuses.
# Usage: bash tools/protocol.sh [<repository>]   (default: the repository that holds this script)
set -euo pipefail

fail() { echo "protocol.sh: $1" >&2; exit 1; }

repo="${1:-$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)}"
version_cs="$repo/Source/Common/Version.cs"
line_cs="$repo/Source/Common/GameLine.cs"
[ -f "$version_cs" ] || fail "$version_cs is missing"
[ -f "$line_cs" ] || fail "$line_cs is missing"

# grep exits 1 without a match, which would end the script under set -e without a word.
fork="$(grep -Po '^\s*public const int Protocol = GameLine\.ProtocolOffset \+ \K[0-9]+(?=;\s*$)' "$version_cs" || true)"
offset="$(grep -Po '^\s*public const int ProtocolOffset = \K[0-9]+(?=;\s*$)' "$line_cs" || true)"
[ -n "$fork" ] && [ "$(grep -c . <<< "$fork")" -eq 1 ] \
  || fail "$version_cs must hold exactly one line 'public const int Protocol = GameLine.ProtocolOffset + <number>;'"
[ -n "$offset" ] && [ "$(grep -c . <<< "$offset")" -eq 1 ] \
  || fail "$line_cs must hold exactly one line 'public const int ProtocolOffset = <number>;'"
echo $((10#$offset + 10#$fork))
