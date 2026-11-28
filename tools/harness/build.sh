#!/usr/bin/env bash
# Builds one commit into a harness build folder: <root>/builds/<short>/ with the mod (including the harness driver),
# the published standalone server, the published mp-harness and build.txt.
# Usage (WSL): wsl -e bash tools/harness/build.sh <full sha> [--repo <path>] [--root <path>] [--force]
#              wsl -e bash tools/harness/build.sh --show-settings
#   --repo           the repository to fetch the commit from (default the repository that holds this script)
#   --root           the harness root folder (see "Settings" below)
#   --force          replace an existing builds/<short>
#   --show-settings  print the root, clone, SDK folder and throttle pattern this run would use, and stop
# Settings: the local file tools/harness/local.conf beside this script (git ignores it; MP_HARNESS_LOCAL names another
# file) holds key=value lines, and # starts a comment line. A value may be bare or in one pair of double or single
# quotes. Every run prints the root and the clone with where each came from. build.sh reads four keys:
#   root      the harness root, an absolute Windows path (D:\x) or WSL path. Order: --root, MP_HARNESS_ROOT, root=,
#             then rwmp-harness in the Windows user's profile folder.
#   clone     the WSL clone the build runs in. Default ~/.cache/rwmp-harness/clone.
#   dotnet    the .NET SDK folder, put first on PATH. Default ~/.dotnet when it exists, else the dotnet on PATH.
#   throttle  the process names that throttle the build, an extended regex. Order: BUILD_THROTTLE_PATTERN, throttle=,
#             then RimWorldWin64.
# Touches: its WSL clone (reset to the commit, cleaned) and <root>/builds. It never starts the game.
# Runtime: several minutes (a solution build and two publishes). While a process matching the throttle pattern runs, or the process list cannot be read, it throttles itself.
set -euo pipefail

fail() { echo "build.sh: $1" >&2; exit 1; }

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
sha=""
repo="$(git -C "$here" rev-parse --show-toplevel 2>/dev/null || true)"
root=""
force=0
show=0
while [ $# -gt 0 ]; do
  case "$1" in
    --repo) [ $# -ge 2 ] || fail "--repo needs a path"; repo="$2"; shift 2 ;;
    --root) [ $# -ge 2 ] || fail "--root needs a path"; root="$2"; shift 2 ;;
    --force) force=1; shift ;;
    --show-settings) show=1; shift ;;
    -*) fail "unknown option $1" ;;
    *) [ -z "$sha" ] || fail "more than one commit id"; sha="$1"; shift ;;
  esac
done

# 0. The local settings.
local_file="${MP_HARNESS_LOCAL:-$here/local.conf}"
local_root="" local_clone="" local_dotnet="" local_throttle=""
if [ -f "$local_file" ]; then
  while IFS= read -r line || [ -n "$line" ]; do
    line="${line%$'\r'}"
    line="${line#"${line%%[![:space:]]*}"}"
    case "$line" in '' | '#'*) continue ;; esac
    [[ "$line" == *=* ]] || fail "$local_file: '$line' is not key=value"
    key="${line%%=*}"; key="${key//[[:space:]]/}"
    value="${line#*=}"; value="${value#"${value%%[![:space:]]*}"}"; value="${value%"${value##*[![:space:]]}"}"
    # A value may be bare or in one pair of double or single quotes.
    if [ "${#value}" -ge 2 ]; then
      case "$value" in \"*\" | \'*\') value="${value:1:${#value}-2}" ;; esac
    fi
    case "$key" in
      root) local_root="$value" ;;
      clone) local_clone="$value" ;;
      dotnet) local_dotnet="$value" ;;
      throttle) local_throttle="$value" ;;
      prepatcher) ;; # prepare-game.ps1 reads it
      *) echo "build.sh: $local_file: unknown key '$key', ignored" >&2 ;;
    esac
  done < "$local_file"
fi

# A Windows path becomes its WSL path, and a leading ~ the home folder.
wsl_path() {
  case "$1" in
    [A-Za-z]:*) wslpath -u "$1" ;;
    '~') echo "$HOME" ;;
    '~/'*) echo "$HOME/${1#'~/'}" ;;
    *) echo "$1" ;;
  esac
}

# rwmp-harness in the Windows user's profile folder, read through Windows interop.
default_root() {
  local profile
  profile="$(cd / && cmd.exe /c 'echo %USERPROFILE%' 2>/dev/null | tr -d '\r')" || profile=""
  case "$profile" in [A-Za-z]:*) echo "$(wslpath -u "$profile")/rwmp-harness" ;; *) return 1 ;; esac
}

if [ -n "$root" ]; then root_from="--root"
elif [ -n "${MP_HARNESS_ROOT:-}" ]; then root="$MP_HARNESS_ROOT"; root_from="MP_HARNESS_ROOT"
elif [ -n "$local_root" ]; then root="$local_root"; root_from="local.conf"
else root_from="profile default"; fi
if [ -n "$root" ]; then root="$(wsl_path "$root")"
else root="$(default_root)" || fail "no harness root: give --root or set root= in $local_file"; fi
# A relative root would land inside the clone, and the clone's next git clean would delete it.
[[ "$root" == /* ]] || fail "the harness root must be an absolute path, got '$root' (from $root_from)"
if [ -n "$local_clone" ]; then clone_from="local.conf"; else clone_from="default"; fi
clone="$(wsl_path "${local_clone:-~/.cache/rwmp-harness/clone}")"
[[ "$clone" == /* ]] || fail "the clone must be an absolute path, got '$clone' (from $clone_from)"
dotnet=""
if [ -n "$local_dotnet" ]; then dotnet="$(wsl_path "$local_dotnet")"
elif [ -x "$HOME/.dotnet/dotnet" ]; then dotnet="$HOME/.dotnet"; fi
throttle="${BUILD_THROTTLE_PATTERN:-${local_throttle:-RimWorldWin64}}"

# Every run names the folders it writes and where they came from.
echo "root=$root (from $root_from)"
echo "clone=$clone (from $clone_from)"
if [ "$show" -eq 1 ]; then
  echo "local=$( [ -f "$local_file" ] && echo "$local_file" || echo "none ($local_file)" )"
  echo "dotnet=${dotnet:-PATH}"
  echo "throttle=$throttle"
  exit 0
fi

# `wsl -e bash build.sh` starts a non-login shell without the SDK on PATH.
[ -z "$dotnet" ] || export PATH="$dotnet:$PATH" DOTNET_ROOT="$dotnet"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

[ -n "$sha" ] || fail "usage: build.sh <full sha> [--repo <path>] [--root <path>] [--force]"
[ -n "$repo" ] || fail "this script is not inside a git repository, give --repo"
# git fetch by id needs the full id.
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || fail "the commit id must be 40 hex characters, got '$sha'"

# 1. The clone.
mkdir -p "$(dirname "$clone")"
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
# An unreadable list throttles. The names come from $throttle (see "Settings" above).
tasks="$(tasklist.exe 2>/dev/null)" || tasks=""
if [ -z "$tasks" ] || grep -qiE "$throttle" <<< "$tasks"; then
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
