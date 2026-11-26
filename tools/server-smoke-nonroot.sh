#!/usr/bin/env bash
# Runs tools/server-smoke.sh as a non-root user, for the checks that root would pass without testing anything.
#
# Usage: [SMOKE_CHECKS="11"] tools/server-smoke-nonroot.sh <directory containing Server.dll>
#
# Check 11 makes files unreadable and directories unwritable with file modes, which root bypasses. CI job containers
# usually run as root, so CI runs check 11 through this script. Run as a non-root user, the script runs the smoke test
# directly. Run as root, it copies the smoke script and the server into a fresh directory that every user can read and
# runs the smoke test there as nobody (uid 65534) with runuser. dotnet must be installed where nobody can run it.
# SMOKE_CHECKS defaults to "11".
set -euo pipefail

usage='usage: [SMOKE_CHECKS="11"] server-smoke-nonroot.sh <directory containing Server.dll>'
dir="${1:?$usage}"
checks="${SMOKE_CHECKS:-11}"
here="$(cd "$(dirname "$0")" && pwd)"
[ -f "$dir/Server.dll" ] || { echo "FAIL: $dir/Server.dll not found" >&2; exit 2; }

if [ "$(id -u)" != 0 ]; then
  exec env SMOKE_CHECKS="$checks" bash "$here/server-smoke.sh" "$dir"
fi

[ "$(id -u nobody 2>/dev/null)" = 65534 ] || { echo "FAIL: no user nobody with uid 65534" >&2; exit 1; }
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cp "$here/server-smoke.sh" "$work/"
cp -r "$dir" "$work/server"
mkdir "$work/home"
chmod -R a+rX "$work"
chown 65534:65534 "$work/home"

# -m keeps the environment (PATH and DOTNET_ROOT from the job), env then sets HOME to a directory nobody owns.
as_nobody() { runuser -u nobody -m -- env HOME="$work/home" "$@"; }

if ! as_nobody dotnet --list-runtimes > /dev/null; then
  echo "FAIL: nobody (uid 65534) cannot run $(command -v dotnet || echo dotnet); install it where every user can read it" >&2
  exit 1
fi
echo "running the smoke test as $(as_nobody id)"
as_nobody env SMOKE_CHECKS="$checks" bash "$work/server-smoke.sh" "$work/server"
