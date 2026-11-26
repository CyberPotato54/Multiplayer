#!/usr/bin/env bash
# Builds one commit into a harness build folder: <root>/builds/<short>/ with the mod (including the harness driver),
# the published standalone server, the published mp-harness and build.txt.
# Usage (WSL): wsl -e bash tools/harness/build.sh <full sha> [--repo <path>] [--root <path>] [--force]
#   --repo   the repository to fetch the commit from   (default the repository that holds this script)
#   --root   the harness root folder                    (default: root= below)
#   --force  replace an existing builds/<short>
# Touches: its WSL clone (clone= below; reset to the commit, cleaned) and <root>/builds. It never starts the game.
# Runtime: several minutes (a solution build and two publishes). While a process matching BUILD_THROTTLE_PATTERN runs, or the process list cannot be read, it throttles itself.
set -euo pipefail
# `wsl -e bash build.sh` starts a non-login shell without the SDK on PATH.
export PATH=~/.dotnet-rwmp:$PATH DOTNET_ROOT=~/.dotnet-rwmp DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

fail() { echo "build.sh: $1" >&2; exit 1; }

sha=""
repo="$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel 2>/dev/null || true)"
root=/mnt/d/rwmp-harness
force=0
while [ $# -gt 0 ]; do
  case "$1" in
    --repo) [ $# -ge 2 ] || fail "--repo needs a path"; repo="$2"; shift 2 ;;
    --root) [ $# -ge 2 ] || fail "--root needs a path"; root="$2"; shift 2 ;;
    --force) force=1; shift ;;
    -*) fail "unknown option $1" ;;
    *) [ -z "$sha" ] || fail "more than one commit id"; sha="$1"; shift ;;
  esac
done
[ -n "$sha" ] || fail "usage: build.sh <full sha> [--repo <path>] [--root <path>] [--force]"
[ -n "$repo" ] || fail "this script is not inside a git repository, give --repo"
# git fetch by id needs the full id.
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || fail "the commit id must be 40 hex characters, got '$sha'"

# 1. The clone.
clone=~/rwmp-build/harness
[ -d "$clone/.git" ] || git clone -q "$repo" "$clone"
cd "$clone"
git fetch -q "$repo" "$sha"
git checkout -q -f --detach FETCH_HEAD
git clean -fdxq
languages=missing
if git submodule update --init --recursive -q; then
  languages="$(git submodule status Languages | awk '{print substr($1,1,40)}' | tr -d '+-')"
  [ -n "$languages" ] || languages=missing
else
  echo "warning: the Languages submodule could not be updated" >&2
fi

# 2. The short id and the existing build.
short="$(git rev-parse --short=7 HEAD)"
export MP_GIT_HASH="$short"
final="$root/builds/$short"
stage="$root/builds/_stage-$short"
if [ -e "$final" ] && [ "$force" -ne 1 ]; then
  fail "$final exists, pass --force to replace it"
fi

# 3. The busy-process throttle.
P=""; M=""
# The process list is captured first: piping it into grep -q exits 141 under pipefail and is always false.
# An unreadable list throttles. BUILD_THROTTLE_PATTERN overrides the names (used to test this block).
tasks="$(tasklist.exe 2>/dev/null)" || tasks=""
if [ -z "$tasks" ] || grep -qiE "${BUILD_THROTTLE_PATTERN:-artemis|RimWorldWin64}" <<< "$tasks"; then
  P="nice -n 19 taskset -c 0-3"; M="-m:2"; echo "THROTTLED"
fi

# Runs a command once more when it fails (the probe saw MSB4166 once on a fresh clone and a runtime pack download fail).
retry() {
  "$@" && return 0
  echo "retrying: $*" >&2
  "$@"
}

# 4. The solution.
echo "== build solution $(date +%T)"
retry $P dotnet build Source/Multiplayer.sln -c Release $M

# 5. The published server and mp-harness.
rm -rf "$stage"
mkdir -p "$stage"
echo "== publish server $(date +%T)"
retry $P dotnet publish Source/Server/Server.csproj -c Release -r win-x64 --self-contained -o "$stage/server" $M
echo "== publish harness $(date +%T)"
retry $P dotnet publish Source/Harness/Harness.csproj -c Release -r win-x64 --self-contained -o "$stage/harness" $M

# 6. The mod folder, with the driver beside the mod's own assemblies (G15).
mkdir -p "$stage/mod"
for d in About Assemblies AssembliesCustom Defs Languages Textures; do
  [ -d "$clone/$d" ] || fail "$d is missing in the clone after the build"
  cp -r "$clone/$d" "$stage/mod/"
done
for f in MultiplayerHarness.dll MultiplayerHarness.pdb MultiplayerHarnessShared.dll; do
  [ -f "$clone/Source/HarnessDriver/bin/$f" ] || fail "Source/HarnessDriver/bin/$f is missing"
  cp "$clone/Source/HarnessDriver/bin/$f" "$stage/mod/AssembliesCustom/"
done

# 7. build.txt.
simple="$(grep -Po '(?<=SimpleVersion = ")[0-9\.]+' Source/Common/Version.cs || true)"
[ -n "$simple" ] || fail "could not read SimpleVersion from Source/Common/Version.cs"
{
  echo "sha=$sha"
  echo "short=$short"
  echo "modVersion=$simple+$short"
  echo "built=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
  echo "languages=$languages"
} > "$stage/build.txt"

# 8. Move the stage into place.
rm -rf "$final"
mv "$stage" "$final"
echo "built $short into $final"
