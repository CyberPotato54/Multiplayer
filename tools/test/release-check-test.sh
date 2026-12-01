#!/usr/bin/env bash
# Tests for tools/release-check.sh. Each test builds a fixture repository in a temp folder (a version, a protocol, a
# build id and every file the script reads), changes one thing and runs the script against it. Needs bash, git and
# GNU coreutils; it needs no network, no Docker and no ssh.
# Run: bash tools/test/release-check-test.sh [name-filter]

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SCRIPT="$ROOT/tools/release-check.sh"
FILTER="${1:-}"
pass=0
fail=0
failed_names=()
T=""
OUT=""
RC=0

# put FILE VERSION PROTOCOL BUILD: writes stdin to FILE, replacing @V@, @P@ and @B@.
put() {
  mkdir -p "$(dirname "$1")"
  sed -e "s/@V@/$2/g" -e "s/@P@/$3/g" -e "s/@B@/$4/g" > "$1"
}

# make_repo DIR VERSION PROTOCOL BUILD [ITEM]: the fixture, every value from the parameters.
make_repo() {
  local d="$1" v="$2" p="$3" b="$4" item="${5-3845506957}"
  rm -rf "$d"
  mkdir -p "$d/tools" "$d/About"
  cp "$ROOT/tools/protocol.sh" "$d/tools/protocol.sh"
  put "$d/Source/Common/Version.cs" "$v" "$p" "$b" <<'EOF'
public static class MpVersion
{
    public const string SimpleVersion = "@V@";
    public const int Protocol = GameLine.ProtocolOffset + @P@;
}
EOF
  put "$d/Source/Common/GameLine.cs" "$v" "$p" "$b" <<'EOF'
public static class GameLine
{
    public const int ProtocolOffset = 0;
}
EOF
  mkdir -p "$d/deploy"
  printf '%s\n' "$b" > "$d/deploy/release-build.txt"
  if [ -n "$item" ]; then printf '%s' "$item" > "$d/About/PublishedFileId.txt"; fi
  put "$d/README.md" "$v" "$p" "$b" <<'EOF'
# Fixture

The Workshop build of version @V@ is this repository's v@V@ tag. The part of its build
string after the `+` is the build id.
EOF
  put "$d/CHANGELOG.md" "$v" "$p" "$b" <<'EOF'
# Changelog

## v@V@ (protocol @P@), 2026-12-01

A paragraph.

## v0.0.1 (protocol 5000), 2026-01-01

Old.
EOF
  put "$d/docs/hosting.md" "$v" "$p" "$b" <<'EOF'
# Hosting

docker pull ghcr.io/cyberpotato54/multiplayer:@V@
docker pull ghcr.io/cyberpotato54/multiplayer:@V@-arm64

The image's tag must match the build of the Workshop mod. Image `@V@` is the server of the Workshop build of version @V@,
which runs protocol @P@ with the new
login. The server logs its build in a line that starts with `Build @V@+`, and so on.
EOF
  put "$d/docs/hosting-unraid.md" "$v" "$p" "$b" <<'EOF'
# Hosting on Unraid

Status: this runbook describes the release image of v@V@, `ghcr.io/cyberpotato54/multiplayer:@V@`.

docker pull ghcr.io/cyberpotato54/multiplayer:@V@
git checkout v@V@

The image's tag names the mod's build. Image `@V@` is the server of the Workshop build of version @V@ (protocol
@P@, build id in `deploy/release-build.txt`), and a client joins only a server of its own build.
EOF
  put "$d/Source/Server/docker-compose.yml" "$v" "$p" "$b" <<'EOF'
services:
  mp:
    image: ghcr.io/cyberpotato54/multiplayer:@V@
EOF
  put "$d/deploy/unraid/my-rimworld-mp.xml" "$v" "$p" "$b" <<'EOF'
<Container version="2">
  <Repository>ghcr.io/cyberpotato54/multiplayer:@V@</Repository>
</Container>
EOF
  put "$d/docs/maintainer-ops.md" "$v" "$p" "$b" <<'EOF'
# Maintainer operations

## Release order

1. Prepare.
2. Build.
3. Staging.
4. Tag.
5. Hint.
6. Server.
7. Workshop.
8. Discord.
9. Public.

## Releasing on the Workshop
EOF
  git -C "$d" init -q
  git -C "$d" add -A
  git -C "$d" -c user.name=t -c user.email=t@example.invalid commit -q -m init
}

gitc() { git -C "$T/repo" -c user.name=t -c user.email=t@example.invalid "$@"; }

setup() {
  T="$(mktemp -d)"
  make_repo "$T/repo" 0.1.2 5711 abc1234
}
teardown() { [ -n "$T" ] && rm -rf "$T"; T=""; }

run() { OUT="$("$@" 2>&1)"; RC=$?; }
run_check() { run bash "$SCRIPT" --repo "$T/repo" "$@"; }

assert_rc() { [ "$RC" = "$1" ] || { echo "    exit code $RC, expected $1"; echo "$OUT" | sed 's/^/    | /'; return 1; }; }
assert_has() { printf '%s\n' "$OUT" | grep -qF -- "$1" || { echo "    output lacks: $1"; echo "$OUT" | sed 's/^/    | /'; return 1; }; }
assert_lacks() { ! printf '%s\n' "$OUT" | grep -qF -- "$1" || { echo "    output holds: $1"; return 1; }; }
# line_after HEADER: the line that follows the header line in the output.
line_after() { printf '%s\n' "$OUT" | grep -A1 -xF -- "$1" | sed -n 2p; }

# ------------------------------------------------------------------ the consistency checks

t_all_files_agree_passes() {
  run_check
  assert_rc 0 || return 1
  assert_has 'release-check: ' && assert_has ' 0 failed.' || return 1
  ! printf '%s\n' "$OUT" | grep -q '^FAIL' || { echo "    a FAIL line"; return 1; }
}

t_reads_version_and_protocol_from_the_source() {
  make_repo "$T/r2" 0.3.4 5799 1234abc
  run bash "$SCRIPT" --repo "$T/r2"
  assert_rc 0 || return 1
  assert_has 'Build 0.3.4+1234abc, protocol 5799'
}

t_a_wrong_version_in_each_file_fails_its_own_check() {
  local row file id
  for row in "README.md readme.version" "docs/hosting.md hosting.image" "docs/hosting-unraid.md unraid.image" \
             "Source/Server/docker-compose.yml compose.image" "deploy/unraid/my-rimworld-mp.xml template.image"; do
    file="${row% *}"
    id="${row#* }"
    make_repo "$T/repo" 0.1.2 5711 abc1234
    sed -i 's/0\.1\.2/0.1.1/g' "$T/repo/$file"
    run_check
    assert_rc 1 || { echo "    file $file"; return 1; }
    assert_has "FAIL $id" || return 1
    assert_has 'PASS source.version' || return 1
    assert_has 'release-check: ' || return 1
  done
  # The text names the file and both values.
  make_repo "$T/repo" 0.1.2 5711 abc1234
  sed -i 's/0\.1\.2/0.1.1/g' "$T/repo/README.md"
  run_check
  assert_has 'README.md names 0.1.1, 0.1.1, Version.cs says 0.1.2.'
}

t_a_wrong_protocol_fails_in_the_docs_and_the_changelog() {
  sed -i 's/5711/5710/' "$T/repo/docs/hosting.md"
  sed -i 's/5711/5710/' "$T/repo/docs/hosting-unraid.md"
  sed -i 's/5711/5710/' "$T/repo/CHANGELOG.md"
  run_check
  assert_rc 1 || return 1
  assert_has 'FAIL hosting.protocol' && assert_has 'FAIL unraid.protocol' && assert_has 'FAIL changelog.heading' || return 1
  assert_has 'names protocol 5710, protocol.sh says 5711.'
}

t_wrapped_sentences_are_read() {
  run_check
  assert_has 'PASS hosting.protocol' && assert_has 'PASS unraid.protocol' || return 1
  assert_has 'PASS hosting.buildline' && assert_has 'PASS unraid.status'
}

t_changelog_still_unreleased_fails() {
  sed -i 's/^## v0\.1\.2 .*/## v0.1.2 (unreleased)/' "$T/repo/CHANGELOG.md"
  run_check
  assert_rc 1 || return 1
  assert_has 'FAIL changelog.heading' && assert_has 'still unreleased'
}

t_changelog_unreleased_is_skipped_in_ci_mode() {
  sed -i 's/^## v0\.1\.2 .*/## v0.1.2 (unreleased)/' "$T/repo/CHANGELOG.md"
  run_check --ci
  assert_rc 0 || return 1
  assert_has 'SKIP changelog.heading'
}

# The form the CHANGELOG uses while a release is open names its protocol already.
t_changelog_unreleased_with_its_protocol_is_skipped_in_ci_mode_and_fails_a_release() {
  sed -i 's/^## v0\.1\.2 .*/## v0.1.2 (protocol 5711), unreleased/' "$T/repo/CHANGELOG.md"
  run_check --ci
  assert_rc 0 || return 1
  assert_has 'SKIP changelog.heading' || return 1
  run_check
  assert_rc 1 || return 1
  assert_has 'FAIL changelog.heading' && assert_has 'still unreleased'
}

t_changelog_heading_with_another_version_fails() {
  sed -i 's/^## v0\.1\.2 .*/## v0.1.3 (protocol 5711), 2026-12-01/' "$T/repo/CHANGELOG.md"
  run_check
  assert_rc 1 || return 1
  assert_has 'FAIL changelog.heading' && assert_has 'names 0.1.3, Version.cs says 0.1.2'
}

t_release_build_shape() {
  local content
  for content in 'ABC1234' 'abc123' 'abc1234\nabc1234'; do
    printf "$content\n" > "$T/repo/deploy/release-build.txt"
    run_check
    assert_rc 1 || { echo "    content: $content"; return 1; }
    assert_has 'FAIL source.build' || return 1
  done
}

t_package_build_txt_must_match() {
  local pkg="$T/pkg"
  mkdir -p "$pkg"
  printf 'version=0.1.2+abc1234\nprotocol=5711\n' > "$pkg/BUILD.txt"
  run_check --package "$pkg"
  assert_rc 0 || return 1
  assert_has 'PASS package.build' || return 1
  run_check --package "$pkg/BUILD.txt"
  assert_rc 0 || return 1
  assert_has 'PASS package.build' || return 1
  printf 'version=0.1.1+abc1234\nprotocol=5711\n' > "$pkg/BUILD.txt"
  run_check --package "$pkg"
  assert_rc 1 && assert_has 'FAIL package.build' || return 1
  printf 'version=0.1.2+abc1235\nprotocol=5711\n' > "$pkg/BUILD.txt"
  run_check --package "$pkg"
  assert_rc 1 && assert_has 'FAIL package.build' || return 1
  printf 'version=0.1.2+abc1234\nprotocol=5710\n' > "$pkg/BUILD.txt"
  run_check --package "$pkg"
  assert_rc 1 && assert_has 'FAIL package.build' || return 1
  run_check
  assert_has 'SKIP package.build'
}

# ------------------------------------------------------------------ tags

t_private_tag_taken_fails() {
  run_check
  assert_has 'PASS tag.private.free' || return 1
  gitc tag lr-v0.1.2
  run_check
  assert_rc 1 || return 1
  assert_has 'FAIL tag.private.free'
}

t_the_upstream_tag_of_the_same_number_does_not_matter() {
  gitc tag v0.1.2
  run_check
  assert_rc 0 || return 1
  assert_has 'PASS tag.private.free'
}

t_private_remote_is_checked() {
  git init -q --bare "$T/priv.git"
  gitc remote add origin "$T/priv.git"
  gitc push -q origin HEAD:refs/heads/main
  run_check --private-remote origin
  assert_rc 0 && assert_has 'PASS tag.private.free' || return 1
  gitc tag lr-v0.1.2
  gitc push -q origin lr-v0.1.2
  gitc tag -d lr-v0.1.2 > /dev/null
  run_check --private-remote origin
  assert_rc 1 && assert_has 'FAIL tag.private.free' && assert_has 'on remote origin' || return 1
  run_check --private-remote nosuchremote
  assert_rc 1 && assert_has 'FAIL tag.private.free'
}

t_public_tag_free_needs_a_remote() {
  run_check
  assert_has 'SKIP tag.public.free' || return 1
  git init -q --bare "$T/pub.git"
  git init -q --bare "$T/pub2.git"
  gitc remote add pubremote "$T/pub.git"
  gitc remote add pubfree "$T/pub2.git"
  gitc push -q pubremote HEAD:refs/tags/v0.1.2
  run_check --public-remote pubremote
  assert_rc 1 && assert_has 'FAIL tag.public.free' || return 1
  run_check --public-remote pubfree
  assert_rc 0 && assert_has 'PASS tag.public.free'
}

t_tagged_mode() {
  run_check --tagged
  assert_rc 1 && assert_has 'FAIL tag.private.exists' || return 1
  gitc tag lr-v0.1.2
  echo more > "$T/repo/more.txt"
  gitc add -A
  gitc commit -q -m later
  run_check --tagged
  assert_rc 0 && assert_has 'PASS tag.private.exists' || return 1
  gitc tag -d lr-v0.1.2 > /dev/null
  gitc checkout -q -b side
  echo side > "$T/repo/side.txt"
  gitc add -A
  gitc commit -q -m side
  gitc tag lr-v0.1.2
  gitc checkout -q -
  run_check --tagged
  assert_rc 1 && assert_has 'FAIL tag.private.exists'
}

t_ci_mode_skips_tags_and_texts() {
  gitc tag lr-v0.1.2
  run_check --ci
  assert_rc 0 || return 1
  ! printf '%s\n' "$OUT" | grep '^[A-Z]* *tag\.' | grep -qv '^SKIP' || { echo "    a tag line that is not SKIP"; return 1; }
  assert_has 'SKIP tag.private.free' || return 1
  assert_lacks 'Workshop change note:'
}

# ------------------------------------------------------------------ the texts

t_texts_are_printed_only_when_nothing_failed() {
  run_check
  assert_has 'Workshop change note:' && assert_has 'Discord line:' || return 1
  sed -i 's/0\.1\.2/0.1.1/g' "$T/repo/README.md"
  run_check
  assert_rc 1 || return 1
  assert_lacks 'Workshop change note:' && assert_lacks 'Discord line:'
}

t_change_note_has_the_format_of_the_workshop_script() {
  run_check
  [ "$(line_after 'Workshop change note:')" = 'Build 0.1.2+abc1234, protocol 5711' ] \
    || { echo "    note: $(line_after 'Workshop change note:')"; return 1; }
  grep -qF 'changenote="Build $build_version, protocol $build_protocol"' "$ROOT/tools/workshop-release.sh" \
    || { echo "    tools/workshop-release.sh builds the change note differently"; return 1; }
}

t_discord_line_has_the_time_when_given() {
  run_check --down-from 20:15
  assert_has 'The server is down from 20:15 for about 10 minutes.' || return 1
  assert_has 'Steam updates the mod by itself; restart RimWorld if it is open.' || return 1
  run_check
  assert_has 'goes down shortly' && assert_lacks 'down from'
}

t_down_from_must_be_a_time() {
  run_check --down-from 25:99
  assert_rc 2 || return 1
  run_check --down-from soon
  assert_rc 2
}

t_build_hint_is_printable_ascii_and_short() {
  local hint
  run_check
  [ "$(line_after 'buildHint line:')" = 'buildHint = "Get the mod: https://steamcommunity.com/sharedfiles/filedetails/?id=3845506957"' ] \
    || { echo "    line: $(line_after 'buildHint line:')"; return 1; }
  hint="$(line_after 'buildHint line:' | sed -e 's/^buildHint = "//' -e 's/"$//')"
  [ "$(printf '%s\n' "$hint" | awk '{ print length }')" -le 120 ] || { echo "    hint too long"; return 1; }
  printf '%s\n' "$hint" | grep -Eq '^[ -~]+$' || { echo "    hint is not printable ASCII"; return 1; }
  printf '12ab' > "$T/repo/About/PublishedFileId.txt"
  run_check
  assert_rc 1 && assert_has 'FAIL workshop.item' || return 1
  rm "$T/repo/About/PublishedFileId.txt"
  run_check
  assert_rc 1 && assert_has 'FAIL workshop.item' || return 1
  assert_has 'FAIL workshop.hint'
}

t_a_full_run_without_the_item_file_fails_and_prints_no_texts() {
  rm "$T/repo/About/PublishedFileId.txt"
  run_check
  assert_rc 1 || return 1
  assert_has 'FAIL workshop.item' && assert_has 'About/PublishedFileId.txt' && assert_has 'FAIL workshop.hint' || return 1
  assert_lacks 'Workshop change note:' && assert_lacks 'buildHint line:' && assert_lacks 'Release order:' || return 1
  run_check --ci
  assert_rc 0 && assert_has 'SKIP workshop.item' && assert_has 'SKIP workshop.hint'
}

t_a_full_run_with_a_bad_item_file_fails() {
  local content
  for content in '12ab' '' '12 34' '99999999999999999999'; do
    printf '%s' "$content" > "$T/repo/About/PublishedFileId.txt"
    run_check
    assert_rc 1 && assert_has 'FAIL workshop.item' && assert_has 'FAIL workshop.hint' || { echo "    content '$content'"; return 1; }
    assert_lacks 'Workshop change note:' || return 1
  done
}

t_host_command_names_the_build_id_version_and_protocol() {
  run_check
  [ "$(line_after 'Host command:')" = 'rwmp upgrade abc1234 live --expect-build 0.1.2+abc1234 --expect-protocol 5711' ] \
    || { echo "    line: $(line_after 'Host command:')"; return 1; }
}

# ------------------------------------------------------------------ the release order

t_order_checklist_is_printed_after_the_texts() {
  local i
  run_check
  assert_rc 0 && assert_has 'Release order:' || return 1
  for i in 1 2 3 4 5 6 7 8 9; do
    printf '%s\n' "$OUT" | grep -q "^$i\. " || { echo "    no step $i"; return 1; }
  done
  [ "$(printf '%s\n' "$OUT" | grep -n 'Release order:' | cut -d: -f1)" -gt "$(printf '%s\n' "$OUT" | grep -n 'Host command:' | cut -d: -f1)" ] \
    || { echo "    the order is not after the host command"; return 1; }
  # A failed check prints no order.
  sed -i 's/0\.1\.2/0.1.1/g' "$T/repo/README.md"
  run_check
  assert_lacks 'Release order:'
}

t_order_puts_the_server_before_the_workshop() {
  local hint server upload
  run_check
  hint="$(printf '%s\n' "$OUT" | grep -n '^[0-9]\. .*buildHint' | head -n 1 | cut -d: -f1)"
  server="$(printf '%s\n' "$OUT" | grep -n '^[0-9]\. .*rwmp upgrade abc1234 live' | head -n 1 | cut -d: -f1)"
  upload="$(printf '%s\n' "$OUT" | grep -n '^[0-9]\. .*upload the Workshop item' | head -n 1 | cut -d: -f1)"
  [ -n "$hint" ] && [ -n "$server" ] && [ -n "$upload" ] || { echo "    hint '$hint' server '$server' upload '$upload'"; return 1; }
  [ "$server" -lt "$upload" ] && [ "$hint" -lt "$server" ] || { echo "    hint $hint, server $server, upload $upload"; return 1; }
}

t_order_names_the_build_and_tag_from_the_source() {
  make_repo "$T/r2" 0.3.4 5799 1234abc
  run bash "$SCRIPT" --repo "$T/r2"
  assert_rc 0 || return 1
  assert_has 'lr-v0.3.4' && assert_has '1234abc' && assert_has 'public tag v0.3.4' || return 1
  assert_lacks '0.1.2'
}

t_order_doc_check() {
  run_check
  assert_has 'PASS docs.order' || return 1
  sed -i '/^## Release order$/d' "$T/repo/docs/maintainer-ops.md"
  run_check
  assert_rc 1 && assert_has 'FAIL docs.order' || return 1
  make_repo "$T/repo" 0.1.2 5711 abc1234
  sed -i '/^9\. /d' "$T/repo/docs/maintainer-ops.md"
  run_check
  assert_rc 1 && assert_has 'FAIL docs.order' && assert_has 'lists 8 numbered steps' || return 1
  rm "$T/repo/docs/maintainer-ops.md"
  run_check
  assert_rc 1 && assert_has 'FAIL docs.order' || return 1
  run_check --ci
  assert_rc 0 && assert_has 'SKIP docs.order'
}

t_real_maintainer_doc_has_the_order_section() {
  local doc="$ROOT/docs/maintainer-ops.md"
  [ -f "$doc" ] || return 0
  tr -d '\r' < "$doc" | grep -q '^## Release order$' || { echo "    no '## Release order' heading"; return 1; }
  grep -qF 'rwmp upgrade' "$doc" && grep -qF 'release-check.sh' "$doc" || { echo "    rwmp upgrade or release-check.sh not named"; return 1; }
  [ "$(grep -c 'right after the upload' "$doc" || true)" = 0 ] || { echo "    the old paragraph is still there"; return 1; }
}

# ------------------------------------------------------------------ robustness

t_a_full_run_without_git_fails_and_prints_no_texts() {
  cp -r "$T/repo" "$T/nogit"
  rm -rf "$T/nogit/.git"
  run bash "$SCRIPT" --repo "$T/nogit"
  assert_rc 1 || return 1
  assert_has 'FAIL tag.private.free' && assert_has 'git cannot read' && assert_has 'SKIP tag.public.free' || return 1
  assert_lacks 'Workshop change note:' && assert_lacks 'Discord line:' && assert_lacks 'Release order:' || return 1
  run bash "$SCRIPT" --repo "$T/nogit" --public-remote pubremote
  assert_rc 1 && assert_has 'FAIL tag.public.free' || return 1
  run bash "$SCRIPT" --repo "$T/nogit" --tagged
  assert_rc 1 && assert_has 'FAIL tag.private.exists'
}

t_ci_mode_passes_without_git_and_without_the_maintainer_doc() {
  cp -r "$T/repo" "$T/nogit"
  rm -rf "$T/nogit/.git" "$T/nogit/docs/maintainer-ops.md"
  run bash "$SCRIPT" --repo "$T/nogit" --ci
  assert_rc 0 && assert_has 'SKIP docs.order' && assert_has 'SKIP tag.private.free'
}

t_a_full_run_with_git_working_is_unchanged() {
  run_check
  assert_rc 0 && assert_has 'PASS tag.private.free' && assert_has 'SKIP tag.public.free' && assert_has 'SKIP package.build' || return 1
  assert_has 'Workshop change note:'
}

t_ci_unreleased_heading_may_name_the_source_or_the_next_version() {
  local h
  for h in 0.1.2 0.1.3 0.2.0 1.0.0; do
    sed -i "s/^## v0\.1\.2 .*/## v$h (unreleased)/" "$T/repo/CHANGELOG.md"
    run_check --ci
    assert_rc 0 && assert_has 'SKIP changelog.heading' || { echo "    heading $h"; return 1; }
    make_repo "$T/repo" 0.1.2 5711 abc1234
  done
}

t_ci_unreleased_heading_with_an_older_or_unrelated_version_fails() {
  local h
  for h in 0.1.1 0.0.9 0.1.4 0.2.1 0.3.0 2.0.0 1.0.1; do
    sed -i "s/^## v0\.1\.2 .*/## v$h (unreleased)/" "$T/repo/CHANGELOG.md"
    run_check --ci
    assert_rc 1 && assert_has 'FAIL changelog.heading' || { echo "    heading $h"; return 1; }
    make_repo "$T/repo" 0.1.2 5711 abc1234
  done
  assert_has 'unreleased heading names'
}

t_usage_errors_exit_2() {
  run bash "$SCRIPT" --bogus
  assert_rc 2 || return 1
  run bash "$SCRIPT" --repo
  assert_rc 2 || return 1
  run bash "$SCRIPT" --repo "$T/missing"
  assert_rc 2 || return 1
  run_check --package "$T/missing-package"
  assert_rc 2
}

t_a_missing_file_fails_instead_of_passing() {
  rm "$T/repo/README.md"
  run_check
  assert_rc 1 && assert_has 'FAIL readme.version'
}

t_the_script_holds_no_private_string() {
  local list="$ROOT/tools/public/private-strings.txt" pattern
  [ -f "$list" ] || return 0
  pattern="$(tr -d '\r' < "$list" | grep -vE '^[[:space:]]*(#|$)' | paste -sd'|')"
  [ -n "$pattern" ] || return 0
  ! grep -iEq -- "$pattern" "$SCRIPT" "${BASH_SOURCE[0]}" || { echo "    a private string is in the script or its test"; return 1; }
}

t_the_real_repository_is_consistent_in_ci_mode() {
  run bash "$SCRIPT" --ci
  assert_rc 0
}

t_the_script_is_not_hard_coded() {
  local hits
  hits="$(grep -nE '0\.1\.[0-9]|57[0-9]{2}' "$SCRIPT" | grep -vE '^[0-9]+:[[:space:]]*#' || true)"
  [ -z "$hits" ] || { echo "    $hits"; return 1; }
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

echo "release-check tests: $pass passed, $fail failed."
[ "$fail" -eq 0 ]
