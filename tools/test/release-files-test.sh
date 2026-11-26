#!/usr/bin/env bash
# Tests for the files that make a release image: deploy/release-build.txt, Source/Server/Dockerfile,
# Source/Server/docker-compose.yml, the Unraid template and docs/hosting.md. They read the files and run the
# Dockerfile's build id check in sh; they need no Docker.
# Run: bash tools/test/release-files-test.sh [name-filter]

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
FILTER="${1:-}"
DOCKERFILE="$ROOT/Source/Server/Dockerfile"
COMPOSE="$ROOT/Source/Server/docker-compose.yml"
TEMPLATE="$ROOT/deploy/unraid/my-rimworld-mp.xml"
HOSTING="$ROOT/docs/hosting.md"
pass=0
fail=0
failed_names=()

# The file without carriage returns, so a Windows checkout reads the same as a Linux one.
lf() { tr -d '\r' < "$1"; }

version() { lf "$ROOT/Source/Common/Version.cs" | sed -n 's/.*SimpleVersion = "\([^"]*\)".*/\1/p'; }

compose_image() { lf "$COMPOSE" | sed -n 's/^    image: //p'; }

t_release_build_is_one_line_of_seven_lowercase_hex_characters() {
  local f="$ROOT/deploy/release-build.txt"
  [ "$(lf "$f" | wc -l)" = 1 ] || { echo "    $(lf "$f" | wc -l) lines"; return 1; }
  lf "$f" | grep -Eqx '[0-9a-f]{7}' || { echo "    line: $(lf "$f")"; return 1; }
}

# Runs the Dockerfile's case check, the RUN that names [0-9a-f] seven times, with MP_GIT_HASH set to $1.
run_build_id_check() {
  local script
  script="$(lf "$DOCKERFILE" | awk '/^RUN case "\$MP_GIT_HASH"/ { on = 1 } on { print } on && /esac/ { exit }' |
    sed -e 's/^RUN //' -e 's/\\$//')"
  [ -n "$script" ] || { echo "    no build id check in the Dockerfile"; return 2; }
  MP_GIT_HASH="$1" sh -c "$script" > /dev/null 2>&1
}

t_dockerfile_takes_a_build_id_of_seven_lowercase_hex_characters() {
  run_build_id_check 135baeb || { echo "    135baeb refused"; return 1; }
  run_build_id_check c1c1c1c || { echo "    c1c1c1c refused"; return 1; }
}

t_dockerfile_refuses_any_other_build_id() {
  local v
  for v in xyz "" 135BAEB 135baeb4 135bae "135 baeb" 135baeg; do
    run_build_id_check "$v"
    [ $? = 1 ] || { echo "    '$v' was not refused"; return 1; }
  done
}

t_dockerfile_checks_the_build_id_before_it_builds() {
  local check build
  check="$(lf "$DOCKERFILE" | grep -n '^RUN case "\$MP_GIT_HASH"' | cut -d: -f1)"
  build="$(lf "$DOCKERFILE" | grep -n '^RUN dotnet build' | cut -d: -f1)"
  [ -n "$check" ] && [ -n "$build" ] && [ "$check" -lt "$build" ] || { echo "    check $check, build $build"; return 1; }
}

t_dockerfile_strips_setuid_and_setgid_bits_in_the_final_stage() {
  lf "$DOCKERFILE" | awk '/^FROM / { final = ($0 ~ / AS final$/) } final { print }' |
    grep -qxF 'RUN find / -xdev -perm /6000 -type f -exec chmod a-s {} +' ||
    { echo "    the final stage has no setuid and setgid strip"; return 1; }
}

t_compose_pulls_the_release_image_of_this_version() {
  local want="ghcr.io/cyberpotato54/multiplayer:$(version)"
  [ "$(compose_image)" = "$want" ] || { echo "    compose image '$(compose_image)', want '$want'"; return 1; }
}

t_template_uses_the_compose_image() {
  lf "$TEMPLATE" | grep -qF "<Repository>$(compose_image)</Repository>" ||
    { echo "    the template's Repository is not $(compose_image)"; return 1; }
}

t_hosting_guide_pulls_the_compose_image() {
  lf "$HOSTING" | grep -qF "docker pull $(compose_image)" ||
    { echo "    docs/hosting.md has no 'docker pull $(compose_image)'"; return 1; }
}

t_compose_builds_with_the_release_build_id_and_opens_no_bootstrap() {
  lf "$COMPOSE" | grep -qF 'deploy/release-build.txt' || { echo "    compose does not name deploy/release-build.txt"; return 1; }
  lf "$COMPOSE" | grep -q 'git rev-parse' && { echo "    compose still builds with git rev-parse"; return 1; }
  lf "$COMPOSE" | grep -q 'MP_REQUIRE_SETTINGS' && { echo "    compose names MP_REQUIRE_SETTINGS"; return 1; }
  return 0
}

# The top-level keys of a settings file, and the table each key sits in, as `table.key` lines.
settings_keys() {
  lf "$1" | awk '/^\[/ { t = $0; gsub(/[][]/, "", t); next } /^[A-Za-z]/ { split($0, a, " "); print t "." a[1] }' | sort -u
}

t_first_run_settings_keep_accounts_and_the_pin_off() {
  local f="$ROOT/deploy/settings.first-run.toml"
  lf "$f" | grep -qx 'accounts = false' || { echo "    accounts is not false"; return 1; }
  lf "$f" | grep -qx 'pin = "Off"' || { echo "    pin is not Off"; return 1; }
  lf "$f" | grep -qx 'password = "SET_ON_THE_SERVER"' || { echo "    no placeholder password"; return 1; }
}

t_first_run_settings_use_only_keys_of_the_example() {
  local extra
  extra="$(comm -23 <(settings_keys "$ROOT/deploy/settings.first-run.toml") <(settings_keys "$ROOT/deploy/settings.example.toml"))"
  [ -z "$extra" ] || { echo "    keys the example does not have: $extra"; return 1; }
}

t_first_run_settings_keep_the_world_rules_of_the_example() {
  local k
  for k in asyncTime multifaction timeControl; do
    [ "$(lf "$ROOT/deploy/settings.first-run.toml" | grep "^$k ")" = "$(lf "$ROOT/deploy/settings.example.toml" | grep "^$k ")" ] ||
      { echo "    $k differs from the example"; return 1; }
  done
}

for fn in $(declare -F | awk '{print $3}' | grep '^t_'); do
  [ -n "$FILTER" ] && [[ "$fn" != *"$FILTER"* ]] && continue
  if "$fn"; then
    pass=$((pass + 1))
    echo "ok   ${fn#t_}"
  else
    fail=$((fail + 1))
    failed_names+=("${fn#t_}")
    echo "FAIL ${fn#t_}"
  fi
done

echo "release files tests: $pass passed, $fail failed."
[ "$fail" -eq 0 ]
