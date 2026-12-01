#!/usr/bin/env bash
# Headless smoke test for the dedicated server.
#
# Usage: [SMOKE_CHECKS="1 2 3 ... 51 53 54"] tools/server-smoke.sh <directory containing Server.dll>
#
# With no settings.toml the server starts in bootstrap mode and idles until a
# client connects. The checks below prove that it survives without a terminal,
# stays quiet while idle, stops cleanly on SIGTERM and on a "stop" line, keeps
# its data out of the install directory when MP_SERVER_DATA is set, refuses
# to start without settings.toml when MP_REQUIRE_SETTINGS is set, and starts from
# a Saved/ whose world command file is truncated: it sets the file aside as .bad,
# writes back the whole commands, loads the world and keeps running.
#
# Checks 1 to 5 and 7 to 9 run with MP_REQUIRE_SETTINGS unset (env -u), so an ambient value
# cannot change them. Check 6 sets it. Check 7 seeds a Saved/ with a truncated world command file
# and expects the server to set it aside, log it and keep running. Check 8 sends a console command, stops the
# server with SIGTERM and expects the command to be saved to Saved/ and loaded again by the next start. Check 9
# seeds a Saved/ that a join point did not finish writing and expects the server to refuse it and exit with code 1.
# Check 10 runs the server of check 8 again under the hardened container's restrictions, emulated without Docker
# (read-only mounts except the data directory, a noexec /tmp, a non-root user without capabilities, no_new_privs,
# the image's environment); it needs unprivileged user namespaces and util-linux 2.38 or later. Check 11 makes the
# data directory, settings.toml and Saved/ unusable in turn and expects the data directory check to stop the server.
# Checks 10 and 11 must run as a non-root user. CI leaves 10 out, because a job container's seccomp profile refuses
# user namespaces, and runs 11 in a separate step as a non-root user, because root bypasses file modes.
#
# Checks 12 to 19 cover accounts, reload and faction memory. Checks 12 to 14 expect an exit and run the server under
# timeout 30. Checks 14 (third run) and 15 to 19 start a server with p1_start, whose console input is a fifo on fd 9, and
# stop it with p1_stop. Check 17 sends SIGHUP. CI runs them with 1 to 9.
#
# Checks 20 to 29 cover world history: the first start adopts Saved/ (20), a restore.request (21),
# MP_RESTORE handled once (22), a refused request (23), an interrupted join point write finished at start (24), a
# marker that names a missing generation (25), saves and rollback on the console (26), a modpin.bin without
# modpin.build and an unreadable one (27), a lost world while history/ holds a generation (28), and a restore over an
# unfinished Saved/ (29). They wait for F0's line "Event server.started:".
#
# Checks 30 to 32 cover the control channel. Each starts a seeded server, waits for "Control channel listening on" and
# talks to it with the binary's own client mode (--ctl and --health, through the ctl function). Check 31 also refuses a
# socket directory that holds other files, and check 32 starts again after a SIGKILL left the socket file behind.
#
# Check 33 covers status.json: it says running within 10 seconds of the start, holds tick 1234 and mode 644, says stopped
# after SIGTERM, and a second start replaces it.
#
# Checks 34 to 36 cover the shutdown command through the control channel. Check 34 schedules an exit in 3 seconds and
# expects the server to stop by itself with code 0, the join point decision and the command log saved. Check 35 schedules
# an exit in 5 minutes and expects SIGTERM to stop the server within 5 seconds. Check 36 schedules a warn countdown and
# expects the server to keep running after it, to say so in status.json and to stop on SIGTERM.
#
# Check 37 covers the webhook command: with a [webhook] url the server logs the webhook line, `--ctl webhook status` names
# the host, SIGTERM stops it with code 0 and neither the log nor status.json holds the url.
#
# Check 38 starts with an unknown key in [webhook] and expects exit code 1 and a log line that names the table and the
# line but not the key.
#
# Check 39 covers account commands that change nothing and the console's unlock of #server.
#
# Checks 40 to 47 cover lag and offline colonies. Check 40 starts with [lag] and
# [offline] tables and reads the console command lag. Check 41 starts with an unknown key in [lag] and expects exit
# code 1. Check 42 sets holdMaps on a world whose Saved/info.xml has no async time and expects the line that says the
# rules are inactive. Check 43 seeds a map, the async info.xml, Saved/mapowners.toml and the faction memory and expects
# the hold at start. Check 44 assigns a map from the console and reads the file it writes. Check 45 seeds an unparsable
# Saved/mapowners.toml. Check 46 seeds a claim recorded after the loaded tick. Check 47 sends pause from the console on
# a world with async time.
#
# Check 48 starts a seeded server, stops it with SIGTERM and expects one timing line for the stop's command log write and
# no clock stop line, since no player plays.
#
# Check 49 sends `syncstats` to an empty server and expects the monitor line and the end line.
#
# Check 50 makes Saved/world_cmds.dat unwritable (a directory stands in its place) and expects the stop's
# command log save to fail with the log line `Event commandlog.failed:` and the command log error line.
#
# Check 51 runs --server-password on a password from standard input and starts the server with the verifier line, with a
# plain password, and with both keys.
#
# Check 52 (T6a) starts the server on a folder whose line.txt names the other game line and expects exit code 1, the
# refusal line that names that line and the folder unchanged (no probe file either). Without Source/Common/GameLine.cs
# beside this script it is skipped.
#
# Check 53 starts a server on a seeded Saved/ with pin Off and no accounts and expects, in order, the line
# `Event server.started: The server started on build ` and, within 5 seconds, `Event server.ready: Build `, each once.
# It also expects that the bootstrap server of check 1 logged server.started and no server.ready.
#
# Check 54 starts a server with a [webhook] url and expects that `--ctl status` prints the four lines only, that
# `--ctl status full` adds the line that starts with `Build ` and the `Webhook:` line with the host, and that
# `--ctl status --json` prints one line that holds `"build"` and the host and nothing of the url's path.
#
# Check 4 also fails when the install directory holds status.json or run, the files that the control channel and the
# status writer leave when a run uses the install directory as its data directory.

# The function start_server <datadir> starts the server on a data directory and waits for its "Event server.started:"
# line. No check calls it today; it stays for later checks.
#
# SMOKE_PROTOCOL is the protocol number check 30 expects in the build line of the server log. When it is unset the
# check computes it with tools/protocol.sh beside this script (GameLine.ProtocolOffset plus the fork number in
# Source/Common/Version.cs); a run that copies the script elsewhere (tools/server-smoke-nonroot.sh) sets it.
#
# SMOKE_CHECKS is an optional space-separated list of check numbers to assert
# (default: every check, 1 to 54; an unknown token is an error). The server of checks 1
# to 3 is started either way. When check 3 is not selected the server is still
# stopped at the end, without asserting its exit code.
set -euo pipefail

usage='usage: [SMOKE_CHECKS="1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 22 23 24 25 26 27 28 29 30 31 32 33 34 35 36 37 38 39 40 41 42 43 44 45 46 47 48 49 50 51 52 53 54"] server-smoke.sh <directory containing Server.dll>'
dir="${1:?$usage}"
all_checks="1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 22 23 24 25 26 27 28 29 30 31 32 33 34 35 36 37 38 39 40 41 42 43 44 45 46 47 48 49 50 51 52 53 54"
for token in ${SMOKE_CHECKS:-$all_checks}; do
  case " $all_checks " in
    *" $token "*) ;;
    *) echo "unknown check \"$token\" in SMOKE_CHECKS (valid: $all_checks)" >&2; echo "$usage" >&2; exit 2 ;;
  esac
done
checks=" ${SMOKE_CHECKS:-$all_checks} "
dll="$dir/Server.dll"
[ -f "$dll" ] || { echo "FAIL: $dll not found" >&2; exit 2; }

pid=""
tmpdirs=()

# Every command that starts a server clears these ambient variables first, so a runner that sets any of them changes
# no run. A check that needs one sets it after this list, as run_bg's callers and c_start's third word do. Every start
# but check 5's first one sets MP_SERVER_DATA again after the list; that one runs without it on purpose.
clean_env="-u MP_REQUIRE_SETTINGS -u MP_RESTORE -u MP_CTL_SOCKET -u MP_SERVER_DATA"

cleanup() {
  if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
    kill -KILL "$pid" 2>/dev/null || true
    wait "$pid" 2>/dev/null || true
  fi
  if [ "${#tmpdirs[@]}" -gt 0 ]; then
    rm -rf "${tmpdirs[@]}"
  fi
}
trap cleanup EXIT

selected() { [[ "$checks" == *" $1 "* ]]; }
fail() { echo "FAIL (check $1): $2" >&2; exit 1; }
pass() { echo "ok   (check $1): $2"; }

# Sets $tmp to a fresh directory that the exit trap removes. It is not run in
# a command substitution, because that would lose the tmpdirs update.
new_tmp() {
  tmp="$(mktemp -d)"
  tmpdirs+=("$tmp")
  mark_line "$tmp"
}

# A server of the 1.6 line marks a new data directory with line.txt and refuses a folder of the 1.7 line (T6a), so
# every directory a check makes is marked for the line of the build under test, as a server marks a new folder at its
# first start. ServerDataLineTest covers the marker itself. Without Source/Common/GameLine.cs beside this script (a
# copy run elsewhere) nothing is written.
smoke_line="$(sed -n 's/^[[:space:]]*public const string Name = "\([0-9.]*\)";.*/\1/p' "$(dirname "$0")/../Source/Common/GameLine.cs" 2>/dev/null || true)"
mark_line() { [ -z "$smoke_line" ] || printf '%s\n' "$smoke_line" > "$1/line.txt"; }

# CPU time (utime + stime) of a process in clock ticks. The command name in
# /proc/PID/stat can contain spaces, so cut everything up to the last ")".
cpu_ticks() {
  local stat rest
  stat="$(cat "/proc/$1/stat")"
  rest="${stat##*) }"
  # rest starts at field 3 (state); utime is field 14 and stime field 15.
  set -- $rest
  echo $(( ${12} + ${13} ))
}

# Wait up to $2 seconds for process $1 to exit. Returns 0 if it did.
wait_gone() {
  local i
  for ((i = 0; i < $2 * 10; i++)); do
    kill -0 "$1" 2>/dev/null || return 0
    sleep 0.1
  done
  return 1
}

# Makes $1 a data directory with settings.toml (a free loopback port) and a Saved/ holding a one-byte world, the
# world command file given as printf input in $2, and state.bin at tick 1234 (0x04D2, little-endian).
seed_saved() {
  mkdir -p "$1/Saved/maps"
  printf 'gameName = "Smoke"\ndirectAddress = "127.0.0.1:0"\ndirect = true\nlan = false\n' > "$1/settings.toml"
  printf 'w' > "$1/Saved/world.dat"
  printf "$2" > "$1/Saved/world_cmds.dat"
  printf '\322\004\000\000' > "$1/Saved/state.bin"
}

# Writes Saved/info.xml of a world in the directory $1; asyncTime is $2 (true or false).
seed_info() {
  mkdir -p "$1/Saved"
  printf '<ReplayInfo><name>Smoke</name><playerFaction>14</playerFaction><spectatorFaction>15</spectatorFaction><asyncTime>%s</asyncTime><multifaction>true</multifaction></ReplayInfo>' "$2" > "$1/Saved/info.xml"
}

# Writes Saved/maps/0.dat with one byte in the directory $1.
seed_map0() {
  mkdir -p "$1/Saved/maps"
  printf 'm' > "$1/Saved/maps/0.dat"
}

# Writes Saved/mapowners.toml in the directory $1 from the printf text $2.
seed_owners() {
  mkdir -p "$1/Saved"
  printf "$2" > "$1/Saved/mapowners.toml"
}

# Turns the faction memory on for the directory $1 seeded by seed_saved and writes Saved/factions.toml with faction 14
# and its member ben. The key multifaction stays among the flat keys; the identity table follows it.
seed_faction_memory() {
  printf 'multifaction = true\n\n[identity]\nfactions = "Owned"\n' >> "$1/settings.toml"
  printf '[factions.14]\nsince = 0\nmembers = ["ben"]\n\n[homes]\nben = 14\n' > "$1/Saved/factions.toml"
}

# Runs the server binary's client mode for the data directory $1 with the remaining arguments, with MP_CTL_SOCKET
# unset so the default <data>/run/ctl.sock is used. Sets ctl_out (standard output and error) and ctl_code.
ctl() {
  local data=$1; shift
  ctl_code=0
  ctl_out="$(env -u MP_CTL_SOCKET MP_SERVER_DATA="$data" timeout 40 dotnet "$dll" "$@" 2>&1)" || ctl_code=$?
}

# The first four bytes of file $1 as an unsigned little-endian integer.
le_int() { od -An -tu4 -N4 "$1" | tr -d ' '; }

# Wait up to $3 seconds for the fixed string $2 to appear in file $1. Returns 0 if it did.
wait_for_line() {
  local i
  for ((i = 0; i < $3 * 10; i++)); do
    grep -qF -- "$2" "$1" 2>/dev/null && return 0
    sleep 0.1
  done
  return 1
}

# Starts the server in the background on data directory $1 with its output in file $2. Further NAME=value words go
# into its environment. MP_REQUIRE_SETTINGS, MP_RESTORE and MP_CTL_SOCKET are cleared first, so ambient values change nothing.
# Sets $pid.
run_bg() {
  local data=$1 log=$2; shift 2
  env $clean_env "$@" MP_SERVER_DATA="$data" dotnet "$dll" < /dev/null > "$log" 2>&1 &
  pid=$!
}

# Waits up to 30 seconds for F0's line "Event server.started:" in log $2. From then on the server thread runs and
# SIGTERM takes the stop path. Fails check $1 with the log otherwise.
wait_started() {
  wait_for_line "$2" 'Event server.started:' 30 || { cat "$2" >&2; fail "$1" "the server did not start within 30 seconds"; }
}

# Stops the background server with SIGTERM; fails check $1 unless it exits with code 0 within 5 seconds.
stop_bg() {
  local code=0
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail "$1" "the server was still running 5 seconds after SIGTERM"
  wait "$pid" || code=$?
  pid=""
  [ "$code" -eq 0 ] || fail "$1" "the server exited with code $code after SIGTERM (expected 0)"
}

# Starts the server once on data directory $1 (seeded by seed_saved), stops it, and sets $adopted to the id of the
# generation that H9 names. Fails check $2 when that start adopted none.
adopt_once() {
  run_bg "$1" "$1/adopt.log"
  wait_started "$2" "$1/adopt.log"
  stop_bg "$2"
  adopted="$(sed -n 's/.*Kept it as generation \([0-9]\{6,9\}-[0-9]\{8\}T[0-9]\{6\}Z\) (adopted)\..*/\1/p' "$1/adopt.log" | head -n 1)"
  [ -n "$adopted" ] || { cat "$1/adopt.log" >&2; fail "$2" "the first start adopted no generation"; }
}

# Writes the 64 byte marker of G20, word $1 (applying, restoring or applied) and generation id $2, to file $3.
write_marker() { printf '%-9s %-53s\n' "$1" "$2" > "$3"; }   # 9 + 1 + 53 + LF = 64 bytes

# Starts the server on data directory $1 (MP_SERVER_DATA set, MP_REQUIRE_SETTINGS unset, stdin from /dev/null, output
# in $1/server.log), sets pid, and waits up to 30 seconds for the line "Event server.started:". Returns 1 when it does
# not appear. No check calls it today; it stays for later checks.
start_server() {
  env $clean_env MP_SERVER_DATA="$1" dotnet "$dll" < /dev/null > "$1/server.log" 2>&1 &
  pid=$!
  wait_for_line "$1/server.log" "Event server.started:" 30
}

# Starts the server on data directory $1 in the background, standard input on fd 9 (a fifo in $1), log in
# $1/server.log, and sets pid. Checks 12 to 19 send console lines with: echo '<line>' >&9
p1_start() {
  rm -f "$1/in"; mkfifo "$1/in"; exec 9<>"$1/in"
  env $clean_env MP_SERVER_DATA="$1" dotnet "$dll" <&9 > "$1/server.log" 2>&1 &
  pid=$!
}
# Stops that server with SIGTERM (check number $1) and closes fd 9.
p1_stop() {
  kill -TERM "$pid"; wait_gone "$pid" 5 || fail "$1" "the server was still running 5 seconds after SIGTERM"
  wait "$pid" || true; pid=""; exec 9>&-
}

# Check 1: the server starts with no terminal and keeps running.
new_tmp; data="$tmp"; data1="$data"
env $clean_env MP_SERVER_DATA="$data" dotnet "$dll" < /dev/null > "$data/server.log" 2>&1 &
pid=$!
ticks0=0
if kill -0 "$pid" 2>/dev/null; then ticks0="$(cpu_ticks "$pid" 2>/dev/null || echo 0)"; fi
sleep 3
if selected 1; then
  if ! kill -0 "$pid" 2>/dev/null; then
    wait "$pid" 2>/dev/null && code=0 || code=$?
    echo "--- server output ---" >&2
    cat "$data/server.log" >&2 || true
    pid=""
    fail 1 "the server exited within 3 seconds of starting (exit code $code)"
  fi
  pass 1 "the server is still running after 3 seconds"
elif ! kill -0 "$pid" 2>/dev/null; then
  pid=""
  fail 1 "the server exited within 3 seconds of starting (check 1 not selected, later checks need it)"
fi

# Check 2: an idle server uses almost no CPU.
if selected 2; then
  ticks1="$(cpu_ticks "$pid")"
  hz="$(getconf CLK_TCK)"
  used_ms=$(( (ticks1 - ticks0) * 1000 / hz ))
  [ "$used_ms" -lt 1000 ] || fail 2 "the idle server used ${used_ms} ms of CPU in 3 seconds (limit 1000 ms)"
  pass 2 "the idle server used ${used_ms} ms of CPU in 3 seconds"
fi

# Check 3: SIGTERM stops the server cleanly.
if selected 3; then
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail 3 "the server was still running 5 seconds after SIGTERM"
  code=0
  wait "$pid" || code=$?
  pid=""
  [ "$code" -eq 0 ] || fail 3 "the server exited with code $code after SIGTERM (expected 0)"
  pass 3 "SIGTERM stopped the server with exit code 0"
else
  kill -KILL "$pid" 2>/dev/null || true
  wait "$pid" 2>/dev/null || true
  pid=""
fi

# Check 4: the install directory stays clean.
if selected 4; then
  stray="$(find "$dir" -maxdepth 1 \( -name settings.toml -o -name save.zip -o -name Saved -o -name status.json -o -name run \) -print)"
  [ -z "$stray" ] || fail 4 "the install directory holds server data: $stray"
  pass 4 "no settings.toml, save.zip, Saved, status.json or run in $dir"
fi

now_ms() { echo $(( $(date +%s%N) / 1000000 )); }

# Runs its arguments and writes how long they took, in ms, to $timefile. Used as the right-hand side of a pipeline, so
# that only the server process is timed and not the (sleep 2; echo stop) writer on the left, which bash waits for.
timefile=""
timed() {
  local t0 c=0
  t0="$(now_ms)"
  "$@" || c=$?
  echo $(( $(now_ms) - t0 )) > "$timefile"
  return "$c"
}

# Check 5: a "stop" line on standard input stops the server, with and without
# MP_SERVER_DATA. The line is sent after 2 seconds. An exit in under 1.5
# seconds means the server never ran as expected (for example the port was
# taken), even when the exit code is 0.
if selected 5; then
  code=0
  new_tmp; timefile="$tmp/elapsed"
  (sleep 2; echo stop) | timed env $clean_env timeout 15 dotnet "$dll" > /dev/null 2>&1 || code=$?
  elapsed="$(cat "$timefile")"
  [ "$code" -ne 124 ] || fail 5 "the server was still running 15 seconds after the stop line"
  [ "$elapsed" -ge 1500 ] || fail 5 "the server exited after ${elapsed} ms, before the stop line was sent (exit code $code); it never ran, for example because the port was taken"
  [ "$code" -eq 0 ] || fail 5 "the server exited with code $code after the stop line (expected 0)"
  pass 5 "a stop line stopped the server with exit code 0"
  # This run used the install directory as its data directory, so the control channel left run/ there (and the status
  # writer leaves status.json). Remove both so that check 4 of a later run on the same directory passes.
  rm -rf "$dir/run" "$dir/status.json"

  new_tmp; data5="$tmp"
  code=0
  new_tmp; timefile="$tmp/elapsed"
  (sleep 2; echo stop) | timed env $clean_env MP_SERVER_DATA="$data5" timeout 15 dotnet "$dll" > /dev/null 2>&1 || code=$?
  elapsed="$(cat "$timefile")"
  [ "$code" -ne 124 ] || fail 5 "with MP_SERVER_DATA the server was still running 15 seconds after the stop line"
  [ "$elapsed" -ge 1500 ] || fail 5 "with MP_SERVER_DATA the server exited after ${elapsed} ms, before the stop line was sent (exit code $code); it never ran, for example because the port was taken"
  [ "$code" -eq 0 ] || fail 5 "with MP_SERVER_DATA the server exited with code $code after the stop line (expected 0)"
  pass 5 "a stop line stopped the server with MP_SERVER_DATA set"
fi

# Check 6: with MP_REQUIRE_SETTINGS=1 and an empty data directory the server
# refuses to start: it exits within 5 seconds with a non-zero code and its output
# mentions MP_REQUIRE_SETTINGS (the ordinary bootstrap line mentions settings.toml too).
if selected 6; then
  new_tmp; data6="$tmp"
  code=0
  env $clean_env MP_REQUIRE_SETTINGS=1 MP_SERVER_DATA="$data6" timeout 5 dotnet "$dll" < /dev/null > "$data6/server.log" 2>&1 || code=$?
  [ "$code" -ne 124 ] || fail 6 "the server was still running 5 seconds after starting without settings.toml"
  [ "$code" -ne 0 ] || fail 6 "the server exited with code 0 without settings.toml (expected non-zero)"
  grep -q 'MP_REQUIRE_SETTINGS' "$data6/server.log" || { cat "$data6/server.log" >&2; fail 6 "the output does not mention MP_REQUIRE_SETTINGS"; }
  pass 6 "without settings.toml the server exited with code $code and named MP_REQUIRE_SETTINGS"
fi

# Check 7: a truncated world command file is set aside and the server keeps running.
if selected 7; then
  new_tmp; data7="$tmp"
  seed_saved "$data7" '\001\000\000\000'
  cp "$data7/Saved/world_cmds.dat" "$data7/seeded_world_cmds.dat"
  env $clean_env MP_SERVER_DATA="$data7" dotnet "$dll" < /dev/null > "$data7/server.log" 2>&1 &
  pid=$!
  wait_for_line "$data7/server.log" 'Loaded state from Saved/ directory' 30 ||
    { cat "$data7/server.log" >&2; fail 7 "the server did not load the world from Saved/ within 30 seconds"; }
  if ! kill -0 "$pid" 2>/dev/null; then
    cat "$data7/server.log" >&2; pid=""
    fail 7 "the server exited at start with a truncated world_cmds.dat"
  fi
  grep -qF 'Saved/world_cmds.dat is truncated: kept 0 of 1 commands. The original is kept as world_cmds.dat.bad.' \
    "$data7/server.log" || { cat "$data7/server.log" >&2; fail 7 "the log does not report the truncated file"; }
  [ -f "$data7/Saved/world_cmds.dat.bad" ] || fail 7 "world_cmds.dat.bad was not kept"
  cmp -s "$data7/Saved/world_cmds.dat.bad" "$data7/seeded_world_cmds.dat" ||
    fail 7 "world_cmds.dat.bad does not hold the seeded original"
  [ "$(le_int "$data7/Saved/world_cmds.dat")" = "0" ] || fail 7 "the repaired world_cmds.dat does not hold a count of 0"
  ! grep -qF 'Bootstrap mode' "$data7/server.log" || { cat "$data7/server.log" >&2; fail 7 "the server entered bootstrap mode"; }
  # SIGTERM only takes the stop path once the modules have started; before that it ends the process with code 143.
  wait_for_line "$data7/server.log" 'Event server.started:' 30 ||
    { cat "$data7/server.log" >&2; fail 7 "the server did not start within 30 seconds"; }
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail 7 "the server was still running 5 seconds after SIGTERM"
  code=0; wait "$pid" || code=$?; pid=""
  [ "$code" -eq 0 ] || fail 7 "the server exited with code $code after SIGTERM (expected 0)"
  pass 7 "a truncated world_cmds.dat was set aside and the server kept running"
fi

# Check 8: a command sent before SIGTERM is saved and loaded again. The console "pause" command adds one world
# command at the loaded tick 1234; with no player the clock does not move. The commands go in through a fifo, after
# the log shows that the world loaded, so the check waits on the log and not on a fixed delay.
if selected 8; then
  new_tmp; data8="$tmp"
  seed_saved "$data8" '\000\000\000\000'
  mkfifo "$data8/in"
  exec 7<>"$data8/in"
  env $clean_env MP_SERVER_DATA="$data8" dotnet "$dll" <&7 > "$data8/run1.log" 2>&1 &
  pid=$!
  wait_for_line "$data8/run1.log" 'Loaded the command log from Saved/: 0 world and 0 map commands.' 30 \
    || { cat "$data8/run1.log" >&2; fail 8 "the server with a seeded Saved/ did not load it within 30 seconds"; }
  echo pause >&7
  wait_for_line "$data8/run1.log" 'Speed set to Paused.' 10 \
    || { cat "$data8/run1.log" >&2; fail 8 "the pause command was not executed within 10 seconds"; }
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail 8 "the server was still running 5 seconds after SIGTERM"
  code=0; wait "$pid" || code=$?; pid=""
  [ "$code" -eq 0 ] || fail 8 "the server exited with code $code after SIGTERM (expected 0)"
  grep -qF 'Saved the command log (stop) at tick 1234.' "$data8/run1.log" \
    || { cat "$data8/run1.log" >&2; fail 8 "the log has no save on stop"; }
  [ "$(le_int "$data8/Saved/world_cmds.dat")" = 1 ] || fail 8 "world_cmds.dat does not hold the command sent before SIGTERM"
  [ "$(le_int "$data8/Saved/state.bin")" = 1234 ] || fail 8 "state.bin does not hold tick 1234"

  env $clean_env MP_SERVER_DATA="$data8" dotnet "$dll" < /dev/null > "$data8/run2.log" 2>&1 &
  pid=$!
  wait_for_line "$data8/run2.log" 'Loaded the command log from Saved/' 30 \
    || { cat "$data8/run2.log" >&2; fail 8 "the restarted server did not load the command log within 30 seconds"; }
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail 8 "the restarted server was still running 5 seconds after SIGTERM"
  wait "$pid" || true; pid=""
  grep -qF 'Loaded the command log from Saved/: 1 world and 0 map commands.' "$data8/run2.log" \
    || { cat "$data8/run2.log" >&2; fail 8 "the restart did not load the saved command"; }
  exec 7>&-
  pass 8 "a command sent before SIGTERM was saved and loaded again at tick 1234"
fi

# Check 9: a Saved/ that a join point did not finish writing is refused. The server exits within 30 seconds with code 1,
# names the marker, does not load the world and leaves the marker in place.
if selected 9; then
  new_tmp; data9="$tmp"
  seed_saved "$data9" '\000\000\000\000'
  printf '\322\004\000\000' > "$data9/Saved/joinpoint.incomplete"
  code=0
  env $clean_env MP_SERVER_DATA="$data9" timeout 30 dotnet "$dll" < /dev/null > "$data9/server.log" 2>&1 || code=$?
  [ "$code" -ne 124 ] || fail 9 "the server was still running 30 seconds after starting with an incomplete join point"
  [ "$code" -eq 1 ] || { cat "$data9/server.log" >&2; fail 9 "the server exited with code $code (expected 1)"; }
  grep -qF 'Saved/joinpoint.incomplete exists: a join point was not completely written' "$data9/server.log" ||
    { cat "$data9/server.log" >&2; fail 9 "the log does not name the incomplete join point"; }
  ! grep -qF 'Loaded state from Saved/ directory' "$data9/server.log" ||
    { cat "$data9/server.log" >&2; fail 9 "the server loaded the world"; }
  [ -f "$data9/Saved/joinpoint.incomplete" ] || fail 9 "the marker was removed"
  pass 9 "a Saved/ with an incomplete join point was refused with exit code 1"
fi

# Runs its arguments in a sandbox that stands in for the hardened container without Docker. $1 is the data directory,
# $2 is rw or ro (the data directory's mount), $3 is the directory mounted on /tmp, the rest is the command. In a user
# and mount namespace every mount is remounted read-only (the install directory and $HOME included), then the data
# directory is bound over itself (writable for rw) and the /tmp directory is bound on /tmp with noexec, nosuid and
# nodev. A nested user namespace then maps the caller's uid and gid back, so the command runs as that non-root user
# with no capabilities, and setpriv sets no_new_privs. Every step execs, the first one included, so the command keeps
# the pid of the shell that calls sandboxed. Call it only in a subshell: in the background, in a command substitution
# or in parentheses.
sandbox_stage1='
set -e
data=$1 mode=$2 tmpsrc=$3 uid=$4 gid=$5; shift 5
while read -r _ _ _ _ mp _; do
  case $mp in /proc|/proc/*|/sys|/sys/*|/dev|/dev/pts|/dev/mqueue) continue ;; esac
  mount -o remount,bind,ro "$mp" 2>/dev/null || true
done < /proc/self/mountinfo
mount --bind "$data" "$data"
[ "$mode" = ro ] || mount -o remount,bind,rw "$data"
mount --bind "$tmpsrc" /tmp
mount -o remount,bind,rw,noexec,nosuid,nodev /tmp
exec unshare --user --map-user="$uid" --map-group="$gid" -- setpriv --no-new-privs -- "$@"
'
sandboxed() {
  local data=$1 mode=$2 tmpsrc=$3; shift 3
  exec unshare --user --map-root-user --mount --propagation private -- \
    bash -c "$sandbox_stage1" sandbox "$data" "$mode" "$tmpsrc" "$(id -u)" "$(id -g)" "$@"
}

# Inside the sandbox: reports every way in which it differs from the hardened container. $1 is the install directory,
# $2 the data directory. Exits 0 when there is nothing to report.
sandbox_probe='
bad=0
report() { echo "$1"; bad=1; }
if touch "$1/.mp-smoke-probe" 2>/dev/null; then rm -f "$1/.mp-smoke-probe"; report "the install directory is writable"; fi
if touch "$HOME/.mp-smoke-probe" 2>/dev/null; then rm -f "$HOME/.mp-smoke-probe"; report "HOME is writable"; fi
if touch "$2/.mp-smoke-probe" 2>/dev/null; then rm -f "$2/.mp-smoke-probe"; else report "the data directory is not writable"; fi
if cp /bin/true /tmp/.mp-smoke-probe 2>/dev/null; then
  if /tmp/.mp-smoke-probe 2>/dev/null; then report "/tmp allows exec"; fi
  rm -f /tmp/.mp-smoke-probe
else
  report "/tmp is not writable"
fi
[ "$(id -u)" != 0 ] || report "the user is root"
grep -Eq "^CapEff:[[:space:]]*0+$" /proc/self/status || report "the process has capabilities"
grep -Eq "^NoNewPrivs:[[:space:]]*1$" /proc/self/status || report "no_new_privs is not set"
exit $bad
'

# Check 10: the server runs under the hardened container's restrictions, emulated by sandboxed above, with the
# environment the image sets (MP_REQUIRE_SETTINGS=1, DOTNET_EnableDiagnostics=0, HOME=/nonexistent). It loads a seeded Saved/, saves a
# console command on SIGTERM and loads it again in a second run, all in the data directory, and the control socket is the
# only thing in /tmp: while the server runs /tmp holds rimworld-mp (mode 700) with ctl.sock (mode 600), and after the
# stop an empty rimworld-mp. A data directory mounted read-only stops the server at start with the data directory check's line. The data
# directories live in /dev/shm, because the sandbox covers /tmp.
if selected 10; then
  [ "$(id -u)" != 0 ] || fail 10 "run the smoke test as a non-root user; root bypasses the permissions this check relies on"
  unshare --user --map-root-user --mount true 2>/dev/null ||
    fail 10 "unprivileged user namespaces are not available (unshare --user failed); leave 10 out of SMOKE_CHECKS here"
  # The image's environment, and the HOME Docker sets from the image's passwd entry for the server's user.
  hardened_env=(env -u MP_RESTORE MP_REQUIRE_SETTINGS=1 DOTNET_EnableDiagnostics=0 HOME=/nonexistent MP_CTL_SOCKET=/tmp/rimworld-mp/ctl.sock)

  data10="$(mktemp -d -p /dev/shm)"; tmpdirs+=("$data10"); mark_line "$data10"
  tmp10="$(mktemp -d -p /dev/shm)"; tmpdirs+=("$tmp10")
  logs10="$(mktemp -d -p /dev/shm)"; tmpdirs+=("$logs10")
  seed_saved "$data10" '\000\000\000\000'
  probe_out="$(sandboxed "$data10" rw "$tmp10" bash -c "$sandbox_probe" probe "$dir" "$data10" 2>&1)" ||
    fail 10 "the sandbox differs from the hardened container: $(echo $probe_out)"

  mkfifo "$logs10/in"
  exec 8<>"$logs10/in"
  sandboxed "$data10" rw "$tmp10" "${hardened_env[@]}" MP_SERVER_DATA="$data10" dotnet "$dll" <&8 > "$logs10/run1.log" 2>&1 &
  pid=$!
  wait_for_line "$logs10/run1.log" 'Loaded the command log from Saved/: 0 world and 0 map commands.' 30 \
    || { cat "$logs10/run1.log" >&2; fail 10 "the sandboxed server did not load the seeded Saved/ within 30 seconds"; }
  echo pause >&8
  wait_for_line "$logs10/run1.log" 'Speed set to Paused.' 10 \
    || { cat "$logs10/run1.log" >&2; fail 10 "the sandboxed server did not run the pause command within 10 seconds"; }
  # Looked at while the server runs. The listener binds on its own thread, so the first line waits for L301;
  # "Speed set to Paused." can come before it.
  wait_for_line "$logs10/run1.log" 'Control channel listening on /tmp/rimworld-mp/ctl.sock.' 30 \
    || { cat "$logs10/run1.log" >&2; fail 10 "the sandboxed server did not open the control channel within 30 seconds"; }
  [ "$(ls -A "$tmp10")" = rimworld-mp ] || fail 10 "the sandboxed /tmp holds more than rimworld-mp: $(ls -A "$tmp10" | tr '\n' ' ')"
  [ "$(ls -A "$tmp10/rimworld-mp")" = ctl.sock ] || fail 10 "the socket directory holds more than ctl.sock"
  [ "$(stat -c %a "$tmp10/rimworld-mp")" = 700 ] || fail 10 "the socket directory is not mode 700"
  [ "$(stat -c %a "$tmp10/rimworld-mp/ctl.sock")" = 600 ] || fail 10 "the socket is not mode 600"
  env MP_CTL_SOCKET="$tmp10/rimworld-mp/ctl.sock" dotnet "$dll" --health > /dev/null 2>&1 || fail 10 "--health failed against the sandboxed server"
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail 10 "the sandboxed server was still running 5 seconds after SIGTERM"
  code=0; wait "$pid" || code=$?; pid=""
  exec 8>&-
  [ "$code" -eq 0 ] || { cat "$logs10/run1.log" >&2; fail 10 "the sandboxed server exited with code $code after SIGTERM (expected 0)"; }
  grep -qF 'Saved the command log (stop) at tick 1234.' "$logs10/run1.log" \
    || { cat "$logs10/run1.log" >&2; fail 10 "the sandboxed server did not save the command log on stop"; }
  [ "$(le_int "$data10/Saved/world_cmds.dat")" = 1 ] || fail 10 "world_cmds.dat does not hold the command sent before SIGTERM"

  sandboxed "$data10" rw "$tmp10" "${hardened_env[@]}" MP_SERVER_DATA="$data10" dotnet "$dll" < /dev/null > "$logs10/run2.log" 2>&1 &
  pid=$!
  wait_for_line "$logs10/run2.log" 'Loaded the command log from Saved/' 30 \
    || { cat "$logs10/run2.log" >&2; fail 10 "the restarted sandboxed server did not load the command log within 30 seconds"; }
  kill -TERM "$pid"
  wait_gone "$pid" 5 || fail 10 "the restarted sandboxed server was still running 5 seconds after SIGTERM"
  wait "$pid" || true; pid=""
  grep -qF 'Loaded the command log from Saved/: 1 world and 0 map commands.' "$logs10/run2.log" \
    || { cat "$logs10/run2.log" >&2; fail 10 "the restarted sandboxed server did not load the saved command"; }
  [ "$(ls -A "$tmp10")" = rimworld-mp ] && [ -z "$(ls -A "$tmp10/rimworld-mp")" ] ||
    fail 10 "the sandboxed /tmp holds more than an empty rimworld-mp after the stop: $(ls -A "$tmp10" | tr '\n' ' ')"

  code=0
  (sandboxed "$data10" ro "$tmp10" "${hardened_env[@]}" MP_SERVER_DATA="$data10" timeout 5 dotnet "$dll") < /dev/null > "$logs10/run3.log" 2>&1 || code=$?
  [ "$code" -eq 1 ] || { cat "$logs10/run3.log" >&2; fail 10 "with a read-only data directory the server exited with code $code (expected 1)"; }
  # The ownership and mount advice after the reason shows that the runtime reported EROFS as the errno the check
  # looks for.
  grep -qF "Data directory check failed: cannot write in $data10 (Read-only file system). The server runs as uid $(id -u), gid $(id -g). That user must own" "$logs10/run3.log" \
    || { cat "$logs10/run3.log" >&2; fail 10 "with a read-only data directory the log does not carry the data directory check's line"; }
  pass 10 "the server ran, saved and reloaded under the hardened restrictions with the control socket as the only thing in /tmp, and refused a read-only data directory"
fi

# Check 11: the data directory check stops the server at start, with exit code 1 and one line naming the path, when the
# data directory is not writable, settings.toml cannot be read, or Saved/ is not writable. File modes stand in for
# files owned by another user, so the check needs a user that does not bypass permissions.
if selected 11; then
  [ "$(id -u)" != 0 ] || fail 11 "run the smoke test as a non-root user; root bypasses the permissions this check relies on"
  for case11 in data settings saved; do
    new_tmp; data11="$tmp"
    seed_saved "$data11" '\000\000\000\000'
    case $case11 in
      data) target="$data11"; chmod 555 "$target"; expected="cannot write in $target (Permission denied)." ;;
      settings) target="$data11/settings.toml"; chmod 000 "$target"; expected="cannot read $target (Permission denied)." ;;
      saved) target="$data11/Saved"; chmod 555 "$target"; expected="cannot write in $target (Permission denied)." ;;
    esac
    new_tmp; log11="$tmp/server.log"
    code=0
    env $clean_env MP_SERVER_DATA="$data11" timeout 5 dotnet "$dll" < /dev/null > "$log11" 2>&1 || code=$?
    chmod u+rwx "$data11" "$data11/Saved"; chmod u+rw "$data11/settings.toml"
    [ "$code" -eq 1 ] || { cat "$log11" >&2; fail 11 "with an unusable $case11 the server exited with code $code (expected 1)"; }
    grep -qF "Data directory check failed: $expected" "$log11" \
      || { cat "$log11" >&2; fail 11 "with an unusable $case11 the log does not say: $expected"; }
  done
  pass 11 "an unwritable data directory, an unreadable settings.toml and an unwritable Saved/ each stopped the server with exit code 1 and one line"
fi

# Runs the server on data directory $1 to its exit under timeout 30 and sets code. The log is $1/server.log.
p1_run_exit() {
  code=0
  env $clean_env MP_SERVER_DATA="$1" timeout 30 dotnet "$dll" < /dev/null > "$1/server.log" 2>&1 || code=$?
}
# Fails check $1 with the log of data directory $2 and the message $3.
p1_bad() {
  cat "$2/server.log" >&2 || true
  if [ -n "$pid" ]; then kill -KILL "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; pid=""; fi
  fail "$1" "$3"
}
# Waits up to 10 seconds for the line $3 in the log of data directory $2, or fails check $1.
p1_expect() { wait_for_line "$2/server.log" "$3" 10 || p1_bad "$1" "$2" "the log has no line: $3"; }
# Sends console line $3 to the server on fd 9 and waits for the reply $4 (check $1, data directory $2).
p1_say() { echo "$3" >&9; p1_expect "$1" "$2" "$4"; }
# A well-formed password hash for the player entries of checks 14, 17 and 19.
p1_hash='pbkdf2-sha256$50000$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA='

# Check 12: an unknown key in players.toml stops the start with exit code 1, names the line, and the password that
# stood on that line does not reach the log.
if selected 12; then
  new_tmp; d12="$tmp"
  seed_saved "$d12" '\000\000\000\000'
  printf '\n[identity]\naccounts = true\n' >> "$d12/settings.toml"
  printf 'version = 1\n\n[players.dylan]\nname = "Dylan"\npassword = "smoke-secret-12345"\n' > "$d12/players.toml"
  p1_run_exit "$d12"
  [ "$code" -ne 124 ] || fail 12 "the server was still running 30 seconds after starting with a bad players.toml"
  [ "$code" -eq 1 ] || p1_bad 12 "$d12" "the server exited with code $code (expected 1)"
  grep -qF 'players.toml is invalid: players.toml, line 5, players.dylan: unknown key.' "$d12/server.log" ||
    p1_bad 12 "$d12" "the log does not name line 5 of players.toml"
  ! grep -qF 'smoke-secret-12345' "$d12/server.log" || p1_bad 12 "$d12" "the log holds the password"
  pass 12 "a players.toml with an unknown key stopped the server with exit code 1 and the password stayed out of the log"
fi

# Check 13: an admin without a login stops the start with exit code 1.
if selected 13; then
  new_tmp; d13="$tmp"
  seed_saved "$d13" '\000\000\000\000'
  printf '\n[identity]\naccounts = true\n' >> "$d13/settings.toml"
  printf '[players.bob]\nname = "Bob"\nadmin = true\n' > "$d13/players.toml"
  p1_run_exit "$d13"
  [ "$code" -ne 124 ] || fail 13 "the server was still running 30 seconds after starting with a bad players.toml"
  [ "$code" -eq 1 ] || p1_bad 13 "$d13" "the server exited with code $code (expected 1)"
  grep -qF 'players.toml is invalid: players.toml, players.bob.admin: admin without a login.' "$d13/server.log" ||
    p1_bad 13 "$d13" "the log does not name the admin without a login"
  pass 13 "an admin without a login stopped the server with exit code 1"
fi

# Check 14: a bad identity table stops the start; stored passwords with accounts off are an error line and the server
# runs. Three runs: an unknown key, a missing table, and accounts off.
if selected 14; then
  new_tmp; d14="$tmp"
  seed_saved "$d14" '\000\000\000\000'
  printf '\n[identity]\ncolour = 1\n' >> "$d14/settings.toml"
  p1_run_exit "$d14"
  [ "$code" -ne 124 ] || fail 14 "the server was still running 30 seconds after starting with an unknown identity key"
  [ "$code" -eq 1 ] || p1_bad 14 "$d14" "run 1: the server exited with code $code (expected 1)"
  grep -qF 'identity: unknown key' "$d14/server.log" || p1_bad 14 "$d14" "run 1: the log has no identity: unknown key line"

  seed_saved "$d14" '\000\000\000\000'
  printf 'version = 1\n\n[players.dylan]\nname = "Dylan"\nhash = "%s"\n' "$p1_hash" > "$d14/players.toml"
  p1_run_exit "$d14"
  [ "$code" -ne 124 ] || fail 14 "the server was still running 30 seconds after starting with players.toml and no identity table"
  [ "$code" -eq 1 ] || p1_bad 14 "$d14" "run 2: the server exited with code $code (expected 1)"
  grep -qF 'settings.toml, identity: missing table' "$d14/server.log" ||
    p1_bad 14 "$d14" "run 2: the log does not say that the identity table is missing"

  seed_saved "$d14" '\000\000\000\000'
  printf '\n[identity]\naccounts = false\n' >> "$d14/settings.toml"
  p1_start "$d14"
  p1_expect 14 "$d14" 'Accounts are off, but players.toml holds 1 passwords. Every name is open to anyone with the server password.'
  kill -0 "$pid" 2>/dev/null || p1_bad 14 "$d14" "run 3: the server exited"
  p1_stop 14
  pass 14 "a bad identity table stopped the server twice, and accounts off with stored passwords ran with an error line"
fi

# Check 15: the account commands from the console, and the file they write.
if selected 15; then
  new_tmp; d15="$tmp"
  seed_saved "$d15" '\000\000\000\000'
  printf '\n[identity]\naccounts = true\n' >> "$d15/settings.toml"
  p1_start "$d15"
  p1_expect 15 "$d15" 'Event server.started:'
  p1_say 15 "$d15" 'player add Bob' 'Added Bob. Bob joins with the server password and chooses a personal password in the join window.'
  p1_say 15 "$d15" 'player list' 'Accounts (1 of 32):'
  p1_expect 15 "$d15" '- Bob: no password yet'
  p1_say 15 "$d15" 'ban Bob test' 'Banned Bob.'
  p1_say 15 "$d15" 'unban Bob' 'Unbanned Bob.'
  p1_say 15 "$d15" 'admin add Bob' 'Bob has no password yet. Grant admin after the first join.'
  p1_say 15 "$d15" 'player unlock Bob' 'Unlocked Bob.'
  p1_expect 15 "$d15" 'Account added: Bob, by console.'
  p1_stop 15
  { grep -qF '[players.bob]' "$d15/players.toml" && grep -qF 'name = "Bob"' "$d15/players.toml"; } ||
    p1_bad 15 "$d15" "players.toml does not hold Bob's entry"
  pass 15 "the account commands answered as specified and wrote players.toml"
fi

# Check 16: the reload command applies a good file, refuses a bad one without leaking the password, and reports a key
# that needs a restart. settings.toml is written whole, so the password stays on line 7.
# Arguments: data directory, directAddress, maxPlayers, the password line, the join message.
p1_settings16() {
  printf 'gameName = "Smoke"\ndirectAddress = "%s"\ndirect = true\nlan = false\nmaxPlayers = %s\nhasPassword = true\n%s\n\n[join]\nmessage = ["%s"]\n' \
    "$2" "$3" "$4" "$5" > "$1/settings.toml"
}
if selected 16; then
  new_tmp; d16="$tmp"
  seed_saved "$d16" '\000\000\000\000'
  p1_settings16 "$d16" '127.0.0.1:0' 8 'password = "smoke-reload-secret"' one
  p1_start "$d16"
  p1_expect 16 "$d16" 'Event server.started:'
  p1_settings16 "$d16" '127.0.0.1:0' 4 'password = "smoke-reload-secret"' two
  p1_say 16 "$d16" 'reload' 'Reload by console: settings.toml and players.toml applied, 0 accounts.'
  p1_settings16 "$d16" '127.0.0.1:0' 4 'password = "smoke-reload-secret' two
  p1_say 16 "$d16" 'reload' 'Reload by console failed: settings.toml, line '
  p1_expect 16 "$d16" 'Nothing was changed.'
  ! grep -qF 'smoke-reload-secret' "$d16/server.log" || p1_bad 16 "$d16" "the log holds the password"
  p1_settings16 "$d16" '127.0.0.1:1' 4 'password = "smoke-reload-secret"' two
  p1_say 16 "$d16" 'reload' 'Reload: directAddress changed in settings.toml and needs a restart.'
  ! grep -qF 'smoke-reload-secret' "$d16/server.log" || p1_bad 16 "$d16" "the log holds the password"
  p1_stop 16
  pass 16 "reload applied a good file, refused a bad one and named the key that needs a restart"
fi

# Check 17: SIGHUP reloads settings.toml and players.toml and the server keeps running.
if selected 17; then
  new_tmp; d17="$tmp"
  seed_saved "$d17" '\000\000\000\000'
  printf '\n[identity]\naccounts = true\n' >> "$d17/settings.toml"
  printf 'version = 1\n\n[players.dylan]\nname = "Dylan"\nhash = "%s"\n' "$p1_hash" > "$d17/players.toml"
  p1_start "$d17"
  p1_expect 17 "$d17" 'Event server.started:'
  printf '\n[players.bob]\nname = "Bob"\n' >> "$d17/players.toml"
  kill -HUP "$pid"
  p1_expect 17 "$d17" 'Reload by signal: settings.toml and players.toml applied, 2 accounts.'
  sleep 2
  kill -0 "$pid" 2>/dev/null || p1_bad 17 "$d17" "the server exited after SIGHUP"
  p1_stop 17
  pass 17 "SIGHUP reloaded the files and the server kept running"
fi

# Check 18: owned faction memory keeps the colony recorded before the loaded tick, drops one recorded after it, and
# writes the file again on stop.
if selected 18; then
  new_tmp; d18="$tmp"
  seed_saved "$d18" '\000\000\000\000'
  printf 'multifaction = true\n\n[identity]\nfactions = "Owned"\n' >> "$d18/settings.toml"
  printf '[factions.12]\nsince = 0\nmembers = ["dylan"]\n\n[factions.31]\nsince = 2000\nmembers = ["alice"]\n\n[homes]\ndylan = 12\nalice = 31\n' > "$d18/Saved/factions.toml"
  p1_start "$d18"
  p1_expect 18 "$d18" 'Faction memory: dropped faction 31, recorded at tick 2000, after the loaded tick 1234.'
  p1_expect 18 "$d18" 'Faction memory: Owned, 1 colonies, 1 players.'
  p1_stop 18
  [ -f "$d18/Saved/factions.toml" ] || p1_bad 18 "$d18" "Saved/factions.toml does not exist after the stop"
  ! grep -qF '[factions.31]' "$d18/Saved/factions.toml" || p1_bad 18 "$d18" "Saved/factions.toml still holds faction 31"
  pass 18 "faction memory dropped the colony recorded after the loaded tick and rewrote its file"
fi

# Check 19: more accounts than maxAccounts is an error line at start; the server runs and refuses to add.
if selected 19; then
  new_tmp; d19="$tmp"
  seed_saved "$d19" '\000\000\000\000'
  printf '\n[identity]\naccounts = true\nmaxAccounts = 1\n' >> "$d19/settings.toml"
  printf 'version = 1\n\n[players.dylan]\nname = "Dylan"\nhash = "%s"\n\n[players.alice]\nname = "Alice"\nhash = "%s"\n' "$p1_hash" "$p1_hash" > "$d19/players.toml"
  p1_start "$d19"
  p1_expect 19 "$d19" 'players.toml holds 2 accounts and maxAccounts is 1. No account can be added until the count is below the limit.'
  p1_expect 19 "$d19" 'Event server.started:'
  p1_say 19 "$d19" 'player add Bob' 'No free account (1).'
  kill -0 "$pid" 2>/dev/null || p1_bad 19 "$d19" "the server exited"
  p1_stop 19
  pass 19 "a players.toml over maxAccounts logged an error, refused an add and the server kept running"
fi

# Check 20: the first start adopts a seeded Saved/ and removes unfinished directories in history/ and desyncs/.
if selected 20; then
  new_tmp; d20="$tmp"
  seed_saved "$d20" '\000\000\000\000'
  mkdir -p "$d20/history/x.tmp" "$d20/desyncs/y.tmp"
  run_bg "$d20" "$d20/server.log"; wait_started 20 "$d20/server.log"; stop_bg 20
  grep -qF 'History: Saved/ matches no stored generation. Kept it as generation ' "$d20/server.log" \
    || { cat "$d20/server.log" >&2; fail 20 "no adopted generation (H9)"; }
  grep -qF 'History: holds 1 generations, ' "$d20/server.log" || { cat "$d20/server.log" >&2; fail 20 "no H3 line"; }
  [ "$(ls "$d20/history" | grep -cE '^[0-9]{6,9}-[0-9]{8}T[0-9]{6}Z$')" = 1 ] \
    || fail 20 "history/ does not hold exactly one generation"
  [ ! -e "$d20/history/x.tmp" ] && [ ! -e "$d20/desyncs/y.tmp" ] || fail 20 "an unfinished directory is still there"
  pass 20 "a seeded Saved/ was adopted and the unfinished directories were removed"
fi

# Check 21: a restore.request is applied at the next start, after the state it replaces is kept as a restore point.
if selected 21; then
  new_tmp; d21="$tmp"
  seed_saved "$d21" '\000\000\000\000'
  adopt_once "$d21" 21
  printf 'x' > "$d21/Saved/world.dat"
  printf 'id = "%s"\n' "$adopted" > "$d21/restore.request"
  run_bg "$d21" "$d21/server.log"; wait_started 21 "$d21/server.log"; stop_bg 21
  cmp -s "$d21/Saved/world.dat" "$d21/history/$adopted/world.dat" || fail 21 "Saved/world.dat is not the generation's"
  [ ! -e "$d21/restore.request" ] || fail 21 "restore.request is still there"
  grep -qF 'Rollback: kept the replaced state as generation ' "$d21/server.log" \
    || { cat "$d21/server.log" >&2; fail 21 "no H11 line"; }
  grep -qE "Rollback: applied generation $adopted\. The world is at tick 1234, [0-9]+ game days [0-9]+ hours before the state it replaced\.\$" "$d21/server.log" \
    || { cat "$d21/server.log" >&2; fail 21 "no H12 line"; }
  [ "$(grep -l 'kind = "prerestore"' "$d21"/history/*/generation.toml | wc -l)" -eq 1 ] \
    || fail 21 "history/ does not hold exactly one prerestore generation"
  pass 21 "a restore.request was applied and the replaced state was kept as a restore point"
fi

# Check 22: MP_RESTORE is applied once; the next start with the same value says it was handled and changes nothing.
if selected 22; then
  new_tmp; d22="$tmp"
  seed_saved "$d22" '\000\000\000\000'
  adopt_once "$d22" 22
  [ "${adopted%%-*}" = 000001 ] || fail 22 "the adopted generation is $adopted, not number 1"
  printf 'x' > "$d22/Saved/world.dat"
  run_bg "$d22" "$d22/run1.log" MP_RESTORE=1; wait_started 22 "$d22/run1.log"; stop_bg 22
  grep -qF "Rollback: applied generation $adopted." "$d22/run1.log" \
    || { cat "$d22/run1.log" >&2; fail 22 "the first start did not apply MP_RESTORE=1"; }
  printf 'x' > "$d22/Saved/world.dat"
  run_bg "$d22" "$d22/run2.log" MP_RESTORE=1; wait_started 22 "$d22/run2.log"; stop_bg 22
  grep -qF 'Rollback: MP_RESTORE=1 was already handled. Remove the variable.' "$d22/run2.log" \
    || { cat "$d22/run2.log" >&2; fail 22 "the second start did not say that MP_RESTORE=1 was handled"; }
  ! grep -qF 'Rollback: applied generation' "$d22/run2.log" || fail 22 "the second start applied a generation again"
  [ "$(cat "$d22/Saved/world.dat")" = x ] || fail 22 "the second start changed Saved/world.dat"
  pass 22 "MP_RESTORE=1 was applied once and then reported as handled"
fi

# Check 23: a request whose id is no generation id is kept as restore.request.bad; the world stays; the server runs.
if selected 23; then
  new_tmp; d23="$tmp"
  seed_saved "$d23" '\000\000\000\000'
  printf 'id = "../x"\n' > "$d23/restore.request"
  run_bg "$d23" "$d23/server.log"; wait_started 23 "$d23/server.log"
  [ -f "$d23/restore.request.bad" ] && [ ! -e "$d23/restore.request" ] \
    || fail 23 "the request was not kept as restore.request.bad"
  grep -qF 'Rollback: refused the request for "../x": "../x" is no generation id or number. Saved/ is unchanged. The request is kept as restore.request.bad.' "$d23/server.log" \
    || { cat "$d23/server.log" >&2; fail 23 "no H13 line"; }
  [ "$(cat "$d23/Saved/world.dat")" = w ] || fail 23 "Saved/world.dat changed"
  stop_bg 23
  pass 23 "a request for ../x was refused and the server ran on"
fi

# Check 24: a marker "applying <id>" makes the start finish the write from that generation.
if selected 24; then
  new_tmp; d24="$tmp"
  seed_saved "$d24" '\000\000\000\000'
  adopt_once "$d24" 24
  write_marker applying "$adopted" "$d24/Saved/joinpoint.incomplete"
  printf 'x' > "$d24/Saved/world.dat"
  run_bg "$d24" "$d24/server.log"; wait_started 24 "$d24/server.log"; stop_bg 24
  cmp -s "$d24/Saved/world.dat" "$d24/history/$adopted/world.dat" || fail 24 "Saved/world.dat is not the generation's"
  [ ! -e "$d24/Saved/joinpoint.incomplete" ] || fail 24 "the marker is still there"
  grep -qF "History: Saved/ was being rewritten when the server stopped. Finished it from generation $adopted." "$d24/server.log" \
    || { cat "$d24/server.log" >&2; fail 24 "no H6 line"; }
  pass 24 "an interrupted join point write was finished from its generation"
fi

# Check 25: a marker that names a missing generation stops the start with exit code 1 and H8, and leaves Saved/ and
# save.zip as they were.
if selected 25; then
  new_tmp; d25="$tmp"
  seed_saved "$d25" '\000\000\000\000'
  write_marker applying 000099-20260101T000000Z "$d25/Saved/joinpoint.incomplete"
  printf 'not a zip' > "$d25/save.zip"
  new_tmp; keep25="$tmp"
  cp -r "$d25/Saved" "$d25/save.zip" "$keep25/"
  code=0
  env $clean_env MP_SERVER_DATA="$d25" timeout 30 dotnet "$dll" < /dev/null > "$d25/server.log" 2>&1 || code=$?
  [ "$code" -ne 124 ] || fail 25 "the server was still running 30 seconds after starting"
  [ "$code" -eq 1 ] || { cat "$d25/server.log" >&2; fail 25 "the server exited with code $code (expected 1)"; }
  grep -qF 'History: Saved/ is unfinished and cannot be completed: the marker names generation 000099-20260101T000000Z, which does not exist. The server does not start.' "$d25/server.log" \
    || { cat "$d25/server.log" >&2; fail 25 "no H8 line"; }
  diff -r "$d25/Saved" "$keep25/Saved" > /dev/null || fail 25 "Saved/ changed"
  cmp -s "$d25/save.zip" "$keep25/save.zip" || fail 25 "save.zip changed"
  pass 25 "a marker that names a missing generation stopped the start with exit code 1"
fi

# Check 26: saves on the console lists the generation; "rollback 1 confirm" writes restore.request and stops the
# server with exit code 0. The console reads a fifo, as in check 8.
if selected 26; then
  new_tmp; d26="$tmp"
  seed_saved "$d26" '\000\000\000\000'
  adopt_once "$d26" 26
  mkfifo "$d26/in"
  exec 9<>"$d26/in"
  env $clean_env MP_SERVER_DATA="$d26" dotnet "$dll" <&9 > "$d26/server.log" 2>&1 &
  pid=$!
  wait_started 26 "$d26/server.log"
  echo saves >&9
  wait_for_line "$d26/server.log" 'Saves: 1 generations, ' 10 \
    || { cat "$d26/server.log" >&2; fail 26 "saves did not answer within 10 seconds"; }
  grep -qE '^1  [0-9-]+ [0-9:]+ UTC  tick 1234  [0-9]+\.[0-9] MiB  adopted  -  R H D$' "$d26/server.log" \
    || { cat "$d26/server.log" >&2; fail 26 "saves did not list generation 1 as adopted"; }
  echo 'rollback 1 confirm' >&9
  wait_gone "$pid" 10 || fail 26 "the server was still running 10 seconds after rollback 1 confirm"
  code=0; wait "$pid" || code=$?; pid=""
  exec 9>&-
  [ "$code" -eq 0 ] || { cat "$d26/server.log" >&2; fail 26 "the server exited with code $code (expected 0)"; }
  grep -qF "Rollback: console asked for generation $adopted (tick 1234). The server stops now and applies it at the next start." "$d26/server.log" \
    || { cat "$d26/server.log" >&2; fail 26 "no H10 line"; }
  [ -f "$d26/restore.request" ] || fail 26 "restore.request was not written"
  pass 26 "saves listed the generation, and rollback 1 confirm wrote the request and stopped the server"
fi

# Check 27: with pin = "On", a modpin.bin without modpin.build counts as another build: it stays in place, the log
# says so and the server runs. With a modpin.build of this build that holds its hash, a modpin.bin that is cut short
# is kept as modpin.bin.bad and the server runs.
if selected 27; then
  new_tmp; d27="$tmp"
  seed_saved "$d27" '\000\000\000\000'
  printf '\n[mods]\npin = "On"\n' >> "$d27/settings.toml"
  printf 'garbage garbage!' > "$d27/modpin.bin"
  run_bg "$d27" "$d27/server1.log"; wait_started 27 "$d27/server1.log"
  wait_for_line "$d27/server1.log" 'Clients with sameBuildOnly' 10 || { cat "$d27/server1.log" >&2; fail 27 "no Build line"; }
  [ -f "$d27/modpin.bin" ] && [ ! -e "$d27/modpin.bin.bad" ] || fail 27 "a modpin.bin without modpin.build was not left in place"
  grep -qF 'Mods: modpin.bin has no modpin.build beside it, so the first verified admin login pins the mod reference again.' "$d27/server1.log" \
    || { cat "$d27/server1.log" >&2; fail 27 "no line for a modpin.bin without modpin.build"; }
  build27="$(sed -n 's/.*Build \([^ ]*\), protocol .*/\1/p' "$d27/server1.log" | head -1)"
  stop_bg 27
  [ -n "$build27" ] || fail 27 "no build in the Build line"
  printf '%s\n%s\n' "$build27" "$(sha256sum "$d27/modpin.bin" | cut -d' ' -f1)" > "$d27/modpin.build"
  run_bg "$d27" "$d27/server.log"; wait_started 27 "$d27/server.log"
  [ -f "$d27/modpin.bin.bad" ] && [ ! -e "$d27/modpin.bin" ] || fail 27 "modpin.bin was not kept as modpin.bin.bad"
  grep -qF 'Mods: modpin.bin is unreadable (it is cut short). It is kept as modpin.bin.bad and the server has no mod reference.' "$d27/server.log" \
    || { cat "$d27/server.log" >&2; fail 27 "no M2 line"; }
  stop_bg 27
  pass 27 "a modpin.bin without modpin.build stayed, an unreadable vouched one was set aside, and the server ran"
fi

# Check 28: a Saved/ that lost world.dat while history/ holds a generation stops the start with exit code 1 and
# H19, and save.zip is not used.
if selected 28; then
  new_tmp; d28="$tmp"
  seed_saved "$d28" '\000\000\000\000'
  adopt_once "$d28" 28
  rm "$d28/Saved/world.dat"
  printf 'not a zip' > "$d28/save.zip"
  code=0
  env $clean_env MP_SERVER_DATA="$d28" timeout 30 dotnet "$dll" < /dev/null > "$d28/server.log" 2>&1 || code=$?
  [ "$code" -ne 124 ] || fail 28 "the server was still running 30 seconds after starting"
  [ "$code" -eq 1 ] || { cat "$d28/server.log" >&2; fail 28 "the server exited with code $code (expected 1)"; }
  grep -qF 'History: Saved/ has no world and history/ holds 1 generations. The server does not start.' "$d28/server.log" \
    || { cat "$d28/server.log" >&2; fail 28 "no H19 line"; }
  ! grep -qF 'Seeding' "$d28/server.log" || fail 28 "the server seeded from save.zip"
  [ ! -e "$d28/Saved/world.dat" ] || fail 28 "Saved/world.dat was written"
  pass 28 "a lost world with a generation in history/ stopped the start"
fi

# Check 29: the state of check 25 plus a valid restore.request: the target is restored without a restore point.
if selected 29; then
  new_tmp; d29="$tmp"
  seed_saved "$d29" '\000\000\000\000'
  adopt_once "$d29" 29
  write_marker applying 000099-20260101T000000Z "$d29/Saved/joinpoint.incomplete"
  printf 'x' > "$d29/Saved/world.dat"
  printf 'not a zip' > "$d29/save.zip"
  printf 'id = "%s"\n' "$adopted" > "$d29/restore.request"
  run_bg "$d29" "$d29/server.log"; wait_started 29 "$d29/server.log"; stop_bg 29
  cmp -s "$d29/Saved/world.dat" "$d29/history/$adopted/world.dat" || fail 29 "Saved/world.dat is not the target's"
  grep -qF 'Rollback: Saved/ was unfinished, so it is not kept as a restore point.' "$d29/server.log" \
    || { cat "$d29/server.log" >&2; fail 29 "no H20 line"; }
  grep -qF "Rollback: applied generation $adopted." "$d29/server.log" || { cat "$d29/server.log" >&2; fail 29 "no H12 line"; }
  ! grep -lqF 'kind = "prerestore"' "$d29"/history/*/generation.toml || fail 29 "a prerestore generation exists"
  pass 29 "an unfinished Saved/ was replaced by the requested generation without a restore point"
fi

# Starts a seeded server on data directory $1 with the environment of checks 30 to 32 (MP_CTL_SOCKET and MP_RESTORE
# unset unless $3 gives VAR=value), log in $1/$2, sets pid and waits up to 30 seconds for the line $4. Returns 1 when it does not
# appear.
c_start() {
  env $clean_env $3 MP_SERVER_DATA="$1" dotnet "$dll" < /dev/null > "$1/$2" 2>&1 &
  pid=$!
  wait_for_line "$1/$2" "$4" 30
}

# Stops the server with pid with SIGTERM, waits 5 seconds and sets c_code to its exit code.
c_term() {
  kill -TERM "$pid"
  wait_gone "$pid" 5 || return 1
  c_code=0; wait "$pid" || c_code=$?; pid=""
}

# Check 30: the control channel answers --ctl and --health, the socket has mode 600 in a directory with mode 700, and a
# SIGTERM removes it.
if selected 30; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 30 "the control channel did not open within 30 seconds"; }
  ctl "$d" --ctl status
  { [ "$ctl_code" -eq 0 ] && grep -qF 'Server: running' <<< "$ctl_out"; } || fail 30 "--ctl status gave code $ctl_code: $ctl_out"
  ctl "$d" --ctl nosuchcommand
  { [ "$ctl_code" -eq 1 ] && grep -qF 'unknown-command' <<< "$ctl_out"; } || fail 30 "--ctl nosuchcommand gave code $ctl_code: $ctl_out"
  ctl "$d" --health
  [ "$ctl_code" -eq 0 ] || fail 30 "--health gave code $ctl_code: $ctl_out"
  [ "$(stat -c %a "$d/run/ctl.sock")" = 600 ] || fail 30 "the socket is not mode 600"
  [ "$(stat -c %a "$d/run")" = 700 ] || fail 30 "the socket directory is not mode 700"
  proto="${SMOKE_PROTOCOL:-}"
  [ -n "$proto" ] || proto=$(bash "$(dirname "$0")/protocol.sh" "$(dirname "$0")/.." 2>/dev/null || true)
  [ -n "$proto" ] || fail 30 "cannot compute the protocol number with tools/protocol.sh"
  grep -qF ", protocol $proto. Clients with sameBuildOnly join with this build only." "$d/server.log" || fail 30 "the log lacks the build line"
  c_term || fail 30 "the server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 30 "the server exited with code $c_code after SIGTERM (expected 0)"
  [ ! -e "$d/run/ctl.sock" ] || fail 30 "the socket file is still there after the stop"
  pass 30 "the control channel answered --ctl and --health, mode 600"
fi

# Check 31: no server means exit code 2 for --ctl and 1 for --health. A socket directory that holds other files is
# refused with L303, the directory is left as it was and the server runs on.
if selected 31; then
  new_tmp; e="$tmp"
  t0=$(now_ms)
  ctl "$e" --ctl status
  [ "$ctl_code" -eq 2 ] || fail 31 "--ctl status with no server gave code $ctl_code (expected 2): $ctl_out"
  [ $(( $(now_ms) - t0 )) -lt 3000 ] || fail 31 "--ctl status with no server took $(( $(now_ms) - t0 )) ms (limit 3000)"
  ctl "$e" --health
  [ "$ctl_code" -eq 1 ] || fail 31 "--health with no server gave code $ctl_code (expected 1): $ctl_out"

  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  mode_before="$(stat -c %a "$d")"
  c_start "$d" server.log "MP_CTL_SOCKET=$d/ctl.sock" "Control channel not started: the directory $d" \
    || { cat "$d/server.log" >&2; fail 31 "the server did not refuse the shared directory within 30 seconds"; }
  [ -f "$d/settings.toml" ] || fail 31 "settings.toml is gone"
  [ "$(stat -c %a "$d")" = "$mode_before" ] || fail 31 "the data directory's mode changed"
  code=0
  env MP_SERVER_DATA="$d" MP_CTL_SOCKET="$d/ctl.sock" dotnet "$dll" --health > /dev/null 2>&1 || code=$?
  [ "$code" -eq 1 ] || fail 31 "--health against the refused path gave code $code (expected 1)"
  c_term || fail 31 "the server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 31 "the server exited with code $c_code after SIGTERM (expected 0)"
  pass 31 "no server gave exit codes 2 and 1; a shared socket directory was refused and left alone"
fi

# Check 32: a SIGKILL leaves the socket file behind, and the next start removes it and listens again.
if selected 32; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 32 "the control channel did not open within 30 seconds"; }
  kill -KILL "$pid"; wait "$pid" 2>/dev/null || true; pid=""
  [ -S "$d/run/ctl.sock" ] || fail 32 "the killed server left no socket file"
  c_start "$d" server2.log '' "Control channel listening on $d/run/ctl.sock." || { cat "$d/server2.log" >&2; fail 32 "the restarted server did not listen again"; }
  ctl "$d" --ctl status
  [ "$ctl_code" -eq 0 ] || fail 32 "--ctl status after the restart gave code $ctl_code: $ctl_out"
  c_term || fail 32 "the restarted server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 32 "the restarted server exited with code $c_code after SIGTERM (expected 0)"
  pass 32 "a stale socket file from a killed server was replaced"
fi

# Check 33: status.json appears within 10 seconds with state running and tick 1234 and mode 644, says stopped after
# SIGTERM, and a second start replaces it within 10 seconds.
if selected 33; then
  new_tmp; data33="$tmp"
  seed_saved "$data33" '\000\000\000\000'
  env $clean_env MP_SERVER_DATA="$data33" dotnet "$dll" < /dev/null > "$data33/run1.log" 2>&1 &
  pid=$!
  wait_for_line "$data33/status.json" '"state": "running"' 10 || { cat "$data33/run1.log" >&2; fail 33 "no status.json with state running within 10 seconds"; }
  grep -qF '"tick": 1234' "$data33/status.json" || fail 33 "status.json does not hold tick 1234"
  [ "$(stat -c %a "$data33/status.json")" = 644 ] || fail 33 "status.json is not mode 644"
  kill -TERM "$pid"; wait_gone "$pid" 5 || fail 33 "the server was still running 5 seconds after SIGTERM"
  code=0; wait "$pid" || code=$?; pid=""
  [ "$code" -eq 0 ] || fail 33 "the server exited with code $code after SIGTERM (expected 0)"
  grep -qF '"state": "stopped"' "$data33/status.json" || fail 33 "status.json does not say stopped after SIGTERM"
  env $clean_env MP_SERVER_DATA="$data33" dotnet "$dll" < /dev/null > "$data33/run2.log" 2>&1 &
  pid=$!
  wait_for_line "$data33/status.json" '"state": "running"' 10 || fail 33 "the second start did not replace status.json within 10 seconds"
  kill -TERM "$pid"; wait_gone "$pid" 5 || fail 33 "the second server was still running 5 seconds after SIGTERM"
  wait "$pid" || true; pid=""
  pass 33 "status.json said running, then stopped, then running again"
fi

# Check 34: shutdown 3s stops the server by itself. The command log is saved with the stop.
if selected 34; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 34 "the control channel did not open within 30 seconds"; }
  ctl "$d" --ctl pause
  { [ "$ctl_code" -eq 0 ] && grep -qF 'Speed set to Paused.' <<< "$ctl_out"; } || fail 34 "--ctl pause gave code $ctl_code: $ctl_out"
  ctl "$d" --ctl shutdown 3s smoke
  { [ "$ctl_code" -eq 0 ] && grep -qF 'Shutdown in 3 s. Reason: smoke.' <<< "$ctl_out"; } || fail 34 "--ctl shutdown 3s smoke gave code $ctl_code: $ctl_out"
  wait_gone "$pid" 10 || { cat "$d/server.log" >&2; fail 34 "the server was still running 10 seconds after the countdown"; }
  c_code=0; wait "$pid" || c_code=$?; pid=""
  [ "$c_code" -eq 0 ] || fail 34 "the server exited with code $c_code after the countdown (expected 0)"
  for line in 'Shutdown scheduled by control: exit in 3 s. Reason: smoke.' \
      'Shutdown: no player is playing, no join point.' \
      'Shutdown: stopping now.' \
      'Saved the command log (stop) at tick 1234.'; do
    grep -qF -- "$line" "$d/server.log" || { cat "$d/server.log" >&2; fail 34 "the log lacks: $line"; }
  done
  pass 34 "shutdown 3s stopped the server with code 0 and saved the command log"
fi

# Check 35: shutdown 5m does not keep SIGTERM from stopping the server.
if selected 35; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 35 "the control channel did not open within 30 seconds"; }
  ctl "$d" --ctl shutdown 5m
  [ "$ctl_code" -eq 0 ] || fail 35 "--ctl shutdown 5m gave code $ctl_code: $ctl_out"
  c_term || fail 35 "the server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 35 "the server exited with code $c_code after SIGTERM (expected 0)"
  pass 35 "SIGTERM stopped a server with a 5 minute countdown"
fi

# Check 36: a warn countdown leaves the server running, status.json says due, SIGTERM stops it.
if selected 36; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 36 "the control channel did not open within 30 seconds"; }
  ctl "$d" --ctl shutdown warn 2s smoke
  [ "$ctl_code" -eq 0 ] || fail 36 "--ctl shutdown warn 2s smoke gave code $ctl_code: $ctl_out"
  sleep 5
  kill -0 "$pid" 2>/dev/null || { cat "$d/server.log" >&2; fail 36 "the server stopped after a warn countdown"; }
  grep -qF 'Shutdown notice: the announced time has passed; waiting to be stopped from outside.' "$d/server.log" \
    || { cat "$d/server.log" >&2; fail 36 "the log lacks the notice line"; }
  ctl "$d" --ctl shutdown status
  { [ "$ctl_code" -eq 0 ] && grep -qF 'Shutdown notice is due. The server waits to be stopped from outside.' <<< "$ctl_out"; } \
    || fail 36 "--ctl shutdown status gave code $ctl_code: $ctl_out"
  wait_for_line "$d/status.json" '"state": "due"' 10 || { cat "$d/status.json" >&2; fail 36 "status.json does not say due within 10 seconds"; }
  c_term || fail 36 "the server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 36 "the server exited with code $c_code after SIGTERM (expected 0)"
  pass 36 "a warn countdown left the server running, said due and stopped on SIGTERM"
fi

# Check 37: the webhook is wired into the server; its url stays out of the log and status.json.
if selected 37; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  printf '[webhook]\nurl = "http://127.0.0.1:9/hook/SMOKESECRET"\n' >> "$d/settings.toml"
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 37 "the control channel did not open within 30 seconds"; }
  wait_for_line "$d/server.log" 'Webhook: json notifications to 127.0.0.1 for 17 event kinds.' 10 \
    || { cat "$d/server.log" >&2; fail 37 "the log lacks the webhook line"; }
  ctl "$d" --ctl webhook status
  { [ "$ctl_code" -eq 0 ] && grep -qF 'to 127.0.0.1' <<< "$ctl_out"; } \
    || fail 37 "--ctl webhook status gave code $ctl_code: $ctl_out"
  sleep 3
  c_term || fail 37 "the server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 37 "the server exited with code $c_code after SIGTERM (expected 0)"
  [ -f "$d/status.json" ] || fail 37 "status.json is missing after the stop, so the url check below would prove nothing"
  ! grep -q SMOKESECRET "$d/server.log" "$d/status.json" || fail 37 "the log or status.json holds the webhook url"
  pass 37 "the webhook command named the host, the server stopped on SIGTERM and the url stayed out of the files"
fi

# Check 38: a [webhook] table with an unknown key stops the start with exit code 1, and the problem names the table
# and the key's line (6) without the key's name.
if selected 38; then
  new_tmp; data38="$tmp"
  seed_saved "$data38" '\000\000\000\000'
  printf '[webhook]\nnosuchkey = 1\n' >> "$data38/settings.toml"
  code=0
  env $clean_env MP_SERVER_DATA="$data38" timeout 10 dotnet "$dll" < /dev/null > "$data38/server.log" 2>&1 || code=$?
  [ "$code" -ne 124 ] || fail 38 "the server was still running 10 seconds after starting with an unknown key in [webhook]"
  [ "$code" -eq 1 ] || { cat "$data38/server.log" >&2; fail 38 "the server exited with code $code (expected 1)"; }
  grep -F 'line 6' "$data38/server.log" | grep -F 'unknown key' | grep -qF 'webhook' \
    || { cat "$data38/server.log" >&2; fail 38 "the log does not name [webhook] and line 6 as an unknown key"; }
  ! grep -qF 'nosuchkey' "$data38/server.log" || fail 38 "the log repeats the unknown key's name"
  pass 38 "an unknown key in [webhook] stopped the start with exit code 1 and named the table and the line"
fi

# Check 39: account commands that change nothing write nothing, and the console unlocks #server.
if selected 39; then
  new_tmp; d39="$tmp"
  seed_saved "$d39" '\000\000\000\000'
  printf '\n[identity]\naccounts = true\n' >> "$d39/settings.toml"
  p1_start "$d39"
  p1_expect 39 "$d39" 'Event server.started:'
  p1_say 39 "$d39" 'player add Zed' 'Added Zed. Zed joins with the server password and chooses a personal password in the join window.'
  p1_say 39 "$d39" 'unban Zed' 'Zed is not banned.'
  p1_say 39 "$d39" 'admin remove Zed' 'Zed is not an admin.'
  p1_say 39 "$d39" 'player reset Zed' 'Zed has no password yet, so nothing was reset.'
  p1_say 39 "$d39" 'ban Zed spam' 'Banned Zed.'
  p1_say 39 "$d39" 'ban Zed spam' 'Zed is banned already with that reason.'
  p1_say 39 "$d39" 'player unlock #server' 'Unlocked #server.'
  p1_expect 39 "$d39" 'Login unlocked: #server, by console.'
  p1_stop 39
  ! grep -qF 'Unbanned: Zed' "$d39/server.log" || p1_bad 39 "$d39" "the log holds an unban of an account that was not banned"
  ! grep -qF 'Admin revoked: Zed' "$d39/server.log" || p1_bad 39 "$d39" "the log holds a revoke of an account that was not an admin"
  ! grep -qF 'Password reset: Zed' "$d39/server.log" || p1_bad 39 "$d39" "the log holds a reset of an account without a password"
  [ "$(grep -cF 'Banned: Zed, by console' "$d39/server.log")" -eq 1 ] || p1_bad 39 "$d39" "the log does not hold exactly one ban of Zed"
  pass 39 "commands that change nothing wrote nothing, and the console unlocked #server"
fi

# Check 40: a settings.toml with [lag] and [offline] starts, and the console command lag prints the configured numbers.
if selected 40; then
  new_tmp; d40="$tmp"
  seed_saved "$d40" '\000\000\000\000'
  printf '\n[lag]\npauseBehindTicks = 120\nwaitSeconds = 20\n\n[offline]\nholdMaps = true\n' >> "$d40/settings.toml"
  p1_start "$d40"
  p1_expect 40 "$d40" 'Event server.started:'
  p1_say 40 "$d40" 'lag' 'Lag: pause at 120 ticks, wait 20 s, slowdown up to 200%, frame time up to 400%.'
  kill -0 "$pid" 2>/dev/null || p1_bad 40 "$d40" "the server exited"
  p1_stop 40
  pass 40 "a server with [lag] and [offline] started and the lag command printed the configured numbers"
fi

# Check 41: a [lag] table with an unknown key stops the start with exit code 1, and the problem names the table and
# the key's line (6) without the key's name.
if selected 41; then
  new_tmp; d41="$tmp"
  seed_saved "$d41" '\000\000\000\000'
  printf '[lag]\nnosuchkey = 1\n' >> "$d41/settings.toml"
  code=0
  env $clean_env MP_SERVER_DATA="$d41" timeout 10 dotnet "$dll" < /dev/null > "$d41/server.log" 2>&1 || code=$?
  [ "$code" -ne 124 ] || fail 41 "the server was still running 10 seconds after starting with an unknown key in [lag]"
  [ "$code" -eq 1 ] || { cat "$d41/server.log" >&2; fail 41 "the server exited with code $code (expected 1)"; }
  grep -F 'line 6' "$d41/server.log" | grep -F 'unknown key' | grep -qF 'lag' \
    || { cat "$d41/server.log" >&2; fail 41 "the log does not name [lag] and line 6 as an unknown key"; }
  ! grep -qF 'nosuchkey' "$d41/server.log" || fail 41 "the log repeats the unknown key's name"
  pass 41 "an unknown key in [lag] stopped the start with exit code 1 and named the table and the line"
fi

# Check 42: holdMaps on a world whose info.xml says it has no async time: the server runs and says the rules are
# inactive.
if selected 42; then
  new_tmp; d42="$tmp"
  seed_saved "$d42" '\000\000\000\000'
  seed_info "$d42" false
  printf '\n[offline]\nholdMaps = true\n' >> "$d42/settings.toml"
  p1_start "$d42"
  sleep 3
  kill -0 "$pid" 2>/dev/null || p1_bad 42 "$d42" "the server exited within 3 seconds of starting"
  p1_expect 42 "$d42" 'Offline: holdMaps and mapSpeed are inactive: Saved/info.xml says the world was created without async time.'
  p1_stop 42
  pass 42 "holdMaps on a world without async time ran and logged that the colony rules are inactive"
fi

# Check 43: a seeded map, the async info.xml, a claim of map 0 for faction 14 and the faction memory with holdMaps: the
# claim loads and the colony is held at start. Nothing is sent while no player moves the clock, so the stop leaves
# tick 1234 and an empty command list for map 0.
if selected 43; then
  new_tmp; d43="$tmp"
  seed_saved "$d43" '\000\000\000\000'
  seed_map0 "$d43"
  seed_info "$d43" true
  seed_owners "$d43" 'version = 1\n\n[[map]]\nid = 0\nfaction = 14\nstate = "claimed"\nby = "ben"\ntick = 1000\nutc = "2026-11-15T12:00:00Z"\n'
  seed_faction_memory "$d43"
  printf '\n[offline]\nholdMaps = true\n' >> "$d43/settings.toml"
  p1_start "$d43"
  p1_expect 43 "$d43" 'Event server.started:'
  p1_expect 43 "$d43" 'Offline: loaded 1 map claims from Saved/mapowners.toml.'
  p1_expect 43 "$d43" 'Offline: holding 1 colonies with 1 maps at start.'
  p1_stop 43
  [ "$(le_int "$d43/Saved/state.bin")" = 1234 ] || p1_bad 43 "$d43" "state.bin does not hold tick 1234"
  [ -f "$d43/Saved/maps/0_cmds.dat" ] || p1_bad 43 "$d43" "Saved/maps/0_cmds.dat does not exist after the stop"
  [ "$(le_int "$d43/Saved/maps/0_cmds.dat")" = 0 ] || p1_bad 43 "$d43" "maps/0_cmds.dat holds a command although no player moved the clock"
  pass 43 "the claim loaded, the colony was held at start and the stop sent no command"
fi

# Check 44: the console command offline assign writes Saved/mapowners.toml, and offline lists the colony.
if selected 44; then
  new_tmp; d44="$tmp"
  seed_saved "$d44" '\000\000\000\000'
  seed_map0 "$d44"
  seed_info "$d44" true
  seed_faction_memory "$d44"
  printf '\n[offline]\nholdMaps = true\n' >> "$d44/settings.toml"
  p1_start "$d44"
  p1_expect 44 "$d44" 'Event server.started:'
  p1_say 44 "$d44" 'offline assign 0 14' 'Map 0 now belongs to ben'"'"'s colony.'
  p1_say 44 "$d44" 'offline' 'faction 14:'
  p1_stop 44
  grep -qF 'id = 0' "$d44/Saved/mapowners.toml" || p1_bad 44 "$d44" "Saved/mapowners.toml has no entry for map 0"
  grep -qF 'state = "assigned"' "$d44/Saved/mapowners.toml" || p1_bad 44 "$d44" "Saved/mapowners.toml does not say assigned"
  pass 44 "offline assign wrote Saved/mapowners.toml and offline listed faction 14"
fi

# Check 45: an unparsable Saved/mapowners.toml is set aside as .bad and the server keeps running.
if selected 45; then
  new_tmp; d45="$tmp"
  seed_saved "$d45" '\000\000\000\000'
  seed_map0 "$d45"
  seed_info "$d45" true
  seed_owners "$d45" 'version = 1\n\n[[map]]\nid = = 1\n'
  p1_start "$d45"
  sleep 3
  kill -0 "$pid" 2>/dev/null || p1_bad 45 "$d45" "the server exited within 3 seconds of starting"
  p1_expect 45 "$d45" 'Offline: Saved/mapowners.toml is unreadable'
  [ -f "$d45/Saved/mapowners.toml.bad" ] || p1_bad 45 "$d45" "Saved/mapowners.toml.bad does not exist"
  p1_stop 45
  pass 45 "an unparsable mapowners.toml was set aside and the server kept running"
fi

# Check 46: a claim recorded after the loaded tick (1234) is dropped, and the one before it stays.
if selected 46; then
  new_tmp; d46="$tmp"
  seed_saved "$d46" '\000\000\000\000'
  seed_map0 "$d46"
  seed_info "$d46" true
  seed_owners "$d46" 'version = 1\n\n[[map]]\nid = 0\nfaction = 14\nstate = "claimed"\nby = "ben"\ntick = 1000\nutc = "2026-11-15T12:00:00Z"\n\n[[map]]\nid = 1\nfaction = 14\nstate = "claimed"\nby = "ben"\ntick = 2000\nutc = "2026-11-15T12:01:00Z"\n'
  p1_start "$d46"
  p1_expect 46 "$d46" 'Event server.started:'
  p1_expect 46 "$d46" 'Offline: removed the claim on map 1 (the command log was cut).'
  p1_expect 46 "$d46" 'loaded 1 map claims'
  p1_stop 46
  pass 46 "the claim recorded after the loaded tick was dropped and the earlier claim stayed"
fi

# Check 47: with the async info.xml the console command pause still answers and is saved as one world command. Check 8
# covers the same command on a world without async time.
if selected 47; then
  new_tmp; d47="$tmp"
  seed_saved "$d47" '\000\000\000\000'
  seed_info "$d47" true
  p1_start "$d47"
  p1_expect 47 "$d47" 'Loaded the command log from Saved/: 0 world and 0 map commands.'
  p1_say 47 "$d47" 'pause' 'Speed set to Paused.'
  p1_stop 47
  [ "$(le_int "$d47/Saved/world_cmds.dat")" = 1 ] || p1_bad 47 "$d47" "world_cmds.dat does not hold the command sent before SIGTERM"
  pass 47 "pause on a world with async time answered and was saved as one world command"
fi

# Check 48: the timing lines of a seeded server without players.
if selected 48; then
  new_tmp; d48="$tmp"
  seed_saved "$d48" '\000\000\000\000'
  run_bg "$d48" "$d48/server.log"
  wait_started 48 "$d48/server.log"
  stop_bg 48
  [ "$(grep -cE 'Timing: command log \(stop\) written in [0-9]+ ms, command count [0-9]+\.' "$d48/server.log")" = 1 ] \
    || { cat "$d48/server.log" >&2; fail 48 "the log does not hold exactly one timing line for the stop's command log"; }
  ! grep -qF 'Clock stopped at tick' "$d48/server.log" || fail 48 "a clock stop was logged with no player"
  pass 48 "the stop's command log write was timed and no clock stop was logged without players"
fi

# Check 49: the console answers syncstats on an empty server. The console thread queues both lines in order.
if selected 49; then
  new_tmp; data49="$tmp"
  code=0
  printf 'syncstats
stop
' | env $clean_env MP_SERVER_DATA="$data49" timeout 15 dotnet "$dll" > "$data49/server.log" 2>&1 || code=$?
  [ "$code" -eq 0 ] || { cat "$data49/server.log" >&2; fail 49 "the server exited with code $code (expected 0)"; }
  grep -qxF 'syncstats monitor mode=Log reference=none lastReferenceTick=-1 changes=0' "$data49/server.log"     || { cat "$data49/server.log" >&2; fail 49 "no syncstats monitor line"; }
  grep -qxF 'syncstats end players=0 segments=0' "$data49/server.log"     || { cat "$data49/server.log" >&2; fail 49 "no syncstats end line"; }
  pass 49 "the console answered syncstats on an empty server"
fi

# Check 50: a command log save that fails raises the event commandlog.failed once. The stop's save is the one that runs
# here: a directory in place of Saved/world_cmds.dat makes the atomic write fail, and the event is logged on its way.
if selected 50; then
  new_tmp; d50="$tmp"
  seed_saved "$d50" '    '
  p1_start "$d50"
  p1_expect 50 "$d50" 'Loaded the command log from Saved/: 0 world and 0 map commands.'
  p1_say 50 "$d50" 'pause' 'Speed set to Paused.'
  rm -f "$d50/Saved/world_cmds.dat"
  mkdir "$d50/Saved/world_cmds.dat"
  p1_stop 50
  [ "$(grep -c '^Event commandlog.failed: The command log could not be saved (stop)' "$d50/server.log")" = 1 ]     || p1_bad 50 "$d50" "the log does not hold exactly one commandlog.failed event for the stop's save"
  grep -qF 'Failed to save the command log (stop)' "$d50/server.log"     || p1_bad 50 "$d50" "the log does not hold the command log error line"
  ! grep -qF 'Event commandlog.recovered' "$d50/server.log" || p1_bad 50 "$d50" "a recovered event came with no good save"
  pass 50 "a failing command log save raised commandlog.failed once"
fi

# Check 51: --server-password prints a passwordVerifier line from a password on standard input and never touches the data
# directory. A start with that line logs no plain text line, a start with a plain password logs it, and a start with both
# keys exits 1 with the refusal. No log holds either password.
if selected 51; then
  new_tmp; d51="$tmp"
  nodata51="$d51/no-such-data"
  code=0
  line51="$(printf 'smoke-verifier-phrase\n' | env $clean_env MP_SERVER_DATA="$nodata51" timeout 60 dotnet "$dll" --server-password 2>"$d51/command.err")" || code=$?
  [ "$code" -eq 0 ] || { cat "$d51/command.err" >&2; fail 51 "--server-password exited with code $code (expected 0)"; }
  case "$line51" in
    'passwordVerifier = "scram-sha256$300000$'*) ;;
    *) fail 51 "--server-password did not print a passwordVerifier line" ;;
  esac
  [ ! -e "$nodata51" ] || fail 51 "--server-password created the data directory"

  new_tmp; a51="$tmp"
  seed_saved "$a51" '\000\000\000\000'
  printf 'hasPassword = true\n%s\n' "$line51" >> "$a51/settings.toml"
  run_bg "$a51" "$a51/server.log"
  wait_started 51 "$a51/server.log"
  stop_bg 51
  ! grep -qF 'holds the server password in plain text' "$a51/server.log" || { cat "$a51/server.log" >&2; fail 51 "a verifier start logged the plain text line"; }

  new_tmp; b51="$tmp"
  seed_saved "$b51" '\000\000\000\000'
  printf 'hasPassword = true\npassword = "smoke-plain-phrase"\n' >> "$b51/settings.toml"
  run_bg "$b51" "$b51/server.log"
  wait_started 51 "$b51/server.log"
  stop_bg 51
  grep -qF 'holds the server password in plain text' "$b51/server.log" || { cat "$b51/server.log" >&2; fail 51 "a plain password start did not log the plain text line"; }

  new_tmp; c51="$tmp"
  seed_saved "$c51" '\000\000\000\000'
  printf 'hasPassword = true\npassword = "smoke-plain-phrase"\n%s\n' "$line51" >> "$c51/settings.toml"
  p1_run_exit "$c51"
  [ "$code" -ne 124 ] || fail 51 "the server was still running 30 seconds after starting with both keys"
  [ "$code" -eq 1 ] || p1_bad 51 "$c51" "the server exited with code $code (expected 1)"
  grep -qF 'settings.toml, passwordVerifier: password and passwordVerifier are both set' "$c51/server.log" ||
    p1_bad 51 "$c51" "the log does not hold the refusal line"

  ! grep -rqF -e 'smoke-verifier-phrase' -e 'smoke-plain-phrase' "$d51" "$a51" "$b51" "$c51" --include=server.log --include=command.err ||
    fail 51 "a log holds one of the passwords"
  pass 51 "--server-password printed a verifier; the verifier start, the plain start and the both-keys refusal behaved and no log holds a password"
fi

# Check 52 (T6a): a folder of the other game line is refused before the server writes into it. The folder is made with
# mktemp so that it carries only the line.txt of the other line (new_tmp would mark it for this line). Without GameLine.cs
# there is no line to name.
if selected 52; then
  if [ -z "$smoke_line" ]; then
    pass 52 "skipped: no Source/Common/GameLine.cs beside this script"
  else
    if [ "$smoke_line" = "1.6" ]; then other52="1.7"; else other52="1.6"; fi
    new_tmp; logs52="$tmp"
    d52="$(mktemp -d)"; tmpdirs+=("$d52")
    seed_saved "$d52" '\000\000\000\000'
    printf 'version = 1\n' > "$d52/players.toml"
    printf '%s\n' "$other52" > "$d52/line.txt"
    tree52() { (cd "$1" && find . -printf '%y %p %s %T@ %m\n' | LC_ALL=C sort && find . -type f -exec sha256sum {} + | LC_ALL=C sort); }
    before52="$(tree52 "$d52")"
    code=0
    env $clean_env MP_SERVER_DATA="$d52" timeout 10 dotnet "$dll" < /dev/null > "$logs52/refused.log" 2>&1 || code=$?
    [ "$code" -ne 124 ] || fail 52 "the server was still running 10 seconds after starting on a RimWorld $other52 folder"
    [ "$code" -eq 1 ] || { cat "$logs52/refused.log" >&2; fail 52 "the server exited with code $code on a RimWorld $other52 folder (expected 1)"; }
    grep -qF "holds the data of a RimWorld $other52 server" "$logs52/refused.log" \
      || { cat "$logs52/refused.log" >&2; fail 52 "the log does not hold the refusal of a RimWorld $other52 folder"; }
    [ "$(tree52 "$d52")" = "$before52" ] || fail 52 "the refused start changed the RimWorld $other52 folder"
    pass 52 "a RimWorld $other52 folder was refused unchanged, with the refusal line in the log"
  fi
fi

# Check 53: server.started names the build and server.ready follows once, as friends can join (pin Off, no accounts).
# The bootstrap server of check 1 raises server.started and never server.ready.
if selected 53; then
  new_tmp; d53="$tmp"
  seed_saved "$d53" '    '
  run_bg "$d53" "$d53/server.log"
  wait_started 53 "$d53/server.log"
  wait_for_line "$d53/server.log" 'Event server.ready: Build ' 5 || { cat "$d53/server.log" >&2; fail 53 "no server.ready event within 5 seconds of server.started"; }
  stop_bg 53
  [ "$(grep -c '^Event server.started: The server started on build ' "$d53/server.log")" = 1 ] || { cat "$d53/server.log" >&2; fail 53 "the log does not hold exactly one server.started event with the build"; }
  [ "$(grep -c '^Event server.ready: Build .* is ready. Friends can join.$' "$d53/server.log")" = 1 ] || { cat "$d53/server.log" >&2; fail 53 "the log does not hold exactly one server.ready event"; }
  [ "$(grep -n '^Event server.started:' "$d53/server.log" | head -n 1 | cut -d: -f1)" -lt "$(grep -n '^Event server.ready:' "$d53/server.log" | head -n 1 | cut -d: -f1)" ] || fail 53 "server.ready came before server.started"
  grep -q '^Event server.started: The server started on build ' "$data1/server.log" || { cat "$data1/server.log" >&2; fail 53 "the bootstrap server of check 1 logged no server.started event"; }
  ! grep -q '^Event server.ready:' "$data1/server.log" || { cat "$data1/server.log" >&2; fail 53 "the bootstrap server of check 1 logged a server.ready event"; }
  pass 53 "server.started named the build and server.ready followed once; the bootstrap server raised no ready"
fi

# Check 54: status keeps its four lines, status full adds the host block and status --json prints one line, all with the
# webhook's host and never its url.
if selected 54; then
  new_tmp; d="$tmp"
  seed_saved "$d" '\000\000\000\000'
  printf '[webhook]\nurl = "http://127.0.0.1:9/hook/SMOKESECRET"\n' >> "$d/settings.toml"
  c_start "$d" server.log '' 'Control channel listening on ' || { cat "$d/server.log" >&2; fail 54 "the control channel did not open within 30 seconds"; }
  ctl "$d" --ctl status
  { [ "$ctl_code" -eq 0 ] && [ "$(wc -l <<< "$ctl_out")" -eq 4 ] && ! grep -q '^Build ' <<< "$ctl_out"; } \
    || fail 54 "--ctl status gave code $ctl_code and not the four lines: $ctl_out"
  ctl "$d" --ctl status full
  { [ "$ctl_code" -eq 0 ] && grep -q '^Build .*, protocol [0-9]*\.' <<< "$ctl_out" && grep -qF 'Webhook: 127.0.0.1, last ' <<< "$ctl_out"; } \
    || fail 54 "--ctl status full gave code $ctl_code and lacks the Build line or the Webhook line: $ctl_out"
  ! grep -q -e SMOKESECRET -e '/hook/' <<< "$ctl_out" || fail 54 "status full holds the webhook url"
  ctl "$d" --ctl status --json
  { [ "$ctl_code" -eq 0 ] && [ "$(wc -l <<< "$ctl_out")" -eq 1 ] && grep -qF '"build"' <<< "$ctl_out" && grep -qF '127.0.0.1' <<< "$ctl_out"; } \
    || fail 54 "--ctl status --json gave code $ctl_code and not one line with the build and the host: $ctl_out"
  ! grep -q -e SMOKESECRET -e '/hook/' <<< "$ctl_out" || fail 54 "status --json holds the webhook url"
  c_term || fail 54 "the server was still running 5 seconds after SIGTERM"
  [ "$c_code" -eq 0 ] || fail 54 "the server exited with code $c_code after SIGTERM (expected 0)"
  pass 54 "status kept its four lines, status full added the Build and Webhook lines and status --json named the host without the url"
fi

echo "server smoke test passed"
