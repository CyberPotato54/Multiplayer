#!/usr/bin/env bash
# Tests for the settings of tools/harness/build.sh: its generic defaults and the local file tools/harness/local.conf.
# They run `build.sh --show-settings`, which prints the settings and stops before any clone or build. Fake wslpath and
# cmd.exe stand in for WSL's tools, so the tests run on any Linux.
# Run: bash tools/test/harness-local-test.sh [name-filter]

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
FILTER="${1:-}"
BUILD="$ROOT/tools/harness/build.sh"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT
pass=0
fail=0

mkdir -p "$TMP/bin" "$TMP/home"
# wslpath -u X:\a\b prints /mnt/x/a/b.
cat > "$TMP/bin/wslpath" <<'EOF'
#!/usr/bin/env bash
p="${2//\\//}"
d="${p:0:1}"
echo "/mnt/${d,,}${p:2}"
EOF
# cmd.exe /c 'echo %USERPROFILE%' prints FAKE_PROFILE with a carriage return, as Windows does.
cat > "$TMP/bin/cmd.exe" <<'EOF'
#!/usr/bin/env bash
printf '%s\r\n' "${FAKE_PROFILE-C:\\Users\\someone}"
EOF
chmod +x "$TMP/bin/wslpath" "$TMP/bin/cmd.exe"

# build.sh --show-settings with the fakes, an empty home and the local file $TMP/local.conf. Leading VAR=value words set
# variables, and the words after them are options of build.sh.
settings() {
  local vars=()
  while [ $# -gt 0 ] && [[ "$1" == [A-Z_]*=* ]]; do vars+=("$1"); shift; done
  env -u MP_HARNESS_ROOT -u BUILD_THROTTLE_PATTERN -u FAKE_PROFILE HOME="$TMP/home" PATH="$TMP/bin:$PATH" \
    MP_HARNESS_LOCAL="$TMP/local.conf" "${vars[@]}" bash "$BUILD" --show-settings "$@" 2>&1
}

# The output holds every line given.
expect() {
  local out="$1" line
  shift
  for line in "$@"; do
    grep -qxF -- "$line" <<< "$out" || { echo "    missing '$line' in:"; sed 's/^/      /' <<< "$out"; return 1; }
  done
}

t_without_a_local_file_the_defaults_name_no_machine() {
  rm -f "$TMP/local.conf"
  expect "$(settings)" "local=none ($TMP/local.conf)" "root=/mnt/c/Users/someone/rwmp-harness (from profile default)" \
    "clone=$TMP/home/.cache/rwmp-harness/clone (from default)" "dotnet=PATH" "throttle=RimWorldWin64"
}

t_the_local_file_sets_root_clone_dotnet_and_throttle() {
  printf '%s\r\n' '# this PC' '' 'root = X:\h-root' 'clone=~/b/c' 'dotnet=~/sdk' 'throttle=renderjob|RimWorldWin64' \
    'prepatcher=X:\pp' > "$TMP/local.conf"
  expect "$(settings)" "local=$TMP/local.conf" "root=/mnt/x/h-root (from local.conf)" \
    "clone=$TMP/home/b/c (from local.conf)" "dotnet=$TMP/home/sdk" "throttle=renderjob|RimWorldWin64"
}

t_indented_comments_and_blank_lines_are_skipped() {
  printf '%s\n' '  # an indented comment' '   ' $'\t' '	# a tabbed comment' '  root=X:\h-root' > "$TMP/local.conf"
  local out
  out="$(settings)" || { echo "    exit $?: $out"; return 1; }
  grep -q 'unknown key\|not key=value' <<< "$out" && { echo "    $out"; return 1; }
  expect "$out" "root=/mnt/x/h-root (from local.conf)"
}

t_a_value_may_be_quoted() {
  printf '%s\n' 'root="X:\with space"' "clone='~/b c'" "throttle='a|b'" 'dotnet=x"' >"$TMP/local.conf"
  expect "$(settings)" "root=/mnt/x/with space (from local.conf)" "clone=$TMP/home/b c (from local.conf)" \
    "throttle=a|b" 'dotnet=x"'
}

t_a_relative_root_or_clone_is_refused() {
  local out
  printf '%s\n' 'root=h-root' > "$TMP/local.conf"
  out="$(settings)" && { echo "    exit 0: $out"; return 1; }
  grep -qF "the harness root must be an absolute path, got 'h-root' (from local.conf)" <<< "$out" ||
    { echo "    $out"; return 1; }
  out="$(settings --root ../x)" && { echo "    exit 0: $out"; return 1; }
  grep -qF "the harness root must be an absolute path, got '../x' (from --root)" <<< "$out" ||
    { echo "    $out"; return 1; }
  printf '%s\n' 'root=/srv/h-root' 'clone=b/c' > "$TMP/local.conf"
  out="$(settings)" && { echo "    exit 0: $out"; return 1; }
  grep -qF "the clone must be an absolute path, got 'b/c' (from local.conf)" <<< "$out" || { echo "    $out"; return 1; }
}

t_the_local_file_takes_a_wsl_root_as_it_is() {
  printf '%s\n' 'root=/srv/h-root' > "$TMP/local.conf"
  expect "$(settings)" "root=/srv/h-root (from local.conf)"
}

t_option_and_environment_come_before_the_local_file() {
  printf '%s\n' 'root=X:\from-file' 'throttle=fromfile' > "$TMP/local.conf"
  expect "$(settings MP_HARNESS_ROOT='Y:\from-env')" "root=/mnt/y/from-env (from MP_HARNESS_ROOT)" "throttle=fromfile"
  expect "$(settings MP_HARNESS_ROOT='Y:\from-env' --root /srv/from-option)" "root=/srv/from-option (from --root)"
  expect "$(settings BUILD_THROTTLE_PATTERN=fromenv)" "root=/mnt/x/from-file (from local.conf)" "throttle=fromenv"
}

# A real build names the root and the clone before it clones; here the clone fails on a missing repository.
t_a_build_names_root_and_clone_before_the_clone() {
  printf '%s\n' 'root=/srv/h-root' "clone=$TMP/clone" > "$TMP/local.conf"
  local out
  out="$(env -u MP_HARNESS_ROOT HOME="$TMP/home" PATH="$TMP/bin:$PATH" MP_HARNESS_LOCAL="$TMP/local.conf" \
    bash "$BUILD" 0123456789abcdef0123456789abcdef01234567 --repo "$TMP/no-repo" 2>&1)" &&
    { echo "    exit 0: $out"; return 1; }
  [ "$(sed -n 1p <<< "$out")" = "root=/srv/h-root (from local.conf)" ] &&
    [ "$(sed -n 2p <<< "$out")" = "clone=$TMP/clone (from local.conf)" ] || { echo "    $out"; return 1; }
  [ ! -e "$TMP/clone" ] || { echo "    the clone exists"; return 1; }
}

t_an_unknown_key_is_named_and_ignored() {
  printf '%s\n' 'root17=X:\other' 'root=X:\h-root' > "$TMP/local.conf"
  local out
  out="$(settings)" || { echo "    exit $?: $out"; return 1; }
  expect "$out" "build.sh: $TMP/local.conf: unknown key 'root17', ignored" "root=/mnt/x/h-root (from local.conf)"
}

t_a_line_without_equals_fails() {
  printf '%s\n' 'root X:\h-root' > "$TMP/local.conf"
  local out
  out="$(settings)" && { echo "    exit 0: $out"; return 1; }
  grep -qF "is not key=value" <<< "$out" || { echo "    $out"; return 1; }
}

t_without_a_profile_folder_and_a_root_it_fails() {
  rm -f "$TMP/local.conf"
  local out
  out="$(settings FAKE_PROFILE='%USERPROFILE%')" && { echo "    exit 0: $out"; return 1; }
  grep -qF "no harness root: give --root or set root= in $TMP/local.conf" <<< "$out" || { echo "    $out"; return 1; }
}

t_the_sdk_in_the_home_dotnet_folder_is_the_default() {
  rm -f "$TMP/local.conf"
  mkdir -p "$TMP/home/.dotnet"
  printf '#!/bin/sh\n' > "$TMP/home/.dotnet/dotnet"
  chmod +x "$TMP/home/.dotnet/dotnet"
  local out
  out="$(settings)"
  rm -rf "$TMP/home/.dotnet"
  expect "$out" "dotnet=$TMP/home/.dotnet"
}

for fn in $(declare -F | awk '{print $3}' | grep '^t_'); do
  [ -n "$FILTER" ] && [[ "$fn" != *"$FILTER"* ]] && continue
  if "$fn"; then
    pass=$((pass + 1))
    echo "ok   ${fn#t_}"
  else
    fail=$((fail + 1))
    echo "FAIL ${fn#t_}"
  fi
done

echo "harness local settings tests: $pass passed, $fail failed."
[ "$fail" -eq 0 ]
