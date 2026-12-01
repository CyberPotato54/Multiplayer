#!/usr/bin/env bash
# Tests for tools/workshop-release.sh with a fake package, a fake gitleaks, a fake steamcmd, a fake wslpath and a
# fake cmd.exe. Needs bash, zip, unzip, awk and GNU coreutils and grep. Nothing here runs the real steamcmd or touches
# a Steam folder.
# Each test runs a copy of the script inside a fake repository under its temp folder, started from a folder outside
# it, so the default item file is the fake repository's About/PublishedFileId.txt.
# The fake wslpath maps <temp>/c/... to C:/... and every other path to //wsl.localhost/Ubuntu/...
# Run: bash tools/test/workshop-release-test.sh [name-filter]

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REAL_SCRIPT="$HERE/../workshop-release.sh"
FILTER="${1:-}"
TAB="$(printf '\t')"
ORIG_PATH="$PATH"
ORIG_HOME="$HOME"
ZIP_NAME="rimworld-mp-mod-0.11.5-abc1234.zip"
pass=0
fail=0
failed_names=()

# make_package: stages a fake mod under $T/stage/Multiplayer
make_package() {
  local s="$T/stage"
  rm -rf "$s"
  mkdir -p "$s/Multiplayer/About" "$s/Multiplayer/Assemblies" || return 1
  cat > "$s/Multiplayer/About/About.xml" <<'XML' || return 1
<?xml version="1.0" encoding="utf-8"?>
<ModMetaData>
  <name>Multiplayer</name>
  <packageId>LordRevan.Multiplayer</packageId>
  <modVersion>0.11.5+abc1234</modVersion>
  <modDependencies>
    <li>
      <packageId>zetrith.prepatcher</packageId>
    </li>
  </modDependencies>
</ModMetaData>
XML
  { printf '\x89PNG\r\n\x1a\n'; head -c 100 /dev/zero; } > "$s/Multiplayer/About/Preview.png" || return 1
  printf 'MZ fake dll' > "$s/Multiplayer/Assemblies/MultiplayerLoader.dll" || return 1
  printf 'version=0.11.5+abc1234\ncommit=abc1234000000000000000000000000000000000\nprotocol=5707\nbuilt=2026-11-23T00:00:00Z\n' > "$s/Multiplayer/BUILD.txt" || return 1
  printf 'MIT License\n' > "$s/Multiplayer/LICENSE" || return 1
  printf 'THIRD-PARTY NOTICES\n' > "$s/Multiplayer/THIRD-PARTY-NOTICES.txt"
}

# zip_package <dir> [zip flags]: zips $T/stage/Multiplayer into <dir> with its checksum
zip_package() {
  local dir="$1"; shift
  mkdir -p "$dir" || return 1
  (cd "$T/stage" && zip -qrX "$@" "$dir/$ZIP_NAME" Multiplayer) || return 1
  (cd "$dir" && sha256sum "$ZIP_NAME" > "$ZIP_NAME.sha256")
}

rezip() { rm -rf "$PKG"; zip_package "$PKG" "$@"; }

setup() {
  T="$(mktemp -d)" || return 1
  PKG="$T/pkg"
  OUT="$T/c/out"
  ITEM="$T/repo/About/PublishedFileId.txt"
  SCRIPT="$T/repo/tools/workshop-release.sh"
  mkdir -p "$T/repo/tools" "$T/repo/About" "$T/cwd" "$T/bin" "$T/c" || return 1
  cp "$REAL_SCRIPT" "$SCRIPT" || return 1
  command -v zip >/dev/null || { echo "    zip is not installed"; return 1; }
  command -v unzip >/dev/null || { echo "    unzip is not installed"; return 1; }
  make_package || return 1
  zip_package "$PKG" || return 1
  cat > "$T/fake-gitleaks" <<'SH' || return 1
#!/usr/bin/env bash
# gitleaks dir <path> ...: finds FAKE_SECRET anywhere under the path
if grep -rq FAKE_SECRET "$2"; then echo "leaks found" >&2; exit 1; fi
exit 0
SH
  cat > "$T/fake-steamcmd" <<'SH' || return 1
#!/usr/bin/env bash
printf '%s\n' "$*" > "$FAKE_STEAMCMD_ARGS"
exit "${FAKE_STEAMCMD_RC:-0}"
SH
  cat > "$T/bin/wslpath" <<'SH' || return 1
#!/usr/bin/env bash
# Fake wslpath: $FAKE_C/... is drive C:, every other path is on the WSL share.
mode="$1"; p="$2"
case "$mode" in
  -u) p="${p//\\//}"
      case "$p" in [Cc]:/*) printf '%s\n' "$FAKE_C/${p:3}" ;; *) exit 1 ;; esac ;;
  -m) case "$p" in "$FAKE_C"/*) printf 'C:/%s\n' "${p#"$FAKE_C"/}" ;; *) printf '//wsl.localhost/Ubuntu%s\n' "$p" ;; esac ;;
  -w) case "$p" in "$FAKE_C"/*) r="C:/${p#"$FAKE_C"/}" ;; *) r="//wsl.localhost/Ubuntu$p" ;; esac
      printf '%s\n' "${r//\//\\}" ;;
  *) exit 1 ;;
esac
SH
  cat > "$T/bin/cmd.exe" <<'SH' || return 1
#!/usr/bin/env bash
printf 'C:\\Users\\tester\\AppData\\Local\\Temp\r\n'
SH
  chmod +x "$T/fake-gitleaks" "$T/fake-steamcmd" "$T/bin/wslpath" "$T/bin/cmd.exe" || return 1
  export GITLEAKS="$T/fake-gitleaks" FAKE_C="$T/c" FAKE_STEAMCMD_ARGS="$T/steamcmd.args"
  export PATH="$T/bin:$ORIG_PATH" HOME="$ORIG_HOME"
  unset STEAMCMD STEAM_LOGIN FAKE_STEAMCMD_RC MP_PRIVATE_STRINGS_FILE
}

teardown() {
  [ -n "${T:-}" ] && rm -rf "$T"
  export PATH="$ORIG_PATH" HOME="$ORIG_HOME"
  T=""
}

# run_release <args...>: runs the script from a folder outside the fake repository and captures stdout, stderr and
# the exit code
run_release() {
  (cd "$T/cwd" && bash "$SCRIPT" "$@") > "$T/stdout" 2> "$T/stderr"
  RC=$?
}

# upload <args...>: --upload with the fake steamcmd and a login
upload() {
  STEAMCMD="$T/fake-steamcmd" STEAM_LOGIN=owner run_release --upload "$@"
}

refused() { # reason substring
  [ "$RC" -eq 1 ] && grep -qF "workshop-release: " "$T/stderr" && grep -qiF -- "$1" "$T/stderr" \
    || { echo "    expected exit 1 and '$1' in stderr, got $RC:"; sed 's/^/    /' "$T/stderr"; return 1; }
}

ok() {
  [ "$RC" -eq 0 ] || { echo "    expected exit 0, got $RC:"; sed 's/^/    /' "$T/stderr"; return 1; }
}

vdf() { echo "$OUT/workshop_item.vdf"; }

# ------------------------------------------------------------------ the VDF and the item id

t_dry_run_writes_content_vdf_and_command() {
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  [ -f "$OUT/content/About/About.xml" ] && [ -f "$OUT/content/BUILD.txt" ] || return 1
  local v; v="$(vdf)"
  grep -qF "\"appid\"${TAB}\"294100\"" "$v" || return 1
  grep -qF "\"publishedfileid\"${TAB}\"0\"" "$v" || return 1
  grep -qF "\"visibility\"${TAB}\"0\"" "$v" || return 1
  grep -qF "\"title\"${TAB}\"Multiplayer (LordRevan)\"" "$v" || return 1
  grep -qF "\"changenote\"${TAB}\"Build 0.11.5+abc1234, protocol 5707\"" "$v" || return 1
  grep -qF "\"contentfolder\"${TAB}\"C:/out/content\"" "$v" || return 1
  grep -qF "\"previewfile\"${TAB}\"C:/out/content/About/Preview.png\"" "$v" || return 1
  grep -qF '+workshop_build_item' "$T/stdout" && grep -qF '+quit' "$T/stdout" || return 1
  [ ! -e "$T/steamcmd.args" ] || return 1
  [ ! -e "$OUT/content/About/PublishedFileId.txt" ] || return 1
}

t_vdf_is_tab_separated_with_no_backslash() {
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  ! grep -q '\\' "$(vdf)" || return 1
  ! grep -qP '^ +"' "$(vdf)" || return 1
  [ "$(head -n1 "$(vdf)")" = '"workshopitem"' ] || return 1
  [ "$(sed -n 2p "$(vdf)")" = '{' ] || return 1
  [ "$(tail -n1 "$(vdf)")" = '}' ] || return 1
  grep -qF "\"description\"${TAB}\"A fork of the Multiplayer mod for one friends' server. It replaces rwmt.Multiplayer; keep only one of them active. Needs Prepatcher. Upstream: https://github.com/rwmt/Multiplayer. By Zetrith, NotFood, Sokyran and the RimWorld Multiplayer Team (MIT license).\"" "$(vdf)" || return 1
}

t_every_vdf_value_is_one_quoted_string() {
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  local bad; bad="$(grep -P '^	' "$(vdf)" | grep -vP '^	"[a-z]+"	"[^"]*"$' || true)"
  [ -z "$bad" ] || { echo "    $bad"; return 1; }
}

t_existing_item_id_updates_and_keeps_the_page() {
  printf '3601234567\n' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF "\"publishedfileid\"${TAB}\"3601234567\"" "$(vdf)" || return 1
  ! grep -qF '"title"' "$(vdf)" || return 1
  ! grep -qF '"description"' "$(vdf)" || return 1
  [ "$(tr -d '[:space:]' < "$OUT/content/About/PublishedFileId.txt")" = "3601234567" ] || return 1
}

t_default_item_file_is_found_from_the_script_folder() {
  # The script runs from $T/cwd, outside any repository: the id still comes from the script's own repository.
  printf '3601234567\n' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF "\"publishedfileid\"${TAB}\"3601234567\"" "$(vdf)" || return 1
}

t_script_without_an_about_folder_beside_it_is_refused() {
  rm -rf "$T/repo/About"
  run_release --dry-run "$PKG" "$OUT"
  refused "--item-file" || return 1
  [ ! -e "$OUT" ] || return 1
}

t_explicit_item_file_is_read() {
  printf '3609876543' > "$T/item.txt"
  run_release --dry-run --item-file "$T/item.txt" "$PKG" "$OUT"
  ok || return 1
  grep -qF "\"publishedfileid\"${TAB}\"3609876543\"" "$(vdf)" || return 1
}

t_missing_item_file_is_refused() {
  run_release --dry-run --item-file "$T/no-such-item.txt" "$PKG" "$OUT"
  refused "no-such-item.txt" || return 1
  [ ! -e "$OUT" ] || return 1
  upload --create --item-file "$T/no-such-item.txt" "$PKG" "$OUT"
  refused "no-such-item.txt" || return 1
  [ ! -e "$T/steamcmd.args" ] || return 1
}

t_empty_item_file_is_refused() {
  : > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  refused digits
}

t_upload_with_id_0_needs_create() {
  upload "$PKG" "$OUT"
  refused "--create" || return 1
  [ ! -e "$OUT" ] && [ ! -e "$T/steamcmd.args" ] || return 1
  printf '0\n' > "$ITEM"
  upload "$PKG" "$OUT"
  refused "--create" || return 1
  [ ! -e "$OUT" ] && [ ! -e "$T/steamcmd.args" ] || return 1
  upload --create "$PKG" "$OUT"
  ok || return 1
  [ -f "$T/steamcmd.args" ] || return 1
  grep -qF "\"publishedfileid\"${TAB}\"0\"" "$(vdf)" || return 1
}

t_create_with_a_known_id_is_refused() {
  printf '3601234567\n' > "$ITEM"
  upload --create "$PKG" "$OUT"
  refused "--create" || return 1
  [ ! -e "$OUT" ] && [ ! -e "$T/steamcmd.args" ] || return 1
  run_release --dry-run --create "$PKG" "$OUT"
  refused "--create"
}

t_upstream_item_id_is_refused() {
  printf '2606448745' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  refused upstream || return 1
  printf '1752864297' > "$ITEM"
  rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused upstream || return 1
  printf '02606448745' > "$ITEM"
  rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused upstream
}

t_non_digit_item_id_is_refused() {
  printf '36012x4567' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  refused digits
}

t_item_id_with_leading_zeros_is_normalised() {
  printf '0003601234567' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF "\"publishedfileid\"${TAB}\"3601234567\"" "$(vdf)" || return 1
}

t_item_id_longer_than_19_digits_is_refused() {
  printf '1234567890123456789' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  rm -rf "$OUT"
  printf '18446744073709551617' > "$ITEM"
  run_release --dry-run "$PKG" "$OUT"
  refused "19 digits" || return 1
  [ ! -e "$OUT" ] || return 1
}

t_double_quote_in_a_vdf_value_is_refused() {
  sed -i 's/0.11.5+abc1234/0.11.5+ab"c/' "$T/stage/Multiplayer/About/About.xml" "$T/stage/Multiplayer/BUILD.txt"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused "double quote" || return 1
  [ ! -e "$OUT/workshop_item.vdf" ] || return 1
}

# ------------------------------------------------------------------ the package

t_checksum_mismatch_is_refused() {
  printf 'x' >> "$PKG/$ZIP_NAME"
  run_release --dry-run "$PKG" "$OUT"
  refused checksum
}

t_missing_checksum_is_refused() {
  rm "$PKG/$ZIP_NAME.sha256"
  run_release --dry-run "$PKG" "$OUT"
  refused ".sha256"
}

t_checksum_naming_another_file_is_refused() {
  # sha256sum -c would pass: the .sha256 lists BUILD.txt, which matches.
  printf 'x\n' > "$PKG/BUILD.txt"
  (cd "$PKG" && sha256sum BUILD.txt > "$ZIP_NAME.sha256")
  run_release --dry-run "$PKG" "$OUT"
  refused "$ZIP_NAME" || return 1
  [ ! -e "$OUT" ] || return 1
}

t_two_zips_are_refused() {
  cp "$PKG/$ZIP_NAME" "$PKG/rimworld-mp-mod-0.11.5-def5678.zip"
  run_release --dry-run "$PKG" "$OUT"
  refused "exactly one"
}

t_top_folder_other_than_multiplayer_is_refused() {
  mv "$T/stage/Multiplayer" "$T/stage/Other"
  rm -rf "$PKG"; mkdir -p "$PKG"
  (cd "$T/stage" && zip -qrX "$PKG/$ZIP_NAME" Other && cd "$PKG" && sha256sum "$ZIP_NAME" > "$ZIP_NAME.sha256")
  run_release --dry-run "$PKG" "$OUT"
  refused "top folder"
}

t_second_top_entry_is_refused() {
  printf 'x' > "$T/stage/.hidden"
  rm -rf "$PKG"; mkdir -p "$PKG"
  (cd "$T/stage" && zip -qrX "$PKG/$ZIP_NAME" Multiplayer .hidden && cd "$PKG" && sha256sum "$ZIP_NAME" > "$ZIP_NAME.sha256")
  run_release --dry-run "$PKG" "$OUT"
  refused "top folder"
}

t_harness_file_is_refused() {
  mkdir -p "$T/stage/Multiplayer/AssembliesCustom"
  printf 'x' > "$T/stage/Multiplayer/AssembliesCustom/MultiplayerHarness.dll"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused harness
}

t_symlink_in_the_content_is_refused() {
  ln -s /etc/hostname "$T/stage/Multiplayer/About/link.txt"
  rezip -y
  run_release --dry-run "$PKG" "$OUT"
  refused "not a regular file" || return 1
  [ ! -e "$OUT/workshop_item.vdf" ] || return 1
}

t_entry_outside_the_mod_layout_is_refused() {
  mkdir -p "$T/stage/Multiplayer/Source"
  printf 'class A {}' > "$T/stage/Multiplayer/Source/A.cs"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused "Source" || return 1
  rm -rf "$T/stage/Multiplayer/Source" "$OUT"
  mkdir -p "$T/stage/Multiplayer/.git"
  printf 'x' > "$T/stage/Multiplayer/.git/HEAD"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused ".git"
}

t_missing_license_or_notices_are_refused() {
  rm "$T/stage/Multiplayer/LICENSE"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused "LICENSE is missing" || return 1
  make_package
  rm "$T/stage/Multiplayer/THIRD-PARTY-NOTICES.txt"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused "THIRD-PARTY-NOTICES.txt is missing" || return 1
  make_package
  rm "$T/stage/Multiplayer/LICENSE"; mkdir "$T/stage/Multiplayer/LICENSE"; printf 'x' > "$T/stage/Multiplayer/LICENSE/a"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused "LICENSE as a folder"
}

t_non_assembly_file_in_assemblies_is_refused() {
  printf 'notes' > "$T/stage/Multiplayer/Assemblies/notes.txt"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused "notes.txt"
}

t_full_mod_layout_is_accepted() {
  local m="$T/stage/Multiplayer"
  mkdir -p "$m/AssembliesCustom" "$m/Defs" "$m/Languages/English" "$m/Textures"
  printf 'MZ' > "$m/AssembliesCustom/Multiplayer.dll"
  printf 'BSJB' > "$m/AssembliesCustom/Multiplayer.pdb"
  printf '<Defs/>' > "$m/Defs/a.xml"
  printf '<LanguageData/>' > "$m/Languages/English/a.xml"
  printf 'png' > "$m/Textures/a.png"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  ok
}

t_large_preview_is_refused() {
  head -c 1000001 /dev/zero > "$T/stage/Multiplayer/About/Preview.png"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused preview
}

t_preview_of_exactly_1000000_bytes_is_accepted() {
  head -c 1000000 /dev/zero > "$T/stage/Multiplayer/About/Preview.png"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  ok
}

t_missing_preview_is_refused() {
  rm "$T/stage/Multiplayer/About/Preview.png"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused preview
}

t_wrong_package_id_is_refused() {
  sed -i 's/LordRevan.Multiplayer/rwmt.Multiplayer/' "$T/stage/Multiplayer/About/About.xml"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused packageId
}

t_package_id_is_read_from_about_xmls_own_element() {
  # The mod's own packageId is wrong; a dependency entry names the fork's id.
  sed -i 's/LordRevan.Multiplayer/rwmt.Multiplayer/; s/zetrith.prepatcher/LordRevan.Multiplayer/' \
    "$T/stage/Multiplayer/About/About.xml"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused packageId || return 1
  # A commented-out packageId does not count either.
  make_package
  sed -i 's/<packageId>LordRevan.Multiplayer<\/packageId>/<!-- <packageId>LordRevan.Multiplayer<\/packageId> -->/' \
    "$T/stage/Multiplayer/About/About.xml"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused packageId
}

t_build_and_mod_version_must_match() {
  sed -i 's/version=0.11.5+abc1234/version=0.11.5+zzz9999/' "$T/stage/Multiplayer/BUILD.txt"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused version
}

t_missing_about_or_build_fields_are_refused() {
  sed -i '/<modVersion>/d' "$T/stage/Multiplayer/About/About.xml"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused modVersion || return 1
  make_package; sed -i '/^protocol=/d' "$T/stage/Multiplayer/BUILD.txt"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused protocol || return 1
  make_package; rm "$T/stage/Multiplayer/About/About.xml"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused "About.xml" || return 1
  make_package; rm "$T/stage/Multiplayer/BUILD.txt"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  refused "BUILD.txt"
}

# ------------------------------------------------------------------ local paths

# plant <file under Multiplayer> <printf format>: writes the bytes, rezips and runs a dry run
plant() {
  mkdir -p "$(dirname "$T/stage/Multiplayer/$1")"
  printf "$2" > "$T/stage/Multiplayer/$1"
  rezip; rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
}

t_local_path_in_the_content_is_refused() {
  plant AssembliesCustom/Multiplayer.dll 'MZ\x00\x00/home/someone/src/obj/Multiplayer.pdb\x00'
  refused "local path" || return 1
  refused "AssembliesCustom/Multiplayer.dll" || return 1
  make_package
  plant Defs/a.xml '<Defs><!-- C:\\Users\\someone\\x --></Defs>'
  refused "local path" || return 1
  make_package
  plant Defs/a.xml '<Defs><!-- /mnt/d/src/x --></Defs>'
  refused "local path" || return 1
  make_package
  plant Defs/a.xml '<Defs><!-- c:/users/someone/x --></Defs>'
  refused "local path" || return 1
  [ ! -e "$OUT/workshop_item.vdf" ] || return 1
}

t_local_path_refusal_names_the_release_build_flag() {
  # A263: a build without ContinuousIntegrationBuild kept the checkout's path in the pdbs' SourceLink data.
  plant AssembliesCustom/Multiplayer.pdb 'BSJB\x00\x01/\x00\x04home\x05other\x04rwmp\x09Languages'
  refused "local path" || return 1
  refused "-p:ContinuousIntegrationBuild=true"
}

t_builders_home_in_the_content_is_refused() {
  export HOME="/srv/zed42"
  plant Defs/a.xml '<Defs><!-- /srv/zed42/rwmp --></Defs>'
  refused "local path"
}

t_local_path_in_a_portable_pdb_is_refused() {
  # A portable pdb stores each part of a document path as its own length-prefixed blob.
  plant AssembliesCustom/Multiplayer.pdb 'BSJB\x00\x01/\x00\x04home\x05other\x06.nuget\x08packages'
  refused "local path" || return 1
  make_package
  plant AssembliesCustom/Multiplayer.pdb 'BSJB\x00\x01\\\x00\x02C:\x05Users\x05other'
  refused "local path" || return 1
  make_package
  export HOME="/srv/zed42"
  plant AssembliesCustom/Multiplayer.pdb 'BSJB\x00\x01/\x00\x03srv\x05zed42\x04rwmp'
  refused "local path" || return 1
  make_package
  plant AssembliesCustom/Multiplayer.pdb 'BSJB\x00\x01/\x00\x0bMultiplayer\x05nuget\x10krafs.publicizer'
  ok
}

t_third_party_assemblies_keep_their_authors_paths() {
  plant Assemblies/RestSharp.dll 'MZ\x00/home/runner/work/RestSharp/RestSharp.pdb\x00'
  ok || return 1
  make_package
  plant AssembliesCustom/RestSharp.dll 'MZ\x00/home/runner/work/RestSharp/RestSharp.pdb\x00'
  refused "local path"
}

t_a_copy_of_system_io_compression_is_refused() {
  # The mod uses the game's own System.IO.Compression (A271); a stale copy from 0.1.0+135baeb would replace it.
  plant Assemblies/System.IO.Compression.dll 'MZ fake dll'
  refused "System.IO.Compression.dll" || return 1
  [ ! -e "$OUT/workshop_item.vdf" ] || return 1
  make_package
  plant AssembliesCustom/system.io.compression.dll 'MZ fake dll'
  refused "System.IO.Compression.dll"
}

t_private_network_address_in_a_text_file_is_refused() {
  local a
  for a in 192.168.1.20 10.0.0.5 172.20.1.1; do
    make_package
    plant Defs/a.xml "<Defs><!-- server $a:30502 --></Defs>"
    refused "private network address in Defs/a.xml" || return 1
    make_package
    plant Defs/a.xml "<Defs><!-- Join at $a. --></Defs>"
    refused "private network address in Defs/a.xml" || return 1
  done
  make_package
  plant Defs/a.xml '<Defs><!-- 172.32.0.1 8.8.8.8 version 1.10.0.0.5 --></Defs>'
  ok
}

t_email_address_in_a_text_file_is_refused() {
  plant Languages/English/a.xml '<LanguageData><!-- someone@example.com --></LanguageData>'
  refused "e-mail address in Languages/English/a.xml" || return 1
  # The common-password list compiled into MultiplayerCommon.dll has e-mail-like entries; binary files are passed over.
  make_package
  plant AssembliesCustom/MultiplayerCommon.dll 'MZ\x00\x00someone@gmail.com.mx\x00'
  ok
}

# ------------------------------------------------------------------ private strings

# strings_file <patterns...>: writes a list with a comment, a blank line and one line of patterns joined with |
strings_file() {
  local joined; joined="$(printf '%s|' "$@")"
  { printf '# made-up patterns for the tests\n\n'; printf '%s\n' "${joined%|}"; } > "$T/private-strings.txt"
  export MP_PRIVATE_STRINGS_FILE="$T/private-strings.txt"
}

t_private_string_in_a_text_file_is_refused() {
  strings_file 'zork-[0-9]+' 'plugh'
  plant Defs/a.xml '<Defs><!-- the Plugh room --></Defs>'
  refused "private string in Defs/a.xml" || return 1
  refused "plugh" || return 1
  ! grep -qi 'the Plugh room' "$T/stderr" || { echo "    the matched text is in stderr"; return 1; }
  [ ! -e "$OUT/workshop_item.vdf" ] || return 1
}

t_private_string_in_a_dll_as_ascii_is_refused() {
  strings_file 'zork-[0-9]+'
  plant AssembliesCustom/Multiplayer.dll 'MZ\x00\x00zork-42\x00\x00'
  refused "private string in AssembliesCustom/Multiplayer.dll" || return 1
  make_package
  plant AssembliesCustom/Multiplayer.pdb 'BSJB\x00\x01zork-7\x00'
  refused "private string in AssembliesCustom/Multiplayer.pdb"
}

t_private_string_in_a_dll_as_utf16le_is_refused() {
  strings_file 'zork-[0-9]+'
  mkdir -p "$T/stage/Multiplayer/AssembliesCustom"
  { printf 'MZ\x00\x00\x01\x00'; printf 'zork-42' | iconv -f UTF-8 -t UTF-16LE; printf '\x00\x00\x05'; } \
    > "$T/stage/Multiplayer/AssembliesCustom/Multiplayer.dll"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused "private string in AssembliesCustom/Multiplayer.dll" || return 1
  refused 'zork-[0-9]+' || return 1
  ! grep -q 'zork-42' "$T/stderr" || { echo "    the matched text is in stderr"; return 1; }
}

t_clean_package_passes_the_private_string_check() {
  strings_file 'zork-[0-9]+' 'plugh'
  plant AssembliesCustom/Multiplayer.dll 'MZ\x00\x00nothing private\x00'
  ok || return 1
  grep -qF 'private strings: no findings' "$T/stdout" || return 1
  [ -f "$OUT/workshop_item.vdf" ] || return 1
}

t_missing_private_string_list_is_skipped() {
  export MP_PRIVATE_STRINGS_FILE="$T/no-such-list.txt"
  plant Defs/a.xml '<Defs><!-- zork-42 --></Defs>'
  ok || return 1
  grep -qF "private-string check skipped: no tools/pub""lic/private-strings.txt" "$T/stdout" || return 1
  # With no variable set, the copy of the script in the fake repository finds no list beside it.
  unset MP_PRIVATE_STRINGS_FILE
  rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF 'private-string check skipped' "$T/stdout"
}

t_private_string_list_without_a_pattern_is_refused() {
  printf '# only a comment\n\n' > "$T/private-strings.txt"
  export MP_PRIVATE_STRINGS_FILE="$T/private-strings.txt"
  run_release --dry-run "$PKG" "$OUT"
  refused "holds no pattern"
}

# ------------------------------------------------------------------ the out dir and Windows paths

t_out_dir_not_empty_is_refused() {
  mkdir -p "$OUT"
  printf 'x' > "$OUT/old"
  run_release --dry-run "$PKG" "$OUT"
  refused "not empty" || return 1
  [ "$(ls "$OUT")" = "old" ] || return 1
}

t_empty_out_dir_is_accepted() {
  mkdir -p "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  ok
}

t_default_out_dir_is_on_the_windows_drive() {
  run_release --dry-run "$PKG"
  refused "not reachable" || return 1
  mkdir -p "$T/c/Users/tester/AppData/Local/Temp"
  run_release --dry-run "$PKG"
  ok || return 1
  local made; made="$(ls -d "$T/c/Users/tester/AppData/Local/Temp/rwmp-workshop/rimworld-mp-mod-0.11.5-abc1234-"* 2>/dev/null)"
  [ -n "$made" ] && [ -f "$made/workshop_item.vdf" ] || { echo "    no out dir under the Windows temp folder"; return 1; }
  grep -qF "\"contentfolder\"${TAB}\"C:/Users/tester/AppData/Local/Temp/rwmp-workshop/" "$made/workshop_item.vdf" || return 1
  grep -qF "$made" "$T/stdout" || return 1
}

t_upload_refuses_an_out_dir_on_the_wsl_share() {
  OUT="$T/wsl-out"
  upload --create "$PKG" "$OUT"
  refused "Windows drive" || return 1
  [ ! -e "$OUT" ] && [ ! -e "$T/steamcmd.args" ] || return 1
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF "warning" "$T/stderr" && grep -qF "Windows drive" "$T/stderr" || return 1
  grep -qF "\"contentfolder\"${TAB}\"//wsl.localhost/" "$(vdf)" || return 1
}

# ------------------------------------------------------------------ modes, options, gitleaks, steamcmd

t_exactly_one_mode_is_required() {
  run_release "$PKG" "$OUT"
  refused "--dry-run" || return 1
  run_release --dry-run --upload "$PKG" "$OUT"
  refused "--dry-run"
}

t_unknown_option_and_wrong_argument_count_are_refused() {
  run_release --dry-run --bogus "$PKG" "$OUT"
  refused "unknown option --bogus" || return 1
  run_release --dry-run
  refused "usage" || return 1
  run_release --dry-run "$PKG" "$OUT" "$T/third"
  refused "usage" || return 1
  run_release --dry-run --item-file
  refused "--item-file needs a path"
}

t_gitleaks_finding_is_refused() {
  mkdir -p "$T/stage/Multiplayer/Defs"
  printf 'FAKE_SECRET=1' > "$T/stage/Multiplayer/Defs/notes.xml"
  rezip
  run_release --dry-run "$PKG" "$OUT"
  refused gitleaks || return 1
  [ ! -e "$OUT/workshop_item.vdf" ] || return 1
}

t_missing_gitleaks_is_skipped_in_a_dry_run_only() {
  GITLEAKS=/nonexistent run_release --dry-run "$PKG" "$OUT"
  [ "$RC" -eq 0 ] && grep -qF 'scan skipped' "$T/stdout" || return 1
  rm -rf "$OUT"
  GITLEAKS=/nonexistent upload --create "$PKG" "$OUT"
  refused gitleaks || return 1
  [ ! -e "$T/steamcmd.args" ] || return 1
}

t_upload_without_steamcmd_is_refused_before_writing() {
  STEAM_LOGIN=owner run_release --upload --create "$PKG" "$OUT"
  refused STEAMCMD || return 1
  [ ! -e "$OUT" ] || return 1
  STEAMCMD="$T/fake-steamcmd" run_release --upload --create "$PKG" "$OUT"
  refused STEAM_LOGIN || return 1
  [ ! -e "$OUT" ] && [ ! -e "$T/steamcmd.args" ]
}

t_upload_runs_the_printed_command() {
  printf '3601234567\n' > "$ITEM"
  upload "$PKG" "$OUT"
  ok || return 1
  [ -f "$T/steamcmd.args" ] || return 1
  [ "$(cat "$T/steamcmd.args")" = "+login owner +workshop_build_item C:/out/workshop_item.vdf +quit" ] \
    || { echo "    args: $(cat "$T/steamcmd.args")"; return 1; }
  # The printed bash line, run as it is, gives the same arguments.
  mv "$T/steamcmd.args" "$T/steamcmd.args.upload"
  local line; line="$(sed -n 's/^steamcmd command (bash): //p' "$T/stdout")"
  [ -n "$line" ] || { echo "    no bash command line"; return 1; }
  (eval "$line") || return 1
  cmp -s "$T/steamcmd.args" "$T/steamcmd.args.upload" \
    || { echo "    printed: $(cat "$T/steamcmd.args"), ran: $(cat "$T/steamcmd.args.upload")"; return 1; }
}

t_steamcmd_exit_code_is_passed_on() {
  printf '3601234567\n' > "$ITEM"
  FAKE_STEAMCMD_RC=7 upload "$PKG" "$OUT"
  [ "$RC" -eq 7 ] || { echo "    expected exit 7, got $RC"; return 1; }
}

t_printed_commands_paste_into_bash_and_powershell() {
  printf '3601234567\n' > "$ITEM"
  mkdir -p "$T/c/steamcmd"
  cp "$T/fake-steamcmd" "$T/c/steamcmd/steamcmd.exe"
  STEAMCMD="$T/c/steamcmd/steamcmd.exe" run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qxF "steamcmd command (bash): \"$T/c/steamcmd/steamcmd.exe\" +login \"<owner>\" +workshop_build_item \"C:/out/workshop_item.vdf\" +quit" "$T/stdout" \
    || { echo "    bash line:"; grep 'bash' "$T/stdout" | sed 's/^/    /'; return 1; }
  grep -qxF "steamcmd command (PowerShell): & 'C:\\steamcmd\\steamcmd.exe' +login '<owner>' +workshop_build_item 'C:/out/workshop_item.vdf' +quit" "$T/stdout" \
    || { echo "    PowerShell line:"; grep 'PowerShell' "$T/stdout" | sed 's/^/    /'; return 1; }
  rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  grep -qxF "steamcmd command (PowerShell): & 'steamcmd.exe' +login '<owner>' +workshop_build_item 'C:/out/workshop_item.vdf' +quit" "$T/stdout" \
    || { echo "    PowerShell line:"; grep 'PowerShell' "$T/stdout" | sed 's/^/    /'; return 1; }
}

t_dry_run_prints_the_release_steps() {
  # Id 0 is the switch release. The server does not load the old pin (it has no modpin.build), so the step is
  # the owner's first join, then the buildHint. No release prints a mods pin step.
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF 'the server moves first' "$T/stdout" || return 1
  grep -qF 'This is the switch release' "$T/stdout" || return 1
  grep -qF 'the owner joins first' "$T/stdout" && grep -qF 'refused until then' "$T/stdout" || return 1
  grep -qF '[onboarding] buildHint' "$T/stdout" && grep -qF 'Mod moved to Steam Workshop:' "$T/stdout" || return 1
  ! grep -qF 'mods pin' "$T/stdout" || { echo "    the switch step names mods pin"; return 1; }
  ! grep -qF 'refuses the new one' "$T/stdout" || return 1
  grep -qF -- '--create' "$T/stdout" || return 1
  # Later releases need no pin step either.
  printf '3601234567\n' > "$ITEM"
  rm -rf "$OUT"
  run_release --dry-run "$PKG" "$OUT"
  ok || return 1
  grep -qF 'the server moves first' "$T/stdout" && grep -qF 'the first verified admin join' "$T/stdout" || return 1
  ! grep -qF 'mods pin' "$T/stdout" || { echo "    a later release names mods pin"; return 1; }
  ! grep -qF 'This is the switch release' "$T/stdout" || return 1
}

# ------------------------------------------------------------------ run

for fn in $(declare -F | awk '{print $3}' | grep '^t_'); do
  [ -n "$FILTER" ] && [[ "$fn" != *"$FILTER"* ]] && continue
  if setup && "$fn"; then
    pass=$((pass + 1))
    echo "ok   ${fn#t_}"
  else
    fail=$((fail + 1))
    failed_names+=("${fn#t_}")
    echo "FAIL ${fn#t_}"
  fi
  teardown
done

echo "workshop-release tests: $pass passed, $fail failed."
[ "$fail" -eq 0 ]
