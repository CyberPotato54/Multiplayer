#!/usr/bin/env bash
# Tests that the scripts that package or build the mod refuse to run when the HarnessControl variable is set. MSBuild reads
# an environment variable as a property, so a leftover HarnessControl from a rig control build would put a control into a
# package that goes to the friends. The scripts must stop before they do anything else.
# Run: bash tools/test/control-build-test.sh [name-filter]

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$HERE/../.."
FILTER="${1:-}"
pass=0
fail=0
failed_names=()

setup() { T="$(mktemp -d)"; }
teardown() { rm -rf "$T"; }

# refuses <script> <expected prefix>: runs the script from a folder outside the repository with HarnessControl set.
refuses() {
  (cd "$T" && HarnessControl=recall-direct bash "$1" > "$T/stdout" 2> "$T/stderr")
  RC=$?
  [ "$RC" -eq 1 ] && grep -qF "$2: HarnessControl is set" "$T/stderr" \
    || { echo "    expected exit 1 and '$2: HarnessControl is set', got $RC:"; sed 's/^/    /' "$T/stderr"; return 1; }
  grep -qF "control build" "$T/stderr" || { echo "    the message does not say control build"; return 1; }
}

t_package_mod_refuses_a_control_build() { refuses "$ROOT/tools/package-mod.sh" "package-mod"; }

t_workshop_bundler_refuses_a_control_build() { refuses "$ROOT/workshop_bundler.sh" "workshop_bundler"; }

t_workshop_release_refuses_a_control_build() { refuses "$ROOT/tools/workshop-release.sh" "workshop-release"; }

t_an_empty_harness_control_is_not_a_control_build() {
  # An empty variable sets nothing in MSBuild either: the script goes on to its own checks (here, the usage line).
  (cd "$T" && HarnessControl= bash "$ROOT/tools/package-mod.sh" > "$T/stdout" 2> "$T/stderr")
  ! grep -qF "HarnessControl" "$T/stderr" && grep -qF "usage" "$T/stderr" \
    || { echo "    an empty HarnessControl was refused:"; sed 's/^/    /' "$T/stderr"; return 1; }
}

t_without_the_variable_the_script_reaches_its_own_checks() {
  (cd "$T" && env -u HarnessControl bash "$ROOT/tools/package-mod.sh" > "$T/stdout" 2> "$T/stderr")
  ! grep -qF "HarnessControl" "$T/stderr" && grep -qF "usage" "$T/stderr" \
    || { echo "    the guard fired without the variable:"; sed 's/^/    /' "$T/stderr"; return 1; }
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

echo "control-build tests: $pass passed, $fail failed."
[ "$fail" -eq 0 ]
