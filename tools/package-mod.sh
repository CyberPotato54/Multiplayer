#!/usr/bin/env bash
# Packages the mod for the friends: a zip, its checksum, BUILD.txt and the join guide. The zip holds the mod, LICENSE
# and THIRD-PARTY-NOTICES.txt.
# Run after: dotnet build Source/Client/Multiplayer.csproj -c Release -p:ContinuousIntegrationBuild=true
# with MP_GIT_HASH set to the first 7 characters of HEAD. ContinuousIntegrationBuild keeps the builder's paths out of
# the pdbs' SourceLink data. A plain build can hold the checkout's path there (seen for the Languages submodule), and
# tools/workshop-release.sh then refuses the package. It works from any directory inside the repository.
# Usage: bash tools/package-mod.sh <output directory>
set -euo pipefail

fail() { echo "package-mod: $1" >&2; exit 1; }

# MSBuild reads an environment variable as a property, so a leftover HarnessControl would carry a rig control into the package.
[ -z "${HarnessControl:-}" ] || fail "HarnessControl is set (${HarnessControl}): a control build of the rig must never be packaged: unset HarnessControl and build again"

[ $# -ge 1 ] && [ -n "$1" ] || fail "usage: bash tools/package-mod.sh <output directory>"
# A relative output directory is relative to where the script was started.
mkdir -p "$1"
out="$(cd "$1" && pwd)"
repo="$(git rev-parse --show-toplevel)" || fail "this is not a git repository"
cd "$repo"

hash="${MP_GIT_HASH:-}"
[ -n "$hash" ] || fail "MP_GIT_HASH is not set"
[ "${#hash}" -eq 7 ] || fail "MP_GIT_HASH must have 7 characters, it is '$hash'"
[ "$hash" != "c1c1c1c" ] || fail "MP_GIT_HASH is the CI test hash c1c1c1c"
full="$(git rev-parse HEAD)"
[ "$hash" = "${full:0:7}" ] || fail "MP_GIT_HASH $hash is not the first 7 characters of HEAD ${full:0:7}"

[ -f AssembliesCustom/Multiplayer.dll ] || fail "AssembliesCustom/Multiplayer.dll is missing, build the client first"
[ -f AssembliesCustom/MultiplayerCommon.dll ] || fail "AssembliesCustom/MultiplayerCommon.dll is missing, build the client first"
[ -f Assemblies/MultiplayerLoader.dll ] || fail "Assemblies/MultiplayerLoader.dll is missing, build the client first"
[ -d Languages/English ] || fail "Languages/English is missing, run: git submodule update --init Languages"
# The mod uses the game's own System.IO.Compression. Builds up to the first upload (0.1.0+135baeb) put the NuGet copy
# into Assemblies, and the client build of the re-cut v0.1.0 and later removes it.
stale="$(find Assemblies AssembliesCustom -iname 'System.IO.Compression.dll' 2>/dev/null | head -n1 || true)"
[ -z "$stale" ] || fail "$stale is a copy from an older build, build the client again or delete it"
[ -f LICENSE ] && [ -f THIRD-PARTY-NOTICES.txt ] || fail "LICENSE or THIRD-PARTY-NOTICES.txt is missing at the repository root"
grep -aqF "$hash" AssembliesCustom/MultiplayerCommon.dll || fail "the assemblies were not built with MP_GIT_HASH $hash"
# The settings page offers "Desync tracing mode" in a Debug build only (a UTF-16 literal in the assembly; the
# #if DEBUG block of Source/Client/Settings/MpSettingsUI.cs, whose comment points back here).
! LC_ALL=C grep -aqP 'D\x00e\x00s\x00y\x00n\x00c\x00 \x00t\x00r\x00a\x00c\x00i\x00n\x00g\x00 \x00m\x00o\x00d\x00e' AssembliesCustom/Multiplayer.dll \
  || fail "AssembliesCustom/Multiplayer.dll is a Debug build, build the client with -c Release"
command -v zip >/dev/null || fail "zip is not installed"

# grep exits 1 without a match, which would end the script under set -e without a word.
version="$(grep -Po '(?<=SimpleVersion = ")[0-9\.]+' Source/Common/Version.cs || true)"
[ -n "$version" ] || fail "could not read the version from Source/Common/Version.cs"
# The wire protocol is computed: GameLine.ProtocolOffset plus the fork number (T6). tools/protocol.sh says why it fails.
protocol="$(bash "$repo/tools/protocol.sh" "$repo")" || fail "could not compute the protocol (tools/protocol.sh)"
line="$(grep -Po '^\s*public const string Name = "\K[0-9.]+(?=";)' Source/Common/GameLine.cs || true)"
[ -n "$line" ] || fail "could not read the line name from Source/Common/GameLine.cs"
echo "package-mod: protocol $protocol (RimWorld $line line)"
full_version="$version+$hash"

stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT

mkdir -p "$stage/Multiplayer"
cd "$stage/Multiplayer"
cp -r "$repo/About" "$repo/Textures" "$repo/Defs" "$repo/Languages" "$repo/AssembliesCustom" "$repo/Assemblies" .
# The fork's MIT license, and the licenses of the shipped third-party assemblies and of Languages (whose own LICENSE
# is removed below; THIRD-PARTY-NOTICES.txt holds its text).
cp "$repo/LICENSE" "$repo/THIRD-PARTY-NOTICES.txt" .
rm -f About/PublishedFileId.txt Languages/.git Languages/LICENSE Languages/README.md
find Languages -name "*.py" -delete
find Assemblies AssembliesCustom -name 'Harness*' -delete 2>/dev/null || true
find . -name 'MultiplayerHarness*' -delete

sed -i "s/<modVersion>.*<\/modVersion>.*\$/<modVersion>${full_version}<\/modVersion>/" About/About.xml

build="version=${full_version}
commit=${full}
protocol=${protocol}
built=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
printf '%s\n' "$build" > BUILD.txt

zipname="rimworld-mp-mod-${version}-${hash}.zip"
rm -f "$out/$zipname" "$out/$zipname.sha256"
cd "$stage"
zip -qrX "$out/$zipname" Multiplayer
cd "$out"
sha256sum "$zipname" > "$zipname.sha256"
cp "$stage/Multiplayer/BUILD.txt" "$out/BUILD.txt"
cp "$repo/docs/joining.md" "$out/JOINING.md"
echo "$out/$zipname"
