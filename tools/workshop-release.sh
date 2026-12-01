#!/usr/bin/env bash
# Turns the friends' zip into a Steam Workshop folder and a steamcmd VDF, and prints the upload command.
# Run after: bash tools/package-mod.sh <package dir>, on a client built with -c Release -p:ContinuousIntegrationBuild=true
# (see tools/package-mod.sh); a plain build can keep the checkout's path in the pdbs, and step 8 refuses it.
# Usage: bash tools/workshop-release.sh (--dry-run | --upload) [--create] [--item-file <path>] <package dir> [<out dir>]
#   --dry-run  builds <out>/content and <out>/workshop_item.vdf and prints the steamcmd command. It runs nothing else.
#   --upload   does the same, then runs exactly the printed command and passes its exit code on.
#   --create   lets --upload create a new Workshop item (item id 0). Without it --upload refuses id 0.
# Environment: GITLEAKS (default gitleaks); STEAMCMD and STEAM_LOGIN (both required by --upload only);
# MP_PRIVATE_STRINGS_FILE (the private-string list, default private-strings.txt in the public subfolder beside this script; tests set it).
# --item-file holds the Workshop item id. Without the option the script reads About/PublishedFileId.txt of the
# repository it lives in (found from the script's own folder, not the current folder); without that file the id is 0
# and the first upload creates the item. Its id then goes into About/PublishedFileId.txt. A named item file that does
# not exist refuses.
# <out dir> must be missing or empty. Without it the script makes a new folder under the Windows temp folder
# (cmd.exe and wslpath), because steamcmd.exe on Windows reads the content through C:/ paths. --upload refuses an out
# dir whose Windows path starts with // (the WSL share); a dry run warns.
# The item's maintainer runs --upload only after the release is approved.
set -euo pipefail

fail() { echo "workshop-release: $1" >&2; exit 1; }
warn() { echo "workshop-release: warning: $1" >&2; }

# A leftover HarnessControl would mean the package holds a rig control (MSBuild reads the variable as a property).
[ -z "${HarnessControl:-}" ] || fail "HarnessControl is set (${HarnessControl}): a control build of the rig must never be packaged: unset HarnessControl and build again"

PACKAGE_ID="LordRevan.Multiplayer"
APP_ID="294100"
TITLE="Multiplayer (LordRevan)"
VISIBILITY="0"
DESCRIPTION="A fork of the Multiplayer mod for one friends' server. It replaces rwmt.Multiplayer; keep only one of them active. Needs Prepatcher. Upstream: https://github.com/rwmt/Multiplayer. By Zetrith, NotFood, Sokyran and the RimWorld Multiplayer Team (MIT license)."
USAGE="usage: bash tools/workshop-release.sh (--dry-run | --upload) [--create] [--item-file <path>] <package dir> [<out dir>]"
# Third-party assemblies the mod ships unchanged from NuGet. They hold their own authors' build paths
# (for example /home/runner/work/RestSharp/...), so the local path check leaves them out.
THIRD_PARTY="0MultiplayerAPI.dll 0PrepatcherAPI.dll LiteNetLib.dll RestSharp.dll Tomlyn.dll"
WINDOWS_DRIVE_HINT="put the out dir on a Windows drive, for example /mnt/c/Users/<you>/AppData/Local/Temp/rwmp-workshop/<name>, or leave it out to use that default"

mode=""
create=""
item_file=""
item_file_given=""
pos=()
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run|--upload)
      [ -z "$mode" ] || fail "give exactly one of --dry-run and --upload. $USAGE"
      mode="$1" ;;
    --create) create="yes" ;;
    --item-file)
      [ $# -ge 2 ] || fail "--item-file needs a path. $USAGE"
      item_file="$2"; item_file_given="yes"; shift ;;
    -*) fail "unknown option $1. $USAGE" ;;
    *) pos+=("$1") ;;
  esac
  shift
done

# A value printed inside a bash command line in double quotes must paste as it is.
check_pasteable() { # <what> <value>
  case "$2" in
    *[\"\`\$\\]*) fail "$1 holds a double quote, backtick, dollar or backslash and does not paste into the printed command: $2" ;;
  esac
}

# 1. The mode, and the upload's environment, before anything is written.
[ -n "$mode" ] || fail "give exactly one of --dry-run and --upload. $USAGE"
[ "${#pos[@]}" -eq 1 ] || [ "${#pos[@]}" -eq 2 ] || fail "$USAGE"
if [ "$mode" = "--upload" ]; then
  [ -n "${STEAMCMD:-}" ] || fail "--upload needs STEAMCMD set to the steamcmd executable"
  [ -n "${STEAM_LOGIN:-}" ] || fail "--upload needs STEAM_LOGIN set to the Steam account name"
fi
[ -z "${STEAMCMD:-}" ] || check_pasteable STEAMCMD "$STEAMCMD"
[ -z "${STEAM_LOGIN:-}" ] || check_pasteable STEAM_LOGIN "$STEAM_LOGIN"
GITLEAKS="${GITLEAKS:-gitleaks}"
have_wslpath=""
command -v wslpath >/dev/null 2>&1 && have_wslpath="yes"

# 2. Exactly one zip and its checksum, and the checksum names that zip and holds.
pkg_in="${pos[0]}"
[ -d "$pkg_in" ] || fail "the package dir $pkg_in does not exist"
pkg="$(cd "$pkg_in" && pwd)"
shopt -s nullglob
zips=("$pkg"/rimworld-mp-mod-*.zip)
shopt -u nullglob
[ "${#zips[@]}" -eq 1 ] || fail "the package dir must hold exactly one rimworld-mp-mod-*.zip, it holds ${#zips[@]}"
zip_file="${zips[0]}"
zip_name="$(basename "$zip_file")"
sum_file="$zip_file.sha256"
[ -f "$sum_file" ] || fail "$zip_name.sha256 is missing"
[ "$(grep -c . "$sum_file")" -eq 1 ] || fail "$zip_name.sha256 must hold exactly one line, for $zip_name"
read -r sum_want sum_name < "$sum_file" || true
sum_name="${sum_name#\*}"
[ "$sum_name" = "$zip_name" ] || fail "$zip_name.sha256 names '$sum_name', not $zip_name"
sum_have="$(sha256sum "$zip_file" | cut -d' ' -f1)"
[ "$sum_want" = "$sum_have" ] || fail "the checksum of $zip_name does not match its .sha256"
command -v unzip >/dev/null || fail "unzip is not installed"

# 3. The out folder: given, or a new folder under the Windows temp folder. It is missing or empty.
if [ "${#pos[@]}" -eq 2 ]; then
  out_in="${pos[1]}"
else
  [ -n "$have_wslpath" ] || fail "give an out dir: the default one under the Windows temp folder needs wslpath"
  win_temp="$( (cd /mnt/c 2>/dev/null || true; cmd.exe /d /c 'echo %TEMP%' 2>/dev/null) | tr -d '\r' | head -n1 || true)"
  [ -n "$win_temp" ] || fail "could not read the Windows temp folder through cmd.exe, give an out dir on a Windows drive"
  temp_u="$(wslpath -u "$win_temp" 2>/dev/null || true)"
  [ -n "$temp_u" ] && [ -d "$temp_u" ] || fail "the Windows temp folder $win_temp is not reachable from here, give an out dir on a Windows drive"
  out_in="$temp_u/rwmp-workshop/${zip_name%.zip}-$(date -u +%Y%m%dT%H%M%SZ)"
fi
if [ -e "$out_in" ]; then
  [ -d "$out_in" ] || fail "the out dir $out_in is not a folder"
  [ -z "$(ls -A "$out_in")" ] || fail "the out dir $out_in is not empty"
fi
out="$(realpath -m "$out_in")"
content="$out/content"
preview="$content/About/Preview.png"
vdf="$out/workshop_item.vdf"

# 4. The item id comes before anything is written to the out folder.
if [ -n "$item_file_given" ]; then
  [ -f "$item_file" ] || fail "the item file $item_file does not exist"
else
  script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
  repo="$(dirname "$script_dir")"
  [ -d "$repo/About" ] || fail "there is no About folder in $repo, the folder above this script's; give --item-file"
  item_file="$repo/About/PublishedFileId.txt"
fi
item_id="0"
if [ -f "$item_file" ]; then
  item_id="$(tr -d '[:space:]' < "$item_file")"
  [[ "$item_id" =~ ^[0-9]+$ ]] || fail "the item file $item_file must hold digits only"
  [ "${#item_id}" -le 19 ] || fail "the item id in $item_file has more than 19 digits"
  item_id="${item_id#"${item_id%%[!0]*}"}"
  [ -n "$item_id" ] || item_id="0"
fi
case "$item_id" in
  2606448745|1752864297) fail "item id $item_id is upstream's item, this fork uses its own" ;;
esac
if [ "$item_id" = "0" ]; then
  [ "$mode" != "--upload" ] || [ -n "$create" ] \
    || fail "the item id is 0 ($item_file is missing or holds 0), so the upload would create a new Workshop item; give --create to do that"
else
  [ -z "$create" ] || fail "--create makes a new Workshop item, but $item_file holds item id $item_id"
fi

# 5. The paths steamcmd.exe reads. Forward slashes (wslpath -m) need no escaping in the VDF.
content_v="$content"
preview_v="$preview"
vdf_v="$vdf"
if [ -n "$have_wslpath" ]; then
  content_v="$(wslpath -m "$content")"
  preview_v="$(wslpath -m "$preview")"
  vdf_v="$(wslpath -m "$vdf")"
fi
case "$content_v$preview_v" in
  //*)
    [ "$mode" != "--upload" ] || fail "the out dir $out is on the WSL share ($content_v), steamcmd.exe may not read it there; $WINDOWS_DRIVE_HINT"
    warn "the out dir $out is on the WSL share ($content_v), steamcmd.exe may not read it there and --upload refuses it; $WINDOWS_DRIVE_HINT" ;;
esac
check_pasteable "the VDF path" "$vdf_v"

# 6. Unzip into a temp folder; the one top folder Multiplayer becomes <out>/content.
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
unzip -q "$zip_file" -d "$tmp/unzip"
shopt -s dotglob nullglob
tops=("$tmp"/unzip/*)
shopt -u dotglob nullglob
[ "${#tops[@]}" -eq 1 ] && [ -d "${tops[0]}" ] && [ ! -L "${tops[0]}" ] && [ "$(basename "${tops[0]}")" = "Multiplayer" ] \
  || fail "the zip must hold one top folder named Multiplayer"
mkdir -p "$out"
mv "$tmp/unzip/Multiplayer" "$content"

# 7. The content is the mod this item is for, in the mod's layout, with regular files only.
odd="$(find "$content" -mindepth 1 ! -type f ! -type d | head -n1)"
[ -z "$odd" ] || fail "the package holds ${odd#"$content"/}, which is not a regular file or a folder"
while IFS= read -r -d '' entry; do
  name="${entry#"$content"/}"
  case "$name" in
    About|Assemblies|AssembliesCustom|Defs|Languages|Textures) [ -d "$entry" ] || fail "the package holds $name as a file, it must be a folder" ;;
    BUILD.txt|LICENSE|THIRD-PARTY-NOTICES.txt) [ -f "$entry" ] || fail "the package holds $name as a folder, it must be a file" ;;
    *) fail "the package holds $name at its top; the mod layout is About, Assemblies, AssembliesCustom, Defs, Languages, Textures, BUILD.txt, LICENSE and THIRD-PARTY-NOTICES.txt" ;;
  esac
done < <(find "$content" -mindepth 1 -maxdepth 1 -print0)
# The licenses travel with every copy (package-mod.sh adds them).
for notice in LICENSE THIRD-PARTY-NOTICES.txt; do
  [ -f "$content/$notice" ] || fail "$notice is missing in the package; package it again with tools/package-mod.sh"
done
for dir in Assemblies AssembliesCustom; do
  [ -d "$content/$dir" ] || continue
  stray="$(find "$content/$dir" -type f ! -name '*.dll' ! -name '*.pdb' | head -n1)"
  [ -z "$stray" ] || fail "the package holds ${stray#"$content"/}; $dir holds only .dll and .pdb files"
done
# The mod uses the game's own System.IO.Compression. A copy in the package would be loaded in its place. Builds
# up to the first upload (0.1.0+135baeb) put the NuGet copy into Assemblies.
compression="$(find "$content" -type f -iname 'System.IO.Compression.dll' | head -n1)"
[ -z "$compression" ] || fail "the package holds ${compression#"$content"/}; the mod uses the game's own System.IO.Compression.dll, delete the copy and package again"

# The value of a direct child element of the root (About.xml's own field, not one inside modDependencies).
own_element() { # <file> <element>
  awk -v want="$2" 'BEGIN { RS = "\001" } { s = s $0 } END {
    while ((i = index(s, "<!--")) > 0) {
      j = index(substr(s, i + 4), "-->")
      if (j == 0) { s = substr(s, 1, i - 1); break }
      s = substr(s, 1, i - 1) substr(s, i + 4 + j + 2)
    }
    n = split(s, parts, "<"); d = 0
    for (k = 2; k <= n; k++) {
      t = parts[k]; g = index(t, ">"); if (g == 0) continue
      tag = substr(t, 1, g - 1); text = substr(t, g + 1)
      if (tag ~ /^[?!]/) continue
      if (tag ~ /^\//) { d--; continue }
      if (tag ~ /\/$/) continue
      sub(/[ \t\r\n].*/, "", tag)
      if (d == 1 && tag == want) { gsub(/^[ \t\r\n]+|[ \t\r\n]+$/, "", text); print text; exit }
      d++
    }
  }' "$1"
}

about="$content/About/About.xml"
[ -f "$about" ] || fail "About/About.xml is missing in the package"
own_id="$(own_element "$about" packageId)"
[ "$own_id" = "$PACKAGE_ID" ] || fail "About.xml packageId must be $PACKAGE_ID, it is '$own_id'"
mod_version="$(own_element "$about" modVersion)"
[ -f "$content/BUILD.txt" ] || fail "BUILD.txt is missing in the package"
build_version="$(sed -n 's/^version=//p' "$content/BUILD.txt" | head -n1 | tr -d '\r')"
build_protocol="$(sed -n 's/^protocol=//p' "$content/BUILD.txt" | head -n1 | tr -d '\r')"
[ -n "$mod_version" ] && [ -n "$build_version" ] && [ -n "$build_protocol" ] \
  || fail "could not read modVersion, BUILD.txt version and BUILD.txt protocol"
[ "$build_version" = "$mod_version" ] || fail "BUILD.txt version $build_version differs from About.xml modVersion $mod_version"
harness="$(find "$content" -iname '*Harness*' | head -n1)"
[ -z "$harness" ] || fail "the package holds a harness file: ${harness#"$content"/}"
[ -f "$preview" ] || fail "About/Preview.png is missing, the Workshop needs a preview image"
preview_size="$(wc -c < "$preview" | tr -d '[:space:]')"
[ "$preview_size" -le 1000000 ] || fail "About/Preview.png is $preview_size bytes, the Workshop preview limit here is 1000000"

# 8. No local path in any file, binary included: the builder's home, /home/, /mnt/ or a Windows user folder. No private
# network address and no e-mail address in a text file.
# A portable pdb stores each part of a document path as its own length-prefixed blob, so in .pdb files the parts
# home, mnt, Users, .nuget and the builder's user name are looked for as such blobs too.
patterns="$tmp/local-paths"
printf '%s\n' '/home/' '/mnt/' ':\users\' ':/users/' > "$patterns"
if [ -n "${HOME:-}" ] && [ "$HOME" != "/" ]; then printf '%s/\n' "${HOME%/}" >> "$patterns"; fi
pdb_regex='(?i)\x04home|\x03mnt|\x05users|\x06\.nuget'
for user_name in "$(basename "${HOME:-/}")" "${USER:-}"; do
  if [ "${#user_name}" -ge 3 ] && [ "${#user_name}" -lt 128 ]; then
    pdb_regex="$pdb_regex|$(printf '\\x%02x' "${#user_name}")\\Q$user_name\\E"
  fi
done
local_hit=""
while IFS= read -r -d '' file; do
  rel="${file#"$content"/}"
  case "$rel" in
    Assemblies/*/*) ;;
    Assemblies/*) case " $THIRD_PARTY " in *" ${rel#Assemblies/} "*) continue ;; esac ;;
  esac
  if LC_ALL=C grep -a -q -i -F -f "$patterns" -- "$file"; then local_hit="$rel"; break; fi
  case "$rel" in
    *.pdb) if LC_ALL=C grep -a -q -P -- "$pdb_regex" "$file"; then local_hit="$rel"; break; fi ;;
  esac
done < <(find "$content" -type f -print0)
[ -z "$local_hit" ] || fail "the package holds a local path (the builder's home, /home/, /mnt/ or a Windows user folder) in $local_hit; build the client with -c Release -p:ContinuousIntegrationBuild=true (the projects' PathMap does the rest) and package again"

# Text files hold no private network address (10/8, 172.16/12, 192.168/16) and no e-mail address. grep -I passes over
# binary files: MultiplayerCommon.dll embeds the public common-password list, which has e-mail-like entries.
private_ip='(^|[^0-9.])(10(\.[0-9]{1,3}){3}|172\.(1[6-9]|2[0-9]|3[01])(\.[0-9]{1,3}){2}|192\.168(\.[0-9]{1,3}){2})([^0-9.]|\.([^0-9]|$)|$)'
email='[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}'
while IFS= read -r -d '' file; do
  rel="${file#"$content"/}"
  if LC_ALL=C grep -I -q -E -- "$private_ip" "$file"; then fail "the package holds a private network address in $rel"; fi
  if LC_ALL=C grep -I -q -E -- "$email" "$file"; then fail "the package holds an e-mail address in $rel"; fi
done < <(find "$content" -type f -print0)

# Private strings. The list is private-strings.txt in the public subfolder beside this script (the export leaves that
# folder out, so a public clone has no list), or the file named by MP_PRIVATE_STRINGS_FILE. Every text file is checked,
# and the strings of every .dll and .pdb in ASCII and in UTF-16LE. A hit names the file and the part of the pattern
# that matched, never the matched text. Without a list the check is skipped.
ps_dir="pub""lic"
ps_file="${MP_PRIVATE_STRINGS_FILE:-$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/${ps_dir}/private-strings.txt}"
if [ ! -f "$ps_file" ]; then
  # The path is assembled so that this exported script does not name the folder the export leaves out.
  echo "private-string check skipped: no tools/${ps_dir}/private-strings.txt"
else
  command -v strings >/dev/null || fail "strings (binutils) is not installed, the private-string check needs it"
  ps_parts="$tmp/private-parts"
  sed -e 's/\r$//' -e '/^[[:space:]]*#/d' -e '/^[[:space:]]*$/d' "$ps_file" | tr '|' '\n' | sed '/^$/d' > "$ps_parts"
  [ -s "$ps_parts" ] || fail "the private-string list $ps_file holds no pattern"
  while IFS= read -r part; do
    rc=0; grep -E -- "$part" /dev/null || rc=$?
    [ "$rc" -le 1 ] || fail "the private-string list $ps_file holds a pattern part that is not a valid extended regex: $part"
  done < "$ps_parts"
  ps_which() { # <file to scan> prints the first pattern part that matches it
    local part
    while IFS= read -r part; do
      if LC_ALL=C grep -a -q -i -E -e "$part" -- "$1"; then printf '%s' "$part"; return 0; fi
    done < "$ps_parts"
    return 1
  }
  ps_scan="$tmp/private-strings-scan"
  while IFS= read -r -d '' file; do
    rel="${file#"$content"/}"
    ps_hit=""
    case "$rel" in
      *.dll|*.pdb)
        { LC_ALL=C strings -a -n 4 -e s -- "$file"; LC_ALL=C strings -a -n 4 -e l -- "$file"; } > "$ps_scan"
        if LC_ALL=C grep -a -q -i -E -f "$ps_parts" -- "$ps_scan"; then ps_hit="$(ps_which "$ps_scan")"; fi ;;
      *)
        if LC_ALL=C grep -I -q -i -E -f "$ps_parts" -- "$file"; then ps_hit="$(ps_which "$file")"; fi ;;
    esac
    [ -z "$ps_hit" ] || fail "the package holds a private string in $rel (matched pattern part: $ps_hit)"
  done < <(find "$content" -type f -print0)
  echo "private strings: no findings"
fi

# 9. A known item id goes into the content.
if [ "$item_id" != "0" ]; then
  printf '%s\n' "$item_id" > "$content/About/PublishedFileId.txt"
fi

# 10. The secret scan.
if command -v "$GITLEAKS" >/dev/null 2>&1; then
  "$GITLEAKS" dir "$content" --redact --no-banner --exit-code 1 >/dev/null 2>&1 || fail "gitleaks found a possible secret in $content, run it without --redact to see where"
  echo "gitleaks: no findings"
elif [ "$mode" = "--upload" ]; then
  fail "gitleaks not found, --upload refuses without the secret scan (set GITLEAKS)"
else
  echo "gitleaks not found, scan skipped (dry run)"
fi

# 11. The VDF. Every upload sends the visibility and the preview again.
changenote="Build $build_version, protocol $build_protocol"
for v in "$content_v" "$preview_v" "$changenote" "$TITLE" "$DESCRIPTION"; do
  case "$v" in *\"*) fail "a VDF value holds a double quote: $v" ;; esac
done
{
  printf '"workshopitem"\n{\n'
  printf '\t"appid"\t"%s"\n' "$APP_ID"
  printf '\t"publishedfileid"\t"%s"\n' "$item_id"
  printf '\t"contentfolder"\t"%s"\n' "$content_v"
  printf '\t"previewfile"\t"%s"\n' "$preview_v"
  printf '\t"visibility"\t"%s"\n' "$VISIBILITY"
  if [ "$item_id" = "0" ]; then
    printf '\t"title"\t"%s"\n' "$TITLE"
    printf '\t"description"\t"%s"\n' "$DESCRIPTION"
  fi
  printf '\t"changenote"\t"%s"\n' "$changenote"
  printf '}\n'
} > "$vdf"

# 12. The commands and the release steps.
ps_quote() { printf "'%s'" "${1//\'/\'\'}"; }
steamcmd_bin="${STEAMCMD:-steamcmd}"
login="${STEAM_LOGIN:-<owner>}"
steamcmd_win="steamcmd.exe"
if [ -n "${STEAMCMD:-}" ]; then
  steamcmd_win="$STEAMCMD"
  if [ -n "$have_wslpath" ] && [ "${STEAMCMD#/}" != "$STEAMCMD" ]; then
    steamcmd_win="$(wslpath -w "$STEAMCMD" 2>/dev/null || printf '%s' "$STEAMCMD")"
  fi
fi
echo "Workshop folder: $out"
echo "steamcmd command (bash): \"$steamcmd_bin\" +login \"$login\" +workshop_build_item \"$vdf_v\" +quit"
echo "steamcmd command (PowerShell): & $(ps_quote "$steamcmd_win") +login $(ps_quote "$login") +workshop_build_item $(ps_quote "$vdf_v") +quit"
echo "Release steps: the server moves first (the live upgrade of the same build), then upload with this command within minutes, after the owner's ship it. tools/release-check.sh prints the order."
echo "Every upload sends visibility public and About/Preview.png again."
if [ "$item_id" = "0" ]; then
  echo "This is the switch release: the server's pin comes from an older build and differs from the new one (its mod list names rwmt.Multiplayer, and its SyncHandlers entry differs when the handlers changed). It has no modpin.build, so the new build does not load it; the file stays until the owner's join replaces it and keeps it as modpin.bin.prev. After the server upgrade and the upload the owner joins first, so the server pins their list on the new build. Friends are refused until then, as \"Updating to a new main\" in docs/hosting-unraid.md says."
  echo "One time, for this switch release: after the owner's first join, set [onboarding] buildHint to \"Mod moved to Steam Workshop: \" and the item's short link (under 120 characters) and run reload, then post the item link."
  echo "The first upload creates the item (--upload needs --create). Put its id into About/PublishedFileId.txt for the next release."
else
  echo "No pin step is needed: the server pins the new build again at the first verified admin join."
fi

# 13. --upload runs exactly that command.
if [ "$mode" = "--upload" ]; then
  rc=0
  "$steamcmd_bin" +login "$login" +workshop_build_item "$vdf_v" +quit || rc=$?
  exit "$rc"
fi
