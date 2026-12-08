# The determinism harness (slice S0)

`mp-harness` runs a standalone server and two real RimWorld instances on one PC, plays a scripted scenario and prints a
verdict. It tests the standalone desync monitor on `next` and later builds. The monitor does not exist on `main`, so
the harness cannot test `main`. The harness is a developer tool for this fork. The friends' server does not use it.

## What S0 settles

Slice S0 covers batch mode (no window, no graphics) with one mixed run. It has no digest, no checkpoint and no fuzzer.
It settles standalone desync detection on `next` with one colony, on a seed without and a seed with multifaction and
async time.

| Checklist item | What S0 gives | What stays manual |
|---|---|---|
| B2.3 `Log` mode with a deliberate desync | `fault-trace` and `fault-count` in `Log`: the `differs` line and its reason | Nothing but the click in the dev menu |
| B2.4 `Report` mode | `fault-trace` in `Report`: the zip with both trace sets, the server's report line, the pause and the join point | The window by eye and its rejoin button |
| B2.2 a join point through an autosave, and a later connection that loads | `autosave`, and `rejoin` with its restarted process | The feel of the wait |
| B3.3 one reference line, one match per player, no `differs` | `pair-run` with the counters | The same on the real container |
| B3.1, B3.2 a stop and a start keep the state | `restart`, with the same server build on this PC and no Docker | The container, the kill, the 05:00 backup |
| The reliability design's join point risk | `joinpoint` and `autosave` | The decision what to do about it |
| A2 the two-instance baseline | Nothing | All of it |
| A1, A3 to A8 | Nothing | All of it: Prepatcher in the owner's own install, the real container, the password, the tunnel |

The join point scenarios have no known positive on any harness build. A `pass` in `joinpoint` or `autosave` is trusted
only next to the fault scenarios (`fault-trace`, `fault-count`) of the same build, which show that the oracle reports a
divergence. A `desync` in a join point scenario is a finding: keep the run folder and report it.

## Rules before any run

- **Never run the harness or the rig while the owner's game runs.** A batch instance that loads a game writes six or
  eight Screenmanager values (width, height, window size and position, and in some runs fullscreen mode and native use)
  into the owner's registry key `HKCU\Software\Ludeon Studios\RimWorld by Ludeon Studios`, although it ends with a hard
  exit. The guard restores those values after the run. The owner's game and a run exclude each other, and the harness
  enforces it in two places. The guard refuses a start while any `RimWorldWin64` process outside the harness root runs: the owner's Steam
  game (`the owner's game runs: <path>`) or another rig's game. A run that sees such a process appear while it runs
  (a check once a second) stops its own instances and the server at once, puts the registry values back at once and
  ends `inconclusive` with the reason `owners-game` (`run` and `replay-twice`; `seed` has no verdict and fails with the
  line `the owner's game runs: <path>`). A game that starts in
  the second or two before the run notices it can still read the harness values, so start the owner's game only while no
  run is under way.
- One run at a time by default: the lock `harness.lock` and the file `BUSY` (while `BUSY` exists no run starts) enforce
  it. With `concurrentRuns = 2` in `harness.toml`, two batch-only rig runs may run together, each with its own slot,
  ports and run folder (see "Two runs at once"). Windowed and `--mixed` runs, `lag-stall`, `lag-joinpoint`, runs with
  `--exclusive`, `replay-twice`, `hosted`, `replay`, `seed`, `prepare-build` and `clean` stay exclusive: nothing runs
  beside them. `BUSY` stops every run.
- No run starts while a process named in `busyProcesses` runs, while the owner's game or
  another rig's game runs, or while the game copy is missing or stale.
- Windowed and mixed runs, and runs planned longer than `maxMinutes`, start only inside `ownerWindow`.

## Setup

0. Write the local settings of this PC once, if the defaults do not fit (see "Local settings" below).
1. Build one commit: `wsl -e bash tools/harness/build.sh <full sha>`. It builds in a WSL clone
   and writes `<harness root>\builds\<short>\` with the mod (including the harness driver), the published standalone
   server, the published `mp-harness` and `build.txt`. `--force` replaces an existing build, `--root` and `--repo`
   move the folders. It throttles itself while a process matching its throttle pattern runs (`RimWorldWin64` unless
   the local settings or `BUILD_THROTTLE_PATTERN` say otherwise). `--repo` defaults to the
   repository that holds the script. WSL git cannot follow the link of a worktree made on Windows, so run the script
   from the main checkout, or give `--repo` with the main checkout's `/mnt/...` path.
   **The version in `build.txt` and in `mp-harness status`.** Both print `modVersion` as `<simple version>+<short sha>` from
   `Source/Common/Version.cs`. The simple version (`SimpleVersion`) moves to the new number at the release commit, but the
   protocol number (`Protocol`) moves earlier, with the first change of the wire in the line. So a build of the v0.1.3 line before its
   release reads `0.1.2+<sha>` (and the `boot` event of a client says the same) while it speaks protocol 5712: that is not a
   stale build and not a v0.1.2 one. Read the protocol (`protocol` in `verdict.json`, `build.protocol`) to tell what a build speaks and
   the sha to tell which commit it is; the version text is only a label until the release commit changes it.
2. Make the game copy once: `pwsh -NoProfile -File tools\harness\prepare-game.ps1`. It copies the Steam RimWorld install
   (without `Mods`) to `<harness root>\game\<version>`, adds Harmony and Prepatcher (commit `9fd1738`) and writes
   `harness.toml` when it is missing, with the copied Steam folder as `steamGame`. Without `-Steam` it copies the
   `steamGame` of an existing `harness.toml`, else Steam's own folder. It never starts the game and never touches the
   Steam folder.
3. Install the build into the copy: `mp-harness prepare-build <short sha>`, the name of the build's folder. It points
   `game\<version>\Mods\Multiplayer` at `builds\<short sha>\mod`, so both instances of a run load one build.
4. Check the setup: `mp-harness selftest` (the registry guard, the process control and the slot locks on this PC) and
   `mp-harness status` (the limits, the game copy, the installed build, the guard and the registry; `--baseline`
   records the registry once the owner's game opens normally).

`harness.toml` keys:

| Key | Default | Meaning |
|---|---|---|
| `steamGame` | Steam's own folder, `C:\Program Files (x86)\Steam\steamapps\common\RimWorld` | The Steam install the copy is made from (`<Steam library>\steamapps\common\RimWorld`); `modset import` reads that library's Workshop folder |
| `maxInstances` | 2 | Most game instances at the same time |
| `priority` | `"BelowNormal"` | Process priority of game and server (`Idle`, `BelowNormal`, `Normal`) |
| `affinity` | 0 | CPU affinity mask of the instances; 0 sets none |
| `maxMinutes` | 15 | A batch run planned at most this long may start any time the guard allows |
| `ownerWindow` | `""` | Local time `HH:mm-HH:mm` (may cross midnight) for windowed, mixed and longer runs; empty means never |
| `busyProcesses` | `[]` (none) | A run refuses to start while one of these runs, for example `["blender"]` |
| `concurrentRuns` | 1 | Runs that may run at the same time: 1, or 2 for two batch-only rig runs ("Two runs at once") |
| `phaseScale` | 1.0 | A number from 1 to 5 that multiplies the rig's phase limits (a role reaching `playing`, 120 s; a window that stands, 120 s) and the slow budget (3 times the plan's planned minutes, so `phaseScale` 5 gives 15 times) on a slower machine; the hang and paused limits keep their size, and so does the server's 30 s load limit (a server load that takes longer than that is not a slow machine's phase). `run.txt` records it as `phaseScale=`. It also reaches each game process as the argument `-mpphasescale=<n>` (left out at 1.0, so older runs and local runs are unchanged), and the driver multiplies every plan verb's time limit (`LimitSeconds`: `join-faction` 120 s, the 30, 60 and 300 s verbs, and the rest) by it: on rig B (5.0) `join-faction` waits 600 s, not 120. The driver logs `[harness] phasescale=<n>` once at boot and writes a `phasescale` event when it is above 1. A limit that a verb keeps inside its own code, not in `LimitSeconds`, is not scaled. |

Harness builds from before `concurrentRuns` refuse the key: `run` and `seed` stop with `harness.toml: unknown key
'concurrentRuns'`, and `status` and `prepare-build` stop on the same error. To run such a build, remove the line;
`concurrentRuns = 1` breaks it the same way. `prepare-game.ps1` writes the key as a comment only. `phaseScale` follows
the same rule: older builds refuse the key, and the template carries it as a comment.

Planned minutes are `ceil(ticks / 50 / 60) + 2` (S1's kinds are under "Planned minutes (G66)").

### Local settings

`mp-harness` finds its harness root in this order: `--root <dir>`, the variable `MP_HARNESS_ROOT`, the root of the
build it runs from (an `mp-harness` in `<root>\builds\<short>\harness\` uses `<root>`), then `rwmp-harness` in the
user's profile folder (`%USERPROFILE%\rwmp-harness`). An `mp-harness` started from a build folder therefore needs no
setting (`RunLayout.cs`, `HarnessArgs.ResolveRoot`).

`build.sh` and `prepare-game.ps1` read the values of one PC from `tools\harness\local.conf` in the checkout that runs
them. Git ignores the file. The variable `MP_HARNESS_LOCAL` names another file. Each line is `key=value`; a line that
starts with `#` (after any spaces) is a comment, as is a blank line, and an unknown key is named and ignored. A value
may be bare or in one pair of double or single quotes (`root="E:\my harness"`).

| Key | Read by | Default | Meaning |
|---|---|---|---|
| `root` | both | `%USERPROFILE%\rwmp-harness` | The harness root, a Windows path (`build.sh` converts it with `wslpath`; it also takes a WSL path) |
| `clone` | `build.sh` | `~/.cache/rwmp-harness/clone` | The WSL clone the build runs in |
| `dotnet` | `build.sh` | `~/.dotnet` when it holds `dotnet`, else the `dotnet` on `PATH` | The .NET SDK folder, put first on `PATH` and set as `DOTNET_ROOT` |
| `throttle` | `build.sh` | `RimWorldWin64` | The process names (an extended regex, matched against `tasklist.exe`) that throttle the build |
| `prepatcher` | `prepare-game.ps1` | none | A Prepatcher folder to copy when the Workshop has none (`harness-source.txt` then says `source=local`) |

The order for the root is `--root` (`-Root`), `MP_HARNESS_ROOT`, `root=`, then the default. A Windows
`MP_HARNESS_ROOT` does not reach `build.sh` in WSL unless `WSLENV` lists it (`WSLENV=MP_HARNESS_ROOT/p`); `root=` in
`local.conf` works for both scripts. `build.sh` refuses a root or clone that is not an absolute path, because a relative
root would land inside the clone, whose next `git clean -fdx` deletes it. `BUILD_THROTTLE_PATTERN` comes before
`throttle=`, and `-Prepatcher` before `prepatcher=`. Every `build.sh` run prints `root=<path> (from <source>)` and
`clone=<path> (from <source>)` before it clones, with the source `--root`, `MP_HARNESS_ROOT`, `local.conf`,
`profile default` or `default`. `build.sh --show-settings` and `prepare-game.ps1 -ShowSettings` print the values a run
would use and change nothing. `prepare-game.ps1` turns `-Steam` into an absolute path before it uses it. For example:

```
# tools\harness\local.conf
root=E:\harness
clone=~/harness-build
dotnet=~/.dotnet-10
throttle=blender|RimWorldWin64
prepatcher=E:\mods\Prepatcher
```

The tests are `tools/test/harness-local-test.sh` (`build.sh`, on any Linux) and `tools/test/harness-local-test.ps1`
(`prepare-game.ps1`; its dry run and real run need Windows).

## Verbs and options

| Verb | What it does |
|---|---|
| `run <scenario>` | Runs a scenario with a server and two instances |
| `seed <name> [--force]` | Makes a seed replay zip with one instance (`plain`: multifaction off, async time off; `mf`: both on; `econ-a`: the economy colony A, `econ-a-sync` with async time off) |
| `facts <run folder> <seed name> [--export]` | Writes `seeds\<seed>\facts.txt` from the facts of the run's input seed and the run's `bind` events (roles `a`, `b` and `seed`); a run whose verdict is not `pass` is refused, as is a rig run without `verdict.json` and a seed run whose seed step did not finish ok. With `--export` it also writes the seed from the run's Saved folder (see the economy scenarios). It also sets the fact `beaconPowered` and the food facts (see the economy scenarios) |
| `status [--baseline]` | Prints the limits, the copy, the build (its mod version is `<simple version>+<sha>`, which reads `0.1.2+<sha>` for a protocol 5712 build before the release commit moves the version: see Setup), the guard and the registry; with `concurrentRuns = 2` also the slots and the registry session, and `--baseline` is refused while a session member lives |
| `selftest` | Checks the registry guard, the process control and the slot locks (Windows only) |
| `prepare-build <short sha>` | Installs a built mod into the game copy; with `concurrentRuns = 2` it takes the exclusive slot and is refused while a run holds a slot |
| `modset import <name> [--workshop <dir>]` / `modset check <name>` | Copies the mods of a named mod set into the harness root and records their manifests; checks the copies against the manifests (see "Mod sets") |
| `clean [--older <N>d]` | Ends leftover processes of earlier runs; `--older` prunes old passing runs; refuses while a run holds the lock |
| `help` | Prints the usage |

Options of `run`: `--ticks N` (default 18000), `--speed 1|2|3` (default 3), `--mode Log|Report` (default `Report`),
`--seed <name>` (default `plain`), `--windowed` (both instances with a window), `--mixed` (A windowed, B batch),
`--password` (the server gets a password, nobody supplies it), `--debugmode` (the economy scenarios and `hosted`: the server
writes `debugMode = true` and `devModeScope = "Everyone"`, and `profile.debugMode` in `verdict.json` is true),
`--build <short sha>` (rig scenarios: the run refuses unless that build is installed; `run replay-twice` and `run hosted`
are not rig scenarios and refuse it with `--build applies to rig scenarios` and exit 3), `--exclusive` (with
`concurrentRuns = 2`: the run takes the exclusive slot), `--modset <name>` (rig scenarios and `hosted`: both instances
load the named mod set, see "Mod sets") and `--root <dir>`. The options that slice S1 adds are in
"`compare`, `export-seed`, `replay` and the new options". `--fuzz` belongs to slice S2 and prints so.
`--server-autosave M` (rig scenarios, 1 to 120) turns on the server's autosave of item 8a: the server's `settings.toml`
ends with the table `[history]` and `autosaveMinutes = M`, written after the scenario's own tables. The server then
starts a join point every M x 3,600 timer ticks, counted from the last completed one, and its timing line in
`server.log` names the cause `autosave`. The clients' own autosave stays as the scenario sets it (`autosaveInterval = 0`
in every scenario but `autosave`).
`--culture-b <name>` (rig scenarios, a culture name such as `de-DE`) starts instance B with `-mpculture=<name>`. The
driver then sets that culture on the main thread and patches `CultureInfoUtility.EnsureEnglish`, which RimWorld 1.6 runs
on the main thread and on every long-event thread to reset the culture to en-US, so the patch sets the chosen culture
instead. `run.txt` records `cultureB=<name>`, and B's `events.log` holds the event `culture name=<name> sample=<1.5 as
text> thread=main`. A name that the game's Mono runtime does not know gives the events `culture error=unknown
name=<name>` and `planerror line=0`, so the run ends with a plan error. A second Windows account with other region
settings (spec O12) is not enough on 1.6, because RimWorld resets the main thread to en-US.
On `--mode Log` the rig writes the table `[desync]` with `heal = false` when the installed build's server knows the table,
so the Log rows keep their meaning once the server heals by default. A server without the table stops at start on an
unknown table, so the rig writes nothing for it. The rig finds out by looking for `healsPerHour` in the assemblies of the
build's `server` folder. `--desync-table auto|on|off` (rig scenarios, default `auto`) overrides the scan: `on` says the
server knows the table and `off` says it does not. `run.txt` carries `desyncTable=known` or `absent` and
`desyncTableChoice=<auto|on|off>` for every run. The heal rows (see "Desync healing rows") write `heal = true` and refuse a
server that lacks the table.

Scenarios: `pair-run`, `fault-trace`, `fault-count`, `fault-heal`, `fault-heal-twice`, `joinpoint`, `autosave`, `rejoin`, `restart`, `lag-stall`,
`lag-joinpoint`, `held-reload`, `stock-view` and `replay-twice`. `stock-view` is the `joinpoint` scenario plus two
verbs of the economy stage 0 window: A runs `stock-open <faction>` (a windowed instance keeps the stock window open
and writes `stockwindow` events with `opens` and `open`; a batch instance does nothing) and B runs `stock-read
<faction> <everyNFrames>` (a refresh of the stock view every n-th frame, and a `stock` event at each multiple of 600
timer ticks with `refreshes`, `skipped`, `guard`, `failed`, `settlements`, `groups`, `readout`, `beacons` and
`unpowered`). The seeds hold no beacon, so the scenario shows the settlement walk, the readout and the window's life
across join points, and `guard` stays 0. The economy scenarios of stage 1 (deliveries) are `stock-read` (EX0),
`pods-usable` (EX1), `econ-seed-b` and `econ-seed-c`; they are described below. `stock-paused` (EX0p, economy item 6)
tests the stock window of a colony whose map is paused. Instance A is the reference and B joins it. After every return
(the in-process rejoin, B's process restart, and the reconnect after a server restart) the instance sends the speed
again, because the return resets its time speed vote and leaves the game paused.

## Scenarios and results

Expected verdicts on `next` at f1229a2 (the fix branch s0-fix adds the corrections below). The runs used the plain seed
and 18,000 ticks unless the row says otherwise.

| Command | Expected | Measured on the first runs |
|---|---|---|
| `run pair-run` | pass | pass, 342 s; B compared 571 of 571 windows. On 1cacb06 (the v0.1.1 login, protocol 5710): pass, 340 s; B compared 563 of 563 windows. On 78af90d (the v0.1.1 quality-of-life branch): pass, 334 s; B compared 564 of 564 windows; `syncstats.log` has no `unparsed` block; each `status` poll prints four lines (`Server`, `World`, `Ticks`, `Players`) |
| `run pair-run --seed mf` | pass | pass, 339 s; B joined through the `join-faction` verb, so no faction window could open; no window besides `Dialog_MessageBox` appeared |
| `run fault-trace` | desync (`monitor`, `client`) | On 78af90d: desync (`monitor`, `client`), 92 s; B's zip `Desync-01.zip` holds 8 files including `local_traces.txt` and `host_traces.txt`; no unknown error with the six-button Desynced window. First runs: desync, 96 s; first difference in the window at tick 2971; B's zip holds `local_traces.txt` and `host_traces.txt` |
| `run fault-trace --mode Log` | desync (`monitor`) | desync, reason `Trace hashes don't match` |
| `run fault-count` | desync | desync, `Wrong random state for the world` at tick 2971 |
| `run fault-count --mode Log` | desync (`monitor`) | desync, the same reason. From v0.1.2 the rig writes `heal = false` for a server that knows the table (row R-HEAL2, "Desync healing rows") |
| `run joinpoint` | pass | pass, 344 s; 9 console lines and 9 `Join point started` lines, each within 0.031 s |
| `run autosave` | pass | pass, 341 s; 3 join points about 126 s apart |
| `run rejoin` | pass | `inconclusive` (`paused`) before the speed command after the return; rerun pending. On 78af90d: pass, 336 s; B rejoined in process at timer 6,426 and again after its restart; `comparedTicks` 18,067 |
| `run restart` | pass | `inconclusive` (`paused`) before the speed command after the return; rerun pending. On 78af90d: pass, 343 s; the server restarted at timer 9,073 and both instances reconnected |
| `run replay-twice` | pass | pass, 28 s; registry note `restored 8 values` |
| `run pair-run --password` | error (`window`) | error, 149 s; the detail names `LoginWindow`. On 1cacb06: error, 142 s; the detail is `a: LoginWindow for 105 s`. The server log holds the start lines for a plain text password and a weak password and never the password itself. On 78af90d: error, 142 s; the detail is `a: LoginWindow for 105 s`; no `Keep trying` text appears in any log |
| `run hosted` | pass | pass, 334 s on 1cacb06; B's last beat: timer 18,000, `valid` 17,941; `comparedTicks` 17,348. On 78af90d: pass, 335 s; `comparedTicks` 17,341; no server process, so no ready event |
| R-READY (the `restart` run) | pass | pass on 78af90d: `server.log` holds, for each of the two starts, one `Event server.started: The server started on build 0.1.0+78af90d.` followed at once by one `Event server.ready: Build 0.1.0+78af90d is ready. Friends can join.` (harness servers run pin Off without accounts); the `pair-run` log holds the same pair once |
| `run pair-run --mixed` | pass | not run (needs the owner window) |
| `run joinpoint --seed mf` | pass | pass, 346 s; 9 and 9 lines |
| `run autosave --seed mf` | pass | pass, 340 s; 3 join points |
| `run lag-stall --seed mf` | pass | pass, 378 s; the server log has one `too far behind` line naming B, then `no longer waiting for HarnessB` with `(the wait rule)` 18.9 s later (the text says 20 s) and `waiting for HarnessB again` 3 s after the stall ended; B's log has `catching up by itself, 1215 ticks behind` |
| `run lag-joinpoint --seed mf` | pass | `inconclusive` (`error-unknown`, `error-one-sided`) on 40c2840: B printed the batch mode `Verse.Text` GUI line once, after its rejoin. The join point started 5.249 s after the stall against the 5 s bound. The cause was the rig's slow loop pass, which a separate branch fixes; the 5 s bound and `DelaySeconds` 1 stay. Every other check holds |
| `run stock-view` | pass | pass, 371 s on 10f2d1a; B's last `stock` line: `settlements=1 guard=0 failed=0`, 46,750 refreshes in 29 lines |
| `run stock-view --seed mf` | pass | pass, 361 s on 10f2d1a; 9 join points; B's last `stock` line: `settlements=1 guard=0 failed=0`, 28 lines |
| `run stock-view --mixed` | pass | not run (needs the owner window); A's last `stockwindow` line should show `opens` of at least 2 and `open=true` |

Notes on the table:

- Rows `rejoin` and `restart`: on the first runs the rig ended them `inconclusive` with the reason `paused`, three runs
  of three. The reference opinions stopped at the tick of B's `PlayerCount` command, the command that brings B back
  after a time speed vote reset for B. The beats kept counting, but a paused game keeps its timer and beats running and
  makes no opinions, so the beats do not show that the world ran. The scenarios therefore send the speed again after
  each return. Whether a reconnect should leave the game paused is an upstream vote rule; the owner decides if it
  matters for the friends' server.
- Row `--password`: a joining client on a standalone server shows `LoginWindow` (`ClientJoiningState`), with
  `ConnectingWindow` open behind it. `GamePasswordWindow` belongs to a hosted game. The rig names the blocking window
  and names `ConnectingWindow` last, also when the window limit fires on it first. From protocol 5710 a server with a
  password awaits a login start and a proof, and the game shows the same windows. The harness still writes the plain
  `password` key, which loads with the start lines of `ServerPasswordSetting` (`PlainTextLine`, `WeakLine`). The rig
  cannot type a password, so no row covers a typed proof.
- The windowed rates of `--mixed` and `--windowed` are not measured yet.
- Rows on 78af90d: the server's `ready` event comes from the harness server's own start, and rows with a hosted game print no ready event. After the six runs each instance's `Config\Mod_Multiplayer_Multiplayer.xml` still holds `autoReconnect` false, `autoResync` false and `saveOnQuit` Never, so the rejoin target write keeps the pinned values.
- No row covers `Keep trying` and the pin wait (harness servers have no accounts and run pin Off, and the rig cannot type a password), the `Join <server>` menu click, the `Make a report` clicks, `status --json` (smoke check 54 covers it) and the planned-list chat line in a running game. A row worth adding later is R-PINWAIT: a server with pin On and accounts where B waits with `Keep trying` until A, an admin, joins. It needs rig support for accounts and a saved login. Until then `Keep trying` and the pin wait are manual staging checks.

## Desync healing rows

From v0.1.2 the server heals a player whose game differs from the reference: in `Log` mode it tells the player in the chat
and reloads it from a fresh join point that the reference makes. The setting is `[desync] heal` (default on) in
`settings.toml`, with `healsPerHour`. Every `--mode Log` row writes `heal = false` when the installed build's server knows
the table (see the option `--desync-table` above), so the older Log rows keep their meaning. The rows below write
`heal = true` and refuse a build whose server lacks the table (`error`, `start`, with the detail `the row needs a server
with the [desync] table (heal), and the installed build's server lacks it`). R-HEAL2 judges only a build whose server knows
the table (the probe or `--desync-table on`); on another build the row does not apply and the run is the older row.

| Row | Command | Expected verdict | Exit code |
|---|---|---|---|
| R-HEAL1 | `run fault-heal --mode Log` (18,000 ticks, about 340 s plus the heal) | `pass`, detail `healed at join point J` | 0 |
| R-HEAL3 | `run fault-heal-twice --mode Log` (24,000 ticks) | `desync` `monitor`, detail `cap held at second fault` | 1 |
| R-HEAL2 | `run fault-count --mode Log` and `run fault-trace --mode Log`, on a build that knows the table | `desync` `monitor` (the older row) | 1 |

A violation of a heal row is the row's own check failing: the verdict is `fail` (exit 5, the code of every row check) with
reason `heal` (`heal-off` for R-HEAL2), the first violation and the count in the detail, and every violation as a `heal:`
(`heal-off:`) finding next to the monitor's own findings. A heal row that ended in a rig error, a crash, a hang or a pause
keeps that verdict, and a desync file written by a client keeps `desync` (`client`). The exit code alone therefore tells a
correct product from a wrong one: R-HEAL1 is 0 and anything else is wrong; for R-HEAL2 and R-HEAL3 1 is right and 5 is wrong. A heal violation is reported
as `fail` even when the run would otherwise read `inconclusive` (for example on coverage) or shows another finding, such as the
monitor's own differs lines; only a rig error, a hang or a pause (the run did not reach its end) and a client desync file
(`desync`, `client`) keep their own verdict.

`fault-heal` is the `fault-count` plan with digests on both roles and the server settings `heal = true`, `healsPerHour =
3`, with one change: B's fault comes 3,000 timers after B's first playing frame (`timer += 3000`, which counts from the step before it: on B that is the last of its steps before the fault, which are the resume watchers, the join and the speed steps, so the baseline sits a frame or two after B's first playing frame), not at the absolute timer 3,000. On the slow rig B plays about 90 s after A, and an absolute fault then fired at the join (tick about 5,000). B writes the timer it applied the fault at in the `fault` event, and the oracle judges the windows below around that timer (`HealCheck.FaultTimersOf`); on a fast rig that timer is still about 3,000. It refuses `--mode Report` and `--mode Off`, because the healer acts only while the desync check is in `Log` mode. The
instances run to the end: the first `differs` line, the first digest difference and the diverged flag of the fault do not
end the run, and the verdict leaves them out when the heal check passes. A desync file written by a client still ends the
run.

On every seed B carries the resume watchers of A before its fault, because a reload that lands after B's speed steps leaves B
paused (rig round 2, rig A, B joined at timer about 1,090). The documented runs name no `--seed`, so they run on `plain`
(one map, no async time): there B gets `resume-paused world <speed>`, which reads the highest `DesiredTimeSpeed` of the maps; on
an async seed it gets one `resume-paused <map> <speed>` per map. A's own watchers are unchanged (a seed with two colonies
only). The watchers sit on the runner's game object, which the in-process rejoin keeps. The gate is armed by B's speed
steps (it reads nonzero), and a read of Paused after the reload while the gate is armed sends the plan's speed once. Nothing
is sent while B is not `Playing`, so no speed command lands inside the reload. The speed is not judged by any heal check
(the checks read windows, join points and digests), so a resend changes only the pace of B. Each resend writes a
`letterpause` event on B, which is evidence only and adds no check to R-HEAL1. Whether the world read really shows Paused
after B's reload on `plain` is confirmed only by a rig run: if the `letterpause` event is missing after the reload and the row
ends `Paused`, the watcher did not see it.

**R-HEAL1 checks, all required.**

1. Server log, in this order: one `differs` line for B naming the reference A and the reason `Wrong random state for the
   world` in a window starting at tick 2,971 to 3,030; one heal line that B drifted and is checked in 10 seconds; one `Join
   point started` line by A; a timing line for that join point with the cause `desync`; one `Join point completed` line; one
   heal line that B is asked to reload from that join point; and after it exactly one `matches reference` line for B, at the
   tick of the join point or later (B reloads at that tick, and the monitor compares the windows of a join point's own tick
   with that tick, so the first window of B after the reload can carry it). No second `differs` line for B, none for A, no heal line that leaves the player as it is,
   no `Join point aborted` line, and no other heal line.
2. Chat: B's chat events hold exactly one line that says its game drifted at the tick of the `differs` line and that the
   server reloads it now, and B rises to `playing` again after it. A's chat events hold no such line, and B is not told that
   the server could not reload it.
3. The reload: the server sends B its world exactly once after the reload request (the line `Timing: world for B built in`)
   and sends A none, and neither instance restarts its process. The `playing` events are not counted: a catch-up also
   makes `Playing()` fall and rise, while the world line is written only when a player joins or rejoins.
4. No rollback of the reference: the level 0 timers of A's `digest.log` rise strictly over the whole run.
5. Equal digests afterwards: from the first tick after B's first `playing` event after the chat line to the end, A and B
   agree at every level 0 tick and every level 1 sample, over at least 3,000 compared ticks. B's lines before its reload
   (the drifted stretch the reload repeats) are left out of that comparison. The first difference of the whole run lies at
   or after tick 2,971.
6. A dropped `Sync`, `Designator` or `DebugTools` line for B between detection and reload (the hold) is allowed and not
   required. B's plan sends none of them in that stretch: the fault verb sends no command, and its speed steps are time
   speed commands, which the hold lets through. The chat line that tells B its order was not sent is not a violation either.
7. The last `syncstats` poll holds a segment of B that opened at or after the join point and compared at least one window,
   and B's player line reads `diverged=false`. The v0.1.3 stats book clears the flag at B's first clean window after the
   reload and keeps the tick of the last divergence (`diverged=false at=<fault tick>`); the segment says B was compared
   again and the cleared flag says the book saw it. A poll that still reads `diverged=true` fails with `the last syncstats
   poll still shows <name> diverged after the heal`. **Control: a 0.1.2 server** (the `v0.1.2` release build of the server,
   which never clears the flag): this check reads RED on it by design, and the row's other checks hold. The rig operator gets
   one by running the row with the server of the `v0.1.2` release (its published folder or `git worktree add` of the tag, then
   `dotnet publish Source/Server/Server.csproj`) in place of the branch's server; run it once to record the RED, then
   run it on the branch's server for the GREEN. R-HEAL3 does not read the flag: its second fault leaves B diverged again by
   design. `status.json` holds `desync.healed` 1 and `desync.heal` true.

The server texts are those of the merged drift healing (int/v0.1.2, merge 7c5354a0), all in the `HealTexts` block of
`Source/Harness/HealCheck.cs`: the healer's own first line says `drifted from`, and `differs from reference` is the sync
monitor's phrase only. A heal line the row does not know (a `why` such as `the heal failed with ...`, the majority guard, a
timeout) is a `heal:` violation that shows its text, and so is the chat line that tells B the server could not reload it.
The join point timing line (cause `desync`) is written by every harness server: the server host sets its timing state in
`OpsModule.AfterLoad`. B's `playing` event after the reload and its `chat` events come from the driver: the server's reload
request runs the same `Rejoiner.DoRejoin` as the `rejoin` verb, and the chat watch keeps its cursor while the client object
lives.

**R-HEAL2 checks.** On a `Log` run of `fault-count` or `fault-trace` whose server knows the table, the rig judges the off
switch: the server log holds no heal line, the server sent B its world once (no reload), and `status.json` holds
`desync.heal` and it is false (a missing file or field is a violation: the merged server writes the file every 5 seconds
and always writes the field). A violation is a `heal-off:` finding and the verdict `fail` `heal-off`.

**R-HEAL3 (`fault-heal-twice`).** The `fault-count` fault runs on B 3,000 timers after B's first playing frame (`timer += 3000`) and again 8,000 timers after the first fault (`fault-count-later 8000`, which waits for the first fault's timer plus the distance: a `timer +=` step would count from the speed step before it), so the second fault is at B's join + 11,000 and a slow join keeps their distance (B4 reached no second fault in round 1; the windows below are around the timers B wrote with the faults). The run is 24,000 ticks, so both faults, the cap decision and the compared ticks fit after a join about 5,000 timers late, with `heal = true`
and `healsPerHour = 1`; the refusals are those of `fault-heal`. The first fault is judged by checks 1 to 3 above (up to the
second `differs` line). Then: a second `differs` line for B in the window 10,971 to 11,030; one heal line that B drifted
(checking); exactly one cap line (B is left as it is, it was reloaded 1 time in the last hour) and no other heal line;
exactly one chat line to B that says the server has reloaded it 1 time in the last hour and leaves it as it is; no second
reload request, no second join point and no second world sent to B; `status.json` as in check 7; and the digests of A and
B agree from the reload to tick 10,999 (over at least 3,000 ticks). The instances run to the end, because the cap line comes
10 seconds after the second `differs` line. The verdict is `desync` (`monitor`): the second `differs` line stays a finding,
and the verdict detail reads `cap held at second fault` when every check holds.

Why the second fault is at 11,000 and the run ends at 18,000: at about 53 ticks a second the first fault is seen at tick
3,030 to 3,090; the heal waits 10 seconds, makes the join point and sends the reload, and B loads and catches up within
about 50 seconds, so B plays again by tick 6,500 at the latest (tick 5,000 at 30 ticks a second). The second detection is
only handled once B has rejoined and compared a window again (a player in the reload phase ignores a new difference), so
the second fault comes well after that: 4,500 ticks (about 85 seconds) later, which also leaves 4,500 compared ticks for the
digest check, which asks for 3,000. The cap decision is taken 10 seconds after the second detection and before the 60 second
spacing of heal runs, so the cap line and its chat come about 530 ticks after the fault, at tick 11,600 at the latest; the
run ends at 18,000, 6,400 ticks (about 120 seconds, 210 seconds at the slow pace) later.

The Paused limit of both heal rows is 240 s (`HealPausedSeconds`, four times the default 60 s), because a reload on the slower rig took over 60 s while no reference opinion came (rig round 2, run B4r: the last opinion at tick 8,641, the verdict `Paused` at clock 11,837). The Hang limit stays at 60 s and `RigTimings.Scaled` is not changed.

Wrong products, and how the rows read them (all `fail` with exit 5):

| Wrong product | Reading |
|---|---|
| No message to B | check 2, `heal: expected exactly one chat line` |
| No reload (the healer is off or never asks) | the heal lines, the chat line and the world line are missing: `heal:` findings |
| Digests still differ after the reload (it reloads from the wrong state) | check 5 |
| The reference A is reloaded, or reloaded instead of B | check 3 (a world line for A, none for B) and check 4 |
| B is reloaded twice | check 3 (two world lines) and check 1 (a second asked line) |
| A heal although `heal = false` | R-HEAL2: `heal-off` (a heal line, a second world line for B or `desync.heal` true) |
| No cap: B is reloaded at the second fault too | R-HEAL3: a second asked line, a second world line, no cap line and no cap chat line |

R-HEAL1 and R-HEAL3 need no control build: each wrong reading is a unit test of `HealCheck`. The one exception is R-HEAL1's
cleared-flag check (check 7), whose control is a 0.1.2 server, which never clears the flag. R-HEAL2 is its own comparison with
R-HEAL1 on the same build. All three rows are unproven until a rig run.

## The lag scenarios

`lag-stall` and `lag-joinpoint` run on the `mf` seed with the server table `[lag]` and `waitSeconds = 20` (the scenario
writes it through `ServerSettingsSpec.ExtraToml`, which takes tables only). The plan verb `stall <seconds>` (1 to 59)
runs on the Unity main thread: it writes `stall seconds=<s> timer=<t>`, flushes the event file and calls `Thread.Sleep`.
The game neither ticks nor sends while it sleeps, and LiteNetLib's own threads keep answering pings, so the server sees
a slow player and no leave. A stalled instance writes no `beat`, so both stalls stay well under the 60 s `Hang`.

- `lag-stall`: B stalls for 40 s at timer 6000. The server holds the clock for 20 s, skips B, and B catches up by itself.
- In `lag-stall` B's vote at the stall (timer 6000) is speed 2: S0's shared B steps vote speed 2 from timer 4500 and
  the run's speed 3 from timer 9000. The server timer runs at about 60 ticks per second whatever the vote, so the checks
  do not change.
- `lag-joinpoint`: A stalls for 30 s at timer 6000. The rig action `ConsoleAfterEvent("a", "stall", 1, "joinpoint")`
  sends `joinpoint` to the server console one second after the rig first reads A's `stall` event. B votes speed 2 at
  timer 6300, a command given while the join point is pending, so the join point's command log is not empty. B rejoins
  at timer 12000.

`held-reload` runs on a seed with two colonies and async time (`two-colony`; the default is 6000 ticks). Its marks count
from the seed's start timer S like those of every scenario that does not make a seed ("Marks count from the seed's
start" below), so the timers named here are offsets and the plan fires them at S plus the offset. After the generic
speed steps at n / 4 and n / 2, B sends `speed 0 <its own map>` at S + 3300, the console sends `joinpoint` at S + 3600,
S + 3900 and S + 4200, and B resumes the map at S + 4500. A map that is paused across a join point must take no tick
from the reload (`fix/load-tick-paused`). The maintainer reads the level 0 lines of both digests and the history generations:
map 1's tick count and random state (`m1=<ticks>:<state>`) stay constant from the first line after the hold to the last
before the resume on A and on B, and every generation's `maps/1.dat` holds the same `mapTicks` and `curWeatherAge`,
while map 0 and the world keep rising by their rate plus one at each join point's start tick.

The monitor's reference moves to B while A is skipped (J1), so the verdict's `oracle.players` list shows B's segments
against A only; A's segment against B is in `syncstats.log`. Coverage rule 1 of the verdict still checks every segment of
the final poll, so the gap is only in the report of `verdict.json` (a player that is the reference in the final poll is
skipped there).

## Economy scenarios (stage 1, deliveries)

The plans of these scenarios name the ids of a seed by `$name` (`$aMap`, `$pod1`, `$bFaction`). The seed's facts
(`seeds\<name>\facts.txt`, `key=value` lines sorted by key) fill in every name they hold when `run` builds the plans; a
name they lack stays in the plan for the runner, which binds it during the run (`$bMap` after `bind-colony b`). A run
that needs a fact the seed lacks is refused with the name of the fact. The frame of EX0 and EX1 (spec 5.3) is a forced
join point, an autosave every minute and B's in-process rejoin at tick 9,000. After the rejoin B sends `speed v` and,
for a seed with async time, `speed v <map>` for each map of the seed (`ExchangeScenarios.ReturnSpeeds`; a scenario that
holds a map passes `0` for it).

**The seed chain.** Each run passes before the next starts.

1. `seed econ-a` (`econ-a-sync` for async time off), then `facts <seed run> econ-a`.
   The seed has 40 cargo stacks: cargo 1 is Steel 74, and cargo 2 to 40 come from official item defs (Core first, then
   the DLCs, each by defName ordinal), 5 each, that no pawn eats, takes, uses or burns. A def with a usable or explosive
   comp is left out.
   The beacon's power is a vanometric power cell (Core: `CompPowerPlant` at -1000 W, no fuel, size 1 by 2), placed on
   terrain with the Medium affordance (`GenConstruct.CanBuildOnTerrain`) so a footprint cell lies within 4 cells of the
   beacon (the game connects within 6, `PowerConnectionMaker.ConnectMaxDist`).
   An earlier wood-fired generator burned out near map tick 204,650 and left every stock line at `groups=0`. A
   Cassandra solar flare still cuts the cell's power for its duration.
   Vanilla 1.6 forbids every Crashlanded starting item, so the colony's kit was food nobody could eat.
   The seed builder allows the kit's survival meals and medicine (`ColonyFood.KitDefs`) in single player before hosting
   (hosting copies the flags into faction A's allowed set) and adds 40 `MealSurvivalPack` in 4 stacks of 10 on free
   cells beyond the beacon's trade radius and 2 cells from the landing cell, so A holds 97 meals. The caravan's pawns
   take `MealSurvivalPack` in stacks of 10 beside the Pemmican 20 (not cargo, no bind), as many stacks as fit under the
   caravan's capacity with 1 kg to spare (worn apparel and weapons count, as the game's caravan mass counts them),
   spread over the pawns and no more than 1,000,000 ticks need. The first two colonists of the measured seed are an
   adult (35 kg) and a teenager (28 kg), so the capacity is 63.0 kg, 46.5 kg are carried and 5 stacks fit: 50 meals,
   30 and 20 over the two pawns, food for about 910,000 world ticks. A seed whose caravan's food then lasts under
   600,000 world ticks for its pawns at 1.6 nutrition a day each (foraging not counted) is refused before hosting
   (`ColonyFood.CaravanMeals`). The seed is refused there because every run ends near world tick 420,000: the caravan
   is formed near the start, the trade seed runs about 220,000 and one run adds about 170,000. The economy seeds start
   the game on difficulty Peaceful with storyteller Cassandra. The plan's `econ-seed-a` step takes the
   difficulty as its seventh argument (`EconSeedRules.DifficultyDefName`); the plain, mf and solo seeds go through the
   `seed` verb and keep Rough. Peaceful (Difficulties.xml) sets threatScale 0.1 and turns big threats, intro threats,
   violent quests and predators that hunt humanlikes off, so one raider no longer destroys the power cell. Only random
   small threats (at threatScale 0.1) can still send a threat letter, which is the one kind that pauses a map
   (`pauseOnLetter` is `AnyThreat`), so the economy runs may see no letter pause; the solo rows (Cassandra Rough)
   are the cover for the letter pauses. The caravan takes two of A's three starting colonists, so the
   seed builder adds one adult colonist of A's faction (generated in single player before hosting with a
   biological age of 20 to 40, spawned on the nearest free cell by the colonist at home and clear of the landing cell;
   `EconSeedRules.ColonistsToAdd`), and A keeps two at home. The kit stays as it was: no item is given or taken. The
   kit's `MedicineIndustrial` is allowed with the meals, for A in the seed builder and for B by `unforbid $bMap
   MealSurvivalPack,MedicineIndustrial`, so a downed colonist is rescued and tended; the `unforbid` event's `count`
   adds the medicine's stack counts to the meals'. The five cells `aWall1` to `aWall5` are the first free cells
   outside the beacon's trade radius, in radial order, that also accept a steel wall. The test is the
   yard's: a `Designator_Build` for `Wall` with `Steel` and the map current, `CanDesignateCell`, because marsh,
   shallow water and similar terrain refuse a wall (on the `-sync` map 4 of the first 5 free cells did, and stock-read
   failed at A's first build). The pick is `WallCells.Pick`; it takes the ring of 10.9 cells around the beacon first
   and a ring of 22.9 cells only when that holds fewer than five.
2. `run econ-seed-b --seed econ-a --debugmode` (9,000 ticks): B makes a colony 2 to 3 tiles from A's with
   `create-faction HarnessColonyB MealSurvivalPack:40`, binds it, allows its survival meals with
   `unforbid $bMap MealSurvivalPack,MedicineIndustrial` (before the yard), builds a walled yard with god mode and the
   server sends a join point; a passing run writes the seed `econ-ab` (`econ-ab-sync`). Then `facts <run> econ-ab`.
   B's kit and top-up are 97 meals, food for three colonists for about 1,091,000 map ticks. The run also ends with a
   console join point at its last timer (9,000), so the world the server saves (`server\Saved\world.dat`
   and the maps) is the world the facts describe. The clients keep playing `SeedGeneration.JoinPointGrace` (3,000)
   ticks past the last timer, so their end mark is 12,000. The rig learns the server's timer from a status reply every
   10 s, so the join point starts up to about 1,200 ticks after the mark (measured on the trade seed's runs at speed
   3), and the grace leaves two polls of margin. The server rewrites `state.bin` at every command-log save and at its
   stop, which comes after both roles hold the end mark, so `econ-ab` opens at the stop tick, at or after 12,000
   (about 12,000 to 12,400). The facts describe the last join point, which completes about 2,000 to 2,700 timer ticks
   before that start, and the seed replays the commands the clients played since then. The rig writes no seed (the
   run ends `error`, reason `seed`) when the last completed join point lies before the run's last timer or
   `state.bin` lies before that join point.
3. `run econ-seed-c --seed econ-ab` (36,000 ticks, 15 planned minutes with the grace): A's caravan walks to B's
   settlement, the server sends a join point 2 s after it arrives and another at the run's last timer, 36,000.
   Then `facts <run> two-colony-trade --export`, which refuses with exit 3 and writes nothing unless the facts
   hold `arrived` (`the caravan did not arrive`) and the server log holds a `Join point completed at tick <t>.` with
   t at least `arrived`; it then writes `seed.zip` (with both colonies), `seed.txt` and `facts.txt`. The facts
   (`aColonists`, `caravanMeals` and the rest) describe the world of the last join point, at or after 36,000 and
   completed about 600 to 1,250 ticks after it. The clients end at 39,000 (the grace) and the seed opens at the stop
   tick, at or after that (about 39,000 to 39,400), so the facts lag the seed's start by about 2,000 to 2,700 timer
   ticks and the seed replays the clients' play since the join point. Every `facts` run of `econ-seed-b` and
   `econ-seed-c` that has a `ticks` line in its `run.txt` first checks the generation (`SeedGeneration.Refusal`): the
   last `Join point completed` line of the server log must lie at or after the run's last timer, and
   `server\Saved\state.bin` (the stop tick) at or after that join point. Otherwise it exits 3 with a message that
   names both ticks and writes nothing. The two earlier runs of the chain stored their worlds at the stop ticks 9,397
   and 36,230, which lay 7,244 and 23,197 ticks after the join points the facts read (2,153 and 13,033; 21,779 on
   `-sync`); the check exists so that no seed hides that again.

**The fact `beaconPowered`.** Every `facts` run that holds the facts `aBeacon` and `aMap` and has the run's last saved
copy of that map (`server\Saved\maps\<aMap>.dat`) reads the beacon `OrbitalTradeBeacon<aBeacon>` in it and writes
`beaconPowered=true` or `beaconPowered=false` from its saved `powerOn` (the game leaves the field out while the trader
is on and writes `False` while it is off). The value is measured, so it replaces one the input seed's facts held. A
saved map without that beacon removes the fact; a run without a saved map, or facts without `aBeacon` or `aMap`, change
nothing. `stock-read` and `econ-seed-c` require the fact to be `true`: a missing fact is named like any missing fact,
and a `false` (or any other value) is refused before the run starts with a message that names the beacon and the map
(`BeaconPower.Refusal`). `pods-usable` and `econ-seed-b` need no beacon stock and do not require it. A seed made before
the power cell has no fact or a `false`, and is built again.

**The food facts.** Every `facts` run measures the food from the run's last saved maps and world, as it does
`beaconPowered`. For each colony whose faction and map the facts hold (`aFaction` and `aMap`, `bFaction` and `bMap`) and
whose `server\Saved\maps\<map>.dat` exists it writes `aColonists` and `bColonists` (living humans of the faction on the
map), `aHungry` and `bHungry` (those with a Malnutrition hediff) and `aMeals` and `bMeals` (the `MealSurvivalPack`
stacked meals that lie in the faction's allowed set, its `customFactionMapData` unforbidden list). With the fact
`caravan` and a `server\Saved\world.dat` it writes `caravanPawns` (the caravan's living pawns, read through its `Thing_`
references into the world's pawns) and `caravanMeals` (the meals in their inventories); a world without that caravan
removes both. The values are measured and replace ones the input facts held. A missing file, or a file that is no XML
text, changes nothing. `econ-seed-c` requires `caravanPawns` to be 2 or more: a caravan of one is immobilized by its own
inventory and gone when its pawn dies, so every caravan row would test nothing, and the run is refused before it starts
with a message that names the caravan (`ColonyFood.CaravanRefusal`). Expected at the trade seeds: `aColonists` 2 (A's
home colonists; the caravan's two pawns are not on the map), `bColonists` 3 or more, `aHungry` and `bHungry` 0,
`caravanPawns` 2 and `caravanMeals` fewer than the 50 the seed starts with, because the pawns eat on the way (about 46
at the first export of the earlier seeds, and fewer the later the world is stored).

The `quit-window` verb (item 4 part 1; a plan step, in `PlanVerbs.ArgCounts`, no arguments) calls `Application.Quit()`,
the call that the window's close button and Alt+F4 end in, so the client's `Application.wantsToQuit` gate decides. It
writes `quit-window` (`state`, `flow`, `batch`) first. If the gate runs and keeps the process alive it writes
`wants-to-quit` (`decision` Begin, Ignore, QuitNow or Allow, and `flow`) and finishes. A gate that never asks fails the
step within 5 s with `quit-window: Application.wantsToQuit did not fire within 5 s`. When the gate lets the quit
through, the process ends before the verb can write; the line `Quit save: the game asked to quit (standalone ..., flow
...): <decision>.` in `Player.log` then shows that the gate ran. The spike plan for a role is `when playing do
quit-window`; run it once with a batch role and once with a windowed role (`--windowed`), and press the window's X and
then Alt+F4 in the windowed one, and hold Alt+F4 for a second in a run with a quit save under way: a request in the
first second of the flow is refused (`Ignore`), so the repeat of a held key does not cancel the save. A gate that fires
on `Application.Quit()` and on both keys needs no fallback; if it does not fire for one of them, part 1 ships without
the gate for that path and the friends keep the menu-only instruction. The harness instances run with `saveOnQuit`
never, so the gate lets the quit through in the spike and starts no quit save; a row that tests the quit save sets
`saveOnQuit` to `WhenLast` for its role.

The leave list (item 4 part 2) shows before a player leaves a standalone server: the caravans of their colony with their
goal and food, its transport pods in flight, its people on a map whose parent is another faction, and the open
sessions it owns. The runner writes it once before every `quit-save` and `quit-window` step as a `leavecheck` event
(`via` the step's verb, `count`, `kinds` the distinct kind names `caravan`, `pods`, `away` and `session` in item order
or `none`, and `text` the item texts joined with ` | `, only when `count` is above 0). The `leavecheck` verb (no
arguments) writes the same event with `via=verb` and finishes at once. While the list window is open, a batch instance
writes `leave-anyway` (`count`) and presses Leave anyway, so a plan never waits on the window; a windowed instance
leaves the window to a person, unless the step is `quit-save anyway` (the one optional argument of `quit-save`: it presses Leave anyway on a windowed instance too; `sitter-refuse` uses it, rig round 8 S2). The `split-open caravanId` verb opens the game's split dialog for the caravan, as its
gizmo does; the mod turns it into the synced caravan splitting session, and the step finishes once the world holds one
(limit 30 s). The `leave-split` scenario (`run leave-split --seed two-colony-trade`, 6,000 ticks, `saveOnQuit`
`WhenLast`) proves the list: B leaves first and its `leavecheck` reads `count=0 kinds=none`; A's `split-open` step is
`ok=true` at 4,800, A's `leavecheck` with `via=verb` reads `count=2 kinds=caravan,session` with `Caravan splitting is
open` in its text, A's `leavecheck` with `via=quit-save` has the same two items, a `leave-anyway` event follows, and
A's `Player.log` has `Quit save: ended as Done` or `ended as NotNeeded`. Each role marks `end` at the main menu after
its quit save and quits when the rig ends the run, since a role whose process exits before every role marked `end` ends
the run as a crash. Which ways out show the list is one switch, `LeaveCheck.ShownOn` (default: the menu's quits, the
waiting box, the window's X and Alt+F4). Without `LeaveEntry.CloseRequest` the close gate starts the quit save as part 1
does.

The `quit-window-spike` scenario (`run quit-window-spike --seed two-colony-trade`, 4,800 ticks, `saveOnQuit`
`WhenLast`) puts the `quit-window` verb into a plan. B joins its faction, leaves through its quit save 600 timer ticks
after it plays (it ends `Skipped` while A plays), marks `end` at the main menu and waits there. A plays alone, marks
`end` at 4,800 and then runs `quit-window`, so its gate decides on `Application.Quit()` as the last player. The end mark
comes first, because the process quits to the OS at the end of the quit save; the rig reads the marks within a quarter
second and waits its 20 second grace for the exit. A batch A writes `leavecheck` with `via=quit-window` (the seed's
caravan), `quit-window`, `wants-to-quit decision=Begin` and `leave-anyway`, and its `Player.log` has `Quit save: the
game asked to quit (standalone True, flow none): Begin.`, the quit save's answers and `ended as Done` or `ended as
NotNeeded`, and a last gate line ending in `Allow.` With `--windowed` the list waits on A's window for a person, who has
the grace to press the window's X (a press in the first second of the list is ignored, a later one leaves) or Leave
anyway. No rig action sends a close request to an instance window yet.

The hold check's H1 (item 4 part 3) accepts a pause with the reason `hold`, `start` or `leave`. A `leave` pause comes
when the last player asks for their quit save, before their last digest line, so for an absence that a `quit-save` step
began the check looks for the pause from that step's `timer` on (the last `quit-save` event of the session the role
left); for any other absence it looks from the leave on. A pause before the leave gives `leak` 0.

The `resume-paused` verb (plan steps, in `PlanVerbs.ArgCounts`):

| Verb | Does | Writes |
|---|---|---|
| `yard-build mapId wallDef stuff [nowait [optional]]` | builds a 7 by 7 wall square nearest the map's center on free cells whose 24 border cells all accept the wall (the designator's check, so marsh and shallow water are skipped), and waits for all 24 walls; the search runs outward from the center: the game's radial list (cut at radius 50 by the verb) first, then the cells past it to the edge of the map, so a map whose near squares are taken gives a farther one. With `optional` (after `nowait`) a map with no square left writes `yard-none` (`map`, `timer`) and the plan goes on; without it the verb ends the run with a plan error. P7 (`pair-long`) uses `optional` for every yard after a role's first, because the 120 by 120 map of the two-colony seed holds fewer than eight yards | `bind` of `yardX`, `yardZ`, `yardWall`; `yard` (`x`, `z`, `wall`, `timer`); `yard-none` |
| `unforbid mapId Def[,Def]` | waits until the map holds no falling `DropPodIncoming`, no unopened `ActiveDropPod` and spawned stacks of the defs, then calls `SetForbidden(false)` (the gizmo's call, synced as `CompForbiddable.Forbidden`) on each spawned thing of those defs not yet in the player's faction's allowed set, and finishes when all are in it (a direct write would desync `m<id>.allowed`) | `unforbid` (`map`, `faction`, `things`, `count`) |
| `stockpile mapId target` | a stockpile designator over the cells the target names that accept one. The target is a beacon thing id (the cells around the beacon, as its own make-matching-stockpile call takes them), `goods:Def` (the cells that hold things of that def), one cell `x,z` or the rectangle `x1,z1,x2,z2`; finishes when the first of those cells lies in a stockpile zone | |
| `deconstruct mapId Def` | god mode on first; the game's deconstruct designator on each building of the def that belongs to this client's colony (god mode destroys it at once); finishes when none is left | |
| `expect-stock factionId minReadout minGroups [minUnpowered]` | refreshes a new stock view of the colony; the check holds when the view reads at least `minReadout` stockpile rows and `minGroups` beacon groups over its settlements, and, with the fourth argument, at least `minUnpowered` trade beacons without power. A refresh that hit the region guard keeps the previous goods, so a failing check looks again on the next frames (up to 5 more) before it is judged; each check writes one `check` event, and the text names the guard hits and each settlement's state. On EX0 (`stock-read`, no stockpile zone) the readout stays 0, so use `0` for `minReadout` there | `check` (`verb=expect-stock`, `ok`, `text`) |
| `wait-stock factionId minReadout minGroups waitTimers` | `expect-stock` that looks again, about twice a second, until the check holds or `waitTimers` timers have passed, then judges (the check is written under the name `expect-stock`). A check that holds at once passes at once. `stock-paused` uses it for A's reads of B's colony, 9,000 timers, because B can play tens of seconds after A on a slow rig and make its stockpile after the absolute timer of the read (rig round 1, B7). |
| `fault-count-later timers` | The `fault-count` fault again once the timer is `timers` past the timer of the first fault this process applied (it throws when none came first). A `timer +=` step counts from the step before it, so `fault-heal-twice` times its second fault from the first with this verb (rig round 1, B4). |
| `create-faction name [Def:count]` | the sidebar's flow; the item joins the first starting pawn's possessions (stacks of at most the def's stack limit) and travels in the synced `CreateFaction` command | `colony` |
| `resume-paused mapId\|world\|all speed` | finishes at once; a watcher sends `speed` again for the map (or the world) when its `DesiredTimeSpeed` reads Paused, once per pause; `all` (async seeds only, and no `speed 0 <map>` hold from the other role) keeps one watcher per open map, adding one for each map that opens later | `letterpause` (`map`, `mapTicks`, `timer`, `letter`) |
| Command | Seed | Expected |
|---|---|---|
| `run stock-read --seed two-colony-trade --debugmode` (`--mixed` adds `stock-open` on A) | `two-colony-trade` | pass; B's last `stock` line `settlements=1`, `groups` at least 6, `failed=0`; the `guard` count is reported |
| `run stock-paused --seed two-colony-trade --debugmode` (async seed only) | `two-colony-trade` | Beacon half on A: A makes a stockpile over its beacon's goods at 3,000 and deconstructs its `VanometricPowerCell` at 3,600; B checks `expect-stock <aFaction> 1 0` (the readout alone, which every build passes) at 4,100 only, and `expect-stock <aFaction> 1 1 1` at 4,100, 5,400 and 9,600. Readout half on B: B makes a stockpile over its survival meals at 3,000 and pauses its own map at 4,200; the join point comes at 4,500 and B's rejoin at 9,000, after which B holds its map at speed 0; A checks `expect-stock <bFaction> 1 0` at 4,100 (B's map still runs: the goods form of the stockpile verb counts, on every build), at 5,400 (after the join point) and at 9,600 (after the rejoin). A's watcher covers A's map only. The first player faction's counter is refreshed at load, so A is never the away colony. Pass: all seven checks true, digests equal, no new error line. Red: the build `8b9cd1ab2b3dc576d391ed18f4d9fb715781d212` holds the rig pieces of this row on next's product code (the harness verbs, the scenario and the `stock` event; `Mp.StockCounts` reports -1 for `beacons` and `unpowered`). On it the two checks at 4,100 that read the readout alone pass, and five fail: the three `1 1 1` checks of B (the dark beacon is skipped, and unpowered reads -1) and the 5,400 and 9,600 checks of A (B's paused map reads readout 0). Build and run it with `wsl -e bash tools/harness/build.sh 8b9cd1ab2b3dc576d391ed18f4d9fb715781d212`, `mp-harness prepare-build 8b9cd1a` and `mp-harness run stock-paused --seed two-colony-trade --debugmode --build 8b9cd1a`; the green run is the same command on the branch head A's three reads of B's colony are `wait-stock` (up to 9,000 timers): on the slow rig B plays about 90 s after A and makes its stockpile after the absolute timer of the first read, which read 0 (NoBeacon) in round 1 (B7); on a fast rig the reads hold at once. |
| `run pods-usable --seed two-colony-trade` | `two-colony-trade` | pass; every check true; `m<id>.allowed` equal on both instances |
| `run econ-seed-b --seed econ-a --debugmode` | `econ-a` | pass; B's yard is built, a join point follows it and another comes at timer 9,000; writes the seed `econ-ab` (the chain list above) |
| `run econ-seed-c --seed econ-ab` | `econ-ab` | pass; the caravan arrives, a join point follows it and another comes at timer 36,000 (the chain list above) |

**Letter pauses.** (The economy seeds run on Peaceful: only threat letters pause a map (`pauseOnLetter` is
`AnyThreat`), and on Peaceful the classic intro's incidents at 204,000 and 324,000 become Misc incidents (no intro
threats), so the economy runs may see no letter pause at all, and only random small threats remain. The watchers below
stay for the other scenarios and for those threats.) On the other difficulties Cassandra's classic intro sends a small
threat when a map's own tick reaches 204,000 and a raid at 324,000, and the mod pauses the map on such a letter. A paused
map stays paused until a player sends a speed again, and the world stops when the last map stops, so a plan that runs a
two-colony-trade map past one of those ticks ends in the rig's `paused` rule. Those two ticks are examples:
any map may open at any age, and A's watchers cover every map (in a run of `econ-seed-b`, colony B's new map got a
ThreatBig "Ancient danger" letter at map tick 12,042 and stayed paused). Role A's plans of every economy scenario, and
of `joinpoint`, `autosave` and `fault-count` on a seed with two colonies, therefore start `resume-paused`: once per map
of an async seed, or once for the world on a seed without async time. `econ-seed-b` makes a map during the run, so its
plan starts `resume-paused all <speed>` (`world` on a seed without async time), and the watcher adds a gate for each
map it sees open, colony B's included; B's plan carries none. The `all` form is for async seeds only (the verb refuses
it without async time, where a map speed command is ignored) and for runs where neither role holds a map with
`speed 0 <map>`, because a hold that B sends reaches only B's runner and A's `all` watcher would undo it. The watcher
reads `DesiredTimeSpeed` only, so a session pause (the clock stops and the speed stays) is left alone. A map reads its
own `DesiredTimeSpeed`. The world form reads the highest raw `DesiredTimeSpeed` among the maps, because
the world component's own getter skips a map whose rate multiplier is 0, and a trade, a ritual or a caravan form on any
map sets that multiplier to 0 on a seed without async time; with no map open it reads the world's own speed. It starts
disarmed, arms when the speed reads nonzero, sends the plan's speed once when the speed reads Paused, and arms again
when the speed reads nonzero. A plan step `speed 0 <map>` on the same instance holds the map and keeps the watcher off
until a nonzero speed has taken effect. The `letterpause` event names the latest letter that arrived at or before the
paused tickable's own tick as `<def>@<arrival tick>` (the archive sorts the letters of every map by their own map
ticks, so its last entry can belong to a map that is further ahead). It also fires for a pause that no letter caused,
such as the one after a time speed vote reset, and then the letter is an old one.

On a seed without async time, B's leave or return resets the time speed votes and the server pauses every map at the
lowest vote. The world watcher of A reads that as a pause and sends the plan's speed again, so the world runs while B is
away. The watcher also undoes the server's `pauseOnDesync` pause in Report mode, which does not matter because the rig
ends at the first finding.

**Marks count from the seed's start.** A scenario writes its marks as ticks of play: `timer >= 4500` is 4,500 ticks into
the run and `--ticks 18000` is a run of 18,000 ticks. The game and the rig compare them with the absolute timer, and a
seed opens at the timer where the run that made it ended (`state.bin`, which the server loads as its game timer; the
the stop tick of the run that made the seed: `econ-ab` opens at about 12,000 to 12,400 and the two-colony-trade seeds
at about 39,000 to 39,400, after the clients' end marks and about 2,000 to 2,700 ticks after the last join point the
facts were read from). `SeedInfo.StartTimer` is the later end of the last section of the seed zip's `info` entry, and
`StartShift` adds it to every `timer >= N` and `tick == N` step and every console action of the plan after the
scenario builds it. `timer += N` and event steps need no shift, and the plan's end tick, which sizes the run's budget,
stays the count. The runs that make seeds (`econ-seed-b`, `econ-seed-c` and `second-colony`) keep their absolute
marks: `econ-seed-c` sends its last join point at timer 36,000 and ends at 39,000 (the grace), so that its 15 planned
minutes (`Scenarios.PlannedMinutes` counts the grace of the runs that make seeds) stay inside the limit of 15. Later
scenarios on a seed that opens at 39,212 shift every mark by it as by any other start. The same shift applies to what
the rig reads back by timer: with `--checkpoints 3000` on a seed that starts at 9,119 the `savehash` steps run at
12,119, 15,119 and so on, the rig compares `save-12119.sha` and the later files (`Scenarios.CheckpointTimers`), and
`fault-state` puts its fault at start + 3,000.

`--checkpoints` and `--devmode` do not apply to the economy scenarios and the run refuses them.

## Reading `verdict.json`

`verdict.json` sits in the run folder `runs\<utc>-<scenario>\`, or `runs\<utc>-s<k>-<scenario>\` for a run in batch
slot k (see "Two runs at once"). Fields: `schema`, `scenario`, `result`, `reason`,
`build`, `profile`, `ticks`, `oracle` (mode, `epochs`, `lastReferenceTick`, `referenceChanges`, and per player
`expected`, `compared`, `dropped`, `lastCompared`, `diverged` and the `segments` against each reference), `errors`
(`known` and `unknown` counts per instance and for the server, `oneSided`, `logLimit`), `checks` (per role the `count` of
`check` events and the texts of the `failed` ones), `findings`, `coverage`,
`evidence` and `seconds`. S1 adds `digest` and `checkpoints` (see "The digest" and "Part B" below) and the reason
tokens listed under "New reason tokens".

| Result | Exit code | Reason tokens |
|---|---|---|
| `pass` | 0 | none |
| `desync` | 1 | `monitor` (the server's monitor reported it), `client` (a client reported it), or both |
| `inconclusive` | 2 | `coverage`, `paused`, `slow`, `stopped`, `owners-game`, `loglimit`, `error-unknown`, `error-one-sided`, `sim-error-one-sided`, `precondition` (a `precondition` did not hold; the detail is `<role>: precondition <name>: <key> <subject>: expected <text>, read <text>`, with `(and n more)` when several did not; a `leg` precondition ends the run so only when no check failed), `joinpoint-order` (the plan's console join point had not started and completed, in that order, before B's `rejoin` step), `late-start` (a role began playing more than 1,200 timers after its plan's first `timer >=` step, so its timed steps ran at once in a burst, after the other role's actions; see below), `view-unreached` (a presence row's plan did not reach every return of B; the returns it did reach restored the view), joined with commas |
| `error` | 3 | `start`, `hang`, `window`, `plan`, `version`, `crash`, `replay-missing` |
| `fail` | 5 | `check` (a check event of the scenario had `ok=false`; the detail is `<role>: <text>` of the first), `viewers-agree` (the two roles' raw viewer readings differ; the detail counts the differences that move a tick rate), `view` (a presence row's first `view` event after a return of B is missing or reads another value than `restored=map`), `log` (the server log lacks what the row expects: the faction list rows), `hold`, `link` |
| refused by the guard | 4 | the lines of the refusal |

- The order is: findings (`desync`), the rig errors (`error`), `inconclusive` (an unmet run-scope `precondition`, `joinpoint-order` and the other tokens above), `fail` (`viewers-agree`, `view`, `check`, `hold`, `link`, `log`, in that order), a run with only an unmet `leg` precondition left (`inconclusive precondition`), a presence plan that did not reach its returns (`inconclusive view-unreached`), `pass`. A run that
  ends `error` or `inconclusive` while checks failed keeps that result and its detail gains `; <n> checks failed`, so a
  check that failed because the run paused or hung never reads as a product failure. Only a run that ended cleanly,
  with every window compared and no unknown error, can be `fail`. A check line without `ok=true` counts as failed.
- **`inconclusive late-start`.** A plan's `timer >= N` step runs as soon as the timer is at or past N, so a role that finishes
  its join's catch-up long after N runs its whole plan in one burst, at a timer after the other role's actions: its
  `precondition` reads see the state those actions made (false `inconclusive precondition`) and its `check` reads fail
  (a false `fail check`). On rig B the joining role b played 270 to 295 s late (timer 57,500 against a first step at 42,795).
  The driver checks once, at the first `playing` frame of the process that started the run (a process the rig starts again
  after a quit is not judged): when the plan's first absolute timed step (`timer >= N`, with only `menu`, `playing`, `timer +=` and
  `tick ==` steps before it) has `N` more than 1,200 timers (healthy rig A runs reach +557, the smallest true late start is +2,354) behind that frame's timer, it
  writes `latestart n=<step> due=<N> timer=<playing timer> slack=1200`. It checks at the first playing frame, and not at each
  step, because a step that merely waited for a slow verb is no late start; the first playing frame is the one point where the
  run's own lateness is known before any step ran. A `timer += N` step before the absolute one does not hide it (v0.1.3). Plans whose timed steps are gated by an `event` step (the
  first step of a row that waits for an event) are never flagged, and a start in time or within the slack is not. The verdict
  ends the run `inconclusive`, reason `late-start` (first of the reasons), with the detail `<role>: step <n> (timer >= <N>) was
  due before <role> began playing at timer <T>, <T-N> timers late (slack 1200); ...`, and the same text as a `late-start:`
  finding. The finding stands below the desync rules (a digest, monitor or client desync still ends `desync`) and above the
  checks: a late role's failed checks end `inconclusive`, with `; n checks failed` in the detail. The rig errors (`error`)
  also outrank it, except `error plan`: a plan step that fails after a late start failed on state the late role read after
  the other role's actions (a caravan read `none`), so that run ends `inconclusive late-start` too, and its detail adds the plan
  error (`; plan error after it: ...`). The fix for a slow rig is on the rig (more speed for b, a longer lead-in); the guard only stops a late
  start from reading as a result.
- `paused` means the polled `lastReferenceTick` stood still for 60 s while the server clock moved and every instance
  played: ticks run and no opinion is made, as in a game paused by a letter or by a reset time speed vote.
- `hang` means a playing instance wrote no beat for 60 s while the server clock moved, or the server clock stood for 60 s
  while every instance played.
- `window` means a window that is not harmless (only `Dialog_MessageBox` is) stood for 120 s, or stood when the
  120 s phase limit passed (both limits times `phaseScale`). The detail names the role, the window and the seconds.
- `owners-game` means a `RimWorldWin64` process outside the harness root appeared during the run. The run stopped its
  instances at once, restored the registry values and says nothing else about the scenario. The detail names the game.
- `coverage` means one of four rules failed: a syncstats poll exists in every epoch, and the last epoch has a final poll;
  for every segment of a non-reference player `expected - compared` stays
  within `max(4, expected / 10)`; after each rejoin, reconnect and server restart the non-reference player compared at
  least one window (unless fewer than 600 timer ticks ran after it, and not flagged for a player that was the reference
  of the segments, or played alone, for all but under 600 timer ticks of its time after the event; without play spans
  its time runs from the event to the poll; `verdict.json` lists the pairs left out as `coverageSkipped`, with its
  reason: the player played under 600 ticks after the event, or is the reference of the epoch's last poll and compared
  no window after the event, or was the reference of the segments or alone for all but under 600 ticks of its time;
  a pair that compared a window after the event is not listed, and neither is any pair of an event less than 600
  ticks before the epoch's last poll: rule 2 does not apply to it); the last reference opinion is at most 300 timer
  ticks older than the server clock at the last poll. The constants are `Coverage.MinTolerance` (4),
  `Coverage.RestartGrace` (600) and `Coverage.StaleReference` (300). The first runs measured a largest gap of 3 and a
  largest final lag of 92 ticks, so none moved.
- `findings` lists what to report: a `desynced` event with its zip, a `differs` line.

## Evidence

A run that does not pass copies into `evidence\` of its run folder: the server's `server.log`, `syncstats.log`,
`Saved\`, `desyncs\` and `status.json` (never `history\`, which holds one world copy per join point), each
instance's `Player.log`, `events.log` and `MpDesyncs\Desync-*.zip`, and `run.txt`. `run.txt` records every input (build,
game version, seed, scenario, settings, launch modes) and, as `registry=<note>`, what the guard did to the registry.

## The guard, the registry and the firewall

- **Registry.** The key is `HKCU\Software\Ludeon Studios\RimWorld by Ludeon Studios`. Only its DWORD values are compared
  and restored (the session counter and id are binary and change at every start). The guard exports the key at the
  start. After the run it puts back the Screenmanager values that the instances wrote and deletes a value that the run
  added, which matters on a key that lacks them, such as a fresh install. Of 149 batch-only runs of 2026-11-16 and 17,
  96 restored six values and 35 eight, and every run whose instances loaded a game changed the key. The note in
  `run.txt` is `unchanged` (the instances never left the entry scene, as in the password run), `restored <n> values`,
  the same with `; the owner's game ran during the run` added, or `restore failed: <names>` (the pending snapshot
  stays). A run that died before its end leaves a pending snapshot. The next run restores it before it takes its own
  baseline, whatever else runs then, and keeps it as its baseline when the restore fails. A RimWorld process whose image
  can no longer be read and that the run itself started and killed does not count as the owner's game. With
  `concurrentRuns = 2` the runs share the key through a registry session (see "Two runs at once").
- **Firewall.** The harness changes no firewall rule. Both instances and the server bind to 127.0.0.1.
- **Hard exit.** Instances end with a hard exit, never Unity's orderly exit. Whether a windowed copy would use a registry
  key of its own through the product name in `app.info` is open (E7, below).

## Two runs at once

With `concurrentRuns = 2` in `harness.toml`, two batch-only rig runs run on this PC at the same time, each with its own
server, port range, run folder and instance folders. Set the key only once every harness build in use carries it: older
builds refuse it. Without the key, or with 1, the harness takes no new lock and writes no new file or line.

- **Slots.** A run takes its slot before it reads anything and keeps it until after its verdict. A batch-only `run` of
  a rig scenario takes batch slot 1 or 2: a shared hold of `harness.lock` plus `locks\slot-<k>.lock`. Every other run
  takes the exclusive slot, which is today's hold of `harness.lock`: `--windowed`, `--mixed`, `lag-stall`,
  `lag-joinpoint` (their checks are wall-clock bounds), `--exclusive`, `replay-twice`, `hosted`, `replay`, `seed`,
  `prepare-build` and `clean`. Each take is tried once: an exclusive run is refused while any slot is held, and a batch
  run is refused while the exclusive slot or both batch slots are held. Harness builds from before the slots take
  `harness.lock` the old way, so they count as exclusive.
- **Ports and folders.** Batch slot 1 uses UDP ports 30512 to 30521 and slot 2 uses 30522 to 30531; the exclusive slot
  keeps 30512 to 30531. A batch run's folder is `runs\<utc>-s<k>-<scenario>`. The run prints `slot batch<k> ports
  <first>-<last>` after `guard ok`, and `run.txt` gains `slot=batch<k>` (or `slot=exclusive`) and `concurrentRuns=2`.
  Take the run folder from the printed line `run folder <path>` or from `locks\slot-<k>.txt`. The newest folder in
  `runs` can be the other slot's run.
- **The `locks` folder.** `slot-<k>.lock`, `registry.lock` and `seed-<name>.lock` are lock files. `slot-<k>.txt` holds
  `pid|startUtc|runFolder` of the slot's latest run, and `registry.session` lists the runs between their registry start
  and end. Nothing in it needs cleaning: the OS frees a lock when its process dies, and a stale record exempts nothing.
- **Registry.** Batch instances write the owner's key as well, so every rig run with `concurrentRuns = 2` (an exclusive
  one included) joins a registry session. Its registry start and end hold `locks\registry.lock`. A run that cannot take
  it within 30 s ends `error` with the reason `start` (`registry.lock was held for 30 s`) before any instance starts. A
  run that starts while another run of the session lives writes that run's baseline back, keeps it as its own and notes
  `registryJoined=<snapshot>` in `run.txt`. Every run restores the values at its end, and only the last live run of the
  session deletes `registry.pending`; a run that ends first notes `; the session stays open for batch<k>`. A member
  lives while its harness process runs or while a game its pid file lists still runs. Compare the key with the baseline
  only when `status` shows no slot held and no session member: before that the other run's instances may write again.
- **The owner's game and `BUSY`.** Each run keeps its once-a-second look, so both runs stop at once when the owner's
  game appears, and a new run is refused while it runs. A game that a slot's run has just killed (listed in that run's
  pid file, no readable image, the same start time) does not count as foreign for the other run; a game with a readable
  image outside the root always does. `BUSY` stops both runs.
- **Seeds.** A rig run holds a reader lock on its `--seed` and a writer lock on a seed it writes (`second-colony`:
  `--out-seed`; `econ-seed-b`: `econ-ab` or `econ-ab-sync`) until after its verdict. `seed <name>` and `hosted
  --save-seed <name>` hold the writer lock of that name for their whole run, and `facts` holds the writer lock of its
  seed and a reader lock on the run's input seed while it writes. A conflict refuses with `refused: seed <name> is in
  use by another run`, exit 4. So two runs never write one seed, and no run replaces a seed that a live run reads.
- **One build.** Both slots run the build installed in the one game copy. `prepare-build` takes the exclusive slot, so
  no install happens while a run holds a slot. A workflow in a batch slot passes `run --build <short sha>` on every rig scenario run (never on `run replay-twice` or `run hosted`, which refuse it),
  because another workflow may install a build between two of its runs: the run then refuses with `refused: the
  installed build is <a>, the run asked for <b>`. `build.sh` may build another sha while runs go. `build.sh --force` on
  the installed sha deletes files a live server runs from, so never use it while `status` shows a slot held.
- **Mod sets.** `run --modset <name>` installs the set into the one game copy, which needs the exclusive slot. A run in
  a batch slot only verifies the installed folders and refuses with `the set is not installed in the game copy` (exit 4)
  when one needs copying, so run once with `--exclusive` after each import (see "Mod sets").
- **Timing figures.** A second run moves the feel and resource figures. Runs whose timing is evidence (the solo Night
  rows) run with `--exclusive` or with `concurrentRuns = 1`.
- **Sharing the rig.** Several runners that share the rig claim slots in a shared lock file: a line `slots=2`, then `exclusive=free`, `batch1=<workflow tag> <HH:mm> build=<sha>` and `batch2=free`. A
  workflow of batch-only rig runs takes one `batch` line, and both `batch` lines name the same build. Anything
  exclusive takes `exclusive`, which needs both `batch` lines free. `slots=1`, or no `slots` line, keeps one holder for
  any run kind. A runner checks that its own line is there before its first run and never edits another line; a slot
  refusal of the harness means the file and the rig disagree, so the runner stops and reports.

## Driver rules for plan steps (v0.1.3)

- **A step runs only while the client can act.** The driver neither begins nor polls a plan step (`PlanRunner.RunStep`)
  while `Mp.CanAct()` is false. `CanAct` is `CanActRule.Allowed(clientPlaying, MP.InInterface, LongEventHandler.AnyEventNowOrWaiting)`:
  a client that is not in its playing state (a menu, a join) is never held; a playing client acts only when the mod's
  `InInterface` holds (no tick, no command, no reload, no current long event) and no long event is waiting. The rule is
  `PlanCursor.Holds(..., canAct)` (false holds every condition kind) plus `CanActRule` (`Source/HarnessShared`). Why: the
  mod's designator, `SyncMethod` and `SyncField` patches send a command only while `InInterface` holds; with a join point's or
  an autosave's long event current they run the vanilla method locally, on one PC only. Rig-1207 `offline-hold` on rig B:
  A's `yard-build` ran inside A's join-point long event and wrote 24 blueprints on A alone, a desync the harness made.
  `Mp.Playing()` stays true during a join point, so it is not enough.
- **Exempt.** Tick steps (`when tick == N`) run in their own long event and never ask. The verbs `quit`, `quit-window`
  and `mark` are not held (they write no synced state, and a quit must end a stuck run). The poll of `quit-save` and
  `replay` is not held (it waits for the main menu, which has no interface).
- **Limits.** Time spent waiting for the client does not count against a verb's `LimitSeconds` (the verb's clock stands
  still while it is held). A step has its own bound: it fails with `waited N s for the client to be able to act` after
  300 s times `phaseScale` of waiting (`CanActRule.WaitLimitSeconds`), so a long event that never ends still ends the row
  as `error plan`. A step that is not yet due waits for free. A join point or an autosave holds for 5 to 7 s.
- **The belt.** A verb that writes through a synced designator or field throws `<what> outside the interface` when
  `MP.InInterface` is false (`Mp.RequireInterface`), so a local write ends the row `error plan` and never reads as a desync:
  `PodArgs.Designate` (`build`, `yard-build`), `build-free`, the fishing zone, `stockpile`, `deconstruct`, and the two
  field-watch writes (fishing zone values, transfer count). Every other synced verb is covered by the step gate above.
- **Late rig actions.** A console `joinpoint` that the rig sends more than 1,200 timers (`LateStartGuard.Slack`) after its
  tick writes a `late-start` finding (`rig action 'joinpoint' for tick T was sent at clock C, N timers late`): the rig holds its
  actions until every role plays, and a slow b makes the join points go out together, so the row's timeline is void. Only join
  points are judged: the healthy rig A sends them at most +573 late and the smallest true late send measured is +2,781. A
  start-shifted `faction add` (a `ConsoleAt` at the seed's start) is not judged: the rig sends it only after both roles play, so it
  is always +1,211 to +2,892 late on a healthy rig A (49 of 49 sends measured), and the label would end every such row
  `inconclusive`. The verdict ends `inconclusive late-start` when nothing worse happened (the row's checks still run); a desync
  still outranks it. The role guard also judges a `timer >= N` step that follows a `timer += N` step (the relative step only
  delays it); an `event` step before it still leaves the plan unjudged.
- **Known harness defects.** (1) A late b cannot test a row whose timeline is fixed: `offline-hold` needs b to be absent
  at S+6,600 and S+8,400, and a b that plays after them tests nothing (the verdict reads `inconclusive late-start`).
  (2) An absolute `timer >=` step that follows an `event` step is never judged late. (3) A `ConsoleAfterEvent` action is
  not judged. (4) Any other thing that writes simulated state from the driver's `Update` outside a verb (none known) would
  still run locally in a long event.

## Known errors

`tools/harness/known-errors.txt` lists the errors known to be harmless, one per line: `<scope> | <why> | <regex>`.
Scope is `batch`, `windowed`, `any` or `server`. The regex is matched against the first line of an error. A person
reviews every addition. Four texts mark a fault in simulation code and never enter the list: `Exception during ticking`,
`Map cmd exception`, `World cmd exception` and `!!! Tickable of`.

The scope may carry one modifier after a comma, `<scope>, one-sided` (for example `batch, one-sided`). An entry with it
may appear on one instance only, and a person adds it only for an error whose cause is local to the instance that logs
it. The one such line is the batch instance's `Root level exception in Update(): System.TypeInitializationException: The
type initializer for 'Verse.Text' threw an exception. ---> System.ArgumentException: You can only call GUI functions from
inside OnGUI.`, logged when a Spectator or a rejoining client draws the world view without ever running OnGUI.

**Known batch noise.** Every batch instance logs about 1,900 lines `Could not execute post-long-event action. Exception: System.NullReferenceException` (from `GlobalTextureAtlasManager.TryInsertStatic`, the null graphics device) per `Player.log` (1,917 in rig round 9; none in a windowed run). The first line of `known-errors.txt` (scope `batch`) matches it, so the error rule counts none of them and neither the verdict nor the error counts change; `KnownErrorsTest.TheRepositoryList_CoversTheProbesLines` pins the line for the batch scope and its absence for the windowed scope. A count of that size in a batch `Player.log` is not a finding.

The list holds eight lines: the texture atlas failure and the missing shader on the null graphics device, the Prepatcher
reflection-only assembly, the resolution line `Resolution too small (0x0), resetting UI scale to 1.5.` (or `... to 1.`;
one line per start of a joining instance; the instances that host a seed do not print it), the server's `SendRaw()`
line when a client leaves, the control channel line, the `Verse.Text` line above and the server's `Faction memory:
Owned, and no colony has a member.` line, which an Owned server prints at each start or reload while no colony has a
member (a fresh Owned server at its first start; by design; the list cannot tell a first start from a
later one). The server writes the control channel line at every start on Windows: `Control channel not started: the
control channel does not run on Windows.` A run whose only unknown server error is a Windows line of this kind is
`inconclusive` and no harness bug: propose the line to the owner.

A row can also know an error for itself alone, in code and not in the list (`RowKnownErrors` in `Source/Harness/KnownErrors.cs`),
when the row's own failed check says the same and must be the verdict: R-SIT6 `sitter-guards` knows `Sitter guard ... is not
applied: ...` (a missing sitter guard), so that run ends `fail check` and not `inconclusive error-unknown`. Every other row, the
server and the replays count the line as unknown.

The plan step `expect-no-error` counts every error, known or not. Its form `expect-no-error unknown` leaves the known
ones out. For it the rig writes `known-patterns.txt` beside each instance's plan: the patterns of the entries whose scope
covers the instance's mode (`batch` or `windowed`, and `any`; never `server`), one per line. The driver reads the file at
boot and counts an error as known by the verdict's rule: a pattern matches its first line with the save data folder
written as `<data>`, and a simulation text is never known (`Shared/KnownErrorLines.cs`). The step fails when the file
is missing. The hold rows use this form (see "v0.1.1 rows").

## Join point counting

`autoJoinPoint` defaults to `Join, Desync`, so every join and every desync also starts a join point. The number of
`Join point started` lines is therefore at least the number of `console joinpoint` lines the rig printed, each console
line followed by one within 5 s. Lines within 5 s after a `playing` event or a `differs` line belong to
`autoJoinPoint`.

Two limits of `JoinPointRequestLimiter` thin out the requests that clients send (the autosaves of the `autosave`
scenario):

- a Save request within 30 s of a written join point is dropped, whatever the settings say;
- accepted requests are spaced by the request window `saveRequestMinSeconds`, which defaults to
  `MultiplayerServer.RequestedJoinPointIntervalSeconds`, 120 s. A request within 120 s of the last accepted one is
  dropped.

A reload ticks every running tickable once, so at a join point's start tick a running map and the world rise by their
rate plus one. A map that is paused (by a letter or by a hold) takes no tick there since `fix/load-tick-paused`;
the `held-reload` scenario checks that.

With an autosave every minute, the `autosave` scenario therefore starts about one join point per 126 s, three in a
run of 18,000 ticks. The limiter logs a drop at detail level, so `server.log` does not show it and the count cannot be
checked from the log alone.

A run with `--server-autosave M` adds the server's own join points, which go past the limiter. Each completed one has a
`Timing: join point at tick <t> (autosave, issuer <name>)` line, and two of them lie at least M x 3,600 timer ticks
apart (more when another join point completed in between, because any completed join point restarts the count).

## The pinned client settings and the environment

- Every instance gets `Config\Mod_Multiplayer_Multiplayer.xml` with `autoReconnect` false, `autoResync` false and
  `saveOnQuit` never, so a client does not return or save on its own.
- The runner removes `MP_RESTORE` and `MP_CTL_SOCKET` from a server child's environment and `MultiplayerRestartConnect`
  from a game child's, so a variable of the owner's session cannot change a run.
- The server runs with `MP_SERVER_DATA=<run>\server` and `MP_REQUIRE_SETTINGS=1`. Its port is 30512, else the next
  free UDP port on 127.0.0.1 up to 30531. With `concurrentRuns = 2` a run in batch slot 1 scans 30512 to 30521 and one
  in slot 2 scans 30522 to 30531, so two runs never pick one port.
- `syncstats` is a server console command; a console or control-channel source may run it (each run raises a
  `command.run` event). Smoke check 49 of `tools/server-smoke.sh` sends it to an empty server and expects the monitor
  line and the end line.

## Measured figures (first runs, f1229a2 with the S0 fixes)

- Timer speed in batch mode: 57.2 to 57.3 ticks a second. A `pair-run` of 18,000 ticks takes 339 to 345 s, fault runs
  95 to 98 s, `replay-twice` 28 s, a seed 24 to 32 s.
- Process start to the menu: A 13.2 s, B 12.9 s. Connecting to playing: 2.4 s and 3.7 s. The server loads in about 5 s.
  A plays at tick 44 about 16 to 21 s after the start, B joins about 38 s after the start.
- Each game instance holds 1.6 to 1.67 GB and uses 14.8 to 17.5 CPU seconds a minute. The server holds 77 to 118 MB and
  uses 0.2 to 0.7 CPU seconds a minute.
- Largest `expected - compared` in any segment of a passing run: 3. Largest final poll lag: 92 ticks.

## What S1 adds

Slice S1 puts a state digest in every run, a comparer for it, a second-colony seed, the `replay` verb, canonical save
hashes, the heavy replay modes and the `hosted` scenario. The runs below are on build `1831d62` (the head of `s1-rig`,
full sha `1831d627a39fb0a6662c19e2f8d63241654d3d1e`), on 2026-11-16 (18:24 to 20:42 local), all in batch mode.

- **Digests are on by default.** Each instance writes `harness/digest.log`; `--no-digest` turns them off (it does not
  apply to `aa`, `hook-one-sided`, `fault-state` or `replay-twice`). The rig compares the two logs after the run and the
  verdict gets a `digest` block.
- **The comparer.** `mp-harness compare <a> <b>` makes the same comparison for two logs by hand.
- **The two-colony seed.** The scenario `second-colony` makes it (below); `replay` and `run --seed two-colony` use it.
- **`replay`.** Replays a seed, a zip or a `Saved` directory in two processes, or twice in one, and compares the
  digests.
- **Part B.** Canonical save hashes (level 2), `savediff`, checkpoints, the round trip, heavy mode, `hosted` and
  `--devmode`. Their runbook follows the Part A rows.
- **What stays manual** (spec 3.15, "After slice S1"): the windowed and mixed runs (`run pair-run --mixed` is
  pending, see the rows), everything on the owner's real container, and the owner's checks in the game.

## The digest

Each instance writes one line per tick (level 0) and, every `--sample K` ticks (default 600), one level 1 line.

```text
t=1 w=3:6358622250 m0=3:193696651747 ids=6965:3
s t=0 m0.things=6282:6a9cdbeda678b545:48efd6605f441d39 m0.pawns=19:88ad0dec39f4c1d2:e7793a0b35bf9cb2 ...
```

- A level 0 line holds the timer `t`, the world (`w`), one entry per map (`m<uniqueID>`) and `ids`, each as
  `count:value`.
- A level 1 line starts with `s` and names its parts (`m0.things`, `m0.pawns`, `m0.jobs`, `world.factions`,
  `f16.research` and so on), each as a count and two hashes. A difference there names the part before anyone reads a
  save.
- `m<N>.zones` and `m<N>.designations` hash every faction's managers (`MultiplayerMapComp.factionData`), each item
  with its faction id as the first hashed value, so the value is the same on every PC whatever faction is local. The
  map's own `zoneManager` and `designationManager` are the current faction's, and the digest runs outside any faction
  scope, so reading them made PC A hash faction 16's zones and PC B faction 18's: a false desync. A map
  with no MpComp hashes its own managers under faction id -1. In MP `factionData` always holds the player and
  spectator factions, so only such a map takes that fallback.
- A `PawnFlyer` (a pawn in flight, for example the `PawnFlyer_Stun` of a pit gate emergence) is hashed without its position (`FlyerDigest`: x, y and z read -2).
  Vanilla rewrites a flyer's `Position` only from drawing (`RecomputePosition`, called by the `DrawPos` getter and `DynamicDrawPhaseAt`), so the client that views the
  map moves an in-flight flyer one cell and the client that does not leaves it: the last sample of `dlc-mono3` in rig round 9 differed on that, thing 82652, though the
  simulation agreed. Its id, def, hit points and faction are still hashed. If a product fix makes the flyer's position deterministic, the rule can stay.
- The hook is a Harmony postfix that reads game state after the tick. The scenario `hook-one-sided` (A writes digests,
  B does not) passed, so the hook leaves the trace hashes alone.
- B's log starts at the join point it loaded. In `aa` B's first line is timer 0 (f = 0) and its first `playing` timer
  is 1703.

The `digest` block of `verdict.json` holds, per side, `on` and the line count, then `comparedTicks` (timers both sides
wrote at level 0), `sampledTicks` (the same at level 1), `badLines` and `firstDiff`. `firstDiff` is the difference with
the smallest (timer, level, field position): `{tick, level, field, a, b, kind}`. `kind` is `pair` (A and B differ at
one timer), `repeat-a` or `repeat-b` (one side wrote a timer twice with different values, see the repeat rule). A pass
has `firstDiff` null, `comparedTicks` close to the run's ticks and `sampledTicks` close to that divided by 600.

On a digest difference `replay` runs again, dumps the level 2 save at the difference's tick and names the element
(`--no-localise` skips it). The rerun can end differently, and the findings then say `the first difference moved from
tick N to tick M` or `the rerun showed no difference up to tick N: the first difference did not reproduce`.

## `compare`, `export-seed`, `replay` and the new options

| Verb | What it does |
|---|---|
| `compare <a> <b>` | Compares two `digest.log` files and prints equal or the first difference |
| `export-seed --saved <dir> --out <zip> [--colonies f:m,f:m]` | Writes a server `Saved` directory as a seed zip |
| `replay <input>` | Replays a seed name, a zip or a `Saved` directory in two processes and compares |
| `savediff <a.sha> <b.sha> [<a.xml.gz> <b.xml.gz>]` | Compares two canonical save hash files (Part B) |

`replay` is its own verb, not a scenario of `run`: write `mp-harness replay <input> ...`, never `run replay ...` (`run`
refuses it as an unknown scenario). It takes no `--build`. Options of `replay`: `--ticks N` (default 18,000), `--speed 1..4` (default 3), `--sample K`, `--twice` (the replay runs
twice and the digests are compared), `--same-process` (the replay runs twice inside one process; the passes write
`digest-1.log` and `digest-2.log`), `--no-localise`, `--windowed`, and the heavy options `--save-every K`,
`--reload-every K`, `--dense T` and `--roundtrip T` (Part B). Options of `run` that S1 adds: `--sample K`,
`--no-digest`, `--checkpoints K`, `--out-seed <name>` (for `second-colony`), `--devmode a|b|ab`, `--debugmode`,
`--save-seed <name>` and `--force`. `run pair-long` takes `--checkpoints 30000` when the flag is
not given, so its checkpoints and the checkpoint part of M9 are measured.

New scenarios: `hook-one-sided`, `aa` (A writes a level 1 line on every tick and B samples as usual; the pair must still
agree at level 0), `fault-state` (a thing's stack count goes up by one on B after timer 3,000, a change only the digest
sees) and `second-colony` (below).

New reason tokens: `digest` (desync: the digests differ), `digest-missing` (inconclusive: both digests are on and the
comparison holds no common level 0 timer, in a run and in `replay` alike) and
`seed` (error: a seed could not be made or read). Part B adds `checkpoint`, `checkpoint-untrusted`,
`checkpoint-missing` and `roundtrip`.

## The two-colony seed

`run second-colony --seed mf` makes it. The default seed `plain` has no multifaction, and `run second-colony` alone
exits 3 with `second-colony needs a seed with multifaction`. A plays the `mf` seed's host faction (16), B founds a
second colony on a tile 6 to 12 tiles away (the `tile` event), the second map generates, and the scenario sends a
console `joinpoint`. The seed (`seeds/two-colony`, or the name of `--out-seed`) is the join point of the second console
`joinpoint`. Its `seed.txt` reads `colonies=16:0,18:1`. Use it with `run pair-run --seed two-colony` and `replay
two-colony`. Make it again with `run second-colony --seed mf`; `--force` replaces an existing seed.

## Runs on 1831d62, Part A

Each row ran as a batch run. A reason in the Result column is the verdict's reason token. Seconds are the verdict's.

| # | Command | Result | Notes |
|---|---|---|---|
| 1 | `run hook-one-sided` | pass, 332.1 s | `digest.a.on` true (18,121 lines), `digest.b.on` false |
| 2 | `run aa` | pass, level 0 equal, 341.1 s | f = 0; B's first playing timer 1703; `comparedTicks` 18,068, `sampledTicks` 31. A and B ran at 57.28 and 57.27 ticks a second, the rate of `pair-run` (57.29), so level 1 on every tick has no visible cost at speed 3 |
| 3 | `run fault-state` | desync, `digest`, 102.4 s | `firstDiff` at tick 3,600, level 1, `m0.things`, kind `pair`. B's `fault` event: `thing.573.stackCount` 300 to 301 on map 0. The instances stopped about 21 s after timer 3,600 |
| 4 | `run pair-run` | pass, 332.0 s | `comparedTicks` 18,082, `sampledTicks` 31, `badLines` 0. `digest.log`: A 1,277,264 B (18,113 lines), B 1,278,992 B (18,137) |
| 5 | `run pair-run --seed mf` | pass, 332.0 s | `comparedTicks` 18,088 |
| 6 | `run rejoin` | pass, 335.6 s | B's file holds three passes (timers 0 to 5999, 0 to 11999, 0 to 18082): 12,000 timers repeat, with 18,000 level 0 and 30 level 1 repeat lines, all matched |
| 7 | `run restart` | pass, 342.6 s | the server restarted at tick 9,049; each side wrote timers 0 to 9059 again after its reconnect, 9,060 level 0 and 16 level 1 repeat lines per side, all matched; `oracle.epochs` 2 |
| 8 | `run joinpoint`, `run autosave`, `run joinpoint --seed mf` | pass, pass, pass (337.8, 333.9, 338.1 s) | `joinpoint` printed 9 console join points. The first try of `autosave` ended `inconclusive` (`owners-game`) at 19:14 because a test launch of the owner's game started during it; the guard stopped the run and restored the registry. The rerun passed |
| 9 | `run fault-trace`, `run fault-count` | desync (`monitor`, `client`), `digest` null | as S0 rows 3 and 5: `Trace hashes don't match` (window from tick 2,971; B's zip holds `local_traces.txt` and `host_traces.txt`) and `Wrong random state for the world` (window 2,971) |
| 10 | `replay plain` | not passed: `inconclusive`, `checkpoint-untrusted`, 33.6 and 33.5 s | digests equal (`comparedTicks` 18,000, `sampledTicks` 30). The end hash at tick 17,999 differs in `game/info`. The build had no passing H2 replay yet (Part B's trust rule) |
| 11 | `replay mf` | not passed: the same reason, 34.5 and 34.4 s | digests equal; `game/info` differs |
| 12 | `replay plain --same-process` | pass, 51.7 s | passes of 17.9 and 17.5 s; `digest-1.log` and `digest-2.log` are byte-identical (18,030 lines each); no end hash in this mode |
| 13 | `run second-colony --seed mf` | pass, 185.9 s | `seed two-colony written`; `colonies=16:0,18:1`; `tile` distance 8.2; the server clock stopped 3,330 ms at tick 1,183 while the map generated, and A's beat interval from 600 to 1200 took 14.34 s against a 10.49 s median; no `hang`. `m1` ticks rose from 6,579 at B's `colony` timer 1,139 to 63,109 at the last common line. The seed holds the second console join point (started tick 3,669, completed 3,717, generation 000003) |
| 14 | `run pair-run --seed two-colony` | not passed: `inconclusive`, `error-unknown`, 187.6 and 188.5 s | the server logged one unknown error while B loaded: `Inconsistent player HarnessB map. Last known map: -1, however received command with transition: 1 -> 0`. Digests equal (14,411 and 14,425 ticks compared); B joined faction 18; both maps ticked. No line was added to `known-errors.txt`; the maintainer decides between a `server` line with its why and a finding |
| 15 | `replay two-colony` | not passed: `inconclusive`, `checkpoint-untrusted`, 66.9 and 67.1 s | digests equal (23,450 and 39 ticks). The end hash at tick 27,118 differs in `game/info`, `game/history` and `world/mpWorldComp`. The log ran: the first level 0 timer is J = 3,669, below `logEnd` 9,119 |
| 16 | `replay <row 13's run folder>/server/Saved` | not passed: the same reason and the same three paths, 66.5 and 67.3 s | `input.zip` holds both maps (`maps/000_0_save`, `maps/000_1_save`) |
| 17 | `run fault-state --seed mf` | desync, `digest`, 101.0 s | `firstDiff` at 3,600, level 1, `m0.things`, `pair`; B's `fault` event `thing.1235.stackCount` 300 to 301 on map 0 (named by `uniqueID`) |
| 18 | `run pair-run --mixed` | pending, not run | every launch fell outside `ownerWindow`; it is tracked separately and does not block S1 |

Open from these rows: rows 10, 11, 15 and 16 need a rerun on the trusted build once the ignore list is judged (Part B);
row 14 waits for the maintainer's decision on its server error.

Open findings:

- The two-colony replays also differ in `game/history` and `world/mpWorldComp`. A calibration on the plain seed does not
  see them. `world/mpWorldComp` is the mod's own world component and may hold simulation state, so rows 15 and 16 will
  desync on the trusted build until someone has read it.
- `run.txt` of a rig run or a seed says `1.6.4871 rev590` (the Steam `Version.txt`); a replay says `rev591` (the input's
  `ReplayInfo.rwVersion`). Both name the game copy `1.6.4871`.
- The local run script `row.ps1` that chained these rows wrote `runfolder.txt` to a wrong path, so the chained row 16
  ran `replay \server\Saved`, exited 3 with no run folder and was run again by hand. That is a bug in that script and no
  harness bug.

## Measured figures, S1 (build 1831d62)

- Timer rate in batch mode stays at 57.3 ticks a second with the digest on, also with a level 1 line on every tick
  (`aa`).
- `digest.log` of an 18,000-tick `pair-run`: about 1.28 MB per side. With a level 1 line on every tick (`aa`, side A):
  9.45 MB.
- A `pair-run` takes 332 s with digests; `replay plain` 33 to 37 s; `replay plain --same-process` 51.7 s;
  `replay two-colony` about 67 s; `second-colony` 186 s.
- The map generation of `second-colony` stops the server clock for about 3.3 s and stretches one beat interval to
  14.3 s.
- Repeats (G54): `rejoin` repeated 12,000 timers on B and `restart` 9,060 timers on each side. All matched.
- The registry guard restored 6 values in the runs on this build. Of the 49 S0 runs, 32 restored 8 values and the rest
  restored 2, 0 or none. `registry-before.txt` of each evidence folder holds the same Width, Height and X values as the
  owner's baseline file (Width 1718, Height 1352, X 1720).

## The repeat rule (G54)

A timer that a side writes twice must carry the same values both times. `rejoin` (B's process restarts and replays from
its join point) and `restart` (both sides reconnect to a restarted server) write repeats on purpose, and the comparer
checks each repeat against the first line of its timer (`repeat-a`, `repeat-b`). A server that the rig had to kill at a
restart ends the run as `stopped`. A server that resumes from an earlier tick after an unclean stop (a pending
`cut.bin`, a server killed outside the rig) simulates another history, which the comparer reports as `repeat-a` or
`repeat-b`. No S1 scenario does that. A crash scenario that turns digests on must first decide how it reads such
repeats.

## Planned minutes (G66)

`run` and `hosted`: `ceil(ticks / 50 / 60) + 2`, so 18,000 ticks plan 8 minutes (the default `maxMinutes` is 15);
`hosted --save-seed` adds 1. `second-colony` plans `ceil(ticks / 50 / 60) + 2 + 3`, so 9,000 ticks plan 8 minutes.
`replay`: the same formula over the log's end plus the ticks (twice that for
`--same-process`), plus `ceil(10 s x the number of scheduled saves or reloads / 60)`; a round trip counts as one.
Measured: `replay plain --save-every 600` plans 13 minutes (29 saves) and `--save-every 1 --dense 1000` plans 12 (20
saves). A run that plans more than `maxMinutes` starts only inside `ownerWindow`. The rerun that localises a
difference is checked again before it starts: the minutes used so far plus `Guard.PlannedMinutes(D)` of the rerun must
stay within the same limit.

## Part B: canonical saves, checkpoints and heavy mode

- **Canonical saves and `savediff`.** A level 2 hash writes a `.sha` file with one line per element of the save (100
  elements on the plain seed, 8,565 bytes). Element paths follow G60: `game/<child>`, `world/<child>`,
  `maps/<uniqueID>/<child>` or `session`. `mp-harness savediff <a.sha> <b.sha>` prints the elements that differ; with
  two `.xml.gz` dumps it also names what changed inside an element. A replay's end hash, the two saves of an H3 round
  trip and a digest rerun's hash write the dumps, so their verdicts name the first differing node of each element
  (`checkpoint <tick>: <element>: <node>: <a> | <b>`, and `roundtrip <tick>: ...` the same way). The saves of an H2 run
  and of a pair run's `--checkpoints` keep hashes only, so `savediff` has only hashes for row 2 below.
- **The ignore list.** `tools/harness/save-ignore.txt` lists the elements that may differ between two instances, one per
  line: `<why> | <regex over the element path>`. A person reviews every line. It may hold only state that is local to an
  instance by the code's own reading (the camera, `SaveLoad.cs:205`), and never simulation state. On this build it has
  three lines: `game/currentMapIndex` and the camera (`game/cameraMap` and `maps/<id>/rememberedCameraPos`, each
  instance's own view). `game/letterStack` has no line: its `letterQueue` of delayed letters (queued for 6 to 900
  ticks by `ReceiveLetter` with a delay) is simulation state that no fork code touches, so it stays compared; the
  element's `letters` field is a field drop (below). An element that is not local is reported as a finding and gets
  no line.
- **Field drops.** `SaveElements.DropLocalFields` removes single fields that hold one instance's real-time reading or
  its own view (the letters a client shows are its faction's view) from the save document before it is split, hashed
  or dumped, so the rest of their element stays compared and the dump is the document that was hashed. Its summary
  gives the reason for each field. Four fields are dropped today:
  `game/info/realPlayTimeInteracting`, `game/letterStack/letters` (with several factions each client keeps only its own
  faction's letters, `Client/Factions/MultifactionPatches.cs` `LetterStackReceiveOnlyMyFaction`, and
  `Client/Patches/Letters.cs` closes some while simulating; the sibling `letterQueue` stays hashed, and so does every
  letter in the archive under `game/history`, with one limit: the archive culls by `Letter.CanCullArchivedNow`, which
  reads each client's own letter list, so once a faction's archive holds more than 200 cullable entries, different
  clients can cull different letters and its history can differ by design), and `startingTime` and `startingFrame` of
  the archived `Message` entries under
  `game/history/archive/archivables` and under each faction's history in `world/mpWorldComp`. `startingTime` times the
  message's fade and, through `Message.Expired`, how long it stays in the live list; `startingFrame` serves only the
  same-frame repeat check in `Messages.AcceptsMessage`. A tick sees either one only through live messages: in
  `Messages.AcceptsMessage` and in the archive's cull (`Message.CanCullArchivedNow` through `Messages.IsLive`). Every
  effect of those reads stays hashed (the archive's entries, the message ID counter and `startingTick`), and so do a
  message's `def`, `ID`, `text`, `startingTick`, `lookTargets` and `quest` and every other kind of archivable. The
  review rule is the ignore list's (a person reviews every drop; the field is local to an instance by the code's own
  reading and never simulation state) with two more conditions: every effect a tick derives from the field stays
  hashed, and each field needs the maintainer's approval and a test showing that a sibling field in the same element
  still changes the hash. A field that fails a test is reported as a finding.
- **Checkpoints and trust (H2).** At a replay's end, and every `--checkpoints K` ticks of a `run`, the instances hash
  the canonical save and the rig compares the hashes. A build is trusted when a passing `replay-h2` verdict
  (`--save-every K`) with that `build.mod` exists in the runs folder (`CheckpointTrust.IsTrusted`). On an untrusted
  build a difference ends `inconclusive` with `checkpoint-untrusted`; on a trusted build it ends `desync` with
  `checkpoint` and the element paths in the findings. `checkpoint-missing` (inconclusive) means a side wrote no hash at
  a planned tick.
- **The end hash.** A two-process replay hashes the save at its last timer (`end - 1`, which is log end + 17,999 for
  18,000 ticks). The `checkpoints` block of the verdict lists the items with `trusted` and `equal`. `--same-process`
  takes no end hash, so `checkpoints` is null there, and so it is in an H2 run.
- **Heavy mode.** `--save-every K` (H2: A hashes the save every K ticks and writes `save-N.sha`; B writes none),
  `--reload-every K` (H1: A saves and reloads every K ticks), `--dense T` (every tick from T - 10 to T + 9 instead of
  every K, with `--save-every` or `--reload-every`) and `--roundtrip T` (H3: A saves, reloads and saves at timer T, and
  the two hashes must be equal). The three modes exclude each other. H1 is expected to end `desync` with `digest` at
  the first reload timer plus one, field `w` (spec deviation 12). A `pass` there is a finding: the load's tick is gone.
- **`hosted`.** `run hosted` starts A as a hosting game with no server process (`pids` lists the two `RimWorldWin64`
  only) and B joins it. The valid rule: B's last beat must show a `valid` timer no more than 300 below its timer.
  Options: `--seed <name>`, `--debugmode` (hosted only until the economy adds it for rig scenarios; the verdict's
  `profile.debugMode` is true) and `--save-seed <name>` (A saves the world into `seeds/<name>` before it quits).
- **`--devmode a|b|ab`.** Turns dev mode on for A, B or both once they play; `profile.devMode.a` and `.b` record it. A
  desync in a run with it names code that reads dev mode inside a tick.
- **Reason tokens.** `checkpoint` and `roundtrip` (desync), `checkpoint-untrusted` and `checkpoint-missing`
  (inconclusive).

### Runs on 1831d62, Part B

All rows were batch runs on 2026-11-16 between 20:04 and 20:42 local.

| # | Command | Result | Notes |
|---|---|---|---|
| 1 | `replay plain --save-every 600` | pass, 36.9 s | the build is trusted from here on. 29 savehash events (timers 600 to 17,400) and 29 `.sha` files of 8,565 bytes (100 elements) on A; B writes none. `comparedTicks` 18,000, `checkpoints` null. Planned 13 minutes |
| 2 | `run pair-run --checkpoints 6000` | not passed: desync, `checkpoint`, 332.1 s | A and B differ only in `game/info`, at 6,000 and 12,000, with the same two hashes both times. The digest is equal (`comparedTicks` 18,074, `sampledTicks` 31). The calibration has not run, so the row stays open |
| 3 | `replay plain --roundtrip 6000` | not passed: desync, `roundtrip`, 35.5 s | before and after differ in `world/worldPawns`, `maps/0/compressedPlantsDeflate` and `maps/0/things`. A rerun (about 35 s) gave the same three elements with the same hashes, so the difference is deterministic. All three are simulation state: a finding, no ignore line. Expected from the next run, which writes the dumps: desync, `roundtrip`, in exactly the elements the dumps explain |
| 4 | `replay plain --reload-every 600` | desync, `digest`, 19.0 s (as expected) | `firstDiff` tick 601, level 0, field `w`, kind `pair`. The run ends at the first difference, so one reload ran |
| 5 | `replay mf --save-every 600` | pass, 36.3 s | `comparedTicks` 18,000, 29 `.sha` files, planned 13 minutes |
| 6 | `replay plain --save-every 1 --dense 1000` | pass, 35.3 s | `logEnd` is 0, so the schedule is timers 990 to 1,009: 20 savehash events and 20 `.sha` files. Planned 12 minutes |
| 7 | `run hosted` | pass, 333.4 s | B's last beat: timer 18,000, `valid` 17,941 (lag 59, limit 300); `pids` lists only a and b; `comparedTicks` 17,345 |
| 8 | `run hosted --seed mf` | pass, 333.4 s | `comparedTicks` 17,399; B joined faction 16; B logged 4 known errors, A 3, none unknown |
| 9 | `run hosted --seed two-colony --debugmode --save-seed hosted-check` | pass, 193.3 s | `profile.debugMode` true; `seeds/hosted-check` written (`from=two-colony`, `colonies=16:0,18:1`; its `seed.txt` and `seed.zip` are kept in the evidence as `row9/hosted-check-seed`), then deleted. `comparedTicks` 8,315, because the seed starts at timer 9,119 and the run ends at the absolute timer 18,000 |
| 10 | `run pair-run --devmode a`, then `--devmode ab` | pass, pass (331.9 and 331.7 s) | `profile.devMode` a true and b false, then both true; no desync |
| 11 | `replay plain` | not passed: desync, `checkpoint`, 33.3 s | the `checkpoints` block holds one item at tick 17,999: trusted true, equal false, `game/info` differs. Digests equal (18,000). The calibration has not run, so the row stays open |

The calibration has not run and no line was added to `save-ignore.txt`. What the runs show:

- `game/info` is the only difference in rows 2 and 11 and in the plain and `mf` replays before trust. Its value also
  differs between two runs at the same stage, so it depends on something outside the simulated state. A read-only IL
  listing of `Verse.GameInfo` in the game copy gives a reason: `ExposeData` writes `realPlayTimeInteracting`,
  `permadeathMode`, `permadeathModeUniqueName`, `startingTile` and `startingAndOptionalPawns`, and `GameInfoUpdate` adds
  `RealTime.realDeltaTime` to `realPlayTimeInteracting` while input arrived within the last 90 s. A batch instance has
  no input, so it adds wall-clock time for the first 90 s of its life and then holds the value. By that reading the
  value is local to an instance. The driver now drops that one field from the canonical save
  (`DropLocalFields`), so the element is compared without it and the start tile and the permadeath fields stay hashed.
  Rows 2 and 11 run again after the drop. The two-colony replays also hold archived messages in `game/history` and
  `world/mpWorldComp`: their `startingTime` and `startingFrame` are dropped the same way (real-time readings; the
  field drops bullet above gives the reason), and the rest of each message stays hashed.
- Row 3 is a finding. A save and reload changes `world/worldPawns`, `maps/0/things` and
  `maps/0/compressedPlantsDeflate`. The round trip now writes both dumps, and its verdict names the first differing
  node of each element. The dumps of the run on a10a48d explain every difference on 1.6.4871. None of them is local to
  an instance, so none gets an ignore line:
  - Map things reorder on load: `Map.FinalizeLoading` respawns non-buildings first, then buildings by size. The id set
    is equal.
  - `ageTracker/lifeStageChange` is True after the load on map pawns and on world pawns.
  - `pather/curPathJobIsStale` is True after the load on moving pawns.
  - `Need_Mood` `recentMemory` `lastLightTick` is reset to the reload tick.
  - The compressed plant growth byte goes up by one on each non-saturated plant. That is a mod bug, fixed on
    `fix/plant-growth`.
  - The load ends with one tick of every tickable that runs. On a build before `fix/load-tick-paused` that included a
    paused or held map: its tick count and random state (`maps/<M>/mpAsyncTime`), `weatherManager` and usually
    `things` changed at every join point. With the fix a paused map takes no tick (its caches come from
    `AsyncTimeComp.InitAfterLoad`), so its tick count stays constant across join points, and a running map still
    rises by one tick at each start tick.
  - On a seed with a queued incident (the `mf` seed; Night 1 row 15) the round trip also names `world/mpWorldComp`,
    with one more node: `incidentQueue/queuedIncidents/li/firingInc/parms/attackTargets` is null before the round trip
    and an empty list after. `IncidentParms.ExposeData` reads the list with `Scribe_Collections.Look` and
    `LookMode.Reference`, and the cross-reference handler (`CrossRefHandler.TakeResolvedRefList`) hands back a new empty
    list where the save had none. It is a vanilla load effect, and every reader treats null and empty alike, so it
    explains the node and is no finding.

Level 2 cost, against G66's 10 s bound for one `savehash` or `reload`. Every figure is far below it, so the bound stays.

- The main thread spends 25 to 37 ms per `savehash`; the hashing runs on a background thread.
- A plain replay takes 17.8 s from `playing` to tick 18,000. With 29 saves it takes 21.6 s (about 0.13 s a save), with
  20 saves 19.8 s (about 0.10 s).
- A round trip (save, reload, save) costs 1.8 to 2.0 s.
- Hosted runs end with B's `valid` 59 ticks behind its timer at timer 18,000 in rows 7 to 9.

## The overnight soak

The command line is

    mp-harness run solo-cycles --seed two-colony --cycles 28 --stretch 18000 --restart-every 4 --kill-every 8 --idle-gap 60@14 --sample 6000

It plays 56 stretches of about 5.3 minutes for two colonies that take turns, with 56 gaps, 57 returns, 14 server
restarts of which 7 are kills, and one empty hour at gap 14. The plan is 1,016,400 timers and 500 planned minutes (about 7.5
hours), so it starts only inside the owner window, and the maintainer starts it only when its planned end lies before 06:30.
`--sample 6000` writes a tenth of the level 1 digest lines. The digest comparer runs with a window of 36,000 timers.

What the run adds for its length:

- The rig reads the server's clock stop lines (L501 and L502) and slow pass lines (L508) with their read time.
- The hold check reads each digest as it reads the file and keeps the timer and the map ticks of each level 0 line, which
  is about a third of the text. The check's parsed lines and per-map series still hold every timer, so the peak memory
  of Conclude falls by less than the text does. A soak holds about 500,000 level 0 lines a role.
- Once a minute, a run planned above `maxMinutes` looks at the disk. It ends as `Stopped` when the run folder holds more
  than 20 GB or less than 50 GB is free on its drive. The rule covers every such run, not only the soak: rows 9 to 11
  (22 to 26 planned minutes) and `pair-long` (83) end `Stopped` after one minute on a drive with less than 50 GB free.
  Creating `BUSY` stops it as before.
- Conclude writes `soak-hours.txt` and the `soakHours` block of `verdict.json` (on every `solo-cycles` run, rows 9 to 11
  included, and on `pair-long`). A line per hour of the run gives the playing seconds; M1 (the sum of the other role's
  stops at each join), M2 (autosave stops), M3 (join point stops and quit save stops) and M5 (join time) as count,
  median and largest in seconds; the largest share of playing time stopped; the median timer rate; the largest world a
  join point wrote and how many were written; the `Saved` and `history` sizes at the hour's last sample; each role's
  fresh-process baseline in MiB; the server's clock stops and their seconds; and the slow pass lines with their passes.
  An hour with no figure is a row of dashes. Below the table the growth lines give the first and last hour's median join
  time, each role's baseline memory growth as the ratio of the last hour to the first (the 1.25 x threshold of M9
  applies to a process's early and late windows in the `feel` block, not to this line), the world growth per timer hour
  with the hours to the 32 MiB cap, and the server's totals.

A soak ends at its first finding by the rules of the rig. One that ends `slow`, `hang` or `paused` goes to the maintainer
for review before another soak starts.

## Mod sets

A run loads the harness's own mods and nothing else. A mod set adds the mods of a real mod list to every instance of a
run, after the harness's own mods and in the set's order. The set lives under the harness root and the run never reads
the Workshop folder or the owner's game.

`modsets\<name>\modset.txt` lists one mod per line in load order: `<package id> | <source> [| windowed-only]`. A package
id holds letters, digits, `.`, `_` and `-`. The source is `workshop:<id>` (a folder of the Workshop content folder) or an
absolute folder. Empty lines and lines that start with `#` are skipped. The harness's own mods (Prepatcher, Harmony,
Core, the five expansions and the fork) are loaded already and a set that lists one is refused.

`windowed-only` marks a mod that cannot run in a batch instance (RimHUD). Multiplayer compares the mod lists of the two
joiners and waits for a click on "Connect anyway" when they differ, which nobody gives in an unattended run, so both
instances always load the same list. A windowed-only mod therefore loads only when both instances are windowed
(`--windowed`). A batch run and a `--mixed` run drop it from both instances and say so in `run.txt`.

`modset import <name> [--workshop <dir>]` reads each source (the Workshop folder is
`<Steam library>\steamapps\workshop\content\294100` of the library that holds `harness.toml`'s `steamGame`, unless
`--workshop` says otherwise), checks that its
`About\About.xml` has the listed package id, copies the folder to `modsets\<name>\mods\<id>` and writes `manifest.txt`
(one `id|file count|sha256` line per mod) and `manifests\<id>.txt` (one `path`, size and sha256 line per file). It hashes
the source as well as the copy and refuses when they differ, as they do when Steam updates an item during the import. It
prints each mod's file count and folder hash and the set's hash. The sources are only read. The import writes nothing when
a source is missing or has another package id. `modset check <name>` recomputes the manifests and refuses when a copy
changed.

`run <scenario> --modset <name>` verifies the copies against the manifest before it starts and refuses (exit 4, no run
folder) when the definition, the manifest or a mod folder is missing, the load order differs from the manifest or a mod no
longer matches. The text names the mod and the first file that differs. The run verifies the copies again under
`harness.lock`, so an import that finishes in between is caught. It then installs the mods into
`game\<version>\Mods\ms-<name>-<id>`, each with a `harness-modset.txt` marker, and removes the `ms-` folders of any other
set. Every run hashes each installed folder against the manifest and copies a folder again when it differs, so a second
run on an unchanged copy writes nothing. The install is refused while a harness game runs. Each instance's
`Config\ModsConfig.xml` then lists the harness's mods and the set's mods the run loads. `run.txt` gets `modset=<name>`,
`modsetHash=<sha256 of manifest.txt>`, `modsetMods=<count>` and `modsetDroppedA=` / `modsetDroppedB=` with the
windowed-only mods the run dropped. `verdict.json` gets a `modset` block with the name, the hash, the mods in load order
and the dropped mods per instance. A run without `--modset` writes none of this. `replay-twice` does not take the option.
No verb but `run` and `modset` accepts `--modset`, and `hosted --save-seed` and `second-colony` refuse it, so a seed never
carries the content of a set without a record of it.

The install writes into the one game copy, so it needs the exclusive slot. With `concurrentRuns = 2` a run in a batch
slot only verifies: it refuses (exit 4, `the set is not installed in the game copy`) when a mod needs copying and leaves
the folders of other sets alone. Run once with `--exclusive` after every import, then batch runs go on in both slots.

List B, the friends' mod list (Multiplayer Compatibility, then the 13 Stage 1 mods), on rig A.
`<harness root>\modsets\listB\modset.txt` holds the set. The harness's own mods stay out of it: Prepatcher, Harmony,
Core, the expansions and the fork load first.

```
rwmt.MultiplayerCompatibility | <a local folder>\MultiplayerCompatibility
GT.Sam.BasicDoubleDoors | workshop:3223646936
CaretCake.Resources.MoreComponentsandSteel | workshop:2873418624
ND.RTPJ | workshop:2962208832
rabiosus.slimrecharger | workshop:2973858097
brrainz.cameraplus | workshop:867467808
Jaxe.RimHUD | workshop:1508850027 | windowed-only
Mehni.Numbers | workshop:1414302321
Jaxe.Bubbles | workshop:1516158345
DawnsGlow.qualcolor | workshop:3513846773
Creeper.BetterInfoCard | workshop:2890920739
CrashM.ColorCodedMoodBar.11 | workshop:2006605356
dubwise.dubsmintminimap | workshop:1662119905
Telefonmast.GraphicsSettings | workshop:1678847247
```

Then the import and the runs:

```
mp-harness modset import listB
mp-harness modset check listB
mp-harness run pair-run --modset listB --exclusive
mp-harness run pair-run --modset listB
mp-harness run pair-run --modset listB --windowed
```

The first run installs the set and the second run is a batch run. Both drop RimHUD from both instances, so the two joiners
have the same mod list. The `--windowed` run loads RimHUD on both instances and tests the setup the friends run. The
package id of each line is the `packageId` in the mod's `About\About.xml`; the import refuses a source whose id differs
from the line. `ModsConfig.xml` gets the ids in lower case, as the game writes them.

## Colony creation and the start-time statics

These pieces let the rig create a colony the way a friend does on the real pages, and read what the digest does not.

- **`create-faction` options.** `create-faction <name> [Def:count] [--scenario <ScenarioDef>] [--ideo <IdeoPresetDef>
  [--structure <MemeDef|random>]] [--cancel-first <ScenarioDef>] [--map-size 200|225|250]`. `--scenario` is the
  scenario of the Create Faction tab (Crashlanded when absent). Without `--ideo` the pawn page opens alone and the
  command carries no preset, as every earlier row did. With `--ideo` the driver opens the pages as Settle stitches them,
  picks the preset and the structure on the ideoligion page (`random` leaves Random, the page's default) and presses
  Next. `--cancel-first` opens the pages with that scenario, presses Back, writes `pages-cancelled` and creates 600
  timer ticks later. `--map-size` picks the tab's map size; without it the command carries 250, the map every earlier
  row made.
- **Read verbs.** Each writes `read what=<what> tick=<timer> text=<value>` and may run as a tick step:
  `scenario-read` (`Find.Scenario.name`), `ideo-read` (each player faction's primary ideoligion as id, culture and
  memes, and the ideoligion id of each of its humanlike pawns) and `static-read RaidDelayTicks`. The verdict compares
  the reads of a and b at the same tick: a pair that differs is a `desync` with the reason token `reads` and a finding
  `read <what> at <tick>: a <x>, b <y>`.
- **Hook and build verbs.** `cctor <class> [timer]` runs a class constructor in that process outside the tick (a
  driver-only test hook; with a timer it writes a check that it ran before it). `build-free <map> <def> <stuff|->`
  builds the def at the first free cell from the map's center (god mode makes it stand at once).
- **Seed `mf-tribe`.** `seed mf-tribe` is `mf` with a Lost Tribe host colony (faction def PlayerTribe).
- **`run second-colony` options.** `--scenario`, `--ideo`, `--structure`, `--cancel-first` and `--map-size` pass to B's
  `create-faction`; any other scenario refuses them. With `--checkpoints K` both roles also run `scenario-read` and
  `ideo-read` at every checkpoint. Name the output with `--out-seed` so a row never replaces `two-colony`.
- **Scenarios `cable-first-use` and `raid-delay`** (9,000 ticks by default). `cable-first-use` needs two colonies and
  `--debugmode`: B runs `cctor CompCableConnection` once playing and A builds an `Electroharvester` with god mode at a
  third of the run; the digest compares the map's random state. In `raid-delay` both read `RaidDelayTicks` at a third
  of the run. The ancient signal quest copies it into its raid delay; that quest comes from hacking an ancient comms
  console, which no debug action generates, so the row reads the static alone.

The rows, run on rig A. The build that shows red is the branch commit with these pieces and no product change; the
branch head shows green. Run `replay plain --save-every 600` on each build first, so a checkpoint difference counts.

| Row | Command | On the red build | On the branch head |
|---|---|---|---|
| R2-1 | `run second-colony --seed mf-tribe --scenario Crashlanded --ideo Unity_Family --structure random --checkpoints 3000 --out-seed r2-1 --force` | `desync`: `reads` (`scenario` Lost Tribe on a, Crashlanded on b; `ideo.f<new>` culture Corunan on a, Astropolitan on b) and `checkpoint` | pass |
| R2-2 | `run second-colony --seed mf --scenario TheAnomaly --checkpoints 3000 --out-seed r2-2 --force` | `desync`: `digest` (b's world random state after its first world ticks) and `reads` (`scenario`) | pass |
| R2-3 | `run second-colony --seed mf --cancel-first TheAnomaly --checkpoints 3000 --out-seed r2-3 --force` | `desync`: `digest` (b's world ticks The Anomaly's parts from the cancel to the creation, R14) | pass |
| R2-5 | `run second-colony --seed mf --map-size 200 --checkpoints 3000 --out-seed r2-5-200 --force`, then the same with `250` and `r2-5-250` | n/a (the red build has no `--map-size`) | pass for both; the maintainer reads M3 (join point stops), M4 (timer rate) and the world bytes of each run |
| D5 | `run cable-first-use --seed two-colony --debugmode --checkpoints 3000` | `desync`: `digest` at A's map after the build (a's process draws two values from the map's random state in the build command, b's none) | pass |
| D6 | `run raid-delay --seed two-colony` | in about four runs of five `desync`: `reads` (`static.RaidDelayTicks` differs, each process drew it from its own random state) | pass, 420 on both |

Make the seed once before R2-1: `seed mf-tribe`. The seeds the rows write (`r2-1` to `r2-3`, `r2-5-200` and
`r2-5-250`) are not used again.

## Troubleshooting

- **No `boot` event.** The first line of every `events.log` is `boot version=<mod version> mode=<batch|windowed>`. When it
  is missing, the driver did not load: check that `prepare-build` installed the mod and that `MultiplayerHarness.dll`
  is in `AssembliesCustom`. The `version` result means the boot version differs from the build's.
- **A `hookerror` event.** The driver writes `hookerror text=...` for three failures, and the rig reports the text as
  `<role> tick hook: <text>`. The tick hook's own failure stops the hook for the rest of the process: no more digest
  lines and no more tick steps. A failed `Harmony` patch at start (`install: ...`) leaves the process without a hook from
  the start. A failed or unfinished hash worker (`savehash <tick>: <why>`, or `not finished after 15 s` when the
  process quit first) writes the same event while the hook goes on, and that tick has no `savehash` line.
- **A blocking window.** The result is `error` with the reason `window` and the window's name in the detail. On a
  password-protected server it is `LoginWindow`. Look at `evidence\a\Player.log`.
- **A stale copy.** The guard refuses with `the game copy is stale` when the Steam version changed. Run
  `prepare-game.ps1 -Force`, then `prepare-build`.
- **A pending registry restore.** `registry.pending` in the harness root means an earlier run died before its end. The
  next run restores it before its own baseline. `status` shows the difference. With `concurrentRuns = 2` a live member
  of the registry session also keeps it (`status` prints `registry session:`); the last run of the session removes it.
- **A start refused for its slot** (`concurrentRuns = 2`). `refused: an exclusive run holds harness.lock (<path>)` and
  `refused: every batch slot is held (concurrentRuns=2)` refuse a batch run; `another run holds harness.lock (<path>)`
  refuses an exclusive one, and `refused: a run holds harness.lock (<path>)` refuses `prepare-build`. `status` names
  the holders. All exit 4. `status` opens `harness.lock` for reading for a moment, so a `status` at the same instant
  can refuse an exclusive run, `prepare-build` or `clean` with no run around: start it again once.
- **`refused: seed <name> is in use by another run`.** Another run reads or writes that seed. Start again once it ends.
- **`refused: the installed build is <a>, the run asked for <b>`.** Another workflow installed a build. Install yours
  with `prepare-build` once no run holds a slot, or run with the installed one.
- **`registry.lock was held for 30 s`.** The run ended `error` `start` before any instance started, because another
  run's registry start or end held the lock. Start it again.
- **A run that ended `paused` or `hang`.** `paused` with the clock moving means the game stood paused: look at
  `Player.log` for the letter's tick and at the commands in `world_cmds.dat`. `hang` means a stall: look at `beat` lines
  in `events.log` and at the `too far behind` line in `server.log`.
- **A run that ended `owners-game`, or a start refused with `the owner's game runs`.** A `RimWorldWin64` outside the
  harness root runs. Quit it (or the other rig's game) and start the run again. `run.txt` holds the registry note.
- **A `skip` event or a tick step that never ran.** `events.log` holds one `step` or `skip` line for each tick step of
  the plan (`n` is the step's number). A `skip` of a `fault-` verb is reported as `<role> skipped <verb> at tick <t>`,
  and a tick step below the end timer with neither line ends the run as a plan error, `Rig.CheckTickSteps` finishing
  it with `<role> never ran tick step N (<verb> at tick T)`: the instance passed that timer without the hook, for
  example after a `hookerror`.
- **A first difference that moved or did not reproduce.** The `replay` rerun that localises a difference can name
  another tick or none. Keep both run folders: the first run's `digest.log` files and the rerun's. The findings carry
  the reason.
- **`checkpoint-untrusted` on a replay.** The build has no passing `replay-h2` verdict yet. Run `replay plain
  --save-every 600` on it first; the end hashes then count.
- **Leftover processes.** `mp-harness clean` ends them, using the `pids` file of each run (id, image and start time
  must still match).

## Open question E7

Experiment E7 asked whether a windowed copy with its own product line in `app.info` writes its Screenmanager values
under its own registry key, which would keep a harness run away from the owner's key. The first attempt quit at the entry
scene, where no instance writes those values, so it answered nothing. A rerun that loads a game before it quits would
answer it. Until then the guard restores the values, and the guard refuses a start while the owner's game runs and
stops a run that sees it appear.

## World news rows

The world news lane files a message, letter or archived
dialog raised in a tick or a command in the archive of the colony it concerns. News that names no colony stays in the
spectator faction's archive, and every player's History tab lists it. These verbs, the digest field and the rows below
check it. The rows run on rig A only, on the seed `two-colony-trade`.

- `expect-archive factionId kind target min [max] [def:<LetterDef>] [label:<word>] [since:<game tick>]` counts the
  entries of that faction's archive (its `factionData` entry, or the installed archive) of `kind` (`message`, `letter`,
  `dialog` or `any`) whose look targets name `target` (`caravan:<world object id>`, `map:<map uniqueID>`,
  `thing:<thingIDNumber>` or `any`). The optional parts come in that order and are taken from the end of the list.
  `def:<LetterDef>` counts only letters of that def (exact name) and `label:<word>` only entries whose archived label
  holds the word in any case, the comparison of `expect-news`; both need the kind `letter` and are refused for another
  kind. With `since:<n>` (always the last argument) it counts only the entries created at or after game tick n
  (`IArchivable.CreatedTicksGame`: a message's `startingTick`, a letter's `arrivalTick`, a dialog's `createdTick`), the
  rule of `archive-census` below. It holds when the count lies in min to max. A missing archive counts 0 and the text
  says so; a bad argument fails the step. It writes one `check` event, text like
  `faction 16 archive: expected 1 or more message naming caravan:13, found 0`, or with a bound
  `faction 17 archive: expected 0 to 0 message naming caravan:13 since tick 218542, found 0`; the text names a def and a
  label after the target (`naming any def:NeutralEvent label:opportunity since tick 267233`).
- `expect-news view|stack kind match min [max]` counts the entries of this PC's History view (`view`: what the build's
  History tab lists, `WorldNewsView.ListFor(Find.Archive)`, or `Find.Archive` on a build without it) or of this PC's
  letter stack (`stack`, letters only) that fit `match`: `any`, `def:<letter def>` (letters only), `text:<word>` (in
  the archived label, any case) or `id:<n>`. It writes one `check` event, text like
  `history view: expected 1 or more message matching text:aurora, found 0`, ending ` (WorldNewsView)` or
  ` (Find.Archive: the build has no WorldNewsView)`.
- `world-condition conditionDef ticks` adds the game condition to the world for `ticks` (2,500 to 60,000 in steps of
  2,500) through the Map tab's debug node "Add Game Condition..." (child: the def's label, grandchild: the duration),
  as one synced command with no map. It needs `--debugmode`, no current map on this PC (`world-view nomap`) and a
  condition def with an end message. It writes `worldconditionsent` (`def`, `ticks`, `node=`) and finishes when the
  condition is active, with `worldcondition` (`def`, `start`, `duration`, `ends`, `timer`).
- `world-view nomap` turns the world view on and leaves no current map, the view the client restores after a map
  command for a player who views no map (`AsyncTimeComp.TrySetCurrentMap`, `ViewRestore.NoMap`). `world-view off`
  afterwards leaves the world shown, as a game with no current map shows it.
- `wait-condition conditionDef signal` finishes at once. A watcher raises `signal`, binds it to the timer and writes
  `conditionend` (`def`, `signal`, `timer`) once the world's condition has been active and is active no longer.

`bind-spectators` (above) binds `$spectators`, the spectator faction's id, for `expect-archive`.

`world-condition` reads the view on every PC. The node's action registers the condition on `Find.CurrentMap`'s
manager, and on `Find.World`'s only when there is no current map, on each PC that runs the command. A PC that views a
map then puts the condition on that map, and the PCs diverge. So every role of a row leaves its map
(`world-view nomap`) before the command and keeps it that way. The rows still do, as a precaution not yet shown on the rig:
`DebugSync.HandleCmd` pins the map index to -1 for a global command of an action that reads `Find.CurrentMap` (see the scope
rule for UI clicks, `Add Game Condition`), so the condition should land on the world on every PC whatever it views. "Do
incident" has no such dependence: see the view rule.

Why not an incident: the verb `world-incident` (fire a world incident through "Do incident") could not fire on
1.6.4871. In multiplayer `GameConditionIncidentTargetPatch` (`Source/Client/Patches/Patches.cs`) lets an incident whose
worker is `IncidentWorker_MakeGameCondition` or `IncidentWorker_Aurora` take only a `Map_PlayerHome` target, and those
are the workers of all three world incidents (Core `Storyteller/Incidents_World_Conditions.xml`: Eclipse, SolarFlare,
Aurora), so `TargetAllowed(Find.World)` is false for each. No vanilla quest makes a world condition either
(`QuestNode_GameCondition.targetWorld` is set by no QuestScriptDef). `world-condition` replaces the verb.

Two more verbs, `site-spawn` and `caravan-enter`, were planned for row WM3. They do not exist: no debug site part
raises a defeat letter inside the budget, and WM3 waits for the ambush verb of hold item 5.

**The digest field `f<id>.letters`.** A level 1 field per entry of the world comp's `factionData`, by ascending
faction id: a set hash over the letters of that faction's archive, each item the letter's id with its def's short hash.
Messages are left out, because a catch-up makes the message archives of two PCs differ. The field compares
letter placement in every row that writes level 1 lines. It has one limit, the cull limit of
`SaveElements.DropLocalFields`: the archive culls by `Letter.CanCullArchivedNow`, which reads each PC's own letter
stack, so once a faction's archive holds more than 200 cullable entries two in-sync PCs can cull different letters. A
level 1 `letters` difference in a row whose archive passed 200 entries can be that cull and needs a look at the save
before it counts as a desync. In a multifaction game an unanswered choice letter of a held type (accept joiner, accept
visitors, ransom demand, creep joiner, choose pawn, baby to child, growth moment) is never culled by that rule, and the
cap of 1,000 such letters per archive drops the lowest ids on every PC alike, so a difference comes only from other
letters.

**`archive-census <dump, run folder or seed zip> [since tick]`.** Report-only: it exits 0 whatever the entries name,
and 3 on a bad argument, a path with no save or a save it cannot read. It reads one `save-*.xml.gz` dump, a seed's
`seed.zip` (its `world/000_save`), or every `save-*.xml.gz` under a run folder (by path) and then the run's
`server/Saved/world.dat`. A run folder can be named by its name under `runs`. For each save it prints
`dump <path> tick=<game tick> timer=<timer>` (`game/tickManager/ticksGame` and the world comp's `timer`), one line per
entry of the spectator's archive and a count line:

```text
dump a\harness\save-60119.xml.gz tick=52310 timer=60119
Message id=812 tick=50477 targets=@WorldObject_13 quest=- colony=16
ChoiceLetter id=815 tick=51002 targets=- quest=- colony=none
spectator entries=2 since=- naming a colony=1
```

- An entry's tick is the game tick it saved: a message's `startingTick`, a letter's `arrivalTick`, a dialog's
  `createdTick`. That is the clock of the context that raised it (the world's, or a map's in a map tick), and the
  timer is another clock. `since` lists and counts only the entries at or after that game tick.
- `targets` lists the look targets with their spaces removed, separated by `;`. `quest` is the entry's quest reference.
- `colony` is the first real colony a target names in the dump, `none` when no target names one, and `?` when a target
  refers to something the dump lacks. A real colony is a player faction other than the spectator: the installed faction
  and every `factionData` key. A world object names its faction; a thing its faction, else a prisoner's host faction,
  else the world object or map that holds it; a cell its map; a map the faction of its parent world object; a tile the
  first world object on it that a colony owns. `Saved/world.dat` holds no map, so a thing or cell on a map reads `?`
  there.

**Rows.** S is the seed's start timer (`StartShift`); T is the seed's start tick, `tickManager/ticksGame` of its
`world/000_save` (`SeedInfo.StartTick`, the `tick=` that `archive-census` prints for the seed; 218542 on the measured
`two-colony-trade`). The client sets the world's clock to T when it loads the save, so the run's arrival, raised in the
world tick, carries a tick at or after T on every role, and the seed's own entries an earlier one. Every
`expect-archive` step of WM1, WM2 and WM2b ends `since:T` (without the bound, the spectator check read the seed's own
message on the caravan, tick 88758, on every build); a caravan row on a seed without T is refused. The control build
is `636271f0` with the lane's harness-only commits cherry-picked onto it, including the commits that replaced
`world-incident` with `world-condition`.

- **WM1** `run world-news --seed two-colony-trade`. Branch: `pass`; on each role both `expect-archive` checks hold 120
  timers after the arrival (since T, `$aFaction` holds 1 or more message naming `caravan:$caravan`, `$spectators`
  holds 0): `faction <aFaction> archive: expected 1 or more message naming caravan:<id> since tick T, found 1` and
  `faction <spectators> archive: expected 0 to 0 message naming caravan:<id> since tick T, found 0`; the checkpoint at
  S + 21,000 is equal; digests are equal, `f<id>.letters` included. Control: `fail`, `check`, both roles:
  `faction <aFaction> archive: expected 1 or more message naming caravan:<id> since tick T, found 0` and
  `faction <spectators> archive: expected 0 to 0 message naming caravan:<id> since tick T, found 1`.
- **WM2** `run world-news-away --seed two-colony-trade`. Branch: `pass`; A quits 300 timers after its caravan order
  and returns 300 s after its exit; B's `caravan` event comes before A's return `playing` (else run it once more with
  a longer delay). The checks of B and of A's return read as in WM1. Control: `fail`, `check`, the same two texts as
  WM1's control on B and on A's return.
- **WM2b** `run world-news-replay --seed two-colony-trade`. Branch: `pass`; A's return replays the arrival; the checks
  read as in WM1. Control: `fail`, `check`, as WM1's control.
- **WM3** waits for hold item 5's ambush verb.
- **WM5** `run world-news-wide --seed two-colony-trade --debugmode`. Both roles leave their maps (`world-view nomap`);
  B adds Aurora to the world 300 timers later (`world-condition Aurora 2500`). Branch: `pass`; after a baseline of
  `history view: expected 0 to 0 message matching text:aurora, found 0 (WorldNewsView)`, both roles list the end
  message in the History view: `history view: expected 1 or more message matching text:aurora, found 1
  (WorldNewsView)`. Control: `fail`, `check`, both roles: the baseline holds (`found 0 (Find.Archive: the build has no
  WorldNewsView)`) and the check after the end reads `history view: expected 1 or more message matching text:aurora,
  found 0 (Find.Archive: the build has no WorldNewsView)` (the view lists the own archive only).
- **WM4** `archive-census` on the dumps of WM1, WM2 and one `offline-hold` run (below). Branch: every `dump` block
  ends `naming a colony=0`. Control: the WM1 dumps list the caravan's arrival with `colony=<aFaction>`.

WM5 has no letter stack check: no vanilla world condition sends a letter at its end, and the debug node sends no start
letter. "A world-wide letter is kept on every PC" rests on the unit tests.

WM4 on each build:

1. `mp-harness archive-census <root>\seeds\two-colony-trade\seed.zip`. The `tick=` of its `dump` line is T, the world's
   game tick where every run on the seed starts. Entries before T come from the runs that made the seed (the
   econ-seed-c caravan arrival is one on a seed made before this lane), and the census leaves them out.
2. `mp-harness archive-census <WM1 run folder> T`, the same for the WM2 run folder, and for one
   `run offline-hold --seed two-colony-trade` run folder (A writes xml dumps at S + 7,200 and S + 9,600). WM1 writes
   `a\harness\save-<S+21000>.xml.gz` and `b\harness\save-<S+21000>.xml.gz`; WM2 has the `Saved\world.dat` of the
   console join point after the arrival. The WM2b and WM5 folders hold news after T only when a join point came after
   it, so they are optional.

Expected on the branch: every `dump` block ends with `spectator entries=<n> since=T naming a colony=0`. Read each
`colony=?` line by hand. Expected on the control: the two WM1 dumps list
`Message id=<n> tick=<t> targets=@WorldObject_<caravan> quest=- colony=<aFaction>` and end with `naming a colony=1`
or more. One limit: a map that lags the world keeps its own clock, so an entry raised in its tick early in the run can
carry a tick below T and be left out.

## DLC rows (5708)

The DLC pack adds one generic
verb that runs a vanilla debug action, small check and drive verbs, two seeds and the rows that prove the pack in game.
The rows run on rig A with `--debugmode`. Rig B cannot start two-colony rows (q5708 R-RIGB: trial `error start`), and
`dlc-bio1`, `dlc-mono2` and `dlc-hold2` run on the `dlc-two-colony` seed, so they run on rig A only. Every
harness commit of the pack touches the harness only, so the control build is the protocol 5707 build with those commits
cherry-picked.
Two integration commits stay off the control because they use code that 5707 lacks: I-1 (`DlcScenarios.Build` sets
L6's `AllowUnsafeActions`, which 5707's `ServerSettingsSpec` does not have) and I-2 (`Mp.QuestColonyOf` calls L3's
`QuestOwners.ColonyOf`). On the control the two guard rows therefore run with the setting off, and `expect-quest`
counts by W3's record only (`QuestOwners.OwnerOf`), which every quest of a seed made on 5707 has.

### The verbs

| Verb | What it does |
|---|---|
| `devaction label [child ...] [at x,z \| pawn id] [map id \| world \| ui]` | Runs one vanilla debug action as this PC's synced debug command. The node is resolved on the sender first: the top label without spaces and in lower case, with or without its `...` and its tool prefix `T: `; each child token by the same normalization, a trailing ` [...]` group dropped (`500points` names "500 points [not now]"). A path that does not resolve, that two children match, or that ends on a node with children fails the step before anything is sent (the refusal lists the first 12 children). World scope: an Action node, sent with no map; needs no current map. Map scope (the viewed map, or `map id`, which must be the current map): sent at `at x,z` or the map's center; refused in the world view. Scope ui: the debug window's own click on an Action node (`DebugActionNode.Enter`) in whatever view the sender has, through the same `Enter` and the same `MpDebugAction` wrapper as a click (the other scopes send the command themselves); needs a current map; writes `devactionsent` with `scope=Click`. A pawn tool needs `pawn id`: the verb first pins the pawn with "T: Toggle Movement" (resending only when the pawn stands on another cell or 600 timers after a send, at most 20 sends), then sends the tool at the pawn's cell; the pin stays on. Writes `devactionsent` (and `devactionpin` per pin send) |
| `expect-quest root factionId\|any min [max] [map:id]` | Counts the quests of the QuestScriptDef whose colony is the faction, by the important quest gate's rule (`QuestOwners.ColonyOf`: W3's record when it is a real colony, else the first real colony owning a map parent its parts name, else the faction of its spawn parts' pawn; no colony in a game without multifaction; `any`: every quest), with `map:` only those with a part whose MapParent field holds that map. One `check` event |
| `quest-clock root mapId signal` | Watches the first quest of the root that appears after the step; when its offer expires, checks that the last sample with the offer open read a tick before `acceptanceExpireTick` and the sample that saw it ended reads `acceptanceExpireTick` or later, on the map's clock, and raises `signal` |
| `expect-no-error [unknown]` | Drains the error queue and checks that no error was logged since the last `mark` step (since the process started without one, so every DLC plan marks `start` once it plays, the plan after a return too). Known errors count too. With `unknown` it counts only the errors no known pattern of the instance's mode covers (the rig's `known-patterns.txt` beside the plan, "Known errors"), and the text names the known ones it left out; the step fails without that file |
| `expect-read key subject expected` | Reads one value on this PC and checks it textually; `*` as expected records the value in the check text and always holds; `*>name` does the same and also binds the value to `$name`, so a later `expect-read` can take `$name` as its expected text and the check fails when the two readings differ (`wait-read` does not take `*>`). `>N`, `>=N`, `<N` and `<=N` compare the read, a whole number, with N (a number or a kept `$name`); the check fails when the read is no number. A `wait-read` takes the comparisons and `!text` too (for example `wait-read pawn-job $pawn:Goto >$base leaked` fires when the pawn's Goto count rises above the kept base). Keys below |
| `wait-read key subject expected signal` | Raises `signal` (bound to the timer) the first time the read holds `expected` (a text, `*`, `!text` or a comparison; `*>` and `~` are not taken); writes `readmatch`; a form that holds on any read (`>=0`, `<=N` for a large N, `!none` on `pawn-job`, which is never `none`) fires on the first frame, and one that no read can satisfy (`<0`, a comparison on a key that reads text) never fires; the parser cannot tell either |
| `cancel-read signal` | Ends every `wait-read` watcher of the run whose signal is `signal` (a watcher whose event never came would otherwise read the game every frame to the end of the run). A watcher that has fired or never existed is no error; the step writes `readcancel signal=<signal> count=<n>`, with the number of live watchers it ended |
| `precondition key subject expected name [leg]` | Reads one value on this PC as `expect-read` does (the same keys, subjects and expected texts but no `*>` keep), and writes a `precondition` event (`name`, `ok`, `scope` `run` or `leg`, `text` = `<name>: <key> <subject>: expected <expected>, read <value>`). It is no check: a failed read counts for no failed check. The verdict reads the events: a precondition that did not hold ends the run **`inconclusive`, reason `precondition`**, with the detail `<role>: precondition <text>` (and `; n checks failed` when checks failed too, which the unmet precondition explains: the checks rested on it). The verdict is `inconclusive` unless a later step throws: a step that throws (a verb on a map that does not exist, `set-world-classic-mortars` with no spectator) ends the run `error`, reason `plan`, which outranks `inconclusive`, and a `precondition: ...` finding. Without `leg` this holds whatever else failed. With `leg` the other legs of the row still decide: a failed check or log violation still gives `fail`, and only a run that would pass is `inconclusive`. A row uses it for what its checks rest on (a caravan with path left to walk), so a run where that did not come about is never a pass and never a fail. The name is `[a-z0-9-]+` |
| `select-thing thingId` | Selects the spawned thing alone, as a click on it does (`Find.Selector.Select`), without changing the map in view or any game state. A `$name` stands for the id. It writes a `select` event (`thing`, `selected`, the count now selected). The presence rows use it to give B a selected colonist before it leaves, so the view memory has a selection to remember |
| `view-map mapId [x,z\|$name]` | The player's map switch with a camera jump (the map's center without a cell). A `$name` stands for a whole cell, such as one kept by `expect-read thing-cell $corpse *>corpseCell` |
| `bind-thing name ThingDef mapId [newest\|oldest [soft]]` | Binds `$name` to the newest (default) or oldest spawned thing of the def on the map. Without `soft` a map with none ends the run `error` (`plan`). With `soft` (the order must be named) a miss writes a `bindmiss` event and binds `$name` to the id 2147483647 (int.MaxValue; a negative id would be refused by the read checks), which no thing has: reads of it say `gone` and a precondition on them ends the run `inconclusive` |
| `signal-after timers signal` | Raises `signal` (bound to the timer, as `wait-read` does) once `timers` timers of play passed since the step, with no read; writes `signalafter`. The bound of a wait whose read may never match: the plan puts it beside the `wait-read` that raises the same signal, and the first step on the signal is a run precondition that tells the two apart (R-MONO3). `cancel-read signal` ends it like a `wait-read` watcher. `timers` is a whole number from 1 to 1,000,000 |
| `animal-column forage\|dig pawnId on\|off` | The Animals tab's checkbox: the column worker's `SetValue` |
| `fish-zone mapId cells` | Designates a fishing zone of up to `cells` cells, sets "Pause when satisfied" through the synced field and binds `$fishZone` |
| `fish-tab zoneId seconds` | Stands for an open fishing tab: every frame for that many seconds reads `PausedDueToResourceCount` and calls `RecheckPausedDueToResourceCount` on this PC; writes `fishtabend` |
| `save-menu name` | The Escape menu's save (`SaveGameWindow.Accept`, bound by name); writes `savemenu` with `file=yes\|no` 10 s later |
| `order-job pawnId JobDef targetId` | The player's job order |
| `gizmo-click thingId word\|@targeter` | Clicks the one command whose label holds the word, or with `@targeter` the one `Command_Action` whose icon is the thing's own targeting icon (`ITargetingSource.UIIcon`, the void monolith's Activate command at every level); fails when it is disabled, when no command or two match, or when the thing has no loaded targeting icon |
| `dialog-option windowType index` | Answers the topmost `Dialog_NodeTree` (option `index`) or `Dialog_MessageBox` (button A 0, B 1) |
| `expect-gizmo thingId word\|@targeter enabled\|disabled\|guarded\|absent` | Judges the command named as in `gizmo-click`. `guarded`: disabled with the tooltip of the thing's own unsafe action guard (MONO-AWAKEN's for the monolith); another reason reads `disabled`, and an expected `disabled` accepts `guarded`. Two matches fail the check; a thing without a loaded targeting icon fails the step, so `@targeter absent` cannot pass on a missing texture. The text carries the label and the `disabledReason`, or the refusal for `absent` |
| `expect-option thingId pawnId word live\|dead\|absent` | Judges the float menu option the pawn gets on the thing's cell |
| `psychic-ritual spotId PsychicRitualDef` | Creates the fork's synced psychic ritual session at the spot and starts it with its default roles |
| `forge-pilot pawnId consoleId` | What a modified client could send while the server forbids gravships: `pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.PilotConsole, console))` from the interface, without the float menu option. The mod syncs that method, so it runs as a command on every PC, where cancel point C1 (GRAV-PILOT) sees it; the option's guard never runs. The thing must carry `CompPilotConsole` and stand on the pawn's map. Writes `forged` (`verb`, `pawn`, `job`, `target`, `timer`) |
| `forge-activate pawnId monolithId` | The job vanilla's `OrderActivation` orders (`Building_VoidMonolith.cs:571-579`): `ActivateMonolith` with the monolith as its only target (1.6.4871 sets no activation item there), sent through the same ordered job sync. `OrderActivation` itself is no sync method, so the verb never calls it: it would run on one PC and desync. Cancel point C2(b) (MONO-AWAKEN) skips it while the server forbids it and the next level is VoidAwakened. Writes `forged` |
| `pit-collapse thingId` | Begins the collapse of the pit gate with the id, on any map, through the synced, debug-only `PitGate.BeginCollapsing` called from the interface (so it runs on every PC; the server drops it without dev mode rights). The collapse ends 25,000 to 27,500 ticks later and its stage 2 holds the last 3,600. Writes `pitcollapse` with `thing` and `timer`, before the send |
| `harbinger-check` | Makes the world's next tick run its harbinger tree check through the client's debug-only synced `HarbingerCheckDebug.CheckNow`, a world command that runs on every PC; the server drops it without dev mode rights. It only sets `GameComponent_Anomaly.nextHarbingerTreeCheckTick` to the world's `TicksGame - 1`, so the check runs in the world's own tick under the spectator, as in play. Writes `harbingercheck` with `timer`, before the send |
| `bind-caravan-pawn name caravanId first\|last` | Binds `$name` to the thing id of the first or last pawn of the caravan's pawn list (`PawnsListForReading` order); needs no seed fact for the pawns. Writes no game state |
| `transfer-count thingId n` | Sets the count of the transferable that holds the thing in the one open session that has transferables (the world's splitting session, else a forming session on a map) through the synced field the dialog's count buttons use (`SyncFields.SyncTradeableCount` inside a field watch), so the change goes out as the field command and the session's owner check runs on every PC. The field buffers its changes: this PC shows the new count at once and sends it 200 ms after the last change, so a plan waits before the next command (`split-owner` waits 600 timers) |
| `split-accept` | Calls the world's splitting session's `AcceptSplitSession`, the call the dialog's Accept button makes; a synced method called outside a command, so it goes out as one. Throws when no splitting session is open |
| `form-open mapId` | Opens the game's caravan forming dialog for the map, as the settlement gizmo does: `new Dialog_FormCaravan(map)`. The mod's constructor patch turns it into the synced `StartFormingCaravan`, which creates the forming session on every PC (the session checks apply: the sender's own faction on a map it is on). Finishes once the map holds a forming session (limit 30 s) |
| `form-instant mapId` | The forming dialog's debug button "Send instantly" for the map's session: the synced, debug-only `DebugTryFormCaravanInstantly` forms the caravan from the pawns that have a count and ends the session. Needs the server's debug mode and dev mode on this PC. Finishes once the map holds no forming session (limit 30 s) |
| `caravan-enter caravanId mapId` | The player's Enter click for a caravan standing on the map's own settlement: builds `map.Parent.GetFloatMenuOptions(caravan)` (the mod syncs each option's action when the list is built) and calls the action of the one option whose label starts with `Enter` (`DlcChecks.EnterWord`; the dev-mode option `... (Dev: instantly)` is left out; a wrong word lists the labels). Finishes once the caravan is gone from the world (limit 30 s) |
| `set-has-quest pawnId 0\|1` | **Test-only.** Needs the server's debug mode, the Odyssey DLC and a trader, else it fails the step with that reason. Writes game state: sets the trader's `Pawn.mindState.hasQuest` outside the command stream, which is why the rig runs it on **each** role's plan on the same signal, before the trade starts (no tick reads the flag in between; only the trade's own quest hand-over does). It exists because the game sets the flag at random (`TradeUtility`, Odyssey only), so the row cannot wait for it. It refuses unless the server's debug mode is on, refuses a pawn that is no trader (`TraderKind` is null), and writes a `testwrite` event (`what=hasQuest`, `pawn`, `value`) for every write, so `events.log` shows each one. It lives only in `Source/HarnessDriver`, which loads only under the harness |
| `bind-trader name mapId` | Binds `$name` to the lowest thing id among the spawned pawns on the map that can trade now (an arrived trade caravan's trader); fails with the number of pawns it saw when none can. Writes no game state |
| `trade-cancel` | The trade window's Cancel button for the world's first trade session: the synced `TradingWindow.CancelTradeSession`, which removes the session and gives a quest-carrying trader's quest on every PC (TRADE-1). Throws when no trade session is open |
| `bind-newborn name mapId` | Binds `$name` to the id of the one spawned pawn of the map that awaits a name (a naming deadline of 0 or more); fails when none does or when several do. Writes no game state |
| `pawn-read pawnId` | Writes one `read` event (`what=pawn`, `text=id=<id> <full name> (alive\|dead)`, `none` for a missing pawn) at the tick step's timer. Run it as a tick step (`when tick == N`) on both roles at one tick: the verdict compares the two texts (`Verdict.ReadDifferences`) and reports `desync, reason reads` when they differ. Writes no game state |
| `queue-incident factionId mapId delayTicks IncidentDef` | Queues the incident for the map in the faction's own queue (its `FactionWorldData` storyteller) through the client's debug-only synced `QueuedIncidentDebug.QueueIncident`, so every PC queues the same entry. The game has no synced way to queue an incident and a local `Add` desyncs, so 5709 carries this one method; the server drops it without dev mode rights. It is a world command: the fire tick is the world's `TicksGame` plus the delay (0 to 600,000), and the client's Add prefix moves it onto the map's clock. The parms are the def's `DefaultParmsNow` for the map, forced. Writes `queueincident` with the queue's entry count before the send |

Read keys: `anomaly-level -` (level def), `forage id`, `dig id` (`true`/`false`), `thing-cell id` (`x,z` or `gone`),
`map-held id` (map id or `none`), `window TypeName` (count of open windows), `ransom-letters pawnId` (ransom demands
over every faction archive naming the pawn), `ransom-target n` (the kidnapped pawn of the n-th demand, oldest first, or
`none`), `goodwill a:b`, `world-ticks -` (`TicksGame/worldTicks`), `growth-session pawnId` (`1`/`0`, every map's and the
world's sessions), `fish-pause zoneId` (`pausedDueToResourceCount/lastPauseCheckTicks`, read from the fields; the map
digest does not hold them), `quests root` (count), `unsafe-actions -` (`on`/`off`: the server's allowUnsafeActions as
this PC's world holds it), `cancels id` (how often this process logged the cancel line `Unsafe action <id> was
cancelled: the server does not allow it.` of an unsafe action id such as `MONO-AWAKEN`), `job-count JobDef` (the spawned
pawns on every map whose current or queued job is of the def), `pawn-job pawnId:JobDef` (how many of that one pawn's
current and queued jobs are of the def; `0` when no map, caravan or world pawn list holds the id, `none` when the thing is
no pawn), `queue factionId` (the faction's own incident queue in
its order, each entry `def@target@fireTick` with `@tried` for an entry that tried to fire, the target a map id, `world`,
`caravan` or `none`, joined by commas; `empty`; `none` without the faction's data), `queue factionId:IncidentDef`
(the count of that def's entries: `1` while one waits, `0` once it has gone), `queue-fire factionId:IncidentDef`
(the fire tick of the first entry of that def, or `none`), `map-ticks mapId` (the map's own
`mapTicks`, or `gone`), `history-letters LetterDef` (the count of letters of that def in this PC's History view, the
entries `expect-news view` reads), `pit-stage id` (the pit gate's collapse: `idle` before `pit-collapse`, then the
stage `1` or `2` of `PitGate.CollapseStage` computed on the gate's map clock (the driver reads outside map context,
where the game's getter would read the world clock); `none` for a thing that is no pit gate, `gone` when missing or
on no map),
`route-cursor -` (the harbinger picker's saved turn `incidentRouteCursor`: the picked colony's place in the roster plus
1; `none` without a game or on a build without the field), `thing-count mapId:ThingDef` (the spawned things of the
def on the map; `none` without the map or the def), `archive-letters factionId:LetterDef` (the letters of that def
in the faction's archive as this PC holds it, the entries `expect-archive` counts; `none` without the archive),
`growth-option pawnId` (`1` when the pawn's growth moment session offers this PC the colonist bar's option to open the
window, else `0`; `none` without a session), `caravans -` (the count of caravans of the player colonies in the world, an NPC
faction's caravan left out; `none` without a world), `caravan-of pawnId` (the id of the caravan that holds the pawn, or
`none`), `transfer-count thingId` (the count of that thing's transferable in the open session, or `none`), `has-quest pawnId`
(`1` or `0`: the pawn's `mindState.hasQuest`; `none` for a missing pawn), `trade-sessions -` (the count of trade sessions of
the world), `traders mapId` (the count of spawned pawns on the map that can trade now; `none` without the map), `map-condition mapId:GameConditionDef` (`1` when the condition is active on that map's own manager, else `0`; `none` without the map or the def), `newborns mapId` (the count of spawned pawns of the map with a naming deadline of 0 or more), `naming-near pawnId` (from the pawn's map clock: `far`, `near` with 600 ticks or fewer to the deadline, `due` past it, `cleared` when the deadline is below 0 because the pawn was named, `none` without a map), `name-state pawnId` (`none` without a pawn or a name, `dead` for a dead pawn, `placeholder` for a name triple whose first name is the translated game word `Baby` (`DlcChecks.BabyNameKey`), else `named`). `queue` also takes `spectator` and
`spectator:IncidentDef`: the spectator faction's queue on the reading PC, `none` outside multifaction. `viewers mapId` is
the number of players this PC counts as looking at the map (`AsyncTime().CurrentPlayerCount`, the value the `PlayerCount`
command moves and the viewed-map update feeds; it is not saved with the game, so a PC that reloaded counts only the
commands it has seen since); `none` without the map. It reads only.

An expected text `!text` (a `wait-read` takes it too) holds when the read differs from `text`; the plan names a kept reading
with it, such as `!$corpseCell` after `expect-read thing-cell $corpse *>corpseCell`, and the runner substitutes the
name before the check.

The cancel line is a `Log.Message`. The driver turns it into a `logmark` event (`LogMarks`), so `events.log` shows when
each PC logged it, and the read key `cancels` counts those lines. The error watch counts only errors, exceptions and
asserts, so `expect-no-error` holds with the cancel lines and needs no exclusion for them.

### The view rule

Vanilla's "Do incident" fires at the private `GetTarget()`: the world while `WorldRendererUtility.WorldSelected`, else
`Find.CurrentMap`. The world view is each PC's own and a map command does not change it, so a PC in the world view, or a
joiner with no map (every map command leaves such a PC in the planet view), fired a map incident at the world, where it
does nothing, and the PCs diverged (R-MONO3 rig B). `DebugIncidentTargetPatch` (`Source/Client/Debug/DebugSync.cs`) now
answers `GetTarget` from the command while a debug command runs: the command's map, else the world object the command
rebuilt as the selection, else the world (`DebugIncidentTargetPolicy`). So the view no longer matters to "Do incident",
"Do incident x10" and "Do incident w/ points"; only `dlc-debug-target` and `dlc-debug-target-world` rely on that,
by putting B in a view that used to diverge. Every other DLC row still puts **every role** on its own map
(`world-view off`, `view-map`) before a map-scoped `devaction` of either role, and in the world view with no map
(`world-view nomap`) before a world-scoped one, because other debug actions read the view (see the list under R-DBGT1).
`devaction` refuses on the sender when its view does not fit. A row's own steps start at `ActAt` = 3,600 timers of play,
after B has joined (about 2,000) and taken its view.

### Labels (RimWorld 1.6.4871)

| Token | Node | Children | Scope |
|---|---|---|---|
| `doincident` | "Do incident" (`labelGetter` adds the target; the path carries the label field) | IncidentDef defName | map |
| `generatequest...` | "Generate quest..." | QuestScriptDef defName, then `<N>points` | map or world |
| `kidnapcolonist`, `forcebirthday`, `tameanimal`, `trainanimal`, `togglemovement` | "T: Kidnap colonist", "T: Force Birthday", ... (pawn tools) | none | pawn |
| `setanomalylevel...` | "Set Anomaly level..." | MonolithLevelDef defName (`Inactive`, `Stirring`, `Waking`, ...) | map |
| `discoverallentities` | "Discover all entities" | none | map |
| `spawnpawn...`, `spawnpawnwithlifestage...`, `spawnthing` | spawn tools | kind (and life stage) or the thing option | cell |
| `incrementtime` | "Increment time..." (PlayingOnMap) | `1hour`, `6hours`, `12hours`, `1day`, `15days` | world. **It moves no clock under async time** (rig rounds 5 and 6): the action only writes the TickManager's scratch value `ticksGameInt` (`TickManager.DebugSetTicksGame`); in a map command `AsyncTimeComp.PreContext` set it to the map's `mapTicks` and `PostContext` puts the old value back, a map's tick then writes `ticksGameInt = mapTicks` again, and the world's tick counts `AsyncWorldTimeComp.worldTicks` on its own. `clock-gap` stayed 52,000 after `incrementtime 15days`. A row that needs a map clock far from the world clock runs on a seed that holds the gap (`derive-clock-gap-seed.ps1`, "The seeds") |

### The seeds

Make them on the control build (`rig/dlc-ctl`), so no 5708 behaviour is baked in:

1. `run dlc-seed --seed two-colony-trade --debugmode`, then `facts <run folder> dlc-two-colony --export`. A spawns a
   9-year-old colonist and a Gorilla at `$aLandX,$aLandZ`, tames and trains it (`expect-read forage $animal true`),
   designates a 12-cell fishing zone on A's map, binds the monolith (oldest `VoidMonolith`) and sets the level Inactive.
   Facts added: `child`, `animal`, `fishZone`, `monolith`. The last `wait-read` raises `arrived` (the fact the export
   needs) and a console join point follows 5 s later.
2. `run dlc-day6 --seed dlc-two-colony --debugmode --ticks 160000 --speed 4`, then `facts <run folder> dlc-day6 --export`.
   It plays until a MechanoidSignal quest exists (`wait-read quests MechanoidSignal 1 arrived`), then a console join
   point. On 5707 exactly one colony gets the quest.
3. `pwsh -NoProfile -File tools\harness\derive-ri2-seed.ps1` derives `dlc-two-colony-ri2` (R-RI2's seed) from
   `dlc-two-colony` without a run. It copies the seed zip entry by entry and changes the world save in two places: the
   world clock (`tickManager/ticksGame`) moves on 360,000 ticks, from 267,233 to 627,233, with `gameStartAbsTick` and
   the map saves as they are, and Ideo_8's Festival precept "Dutiful Immolation" gets `isAnytime` False and
   `triggerDaysSinceStartOfYear` 21. The seed has the world clock 360,000 ticks (6 days) further ahead of the maps'
   clocks than its source has. The maps keep their saved clocks and tick on from them in the run. A real async game has
   its maps ahead of the world, so the seed is built for this row and is not a state that play reaches. `facts.txt` is
   copied as it is; `seed.txt` names the source (`from=`) and the edits (`derived=`). The same
   source gives the same bytes; `-Force` replaces an existing seed. Its test is `tools/test/derive-ri2-seed-test.ps1`.
   Why the clock moves: the festival's opportunity letter needs the world's game tick at or above 600,000 (60,000
   times Festival's `skipOpportunityLettersBeforeDay`, 10, the PreceptDef default), and dlc-two-colony's world never
   gets there inside a row. Why day 21: the shifted world starts at day 20.7 of the year, so the trigger fires at
   world tick 645,000, 17,767 world ticks after the start, with no time jump.

4. `pwsh -NoProfile -File tools\harness\derive-clock-gap-seed.ps1` derives `dlc-two-colony-gap` (the seed of `ritual-funeral` and
   `dlc-scanner`) from `dlc-two-colony` without a run. It copies the seed zip entry by entry and changes three numbers: the world
   clock (`tickManager/ticksGame`, 267,233) grows by `-WorldShift` (700,000) and A's map clock (`mapTicks` of
   `maps/000_0_save`, 313,546) by the shift `-MapShift 0=1300000` names. B's map (314,863) is left. The seed holds A's map 646,313
   ticks ahead of the world and B's 652,370 behind it, both more than the nine days (540,000) that a funeral obligation lasts.
   Why: the game's `incrementtime` moves no clock under async time (rig round 6, see the devaction table), so a row that needs the
   gap cannot make it with a step. `gameStartAbsTick` and every other value stay, so the dates move with the clocks, as in
   `dlc-two-colony-ri2`. `facts.txt` is copied; `seed.txt` names the source (`from=`) and the edit (`derived=`). The same source gives
   the same bytes; `-Force` replaces an existing seed. Its test is `tools/test/derive-clock-gap-seed-test.ps1`. Unproven until a rig run:
   whether a map 1.3 million ticks on loads and ticks without a new error line.

Copy the seeds to rig B's `seeds\`.

### The rows

All rows run on `dlc-two-colony` but `dlc-seed` (two-colony-trade), `dlc-day6` (dlc-two-colony), `dlc-quest1`
(dlc-day6), `dlc-ri2` (dlc-two-colony-ri2) and `dlc-save1` (`mf`); a row on another seed is refused. Leave out `--seed` and a DLC row takes its own seed (`dlc-quest1` on `dlc-day6`). Rig round 1 ran `dlc-quest1 --seed dlc-two-colony`, the seed of the other rows, and the run was refused after 1 second: the row runs on `dlc-day6`, and a run with that seed (or none) passed. "Fix" is the integrated 5708 build, "control" is
`rig/dlc-ctl`.

| Row | Scenario | Expected on the fix | On the control |
|---|---|---|---|
| R-BIO1 | `dlc-bio1` | growth session for `$child`, then the kidnap: `growth-session 0`, `map-held none`, no error | fail: the session throws each map tick (error check) |
| R-TRADE | `dlc-trade` (v0.1.2) | after the cancel `has-quest` reads 0 on both roles, digests equal | ctl: a build with the TRADE-1 fix reverted (the original `Close` runs on the clicking PC only), so B reads 1 or the digests differ; unproven RED until the control runs |
| R-BIO1, return half | `dlc-bio1-return` (v0.1.2) | the child leaves on a caravan and comes back: `growth-session 0` while away and after the return, `map-held` `none` then A's map, `caravan-of` the caravan then `none`, no error | a session that survives the trip or starts again on return reads `growth-session 1`; the session that throws each map tick while the child is away fails the end check (the R-BIO1 control) |
| R-BIO2 | `dlc-bio2` | windowed. Machine check: at the session's start (`grown`) and 600 timers later `growth-option $child` reads 1 on A and 0 on B. The window reads past the letter's timeout (`GrowthMomentWindow` 1 on A, 0 on B) only confirm that the timeout came | fail: B's `growth-option` reads 1 (the colonist bar offers B the window); the window itself opens on A only on both builds |
| R-ANO4 | `dlc-ano4` (A windowed, `--mixed`) | A views the corpse, turns god mode on at ActAt + 1,500 (the corpse offers "DEV: Teleport" only with dev mode and god mode), clicks the teleport (`gizmo-click $corpse Teleport`) and turns god mode off; the corpse moves. Machine check: A's read at ActAt + 2,400 is `!$corpseCell`, so it fails when the corpse stayed on the kept cell. The cells at ActAt + 1,200 to 4,800 are equal on both roles (the operator compares the two check texts, first-run check 12; the digests judge the same positions). Unproven until a rig run | ctl-a: vanilla `IsOutsideView` reads each PC's camera, so A, which views the corpse in its window, keeps it on the kept cell and A's `!$corpseCell` check fails, while B's copy moves and the digests differ. A runs windowed because a batch camera's view rect holds no cell; `run` refuses the row with a batch A |
| R-ANO6 | `dlc-ano6` (spike) | owner check (q5708 prep 4.2); not automatable as built, and no sweep runs it (code has no sweep list: the scenario names in the usage line and `DlcScenarios.Names` include `dlc-ano6`, so a sweep built from them must leave it out). The row spawns the ritual spot through `devaction spawnthingwithwipemode Vanish PsychicRitualSpot at x,z` (plain `spawnthing` lists only IsDebugSpawnable defs, which leave out player-buildable buildings), starts the ritual and counts unknown errors only (`expect-no-error unknown`: the Stirring set logs the known `6da804d6` error). Nobody picked up the Bioferrite offering in 6,000 timers, so the offering and the hold are not proven | the hold throws on a whole stack |
| R-MONO1 | `dlc-mono1` | A investigates the monolith; the console join point goes 2 s after A's dialog asks (`JoinPointBeforeRejoin`), and B rejoins only on `joinpoint-done`. B then views A's map (the dialog is held in map 0's `mapDialogs` and drawn only on that map's view), reads `window Dialog_NodeTree` = 1 (600 timers after it plays again), and views its own map again. A answers at ActAt + 4,800 timers, so B's read cannot race the answer. Both reach Stirring. The end check is `expect-no-error unknown`: the rejoin's reload logs the known errors a second time | B's load fails |
| R-MONO2 | `dlc-mono2` | both roles read the revealed letter `ThreatBig` in A's archive at least once at their `revealed` (`archive-letters <aFaction>:ThreatBig`); A's History view lists it | not RED on one rig, see below |
| R-MONO3 | `dlc-mono3` | A views its map through collapse stage 2. The end check is `expect-no-error unknown` (the level set logs the known `6da804d6` error). Both roles watch for the gate (`wait-read thing-count <aMap>:PitGate >=1 emerged`, not exactly 1, since a second gate may stand; it emerges 5,000 to 20,000 ticks after the incident) and bind the **oldest** PitGate of A's map on the `emerged` signal (B with `soft`: no gate binds the id 2147483647, which reads `gone`); A then runs `pit-collapse` at once (the gate fires no incident before its collapse, because `PitGate.IsCoolingDown` holds 450 ticks after it opens). The run lasts 54,100 timers, past the latest emergence and collapse. Machine check: both roles start `wait-read pit-stage $pitgate 2 stage2` (it does not block; the stage is computed on the gate's map clock), the step on the `stage2` signal marks it, and `expect-read pit-stage $pitgate 2` follows a frame or more later (the next step on that signal; the cursor runs one step per frame), because the stage is the last 3,600 map ticks before the collapse and the gate is gone after it: a read 300 timers later read `gone` five seconds after the signal in rig round 2 (row A1), though the signal had proved stage 2; the digests are equal. **Bounded waits, and what a run may read.** `signal-after N signal` raises a signal after N timers of play: `signal-after 21200 emerged` (the latest emergence in ticks plus margin; on B it starts at the incident's time, ActAt+300, because B joins before the incident and a timer from its own start would be due before a late emergence; the `emerged` watcher is cancelled after the bind) and `signal-after 28700 stage2` (the latest collapse plus margin); a second watcher `wait-read pit-stage $pitgate gone stage2` raises `stage2` when the bound gate is gone. The first step on `stage2` is the run precondition `stage2-reached` (`pit-stage $pitgate 2`): when the signal came from a timer or from the gate's disappearance it reads `idle` or `gone` and the run ends **`inconclusive precondition`** within minutes; `cancel-read stage2` ends the watchers after the read. **Expected outcomes, plainly.** Binding the oldest gate makes B bind the gate A collapses only if B is playing before that gate is gone. `pass` needs B to join before the first gate collapses. A late B (round 9: A's gate 35748 was gone when B joined at timer 79,660, and B's only gate was the later 36821, which stays idle) cannot see stage 2: the run is `inconclusive precondition` (`stage2-reached`), not a hang, and not a pass; its digest verdict still applies. The earlier claim that binding the oldest gate fixes the late joiner was wrong. Unproven until a rig run | ctl-a: the shake draw moves the map's random stream on A only, which views the gate's map, so the digests differ (the stage read holds there too). The harness does not run the control itself |
| R-MONO-END | `dlc-mono-end` (windowed, operator; a batch A is refused) | Disrupted on both, credits on A only, no unknown error (the end check is `expect-no-error unknown`) | not run |
| Q1 spike | `dlc-timejump` | digests equal; the two `world-ticks` readings | n/a |
| R-RI2 | `dlc-ri2` (dlc-two-colony-ri2) | the shared ideo's festival fires at world tick 645,000 with no time jump; at timer 12,000 A's archive holds 1 or more `NeutralEvent` letters labelled `opportunity` since the seed's world tick, B's none. Unproven until a rig run | ctl-a: the spectator raises the letter in its own archive, so A's count reads 0 and A's check fails |
| R-QUEST1 | `dlc-quest1` | each colony has exactly one MechanoidSignal quest | the other colony has none |
| R-HOLD1 | `offline-hold` (unchanged) | its held hashes. A b that plays after the console join points (the rig sends them late, `inconclusive late-start`) cannot test the hold | passes |
| R-HOLD2 | `dlc-hold2` | the quest (`ThreatReward_GameCondition_Joiner`, see first-run check 8) is generated from the world view; its map is A's; B's held hashes equal. The "500 points" child reads with no "[not now]" and the quest appears (v0.1.1 rows) | no RED on one rig (regression row) |
| R-HOLD3 | `dlc-hold3` | the offer (`ThreatReward_GameCondition_Joiner`, 1 to 2 days; the run lasts 150,000 timers) expires at its tick on B's map clock (the check brackets it between two samples); no desync from the debug command. Unproven until a rig run | expires early |
| R-ANIM | `dlc-anim` (`--mixed` or `--windowed`: `animal-column` draws the Animals tab's table and a batch A throws in `Verse.Text`; the run refuses a batch A, sweep 1205 P77) | `forage false` on both | B keeps `true` |
| R-FISH | `dlc-fish` | the `fish-pause` readings equal on both roles | A's tab rewrites the flags |
| R-RANSOM | `dlc-ransom` | one demand names the colonist; targets equal on both | the PCs pick differently |
| R-SAVE1 | `dlc-save1` | a join point follows the creation by itself (verdict join point count at least 1) | none |
| R-SAVE2 | `dlc-save2` | digests equal after the join point; `savemenu file=yes` | A's save differs |
| R-GUARD | `dlc-guard-off`, `dlc-guard-on` (A windowed, `--mixed`; a batch A is refused) | the Activate command (`@targeter`) `guarded` by MONO-AWAKEN's tooltip; `enabled` with the setting on | off half: enabled. Expected on the fix: the verdict is `pass`: the end check is `expect-no-error unknown`, so the known level error `6da804d6` does not fail it |
| R-UNSAFE-OFF-FORGED | `dlc-unsafe-forged` (rig A) | on the cancel signal `cancels MONO-AWAKEN 1`, `job-count ActivateMonolith 0` and `window Dialog_MessageBox 0`, 600 timers later the job and line counts again, and `anomaly-level Waking`, on both roles; digests equal; no error | not run (the read key `unsafe-actions` needs the 5709 game comp) |
| R-UNSAFE-RELOAD | `dlc-unsafe-reload` (rig A; windowed A only, `--mixed`: the batch tries ended `error plan` on a null texture in the game's gizmo code) | both flags read `off` after the reload; A's check `expect-gizmo <monolith> @targeter guarded` holds (a verdict of `inconclusive error-unknown` from the known Waking NRE hides a failed check in its detail `n checks failed`, so read A's check line); the same three checks on both; after the join point and B's rejoin `unsafe-actions off` and `cancels MONO-AWAKEN 1` on both; digests equal; no error | not run (the same) |
| R-INCIDENT-OWNTICK | `incident-owntick` (5709) | the entry waits while B's map is paused, fires in B's map's tick after the resume; digests equal | see "Queued incident rows" |
| R-INCIDENT-HELD | `incident-held` (5709) | the entry waits through the hold and the join point, fires after B returns; B's held hashes equal | see "Queued incident rows" |
| R-INCIDENT-ROUTE | `incident-route` (5710) | `queue spectator:HarbingerTreeSpawn 0` at ActAt + 600, after each forced harbinger check and at the end; each colony's count reads 2 at ActAt + 600; after two `harbinger-check`s `route-cursor` differs from its kept reading (two colonies picked); the verdict has no unknown error (a failed transpiler shows as one); digests equal | the spectator's count is above 0 from the start and holds A's four entries; `route-cursor` reads `none` |

R-ANO4 runs with A windowed: `run dlc-ano4 --seed dlc-two-colony --debugmode --mixed`. ctl-a's `IsOutsideView` reads
A's camera, and a batch camera's view rect holds no cell (the batch display is 0x0), so a batch A moves the corpse like
B and the control cannot fail; `run` refuses the row without a windowed A.

R-BIO2 runs windowed: `run dlc-bio2 --seed dlc-two-colony --debugmode --windowed` (127,200 ticks, owner window). BIO-2
gates the colonist bar's option to open the growth window (`GrowthMomentSession.GetBlockingWindowOptions`) to the
child's own players. The window's own opening at the timeout checks the child's players on both builds, so the window
reads cannot tell the builds apart. The machine check is the option: `growth-option $child` reads 1 on A and 0 on B at
the session's start and 600 timers later, and ctl-a reads 1 on B. The window reads past the timeout only confirm that the
timeout came. A's resume watchers cover both maps, so a letter pause
does not stop the clocks before the timeout; they read the speeds only, so the session's pause at the timeout holds.

R-MONO2: A sets Stirring at ActAt and fires `SightstealerArrival` 300 timers later. The reveal letter goes to A's
archive, which B's History view never lists (`WorldNewsView`: B's own archive and the spectator's entries routed to B).
Both roles therefore `wait-read archive-letters <aFaction>:ThreatBig 1 revealed`, the letter in A's archive as each PC
holds it. 600 timers after `revealed` each runs `expect-archive <aFaction> letter any 1 def:ThreatBig` and
`expect-read archive-letters <aFaction>:ThreatBig *`, and A also runs `expect-news view letter def:ThreatBig 1` and
`expect-read history-letters ThreatBig *`. The row plays 36,000 ticks. If no sightstealer is revealed the role blocks at
`revealed` and the run fails, which reads as "no reveal". The control's choice between letter and message reads each
process's real time, and both rig instances see the reveals at the same wall time, so both PCs choose alike and the
control cannot differ between them on one rig. The row proves the letter def and equal letters on the fix; the control
half stays an owner check.

R-RI2 runs on `dlc-two-colony-ri2` (see "The seeds") and counts
`expect-archive <faction> letter any <min> [max] def:NeutralEvent label:opportunity since:<seed tick>` at timer 12,000:
A's archive 1 or more, B's none. The seed's world starts at 627,233 and the festival's trigger fires at 645,000, about
3,000 timers in at the 6 world ticks a timer of the v0.1.1 runs, so the check leaves room for a slower world. The row
sends no time jump. What the row rests on:

- The colonies and the spectator follow one ideo, Ideo_8. The ideo ticks in the world tick, and RI-2's
  `IdeoTick_FollowerContext` pushes its first real follower, A (faction 16), so the trigger's
  `Faction.OfPlayer.ideos.Has(ideo)` holds and the letter is archived under A. B gets none: the old expectation
  (B 1 or more, A none) was wrong for a shared ideo. Without the fix the world tick runs under the spectator, which
  follows Ideo_8 too: the obligation is added and the letter is raised with no target (the spectator has no home map),
  so it stays in the spectator's archive and A's count reads 0.
- The letter is `Find.LetterStack.ReceiveLetter(obligation.LetterLabel, ..., LetterDefOf.NeutralEvent, ...)` in
  `Precept_Ritual.AddObligation`, and `RitualObligation.LetterLabel` is the key `RitualOpportunity`, "{0} opportunity"
  in the English Keyed files: "Dutiful Immolation opportunity".
- AddObligation's other `NeutralEvent` letter, for a required ideo role that is inactive
  (`LetterObligationRoleInactive`), holds no "opportunity", and it comes in place of the obligation. The ritual's behavior (SacrificeAnimal) requires the
  moralist role, which the seed saves `active`; its other required roles (the animal, the prisoner) are no ideo roles.
- Festival allows optional obligations, so `ObligationsActive` does not stop AddObligation. The letter needs the
  world's game tick at or above 600,000 (`skipOpportunityLettersBeforeDay` 10), which the derived seed starts above.
- The checks count letters since the seed's world tick, 627,233. Letters stamped by a map clock (about 314,000 to
  420,000 in a run) fall below it; the festival letter carries the world clock.
- Before the derived seed, the v0.1.1 run could not discriminate (see "v0.1.1 rows"): the ritual was `isAnytime`, the
  world clock stayed below 600,000, and `incrementtime ... world` did not move it.


Not built: R-GUARD's gravship half (needs an operator-made `dlc-gravship` seed: an Odyssey gravship start
saved through `export-seed`; until then an owner check with a screenshot).

`allowUnsafeActions` is set only for `dlc-guard-on`, `dlc-mono-end` and `dlc-unsafe-reload`
(`DlcScenarios.NeedsUnsafeActions`): `DlcScenarios.Build` writes `allowUnsafeActions = true` into their server's
`settings.toml`; every other row leaves the key out (the server's default, off).

### The unsafe action rows (protocol 5709)

They prove the server enforcement of `allowUnsafeActions` (S-design section 7, rows 1 and 2) with `--debugmode`, on
`dlc-two-colony` with the fact `monolith`. Like every two-colony row they need a rig that starts two-colony rows (rig A;
rig B cannot, q5708 R-RIGB). A binds its oldest colonist as `$colonist`, sets the level Waking and discovers every
entity, so the monolith's next activation is void awakening.

- `run dlc-unsafe-forged --seed dlc-two-colony --debugmode` (12,000 ticks, the flag off from the start). A checks
  `unsafe-actions off` and runs `forge-activate $colonist $monolith`. Each role waits for its own cancel line
  (`wait-read cancels MONO-AWAKEN 1`). On that signal it checks that the line was logged once, that `job-count
  ActivateMonolith` reads 0 and that `window Dialog_MessageBox` reads 0. 600 timers later it reads the job count and
  the line count again, and then the level reads Waking. The reads on the signal tell the cancel in the command (C2(b))
  from the C6 backstop, which logs the same line: under C6 the job ran, its first toil opened the void awakening
  confirmation, and the pawn is still in the job's last 360-tick wait when the line comes. The cancel line carries no
  timer, and the `readmatch` timer is the time of the read, which can lag the command by a frame. Both PCs ran the
  cancel in the same command when each logs exactly one cancel line and the digests stay equal.
- `run dlc-unsafe-reload --seed dlc-two-colony --debugmode` (12,000 ticks, the flag on at the start). A checks
  `unsafe-actions on`. At 4,500 timers of play both roles mark `unsafe-off`. Once the rig has read both marks, the rig
  action `ReloadSettingsAfterMark` does the operator's step: it writes `server\settings.toml` again with the key left
  out (off) and sends `reload` to the server console, the command that `mpctl reload` sends on a Linux server (the
  control channel does not run on Windows). It prints `settings.toml: allowUnsafeActions = false, then console reload
  after mark unsafe-off`, and `server.log` gains `Reload: allowUnsafeActions is now off for every player.` Each role
  waits until its own flag reads off (`readmatch` with the signal `flag-off`; the two timers should be equal). A then
  checks `expect-gizmo <monolith> @targeter guarded` (the Activate command, whatever the level's label, greyed by the
  MONO-AWAKEN guard's own tooltip) and forges the activation, and both roles check the cancel as above. Each role
  then runs `expect-no-error`, which counts from the mark `unsafe-off`, so the reload, the forge and the cancel are
  covered before the join point. The console sends `joinpoint` at 7,800, B rejoins at 8,600, and both roles mark
  `settled` after it (the reload logs the known batch `Verse.Text` line). Then both read `unsafe-actions off` and still
  `cancels MONO-AWAKEN 1`.

Gaps. `dlc-two-colony` has no gravship, so `dlc-unsafe-forged` forges the activation alone: no `forge-pilot`, no forged
launch ritual and no forged landing confirm on that seed. The row forges the pilot job as well when the seed's facts
hold `pilotConsole` (a pilot console's thing id on A's map) and then checks `cancels GRAV-PILOT 1` and `job-count
PilotConsole 0` on both roles. To add it, the operator makes a seed with an Odyssey gravship on A's map (an Odyssey
gravship start saved through `export-seed`, the `dlc-gravship` seed that R-GUARD's gravship half waits for), binds the
console's thing id and writes `pilotConsole=<id>` into that seed's `facts.txt`; the rows' seed check then needs that
seed added beside `dlc-two-colony`. The forged `ShowRitualBeginWindow` (C3), the forged pre-launch confirm that opens
the landing site picker and the forged landing-tile confirm (C5) of row 1 have no verb yet; their cancels stay covered
by the ClientCompile tests only. The design's third client that joins after the reload is B's rejoin here, since the
rig runs two instances. Only A checks the greyed Activate gizmo after the reload: B would need a view step onto A's
map, which the view rule keeps each role off. Row 3 (`dlc-guard-on` and `dlc-mono-end` with the flag on) runs as
before.

### First-run checks for the rig operator

The `devaction` refusal lists the children it saw, so a wrong token shows the right ones in the step's failure text.

1. Whether the Animals tab has a table (`animal-column` builds one with the tab's `CreateTable` if not). It draws the tab, which needs the game's GUI text, so `dlc-anim` runs with a windowed A (`--mixed`); a batch A threw in `Verse.Text` (sweep 1205, P77).
2. The seed maps' fishable water and the Fishing research (`fish-zone` refuses without both); R-SAVE2 needs a river or
   coast map for the seasonal flood.
3. The monolith on map 0 of two-colony-trade (`bind-thing monolith` throws without it; then add it with
   `devaction spawnthing VoidMonolith at ...`); the corpse ThingDef (`UnnaturalCorpse_Human`); the `spawnthing` child
   label form; the ritual spot's label. R-ANO4 clicks the corpse's Teleport gizmo with `gizmo-click $corpse Teleport`
   between `god-mode on` and `god-mode off` (the gizmo needs god mode; the v0.1.1 run without it found only Allow).
4. The monolith JobDef names (`InvestigateMonolith`, `ActivateMonolith` exist in `JobDefOf`); the persistent dialog's
   window type.
5. Whether `SetLevel` raises the level's incidents; R-MONO-END's goodwill target (not checked yet). R-MONO3 needs
   `doincident PitGate` at level Waking to spawn a `PitGateSpawner` on A's map, whose `PitGate` emerges 5,000 to
   20,000 ticks later (both roles wait for it with `thing-count`), and `pit-collapse` to reach the gate. The collapse
   tick is 25,000 to 27,500 ticks after the call, so the run must read the pit gate's stage 2 (`CollapseStage`, the
   last 3,600 ticks before `collapseTick`) inside its 54,100 timers; check the `emerged` and `pitcollapse` timers and
   the first digest after them.
6. The psychic ritual's default role assignment and the offering in the invoker's inventory; the ritual def
   (`SummonAnimals` is a guess).
7. The Q1 spike: whether a world "Increment time" keeps the world clock consistent (`world-ticks` before and after,
   digests). "Increment time" is a PlayingOnMap action, so it may be missing from the tree in the world view. R-RI2 no
   longer jumps: its seed starts the world 17,767 ticks before the festival's tick.
8. R-HOLD2 has no RED on one rig (regression row). Both hold rows generate
   `ThreatReward_GameCondition_Joiner` at `500points`, chosen against the 1.6.4871 defs. The q5708 rig run labelled
   every points child of `ThreatReward_Raid_Joiner` "[not now]" (no quest, on both rows). Cause: the dlc-two-colony
   seed descends from two-colony-trade, made on difficulty Peaceful, which sets `allowViolentQuests` false;
   `QuestNode_Raid.TestRunInt` then returns false, so `QuestScriptDef.CanRun` is false for every points child and map.
   The new script (Royalty) needs no violence, picks its map with `QuestNode_GetMap` (HELD-b), holds a
   `QuestPart_PawnsArrive` from generation (HELD-a) and an offer of 1 to 2 days (60,000 to 120,000 ticks), which the
   150,000 timers of R-HOLD3 cover. R-HOLD3's run must be long enough for B's map to tick the full offer after B's
   return (B's map clock stands still while B is away); the 150,000 figure is unproven until a rig run. That the
   child reads "500 points" with no "[not now]" and that the quest appears is unproven until a rig run; if it fails, the step failure lists the children. The R-HOLD3 desync of q5708 (Q-report
   9.1) came from `DebugSync.RecreateGraphAndGetNode`: it kept a debug graph built earlier. The sending PC had built the
   points children before it sent (outside any tick), while the other PCs built them inside the command; their
   `CanRun` test run draws map random numbers through `QuestNode_GetMap`, so the map's random stream moved on the
   receiving PCs only. The fix builds a fresh graph in every command (`rootDebugActionNode = null` first), so every PC
   runs the same getters at the same point. It is covered by a source test; the rig run is the proof.
   R-RI2's festival letter should be a `NeutralEvent` letter labelled "<ritual> opportunity", and `expect-archive` counts
   it by `def:NeutralEvent label:opportunity`; this is unproven until a rig run (see the R-RI2 paragraph).
9. `expect-quest`'s colony for a quest that neither W3's record nor its parts give a colony (the text counts them as
   owner=none).
10. `quest-clock` reads the end in the first frame after the offer expires: at a high speed a frame holds several
    ticks. The check brackets the expiry between the last sample with the offer open and that frame, so the speed
    does not change the verdict.
    The check cannot see an error smaller than one sampling step: at a 12-tick step an offer that ends up to 11 ticks
    early or late still passes.
11. `expect-option` uses `FloatMenuMakerMap.GetOptions` for the pawn alone with the thing's map current.
12. The `*` readings (R-ANO4's equal cells, R-FISH, R-RANSOM's second target, the time jump) are compared by reading
    both roles' check texts at the same timers: no verdict rule compares them yet. The `!text` form is enforced per
    role (R-ANO4's moved corpse) and compares one role's readings only.

### Queued incident rows (5709)

Protocol 5709 runs a queued incident for a map only in that map's own tick, on its clock and random stream
(`IncidentQueueOwnMapTick`; before it, an entry fired in the first tick of any clock past its fire tick, the dlc-day6
desync). Two rows prove it in game. Both run on `dlc-two-colony` with `--debugmode` (the verb's synced method is debug
only), read the facts `aFaction`, `bFaction`, `aMap`, `bMap`, and queue a forced `ResourcePodCrash` with a delay of
600 ticks into **B's faction queue** for **B's map** (`DlcScenarios.QueuedDef`, `QueueDelay`). A sends the command; it
runs as a world command on every PC. Both need a rig that starts two-colony rows (rig A; rig B cannot, q5708 R-RIGB).

**R-INCIDENT-OWNTICK, `incident-owntick`** (12,000 ticks). B pauses its own map at ActAt - 1,200 (A has no resume
watcher for it). At ActAt A records `map-ticks` of both maps and queues. Both roles check `queue bF:ResourcePodCrash 1`
and record the queue at ActAt + 300 and again at ActAt + 3,000 with both maps' clocks. B resumes its map at
ActAt + 3,300. Both roles then wait for the count to read 0 (`fired`) and record B's map clock and the queue. Operator
steps:

1. Read the recorded queue: the entry is `ResourcePodCrash@<bMap>@F`. Both roles keep F (`queue-fire` read `*>fireAt`);
   at ActAt + 3,000 A's check `map-ticks <aMap> >$fireAt` and B's check `map-ticks <bMap> <$fireAt` hold, so a run in
   which A's clock is not past F fails its check instead of passing without testing the skip (the seed gap below
   explains when that happens). B's map clock must still equal its ActAt reading (paused), below F.
2. After the resume both roles' `map-ticks <bMap>` at `fired` are equal and at least F (a frame holds a few ticks at
   speed 3); `fired` comes after B's resume timer. The digests are equal.
3. Confirm the fire in both Player.logs: the incident tally's first-seen line `Incident ResourcePodCrash on a map of
   <B's faction> ran as ... (tick).`, and the pod's letter on B's map. A forced fire that fails (no drop cell) is
   dropped, since the entry has no retry window, and also reads 0.

**R-INCIDENT-HELD, `incident-held`** (18,000 ticks, dlc-hold2's frame: solo settings with `holdMaps = true`, B quits
with a quit save at 6,000 and returns about 60 s later). A hashes B's held map at 7,200 and 9,000, queues at 7,500,
checks `queue bF:ResourcePodCrash 1` and reads the queue at 7,800 (kept as `*>waiting`) and at 9,300 (expected
`$waiting`, so the check fails when it differs), around a console join point at 8,400. A second console join point at
6,600, after B's leave pause, gives the held map its first reload before the first hash, as on offline-hold: a reload
sets pawn fields only a map tick clears, so a held map hashes equal only between two reloaded states (R1Q 3.1: with
8,400 alone `maps/1/things` differed by those fields). The pair is required: when the verdict's H4 cannot judge it
because a join point came late or B returned before 9,000, or neither hash file has a map 1 element, the run is
`inconclusive hold-missing`. A missing or late hold pause stays H1's `fail hold`. After B's return its map runs again; A and B's return plan wait for `fired` and record B's map clock; A marks
`settled` at the fire, so its end check leaves out the join point's reload. Operator steps:

1. The server log's 6,600 join point lies after B's leave pause and before 7,200, and the 8,400 one between A's
   7,800 check and the 9,000 hash; all lie inside B's absence (as for dlc-hold2). Otherwise the verdict reads
   `hold-missing`: run again.
2. Both count checks read 1 and the 9,300 queue check holds (the verdict fails the run when the two queue readings
   differ): the join point carried the entry with its fire tick F. The held hashes are equal (the verdict's H4 reports
   any `maps/1/` element that differs as `fail hold`): nothing fired into the held map.
3. `fired` comes after B's return and its map's resume; `map-ticks <bMap>` at the fire is at least F and equal on A and
   on B's return plan; digests equal; the tally's `ran` line as in R-INCIDENT-OWNTICK.

**R-INCIDENT-ROUTE, `incident-route`** (5710, 24,000 ticks, the facts `aFaction`, `bFaction`, `aMap`, `bMap`). Both
roles read the spectator's queue. A seed made before 0.1.1 holds harbinger tree entries there; the candidate drops them
at load and routes new ones to the map's owner, so `queue spectator:HarbingerTreeSpawn` reads 0 at ActAt + 600 and at
the end. On a control without Task 3 the count is above 0 from the start. Digests equal. The read subject `spectator`
names the spectator faction's queue on the reading PC. Steps: both roles record `queue spectator *` at ActAt. A then
runs `bind-spectators` and queues four forced `HarbingerTreeSpawn` entries into `$spectators` with `queue-incident`,
two for A's map (delays 6,000 and 9,000 ticks) and two for B's (12,000 and 15,000), as world commands
(`DlcScenarios.RoutedDelays`). The delays count in map ticks: at speed 3 a map runs 6 ticks a timer, so every entry
still waits at ActAt + 600 (3,600 ticks). There both roles check the spectator's count 0 and each colony's count 2
(`queue aF:HarbingerTreeSpawn 2`, `queue bF:HarbingerTreeSpawn 2`). `queue-incident` names the map, so this part
proves the routing by the map's owner and the load step.

The picker, which chooses the colony of the world's own harbinger checks in turn, is proven in game from ActAt + 4,200
(`DlcScenarios.ForcedCheckAt`, after the last queued entry has fired). Both roles record `route-cursor -`, and A runs
`harbinger-check`, so the world's next tick runs its check under the spectator, as in play. 300 timers later both keep
the cursor (`route-cursor - *>pick1`) and check the spectator's count 0, and A forces the second check. 300 timers
after that both check `route-cursor - !$pick1` and the spectator's count 0 again. The cursor after a pick is the picked
colony's place in the roster plus 1 (1 for A, 2 for B on this seed), so a second reading that differs from the first
means the two checks went to two different colonies. 120 timers before the end both check the spectator's count 0
again and record both colonies' queues. The row has no error check from the process start, since `expect-no-error`
counts known errors too. A transpiler that finds unknown IL at patch time logs an error, and the run's verdict reports
it as an unknown error (`error-unknown`). Operator steps:

1. The ActAt readings of `queue spectator *` are equal on both roles and hold no `HarbingerTreeSpawn@<colony map>`
   entry. Each client's Player.log holds `dropped <n> map incidents that waited in the spectator's queue of an older
   save` once when the seed held any.
2. The four checks at ActAt + 600 hold on both roles: the Add rule handed every entry to the queue of its map's owner.
3. The three `route-cursor` readings are equal on both roles, the second differs from the first by the check, and the
   incident tally in both Player.logs names a `HarbingerTreeSpawn` on a map of each colony after the two checks (a
   forced fire with no free cell is dropped, so the tally line is the operator's confirmation; the machine check is the
   cursor).
4. The end readings are equal on both roles. A colony's own harbinger checks that the world queued during the run also
   land in its own queue.

On the control (the candidate with Task 3's product commit reverted; `harbinger-check` and the read keys stay, since
they live in the harness commit) the ActAt reading already holds the seed's harbinger entries, the ActAt + 600 checks
fail (the spectator holds A's four entries and each colony reads 0), `route-cursor` reads `none` three times so the
`!$pick1` check fails, and the spectator's count after each forced check is above 0.

Ownership as the routing and the load step read it is `MapRouting.OwnerOf`: a colony's map is its faction's, and a
pocket map or a site where a real player's free colonists stand counts as that player's too. The load step drops a
spectator entry for such a map as well, the same as the Add rule routes a new one.

**Known gaps.** On the one world tick at `metalHellClosedTick + 60` (after Disrupt), `GameComponentTick` runs under the
void node activator's faction (`DisruptGoodwillForTheActivator`). A harbinger pick on that tick goes to the activator's
queue and is not routed; it still fires in its map's own tick, since every faction's storyteller ticks in every map's
tick.

**Seed gaps.** No seed fact holds the map clocks. `dlc-two-colony`'s map 1 was made by `second-colony`, and a new
colony map starts at mapTicks 0, so map 0 should lead map 1 by the world's age at that time; nothing checks it. The
OWNTICK row therefore records both clocks instead of assuming the lead (operator step 1). The HELD row's window
(B away from 6,000 past 9,000) is dlc-hold2's assumption, measured in wall time by the rig: R1Q's HELD came back
at 10,510, and the 6,600 join point's save stall moves the return to a lower timer.

**On a control build** (5709 with lane I's three client commits reverted, this harness commit kept, since the verb's
synced method exists only from it): OWNTICK's count reads 0 by ActAt + 3,000 while B's map is still paused, because
the entry fired in A's map's tick or the world's. HELD's count reads 0 by 9,300: the world tick reached the entry and
the HELD-c rule dropped it.

### v0.1.1 rows (protocol 5710)

The rows ran on rig A on 2026-11-27. The candidate is 45527b9, the branch head before this record (the record changes
docs only). Control A is the local branch `rig/v011-ctl-a` (ccafeaf): the head with the product hunks of ANO-1, ANO-3,
ANO-4/5 (`UnnaturalCorpse_IsOutsideView`, `AnomalyUtility_IsValidUnseenCell`), RI-2 (`IdeoTick_FollowerContext` only),
HELD-a, HELD-b, HELD-d and BIO-2 taken out; HELD-c stays. Control B is the local branch `rig/v011-ctl-b` (34708f4): the
head with Task 3's product commit 4d0afd1d reverted. Neither control is merged. Every row ran with `--seed
dlc-two-colony --debugmode --build <short>`, R-HOLD1 with `--seed two-colony-trade --build <short>`, and R-BIO2 with
`--windowed` added. "Met" means every check held, the digests were equal and the only unknown errors were known ones.

| Row | Build | Verdict | Run folder | Met | RED | Evidence |
|---|---|---|---|---|---|---|
| R-INCIDENT-ROUTE | 45527b9 | pass | 20261127-083235-incident-route | met | - | the spectator's count read 0 at all four reads; each colony read 2 at ActAt + 600; `route-cursor` read 1, then 2 after the first check and 1 after the second; both Player.logs: `dropped 8 map incidents that waited in the spectator's queue of an older save` |
| R-INCIDENT-ROUTE | 34708f4 | fail check | 20261127-125354-incident-route | not met | RED | the spectator's queue held the seed's 11 harbinger entries at ActAt, 15 at ActAt + 600, 16 and 17 after the two checks and 20 at the end; each colony read 0; `route-cursor` read `none` three times |
| R-INCIDENT-OWNTICK | 45527b9 | pass | 20261127-092517-incident-owntick | met | regression row | F = 380604; at ActAt + 3,000 A's map read 399142 and B's paused map 380004; the entry fired at B's map tick 380610 on both roles |
| R-INCIDENT-HELD | 45527b9 | pass | 20261127-092926-incident-held | met | regression row | both counts 1, the 9,300 queue equal to the 7,800 one; fired at B's map tick 401215 after the return; H4 judged the held hashes equal |
| R-INCIDENT-HELD | 45527b9 | pass | 20261127-093530-incident-held | met | regression row | as the first try |
| R-HOLD1 | 45527b9 | pass | 20261127-094136-offline-hold | met | regression row | H4 judged the held hashes equal |
| R-RI2 | 45527b9 | fail check | 20261127-082403-dlc-ri2 | not met | - | B's archive holds 0 `NeutralEvent` letters labelled `opportunity`, A's 0 |
| R-RI2 | 45527b9 | fail check | 20261127-094732-dlc-ri2 | not met | - | as the first try |
| R-RI2 | ccafeaf | fail check | 20261127-114201-dlc-ri2 | not met | not RED | the same readings as the candidate |
| R-MONO2 | 45527b9 | inconclusive error-unknown, slow | 20261127-084032-dlc-mono2 | not met | - | A read `history-letters ThreatBig 1` at timer 64040 and its checks held; B never read 1 and waited until the 42-minute limit; the unknown error is `Removing haul destination that isn't registered Sarcophagus12875`, logged on both roles after A's end mark; digests equal |
| R-MONO2 | ccafeaf | inconclusive slow | 20261127-105939-dlc-mono2 | not met | not RED | A read 1 at timer 64022; B never read 1; digests equal |
| R-ANO4 | 45527b9 | error plan | 20261127-083005-dlc-ano4 | unproven | - | `gizmo-click: no label holds 'Teleport'; labels: Allow`; the corpse's cell read 65,65 on both roles before the click |
| R-ANO4 | ccafeaf | error plan | 20261127-105707-dlc-ano4 | unproven | - | the same refusal; the cell read 66,62 on both roles |
| R-MONO3 | 45527b9 | error plan | 20261127-092255-dlc-mono3 | unproven | - | `bind-thing: no spawned PitGate on map 0`, 300 timers after `doincident PitGate` |
| R-MONO3 | ccafeaf | error plan | 20261127-114757-dlc-mono3 | unproven | - | the same refusal |
| R-HOLD2 | 45527b9 | fail check | 20261127-095327-dlc-hold2 | not met | - | the quest generated on map 0 (A's); A's `expect-no-error` read 1 error since the mark; held map 1 hashes differ in `maps/1/things`; digests equal |
| R-HOLD2 | 45527b9 | fail check | 20261127-095930-dlc-hold2 | not met | - | the quest on map 0; the same `expect-no-error` failure; held hashes equal |
| R-HOLD2 | 45527b9 | fail check | 20261127-100532-dlc-hold2 | not met | - | as the second try |
| R-HOLD2 | ccafeaf | fail check | 20261127-115012-dlc-hold2 | not met | not RED | the quest on map 0; the same `expect-no-error` failure; held hashes equal |
| R-HOLD2 | ccafeaf | fail check | 20261127-115615-dlc-hold2 | not met | not RED | as the first control try |
| R-HOLD2 | ccafeaf | fail check | 20261127-120217-dlc-hold2 | not met | not RED | as the first control try |
| R-HOLD3 | 45527b9 | fail check | 20261127-101133-dlc-hold3 | not met | - | `offer expires at map tick 504550, expired at map tick 560317`; the world clock read 504556 at that frame; digests equal |
| R-HOLD3 | ccafeaf | fail check | 20261127-120820-dlc-hold3 | not met | not RED | `offer expires at map tick 497327, expired at map tick 545740`; the world clock read 497338 at that frame |
| R-BIO2 (windowed) | 45527b9 | fail check | 20261127-130151-dlc-bio2 | unproven | - | `window GrowthMomentWindow: expected 1, read 0` on A, B read 0; the world and both maps stood still from timer 56,178 (world 336810, map 0 389437) to the end |
| R-BIO2 (windowed) | ccafeaf | fail check | 20261127-133936-dlc-bio2 | unproven | not RED | A read 0, B read 0; the world and both maps stood still from timer 61,999 (world 371736, map 0 424438) to the end |
| DAY6-LONG (`dlc-day6 --ticks 160000 --speed 3`) | 45527b9 | pass | 20261127-141738-dlc-day6 | met | - | digests equal to the end (166,676 compared ticks); B compared 5,250 windows; no unknown error |

Notes on the rows that were not met or not proven:

- **R-RI2** is unproven: a date ritual's trigger adds its obligation only on the exact tick of its date
  (`RitualObligationTrigger_Date.Tick` compares the tick for equality), the row's four 15-day time jumps skip those
  ticks, and the 18,000 played ticks held no festival date, so B got no festival letter on either build.
- **R-MONO2.** B's History view lists B's own archive and the spectator's entries routed to B (`WorldNewsView`). The
  reveal letter of a sightstealer on A's map belongs to A: A's History view lists it, B's never does, and B waits at
  `revealed` on both builds. A's half held on both builds, and the digests stayed equal. The control cannot be RED on
  one rig.
- **R-ANO4** is unproven: the corpse offers "DEV: Teleport" only while `DebugSettings.ShowDevGizmos` holds, which needs
  dev mode and god mode, and the rig instances run without god mode, so `gizmo-click` finds only Allow (a windowed
  instance has no god mode either, so no second try ran).
- **R-MONO3** is unproven: the PitGate incident spawns a `PitGateSpawner`, whose gate emerges 5,000 to 20,000 ticks
  later (`groundSpawnerSpawnDelay`), and the row binds the gate 300 timers after the incident (no second try ran: the
  same plan fails the same way).
- **R-HOLD2.** The "500 points" child of `ThreatReward_GameCondition_Joiner` read with no "[not now]" and the quest
  appeared in all six tries, each time on A's map, so the control showed no RED. A's `expect-no-error` failed in all six
  tries on one known error: the batch `Verse.Text` line, which A logs again when it draws the world view after the join
  point of B's return (A's Player.log). The verdict's H4 skipped the held hashes (`lacks a join point reload before and
  between them`: the row has no join point before its first hash). Compared by hand, the held map's elements were
  equal in five of the six tries. In the first candidate try `maps/1/things` differed: a pawn in an
  `AncientCryptosleepCasket` on B's held map gained a `Lover` relation to the quest's generated joiner, a SpaceRefugee
  world pawn, at its generation.
- **R-HOLD3.** `quest-clock` reads `Quest.State` on A's interface. Vanilla reports `EndedOfferExpired` from
  `TicksUntilExpiry` against the reader's `TicksGame`, and the client's quest context patches do not cover that
  getter, so the read followed the world clock on both builds (504556 against 504550, 497338 against 497327). The row
  as written cannot tell the candidate from the control. No second candidate try ran, since the control showed the
  same mechanism. A's `expect-no-error` also read 2 known errors after the mark (A's own restart and reconnect).
- **R-BIO2** is unproven: the row turns A's resume watchers off, a pause that nothing resumed stopped the world and
  both maps long before the growth letter's 120,000-tick timeout, and the window opens only at that timeout, so it
  never opened (the batch runs of 2026-11-24 and 2026-11-26 stood still the same way).

The harness fixes after that run (the rows to run again; each row's own commit):

- **R-HOLD2 and R-HOLD3** end with `expect-no-error unknown` on A and on B's return plan, so the known batch
  `Verse.Text` line of the join point reloads and A's reconnect lines no longer fail the row; an unknown error still
  does. R-HOLD3's expiry check stays `quest-clock`, which reads `Quest.State` (a product fix makes that getter follow
  the quest map's clock). R-HOLD2 asserts no expiry tick. R-HOLD2's control cannot pick B's held map on one rig: A's
  command runs under A's faction, where `Map.IsPlayerHome` counts only A's maps, and under the spectator
  `MapPawns.FreeColonists` is empty on every map, so `QuestNode_GetMap` never offers B's map on either build.
  R-HOLD2 therefore has no RED on one rig and stays a regression row for HELD-b.
- **R-ANO4** turns god mode on (`god-mode on`, A's own flag and the synced, debug-only `SetGodMode`) right before
  the click at ActAt + 1,500 and off right after it, so the corpse offers "DEV: Teleport". The click's synced lambda
  only sets the corpse's `teleport` flag on every PC; the move itself runs in the corpse's tick, where the candidate's
  `IsOutsideView` ignores the camera and ctl-a's reads it. A runs windowed (`--mixed`; `run` refuses a batch A): a
  batch camera's view rect holds no cell, so a batch A moved the corpse like B and ctl-a could not fail.
- **R-MONO3** binds the gate after its latest emergence: both roles run `wait-read thing-count <aMap>:PitGate 1
  emerged` (the new read key counts a def's spawned things on a map; its signal logs the emergence) and bind
  `$pitgate` at the deadline ActAt + 20,900, 600 timers after the latest emergence, and A sends `pit-collapse` after
  its bind. A gate that never emerges fails the bind (`error plan`, "bind-thing: no spawned PitGate on map 0") at that
  timer, long before the 42-minute limit. The row lasts 54,100 timers (20,000 more for the emergence). On ctl-a the shake draw
  moves the map's random stream only on A, which views the gate's map, so the digests differ. (Replaced in v0.1.2, see below.)
- **R-MONO2** reads A's archive on both roles (`archive-letters <aFaction>:ThreatBig`, a new read key) where it read
  each role's History view: B's view never lists A's letter, so B waited to the 42-minute limit. A still checks its own
  History view. The row stays not RED on one rig (see the R-MONO2 paragraph above).
- **R-BIO2** turns A's resume watchers on (the row had them off, and a pause nothing resumed froze every clock
  long before the timeout) and adds its machine check at the session's start: the new read key `growth-option $child`
  reads 1 on A and 0 on B at `grown` and 600 timers later. ctl-a, without BIO-2, offers B the colonist bar option and
  reads 1. The window reads past the timeout stay; they read alike on both builds.
- **R-RI2** runs on the derived seed `dlc-two-colony-ri2` (`tools/harness/derive-ri2-seed.ps1`, see "The seeds").
  On `dlc-two-colony` it could not discriminate: A, B and the spectator follow one ideo (Hominid Philosophy), whose
  only date ritual (Dutiful Immolation, day 51) is `isAnytime`, so `RitualObligationTrigger_Date.Tick` returned before
  it compared the tick; `incrementtime ... world` did not move the world clock (the digest's `w` ran 6 ticks a timer
  straight through B's four jumps, 267,240 to 415,254 over 24,669 timers, as in q5708); and the world clock stayed
  below 600,000, where Festival's opportunity letter starts. The derived seed makes the ritual a day-21 festival and
  starts the world at 627,233, so the trigger fires at 645,000 inside the run with no jump. The row drops the
  `incrementtime` steps and expects the letter in A's archive, the ideo's first real follower that
  `IdeoTick_FollowerContext` pushes, and none in B's: A 1 or more and B none on the candidate, A 0 on ctl-a.

The v0.1.2 harness fixes:

- **R-MONO3 stage read.** The driver computes the pit stage from the gate's map clock (`DlcChecks.PitStage` on
  `collapseTick` and the map's `mapTicks`) where it read `PitGate.CollapseStage` on the world clock. Map 0 ran about
  42,000 ticks ahead of the world in run 20261127-164810-dlc-mono3, so the old read stayed at stage 1.
- **R-MONO3 bind.** Both roles bind the gate on the `emerged` signal and A sends `pit-collapse` in the same step
  chain, where the bind used to wait for a fixed timer 600 timers after the latest emergence. A gate that is not
  collapsing fires an incident once its 450-tick cooldown ends, so the old bind let it fire a fleshbeast incident on
  A's map first. A gate that never emerges no longer fails fast: the run waits for the slow limit.
- **R-HOLD3 expiry check.** `quest-clock` checks that the last sample with the offer open read a tick below
  `acceptanceExpireTick` and the sample that saw it ended reads that tick or later, where it allowed 2 ticks either
  way. The watcher samples once a frame and map 1 played 12 ticks a timer in run 20261127-190413-dlc-hold3, so the
  expiry fell 6 ticks past its tick on a correct product. The bracket holds at any speed, and an offer that ends
  before its tick (the control's 30,350 ticks early) fails it. Unproven until a rig run.

The v0.1.2 caravan, trade and baby rows:

- **`split-owner` (AUTH).** `run split-owner --seed two-colony-trade` (6,000 ticks, 4 planned minutes at 50 timers a
  second, no debug mode). The seed must hold exactly one player caravan, since the row reads `caravans -` as 1 before the
  split and 2 after it (`caravans` counts the caravans of player colonies in the world); a seed with two makes both
  roles fail the first read, and that is the seed's fault, not the product's. A splits the seed's
  caravan the way the dialog does (`split-open`, `transfer-count` of the last pawn to 1, `split-accept` 600 timers
  later), and both PCs read two caravans, the moved pawn in a different caravan from the kept one, and no unknown error.
  It shows that the honest owner's count and accept pass the v0.1.2 session checks (`SessionIssuer`, the cancel of
  `SyncTradeableCount`, `AcceptSplitSession`). A refused count or accept leaves the caravan whole: both roles fail
  `expect-read caravans - 2` at timer 4,800, a known timer. A count that every PC cancels while A's buffered field keeps it
  locally also leaves A's session state different from B's, which the digests can show. The row is a regression row for the checks, not a proof that they exist: the
  v0.1.1 head, which has no checks, passes it too; the proof that the checks refuse a forged command is the unit tests of
  the session checks. B reads the same keys (it binds the same pawns with `bind-caravan-pawn`) and its
  `wait-read transfer-count $mover 1 counted` writes the `readmatch` event that shows when A's synced count reached it.
  The row does not show that B's window is read-only: B's window opens on every PC, but no verb clicks it, and the
  read-only flag is interface state, not a command. Unproven until a rig run. First-run check: if `caravans -` stays 1
  after `split-accept`, read A's `Player.log` for the dialog's refusal (`TrySplitCaravan` refuses a split that leaves a
  side without a colonist or over its mass; the last pawn of the seed's caravan may be an animal) and for the warning
  `refused a command from faction`, which the session checks log.

- **`dlc-bio1-return` (R1).** `run dlc-bio1-return --seed dlc-two-colony --debugmode --windowed` (windowed only: `run` refuses a batch A, because `caravan-enter` builds the map parent's float menu options and a batch instance throws `only call GUI functions from inside OnGUI`, as rig round 1 found; `--mixed` also works) (`ActAt` + 9,000 = 12,600 ticks, 7 planned minutes at 50
  timers a second). A forces
  the child's birthday and waits for the growth session, marks `away`, opens the forming dialog on its map (`form-open`),
  gives the child a count of 1 (`transfer-count`, the only pawn with one), forms the caravan 600 timers later
  (`form-instant`; the count is a buffered synced field, sent 200 ms after the last change, so the form waits behind it),
  reads `growth-session 0` 2,500 timers after the form and keeps the caravan's id (`caravan-of $child *>trip`), then clicks
  Enter (`caravan-enter $trip $aMap`) and reads, once the child is back on the map, `growth-session 0` and `caravan-of
  none`. B reads the same session and map readings. The product rule it judges: `GrowthMomentSession` is active only while
  the child's `MapHeld` is its map, `Tick` removes an inactive session, `GetSessionFor` skips a child that left, and
  nothing starts a session when the child returns (`TryAddSession` runs from the letter's receipt only). Wrong product 1,
  the missing guard (the session ticks a child that left): the session throws each map tick while the child is away and
  the end check, which counts from the `away` mark, fails; the R-BIO1 control build shows it, and no new control is
  needed. Wrong product 2, a session that survives the trip or restarts on return: `growth-session` reads 1 after the
  return and the check fails. Both roles read the return at timer `ActAt` + 6,000 first, so a child that never returns
  fails a check at a known timer. Unproven until a rig run. First-run checks: (1) a child alone forms a caravan with
  `DebugTryFormCaravanInstantly`, which needs one owner colonist among the pawns (if the game refuses, `caravan-of`
  stays `none` and `form-instant` ends after its limit: read `Player.log` for the message); (2) the label of the Enter
  option in the instance's language (`DlcChecks.EnterWord`, game text); (3) the enter cooldown
  (`EnterCooldownBlocksEntering`) can delay or refuse the entering: the step then fails with the option's text, and the
  return check at `ActAt` + 6,000 leaves 3,000 timers over for it.

- **`dlc-trade` (R2).** `run dlc-trade --seed dlc-two-colony --debugmode` (`ActAt` + 9,000 = 12,600 ticks, 7 planned
  minutes at 50 timers a second). The product rule (TRADE-1): vanilla's `Dialog_Trade.Close` gives a quest-carrying
  trader's quest, the fork's dialog never closes that way, so the synced commands that end the session give it
  (`MpTradeSession.GiveTraderQuest`, called from `TradingWindow.CancelTradeSession` and `TryExecute`). A does Do incident
  `TraderCaravanArrival`; both roles wait for one trader that can trade now (`traders $aMap 1`) and bind it
  (`bind-trader`); both write `hasQuest` 1 with the test-only `set-has-quest` on that signal; A's colonist trades with it
  (`order-job ... TradeWithPawn`). Both roles check `trade-sessions - 1` at `ActAt` + 4,900, a known timer: every step
  from the write to that check is a timer step, so a trade that never opens ends the row with a failed check that says
  so, where a step that waits for a signal would stall the plan (steps run in order). A cancels at `ActAt` + 5,000
  (`trade-cancel`) and both roles read `has-quest $trader 0` at `ActAt` + 5,600: `ReceiveQuestFromTrader` clears the
  flag after it generated the quest. The end check is the unknown-error form, since the quest generation may log known
  errors; the digests judge that both PCs generated the same quest. `set-has-quest` ends the row as an error plan, with
  its reason in the step's failure text, when the server's debug mode is off, when Odyssey is not active (without it
  `ReceiveQuestFromTrader` returns at once, so the flag could never clear and the last check would read like a product
  failure) or when the pawn is no trader (`DlcChecks.SetHasQuestRefusal`). Wrong product: the TRADE-1 fix reverted
  (vanilla `Close` gives the quest on the clicking PC alone): B's `has-quest` stays 1 and its check fails, and the
  digests differ at the quest generation. A control build is needed (the candidate with `GiveTraderQuest` removed from
  `CancelTradeSession` and the `HandleCancelTrade` prefix restored); until the lead builds it the row is **unproven
  RED**, since it has only shown it can pass. Unproven until a rig run. About the test write: it is simulation state
  outside the command stream, and each role makes it on its own frame after the arrival signal, so the two writes can
  land a few ticks apart. The per-tick digest (`Digest.cs`) holds no `mindState` field and does not see it. A
  checkpoint or save hash (`savehash`, `--checkpoints`) would see it, since `hasQuest` is saved with the pawn, and a hash
  taken between the two writes would differ. The row takes none in that window: the builder refuses `--checkpoints` for
  every DLC row, the plans hold no `savehash`, `roundtrip` or `reload` step, and the row has no console join point
  (a test pins this). Both roles hold the same value from the second write on. First-run checks: (1) the incident def and
  the label form of `TraderCaravanArrival` in Do incident (a wrong token lists the children); (2) the arrival gives
  exactly one trader that can trade now (`wait-read traders $aMap 1` needs the count to hit 1); (3) `TradeWithPawn` needs
  the negotiator within reach: the first run shows how long the walk takes against `ActAt` + 4,900 (a trade that has not
  opened by then fails the check); (4) `testwrite` events on both roles.

- **`dlc-baby` (D1).** `run dlc-baby --seed dlc-two-colony --debugmode` (`ActAt` + 66,000 = 69,600 ticks, 26 planned
  minutes at 50 timers a second: above the default `maxMinutes`, so it needs the owner window). The product rule: a baby
  that nobody named gets the generated default name when its naming deadline passes, from the simulation
  (`BabyNamingDeadline`, a postfix of `Pawn.TickRare` that reads the pawn's name, its `babyNamingDeadline` and the map
  clock, and no letter). The route to a newborn needs no new verb for the birth: A's `devaction givebirth pawn $mother`
  runs the debug tool "T: Give birth" (`Hediff_Pregnant.DoBirthSpawn`) on the colony's oldest colonist, which generates a
  newborn of the colony's faction: its name is the placeholder triple (`PawnBioAndNameGenerator`: "Baby", last name) and
  its `babyNamingDeadline` is the map clock plus 60,000 (`PawnGenerator.GenerateRandomAge`). That tool sends no
  `ChoiceLetter_BabyBirth` (the letter is made in `PregnancyUtility.ApplyBirthOutcome`, which the tool does not call),
  and the rule under test reads no letter, so no letter is needed: nothing in either plan names the baby, answers a
  letter or sets a field, and the default name is the product's own tick's doing.
  Binding: both roles wait for `newborns $aMap` (the spawned pawns of A's map with a naming deadline of 0 or more) to
  read 1 and bind that pawn on the signal (`bind-newborn baby $aMap`), so both bind the same pawn whatever else spawns;
  the first `pawn-read` writes `id=<id> <full name> (alive|dead)` with the fixed key `pawn`, so two roles that bound
  different pawns differ in the verdict's read comparison. Reads: `name-state` is `placeholder` right after the bind and
  at `ActAt` + 1,500 (`pawn-read`, a tick step). The deadline is on the baby's map clock and a map plays one or more
  ticks per timer (12 at most on a fast map), so a timer cannot say how near the deadline is. Two guards follow from
  that. At `ActAt` + 4,000 timers (4,000 to 48,000 ticks) both roles read `naming-near far` and `name-state
  placeholder`, which fails a product that names the baby early. Then each role reads `name-state placeholder` on the
  first frame where `naming-near` reads `near` (600 ticks or fewer before the deadline, `DlcChecks.NamingNear`), and at
  `ActAt` + 60,600 timers (past the deadline at any speed, with room for the rare tick's 250 ticks) it reads `named`,
  and the tick step `ActAt` + 60,900 writes the name again. Arithmetic: the baby is born at map tick M, due at M +
  60,000 and named on the first `TickRare` after that, within 250 ticks. At one tick per timer `near` comes at about
  timer `ActAt` + 59,400 and the named read, at 60,600, leaves 600 ticks after the due tick; at 12 ticks per timer the
  baby is named near timer `ActAt` + 5,000 and the 60,600 read is far past it. A product that names the baby between the
  `ActAt` + 4,000 read and `near` (a name cleared the deadline before `near` was ever read) stalls the plan at the near
  step and the run ends inconclusive (too slow); the `readmatch` event with signal `named` shows when it happened. A baby
  that died after its naming still reads `named` (rig round 1, A15: the baby was named and died before the old read at
  1,200 timers, and both builds ended `expected named, read dead`); a baby that died with the placeholder reads `dead`, so
  the failed `named` check says `read dead`: such a run proves nothing about the product, and is run again (a newborn
  needs feeding). The candidate then reads `named` and the control `placeholder`. The end check is the unknown-error form. Wrong product,
  the head without the fix (the default is never applied): the final read says `placeholder` on both roles and its check
  fails; a product that applies the default on one PC only (a client-side `OpenLetter` path) reads `named` on one role
  and `placeholder` on the other, and the `pawn-read` comparison reports `desync, reason reads`. The head without the
  fix is the control: run the row there first, then on the fix. Unproven until a rig run. First-run checks: (1) the
  label of the tool in the Do-tool listing (`givebirth`; a wrong token lists the children); (2) `newborns $aMap` reads 1
  after the tool and the name reads `placeholder` at once (it needs a player faction mother and Biotech); (3) the
  `pawn-read` ids and names equal on both roles at `ActAt` + 1,500 and + 60,900, the second without `Baby` and ending
  `(alive)`; (4) whether `history-letters BabyBirth` is wanted (the tool makes no such letter, so no key is added).

The v0.1.2 harness extension:

- **Waking rows end with the unknown-error check, gizmo rows need a windowed A.** `dlc-guard-off`, `dlc-guard-on`,
  `dlc-mono3` and `dlc-mono-end` set the anomaly level to Waking, which logs the known `6da804d6` error after the start
  mark, so the counting end check read `fail check` on a correct product (run 20261126-092318-dlc-guard-on, gizmo
  `enabled`, verdict `inconclusive error-unknown,error-one-sided; 2 checks failed`). They now end with
  `expect-no-error unknown`; Stirring rows keep the counting check. `dlc-guard-off`, `dlc-guard-on`, `dlc-mono-end`
  and `dlc-unsafe-reload` read or click the monolith's Activate command, which vanilla's gizmo code cannot draw in a
  batch instance (a null terrain texture ended the batch tries `error plan`), so `run` refuses a batch A for them:
  use `--mixed` or `--windowed`.
- **Numeric compare in `expect-read`.** The expected text takes `>N`, `>=N`, `<N` and `<=N`, and the new read key
  `queue-fire factionId:IncidentDef` returns the fire tick of the first entry of that def, or `none`. R-INCIDENT-OWNTICK
  keeps F with `*>fireAt` and compares both maps' clocks with it.

#### Rerun round (8029c00)

The fixed rows ran again on rig A on 2026-11-27, one try each. The candidate is 8029c00, the branch head with the
harness fixes above and the quest clock fixes (an offer expires on its map's clock, generation stamps move to that
clock, a building leaves the haul list it was registered in). Control A2 is the local branch `rig/v011-ctl-a2`
(6423799): 8029c00 with ccafeaf's Part A revert cherry-picked, so the quest clock fixes and every harness commit stay
and the product hunks of ANO-1, ANO-3, ANO-4/5, RI-2, HELD-a, HELD-b, HELD-d and BIO-2 are out. It is not merged. The
run lines are the docs' own: `--seed dlc-two-colony --debugmode --build <short>`, R-ANO4 with `--mixed`, R-BIO2 with
`--windowed`, R-RI2 on `--seed dlc-two-colony-ri2`, R-HOLD1 on `--seed two-colony-trade`.

| Row | Build | Verdict | Run folder | Met | RED | Evidence |
|---|---|---|---|---|---|---|
| R-ANO4 (mixed) | 8029c00 | pass | 20261127-163754-dlc-ano4 | met | - | the corpse read 65,65 on both roles before the click and 18,4 on both after it; A's `!$corpseCell` held; digests equal |
| R-ANO4 (mixed) | 6423799 | desync | 20261127-194941-dlc-ano4 | not met | RED | A's corpse stayed on 60,63 (`thing-cell 35726: expected !60,63, read 60,63`); the digests differ at tick 56400 in `m0.things`, and B reported a desync at 56431 (wrong random state on map 0) |
| R-RI2 | 8029c00 | pass | 20261127-164215-dlc-ri2 | met | - | at timer 12,000 both roles read A's archive 1 `NeutralEvent` letter labelled `opportunity` since tick 627233 and B's 0; digests equal |
| R-RI2 | 6423799 | fail check | 20261127-195222-dlc-ri2 | not met | RED | both roles read A's archive 0 and B's 0 |
| R-MONO3 | 8029c00 | inconclusive slow | 20261127-164810-dlc-mono3 | not met | - | the gate emerged at timer 56,310 and A began its collapse at 75,682; `pit-stage` never read 2, so both roles waited to the 63-minute limit (see below); the digests stayed equal over 221,949 compared ticks |
| R-MONO3 | 6423799 | desync | 20261127-195808-dlc-mono3 | not met | RED | the same emergence and collapse; the digests differ at tick 79571 in `m0` (map 0's random state), and B reported a desync at 79560 |
| R-BIO2 (windowed) | 8029c00 | pass | 20261127-175133-dlc-bio2 | met | - | `growth-option` read 1 on A and 0 on B at `grown` (timer 54,808) and 600 timers later; the window opened on A at timer 74,808, when map 0 reached the letter's timeout; B's window read 0; digests equal |
| R-BIO2 (windowed) | 6423799 | fail check | 20261127-200725-dlc-bio2 | not met | RED | B's `growth-option` read 1 at both reads; the window reads past the timeout matched the candidate's |
| R-MONO2 | 8029c00 | pass | 20261127-182916-dlc-mono2 | met | regression row | both roles read A's archive 1 `ThreatBig` letter at timer 63,905; A's History view listed it; no `Removing haul destination` error |
| R-HOLD2 | 8029c00 | pass | 20261127-184025-dlc-hold2 | met | regression row | the quest on map 0 (A's); `expect-no-error unknown` left 1 known error out on A; H4 skipped the held hashes (`lacks a join point reload before and between them`) |
| R-INCIDENT-ROUTE | 8029c00 | pass | 20261127-184627-incident-route | met | regression row | the spectator's count read 0 at every read; each colony read 2; `route-cursor` read 1, 2, 1 |
| R-INCIDENT-OWNTICK | 8029c00 | pass | 20261127-185406-incident-owntick | met | regression row | every check held; digests equal |
| R-HOLD1 | 8029c00 | pass | 20261127-185816-offline-hold | met | regression row | no hold violation and no skipped held hash |
| R-HOLD3 | 8029c00 | fail check | 20261127-190413-dlc-hold3 | not met | - | `offer expires at map tick 466815, expired at map tick 466821`: map 1 ran 12 ticks a timer (466809 at timer 71,294, 466821 at 71,295), so the driver first saw the expiry at the first sample after it (see below); `expect-no-error unknown` held; digests equal |
| R-HOLD3 | 6423799 | fail check | 20261127-204510-dlc-hold3 | not met | RED | `offer expires at map tick 478817, expired at map tick 509167`: the offer ended when the world clock passed its tick (world 478816 at timer 79,847, the frame before), 30,350 ticks early on B's map clock |

Notes on the rerun:

- **R-MONO3.** `PitGate.CollapseStage` compares `collapseTick` with the reader's `TicksGame`. The collapse began in a
  command on map 0, so `collapseTick` is on map 0's clock, while the driver's `pit-stage` read runs outside any map
  context and gets the world clock. Map 0 ran about 42,000 ticks ahead of the world at the collapse's begin (world
  453840, map 0 495677 at timer 75,682) and gained on it, so the read showed stage 1 until the gate was gone and
  never showed 2. The read needs the gate's map clock; the product's own tick reads it there. The row's
  discrimination came from the digests: equal on the candidate through the collapse, different on ctl-a2 at map 0's
  random state.
- **R-HOLD3.** The candidate's offer expired on B's map clock, 6 ticks after its tick, and the check allows 2.
  `quest-clock` samples the map clock once a timer and map 1 ran 12 ticks a timer, so the check's tolerance is
  below its own sampling step. No second try ran: a pass would come from where the tick falls inside a timer. The
  first round read the world clock (504556 against 504550, 497338 against 497327).

## Game state rows (v0.1.2)

The rows of the game state stream. They run on rig A (two-colony async seeds: B cannot start them), with `--debugmode`,
and share the frame of the DLC rows: A plays the host faction, B joins `$bFaction`, both switch on dev mode and view their
own map, `mark start`, A's steps from timer 3,600, `expect-no-error` just before the end. The scenarios are in
`Source/Harness/GameStateScenarios.cs`.

### Quest hand-off verbs and keys (G5)

| Verb or key | Takes | What it does |
|---|---|---|
| `quest-handoff` | `root toFactionId` | Calls the synced `QuestHandOff.Give`, the entry the Quests tab's button calls, for the first open quest of the root (not ended, `NotYetAccepted`) that the local colony owns. A refusal happens in the command on every PC (one warning line each); the verb does not fail on it. A root with no such quest fails the step. |
| `forge-quest-handoff` | `root toFactionId` | Sends the same synced method for the first open quest of the root that the local colony does not own, past the interface. Every PC must refuse it. |
| `forge-quest-accept` | `root` | Sends the synced `Quest.Accept` for the first open quest of the root as the local colony, whoever owns it. When the local colony owns it and it has a reward choice (two options or more) the verb first sends the synced `Choose` of the first option, as the quest tab's per-choice accept button does; a forged accept of another colony's quest sends no choice. Without the choice vanilla logs "Tried to accept a quest but QuestPart_Choice still has a choice unresolved" (`PreQuestAccept`) (the button of a colony that was not handed the offer is disabled). A quest that needs an accepter takes the first colonist that can accept it. |
| `allow-violent-quests` | `-` | Sets `allowViolentQuests` of the storyteller difficulty on every PC by sending the debug action `harnessallowviolentquests` (devaction takes lower case labels without spaces), which the driver adds: a debug command that the server relays by its dev mode check, as it does `devaction`, and every PC runs. (The storyteller field `SyncStorytellerDifficulty` is host only and the rig's standalone server has no admin account, so the server dropped that command; bb69738.) The row puts it in A's plan. Harness only: it fails without a playing client or the server's debug mode, and it changes nothing else of the difficulty (the seed stays on Peaceful for the other settings). Without it the violent quest roots read `[not now]` on the Peaceful seed. |
| `quest-generate` | `root points` | `devaction generatequest... root ...` on this PC's own map. It tries the shapes of the debug node in turn (`root points`, `root points *Don't set`, `root *Don't set`, `root`) and sends the first that resolves to an action. A root that no shape resolves for (the `quest-generate-skip` line names the children of the node) or that the tree marks `[not now]` (CanRun is false there: the debug action would make no quest, as on a Peaceful difficulty for the violent roots) is skipped with a line that says why. Any other error, no playing client included, fails the step. |
| `quest-owner` | `root` | Read key of `expect-read` and `wait-read`: the owner record of the newest quest of the root that has not ended, as a faction id, or `none`. |
| `quest-handed` | `root` | The colony that handed that quest over (a faction id), or `none`. |
| `quest-offer-left` | `root` | `Quest.TicksUntilExpiry` of that quest (the ticks left on the clock of the map it is cached to), `-1` for an offer with no expiry, `none` without a quest. |
| `quest-state` | `root` | The quest's `QuestState` name, or `none`. |
| `quest-verdict` | `root` | What `QuestHandOffRule.Check` says on this PC for that quest from the local colony to the first other real colony: `allowed` or the refusal text. Every `expect-read quest-verdict` also writes a `quest-parts` event line (`root=<root> parts=<names>`) before its check: the distinct short part type names of that quest, sorted, comma-separated (`QuestPart_Delay,QuestPart_SpawnWorldObject`), or `none` without a quest; a character outside letters, digits and ``_.,`+-`` in a name is written as `_` so the line is always valid (`DlcChecks.QuestPartsEvent`). It shows which parts the rule judged, e.g. which branch vanilla's random node drew for a sweep root. |

All five keys take a quest root def name as their subject. Reuse `expect-quest`, `quest-clock`, `expect-archive`,
`devaction generatequest...` and `rejoin`. The three verbs sit in `Source/HarnessDriver/QuestHandOffVerbs.cs`; their mod
calls are in the `Mp` partial class of that file.

### Quest hand-off rows

The root the rows hand over is `GameStateScenarios.HandOffRoot` = `PollutionDump` (`HandOffRootConfirmed` is true). The
second quest-sweep run (9783aaeb) showed it `allowed` at 500 points with the owner on both roles; it is the only offer of that run
that is (nine are refused by tier, fourteen read `[not now]` on the Peaceful seed, see `quest-sweep-violent`). What it is
(`Biotech/Defs/QuestScriptDefs/Script_PollutionDump.xml`, `QuestNode_Root_PollutionDump`): an asker from a non-hostile faction
leader, a `Delay` of 2,500 ticks that holds the `DropPods` of the wastepacks (`canRetargetAnyMap`, `dropAllInSamePod`), the
rewards (`GiveRewards`, items only, from the asker) and the end; it waits for a player home map and expires after 4 to 8 days.
**It pays when the Delay runs out, not at the give or the accept**: the Delay is enabled by `Quest.Initiate` at the accept, so the
wastepacks land on the accepter's map about 2,500 ticks after the accept, and the rewards after them. The rows therefore read the
owner, the giver, the state and the time left, and none reads the pods. A later row for the delivery needs a read key for the
wastepack count of a map and an accept; the rule's retarget of the pods is what it would prove. The rows generate with
`quest-generate`, which tries the shapes of the debug node (points, then population), so a node with a population child still
resolves. Reading one quest of a root means the newest quest of the root (highest id) that has not ended, which is the one the last generation made even when another colony holds an older quest of the same root, so each row generates one
quest of its root.

| Row | Command (seed `two-colony-trade`, `--debugmode`) | Expected | Control build |
|---|---|---|---|
| R-QH1 `qh-handoff`, honest hand-off with unequal clocks | B holds its map at speed 0 from timer 3,300 to 6,900. A generates the offer (`quest-generate`), reads `quest-owner` (A) and `quest-verdict` (`allowed`), keeps `quest-offer-left` as `$left` and runs `quest-handoff` in the same timer (4,200). At 5,100 both roles read `quest-owner` = B and `quest-handed` = A, B's archive holds one letter labelled `gave you a quest` and A's none, and A reads `quest-offer-left ~$left/600`: from `$left` - 600 up to `$left` (B's map is frozen, so the offer lost only the ticks between the keeping and the command) | pass; digests equal; no unknown error | a build with the `RebaseStamps` call removed: the time left grows by the clock gap and the upper bound fails; a build with the sign of the rebase wrong: it shrinks by twice the gap and the lower bound fails |
| R-QH2 `qh-refusals` (seed `dlc-two-colony`) | A generates a `MechanoidSignal` quest, reads its `quest-verdict` and runs `quest-handoff` (refused: its spawn part); B runs `forge-quest-handoff` on it. Both roles read `quest-owner` = A and `quest-handed` = `none`. **The forged give of the refused quest tests the rule only** (with `SessionIssuer.Allows` removed it still passes, because the rule refuses first). `HandOffRootConfirmed` is true, so the row also generates `PollutionDump` on A and B forges a give of it, which only the issuer check refuses | owner unchanged on both roles; one warning line per refusal in each log (read by hand, the rig has no log verb for it); digests equal | a build with `QuestHandOffRule.Check` returning allowed: the quest moves, the read fails; a build without the issuer check: the forged give moves it. The public quest, the accepted quest and the cap of three are not run by this row. |
| R-QH3 `qh-accept-refusal` | R-QH1, then A runs `forge-quest-accept`; both read `quest-state` = `NotYetAccepted`; B runs `forge-quest-accept`; both read `quest-state` different from `NotYetAccepted`. The reward leg (silver on B's map) of the first version is dropped: a site quest pays by pods when the site is cleared, days later, so a correct product would fail it | A's accept does nothing on both roles, B's accept works | a build with the accept prefix returning true: A's accept succeeds and the first state read fails |
| R-QH4 `qh-joinpoint` | R-QH1, then a console join point and `rejoin` of B, speeds again, then 3,000 timers later both roles read `quest-owner` and `quest-handed`, B reads `quest-offer-left >=0`; B's end check is `expect-no-error unknown` (its restart repeats three known startup lines) | digests equal after the rejoin; owner and giver match | cannot be forced to fail by order alone: the order is proved by `QuestCacheOrderTest`; the row is a smoke test |

#### What the rule allows (tiers)

| Tier | Parts | Condition | Decompile facts |
|---|---|---|---|
| Plain | filters, passes, `QuestEnd`, `Log`, `GiveTechprints`, `Filter_AcceptedAfterTicks` and others | none | no field of a map, pawn, thing, faction or world object type; `timeTicks` is a duration (`Quest.TicksSinceAccepted`) |
| 1 pending activable | `Delay`, `DelayRandom`, `WorldObjectTimeout`, `DescriptionPart`, `InspectString` | `State == NeverEnabled`, `EnableTick == -1`, targets free | `QuestPartActivable.cs:28-35, 147, 219-223`; the offer's parts enable on `Quest.Initiate` at accept (`QuestGen.cs:205`, `Quest.cs:344-353, 590`) |
| 2 free targets | `SpawnWorldObject`, `DestroyWorldObject`, `Letter`, `Message` | every world object, look target and pawn is free (unspawned, no map, no player faction) | the site is placed near the giver at generation (`QuestNode_Root_Site.cs:126-138`) and spawned at accept (`QuestPart_SpawnWorldObject.cs:47-66`): its tile stays near the giver, so the window says so |
| 3 joiners | `JoinPlayer` (retargetable), `RequirementsToAcceptPlanetLayer` (map parent only, `mapPawn` null), the pawn filters (`Filter_AnyPawn*`, `Filter_AllPawns*`, `Filter_PawnDestroyed`) | every pawn is an unspawned world pawn of no player faction (`Find.WorldPawns`) | arrival reads `mapParent`, `pawns`, `joinPlayer`, `makePrisoners` and `Faction.OfPlayer` in the recipient's tick (`QuestPart_JoinPlayer.cs:43-75`) |

Everything else stays refused: threat parts, shuttles and ships, accepter-bound parts, Royalty title and throne parts,
subquest generators and `AddQuest`, Anomaly parts, an activable part that already runs, a mod part not in the table, and
a quest with no retargetable part.

The "free" check of tiers 1 to 3 runs at give, not at accept, and reads synced state on every client alike: a pawn may be spawned before
the accept, as in a quest that was never handed over, and nothing re-checks it at accept. The give also asks
`Quest.IsParentSuitableForQuest` of the recipient map for the quests whose parts re-pick their map at fire time, and refuses
with a text instead of letting the part pick another map later.

#### The sweep (`quest-sweep`)

Rig A, seed `dlc-two-colony`, `--debugmode`. For each of the roots of `GameStateScenarios.SweepRoots` (the offers: the roots with a
`rootSelectionWeight` above 0 in the game's QuestScriptDefs and the `ThreatReward_*` children, without the 19 `autoAccept` roots, 24 in all),
every 300 timers A runs `quest-generate root 500points` and 150 timers later reads `quest-verdict root *` and
`quest-owner root *`; B reads `quest-owner root *`. Expected output, one pair of `check` events per root in `events.log` of
A, shaped `quest-verdict <root>: expected *, read <text>`:
- `allowed` for a root the rule passes (`PollutionDump` is the one of the second run, and the root of the hand-off rows);
- the refusal text, which names the first offending part type (`This quest is tied to your colony (QuestPart_X), so it
  cannot move.`), or `Only an open offer can be given.`, `This quest has no reward or target that could move.`, and so on;
- `none` when no quest was generated (the script could not run, or `quest-generate-skip` says why).
The row ends with `expect-generated 1` on A: the check fails when every root was skipped, and when more than 2 roots were skipped for a changed tree (`QuestGenerateArgs.MaxTreeChangeSkips`; the check text reads `generated N, expected at least M; T roots skipped for a tree change, expected at most 2`, which is the count the sweep ends with, in the `check` event of `expect-generated`). A changed tree is tried twice: the step resolves the path and sends again once, and skips the root only when the second try finds the path gone too (the reason says `twice`), so an intermittent flip costs no root and a root that never resolves is counted. `quest-generate` skips a root three ways, each with a `quest-generate-skip` line (`root`, `reason`): no debug-node shape resolves (the reason names the refusal and the children), the tree marks the chosen path `[not now]` (the reason names the labels), or the chosen path no longer resolves when the inner `devaction` rebuilds the tree, on both tries (the reason says `the debug tree changed between two builds ... twice` and names the path; the throw comes from `DevAction.Resolve` inside the inner `Begin`, where `Mp.DebugNodePathMatching` resolves the path and `Mp.DebugNodeActionType` rebuilds the graph and gets null; the label's `[not now]` state flips with `CanRun`, as run 20261130-054754's step 53 showed on `ThreatReward_SiteThreat_ItemPod`). The third case is the one `InvalidOperationException` whose text holds `does not resolve as a command`; `DevActionVerb.Begin` throws it from `DevAction.Resolve` before it sends anything. Any other error fails the step. A skipped root does not count for `expect-generated`. The roots that are `autoAccept` in the game's defs (`OpportunitySite_ItemStash`, `_DownedRefugee`, `_PeaceTalks`, `_PrisonerWillingToJoin`, `_DistressCall`, the Ideology and Odyssey site roots and `GravshipWreckage`: 19 in `AutoAcceptedRoots`) are not offers: `QuestGen.Generate` accepts them at once (`QuestGen.cs:149-164`), so they are not in the sweep and are never handed over.
`quest-owner root` reads the same value on both roles (the owner of the quest, or `none`). A generation that makes more than
one quest of a root reads the first one only.

#### The violent sweep (`quest-sweep-violent`)

The same row as `quest-sweep` (seed `dlc-two-colony`, `--debugmode`, same roots, same reads) with one more step: 300 timers
before the first root A runs `allow-violent-quests`, so every PC holds `allowViolentQuests = true` when the first root is
generated. The Peaceful seed makes 14 roots read `[not now]` (the ThreatReward raid, infestation, manhunter, mech pod,
mystery, multi-faction and site roots, `OpportunitySite_BanditCamp`, `ShuttleCrash_Rescue`, `Mission_BanditCamp`); here they
are generated and read their verdict. The row ends with `expect-generated 12` (`ViolentMinimumGenerated`), so a run in which
the setting did not take effect (about ten roots generate), or in which more than 2 roots were skipped for a changed tree, fails at the end (the 12 also bounds the other skips, since a skipped root is not generated; the plain sweep's floor of 1 bounds only the all-skipped case, so its tree-change skips are bounded by the 2). Both sweeps end with `expect-no-error unknown` on both roles: the TradeRequest root logs vanilla's known `Grammar unresolvable. Root 'root'` line, which the counting form failed on (run 20261130-054754: `1 errors since the mark: 4 at the mark, 5 now`). Rerun: `mp-harness run quest-sweep-violent --seed dlc-two-colony --debugmode --build <7 characters>`, built as the plain sweep.

What each row needs on the rig: a seed with two colonies and async time (`two-colony-trade`, and `dlc-two-colony` for
R-QH2, which needs the Odyssey script `MechanoidSignal`), the server in debug mode, facts `aFaction bFaction aMap bMap`
(`facts <run folder> <seed>`), and a build of the branch head. A mod that gives the hand-off command another colony's
quest is the forged verb. Unproven until a rig run.

### Pod gift and "my pawns" rows (S9, F3)

Rig A. The gift rows run on the seed of `pods-usable` (async time, multifaction, two colonies, loaded pods on A's map) and read its
facts (`aFaction bFaction aMap bMap aTile bTile pod1 pod2 pod1Allowed pod2Item aLandX aLandZ yardX yardZ`); the claim rows run on
`two-colony-trade` with the base facts. All need `--debugmode`. The scenarios are in `Source/Harness/GameStateScenarios.cs`.

| Verb or key | Takes | What it does |
|---|---|---|
| `launch-pods` | `podThingId destTile destMapId x,z [note:text]` | As before; with `note:text` the action is the gift action with that note, as the note window builds it. The launch command stamps the sender. An underscore in the text is a space. |
| `forge-launch-pods` | `podThingId destTile destMapId x,z senderFactionId note` | Sends the synced `TryLaunch` with a gift action whose sender is the given faction; `note` is `len:N` for N characters or a word. The command overwrites the sender and cuts the note to 120 characters. |
| `forge-launch-other` | `podThingId destTile destMapId x,z` | Launches pods of another colony past the Load gizmo. The command refuses it. |
| `claim`, `release`, `take-over` | `pawnId` | The synced `PawnClaims` method of that name with this PC's player name, as the Mine and Take over buttons call it (without their chat line). |
| `forge-claim` | `pawnId name` | Sends the claim command with a name of the plan's choosing for a pawn of the other colony. The command checks the sender's faction against the pawn's. |
| `order-pawn` | `pawnId` | A Goto order through the synced `TryTakeOrderedJob`, as the float menu sends it. For a claimed pawn the interface guard stops it before it sends. The cell is five cells from the pawn: the first of a fixed scan (east, west, north, south, then the four diagonals; `OrderCells`) that is in bounds, standable and reachable by the pawn (`CanReach`, on the cell, danger up to deadly), so the Goto lasts long enough for the watcher to see it. When none qualifies the step fails (`no reachable cell 5 away`), so the row cannot pass blind. The step writes an `order` event (`pawn`, `cell=x,z`, `forge`). Only the role that runs the step chooses, and the cell travels in the command. |
| `forge-order` | `pawnId` | The same order and the same cell rule past the interface guard (`PawnClaimSendGuard.bypass` for one call): the command is executed as always. |
| `claims` | `-` | Read key: the claim table as `id=name` pairs in id order, or `none`. |
| `claim-reason` | `pawnId` | Read key: the reason the gate gives for the pawn on this PC (the float menu and the draft button read the same function), or `none`. |
| `letter-text`, `letter-note`, `letter-from` | `factionId` | Read keys: the newest gift letter in that colony's archive as this PC holds it: its text with line breaks as `\|`, the quoted note (or `none`), the sender's faction id (or `none`). |

| Row | What | Expected | Control build |
|---|---|---|---|
| R-GIFT1 `gift-note` | A launches `pod2` onto B's map with `note:thanks` | B's archive holds one `A gift from` letter, A's none; `letter-from` = A, `letter-note` = `thanks`, `letter-text` equal on both roles; digests equal; the landing as before | a build with the `FactionContext.Push` removed in `Arrived`: the letter lands in A's archive, `fail` |
| R-GIFT2 `gift-forged` | A forges sender = B and a 5,000 character note | `letter-from` = A, the note is 120 characters, on both roles | a build whose command prefix trusts the payload sender: the letter names B, `fail` |
| R-GIFT3 `gift-forged-launch` | B forges a launch of A's loaded `pod2` | the pod stays (`thing-cell` is not `gone`), a warning line in both logs, no letter, digests equal | a build without `TransporterLoadingOpenRule.Allows` in the prefix: the pod leaves, `fail` |
| R-GIFT4 `gift-plain` | A lands `pod1` on its own map | no `A gift from` letter in any archive. Read together with R-GIFT1: it can fail when a letter appears and passes on that row's control | none |
| R-GIFT5 `gift-joinpoint` | R-GIFT1 with a console join point right after the launch and B's `rejoin` while the pods fly | the letter still arrives with the note after the reload, digests equal; B's end check is `expect-no-error unknown` (its restart repeats three known startup lines, which the counting form counted: `3 errors since the mark: 4 at the mark, 7 now`, run 20261130-050917) | a build with the note field not saved: the note reads `none` after the reload, `fail` |
| R-CLAIM1 `claim-table` | B joins A's colony as a second player. A claims pawn P, B takes it over, A releases, A claims again, a console join point and B's `rejoin` | `claims` is equal on both roles after each step (`!$c1` after the take over, `none` after the release), digests equal, the table survives the rejoin; B's end check is `expect-no-error unknown` (the same restart lines, run 20261130-051358) | a build without the sorted table cannot be forced to fail by two entries: the unit test carries it |
| R-CLAIM2 `claim-foreign` | B, a colony of its own, runs `forge-claim` for A's pawn | `claims` unchanged on both roles, a warning in each log | a build without `SessionIssuer.Allows` in `PawnClaims`: the entry appears, `fail` |
| R-CLAIM3 `claim-gate` | B (in A's colony) asks `claim-reason` for A's claimed pawn and runs `order-pawn` | the reason is not `none`; the watcher's own signal decides the row. Both roles read `name-state $pawn !none` (a wrong pawn binding would read 0 everywhere and pass), then at ActAt + 480, in this order: `expect-read pawn-job $pawn:Goto *>base`, `expect-read pawn-job $pawn:NoSuchJob *>leaked` (binds `$leaked` to 0, a read no pawn can answer) and `wait-read pawn-job $pawn:Goto >$base leaked`; B orders at +500, at a cell five away that is standable and reachable by the pawn (none such fails the step: an unreachable cell would end the Goto in its first tick, unseen); at +1,200 `cancel-read leaked`, then `expect-read pawn-job $pawn:NoSuchJob $leaked` and `expect-read pawn-job $pawn:Goto $base`. If a Goto ever rose above the base the watcher rebinds `$leaked` to the timer and the end read fails (expected the timer, read 0), however short the Goto was. No step waits on the signal: a plan is one sequential cursor, so a step on an event that never comes would stop every step after it (the claim rows hung on that in their first form). Residual risk: a natural Goto of the claimed pawn between +480 and the end of the window fires the watcher too (one colonist, 720 timers; the `readmatch` line names the timer, to tell it from the order's at +500); a pawn already on a Goto at the base (a base of 1: `bind name=base value=1`) cannot show a replaced Goto, because the count stays 1, so a wrong product does not fire the watcher either; the end read of the Goto count then usually reads 0 (the natural Goto has ended) against the base 1, and the row fails on a correct and a wrong product alike, which is the safe direction and not a pass (a pass only if the natural Goto still runs at +1,200). Tell these cases apart in the events: a `readmatch` of the signal with a timer before B's `order-pawn` step (`step ... verb=order-pawn`, about +500) is a natural Goto, and `bind name=base value=1` is a busy pawn; rerun either way | a build without the send guard: the job appears, `fail` |
| R-CLAIM4 `claim-slips` | B runs `forge-order` on A's claimed pawn past the guard | the order executes on both roles, digests equal: the gate is interface only. A Goto of a few cells ends within a few dozen ticks (the read 700 timers after the order read 0 on both roles, run 20261130-052645), so the watcher decides: the same three steps at ActAt + 480 with `slipped` (base first, `*>slipped` bound to the 0 read of `NoSuchJob`, then the `wait-read`), `forge-order` at +500, `cancel-read slipped` at +1,200 and the end read `expect-read pawn-job $pawn:NoSuchJob !$slipped`, which holds only if the watcher rebound `$slipped` to the timer. A forged order that never lands leaves 0 and the read fails with its text, not a hang. The order aims at a standable cell the pawn can reach (see `order-pawn`), and an unreachable neighbourhood fails the step instead of ending the Goto unseen. The limits are those of R-CLAIM3, the other way round: a natural Goto in the window passes the row even if the forged order never lands (a wrong pass; the `readmatch` timer before B's `forge-order` step shows it, and then the pass does not count), a replaced Goto on a base of 1 fails it (a wrong fail on a correct product; `bind name=base value=1` and no `readmatch` show it) | none; the row is expected to pass and exists so the limit is on record |

What the gate does not cover, and what the docs say plainly: a modded or altered client can still order a claimed pawn, because
the gate is interface only (a command carries no name that the simulation could judge). A mod that gives orders through its own
synced method, designations, zones, bills, work priorities, area restrictions and the orders the simulation gives itself are not
gated either. R-CLAIM4 is that limit, as a row. Both rows read the claimed pawn alone (`pawn-job`), so other colonists and animals
cannot move the reading.

## Culture rows (T6a)

The rows run on rig A with `--culture-b de-DE` (see the option above): instance B writes and reads numbers in a
decimal-comma culture. The UI scale line of the null display prints `1.5` on A and `1,5` on B, so `known-errors.txt`
carries that line with the `one-sided` scope.

| Row | Command | Build | Verdict | Evidence |
|---|---|---|---|---|
| R-CULT0 (control) | `run pair-run --culture-b de-DE --checkpoints 600 --build 13290d4` | commit A: the flag, no U2 fix | `inconclusive checkpoint-untrusted` (RED) | all 29 checkpoints (600 to 17400) unequal in the same 12 elements: game/scenario, game/storyteller, world/info, world/grid, world/factionManager, world/worldPawns, world/features, world/components, world/mpWorldComp, maps/0/waterBodyTracker, maps/0/wildPlantSpawner, maps/0/things; the monitor and the digest show no difference (`firstDiff` null) |
| R-CULT1 | `run pair-run --culture-b de-DE --checkpoints 600 --build 9342b2a` | commit 9342b2a, with U2 | `pass` | all 29 checkpoints equal; B compared 564 of 564 windows; B's `events.log` holds `culture name=de-DE sample=1,5 thread=main` |
| R-CULT2 | `run rejoin --culture-b de-DE --build 9342b2a` | commit 9342b2a, with U2 | `pass` | B's `culture` event after its first start and after its restart; `comparedTicks` 18,074, `repeatsUnchecked` 0 |

A checkpoint difference is never a desync verdict: the run ends `inconclusive` with `checkpoint-untrusted`, and the
differing elements are the finding. R-CULT0 runs on the commit A build with the current `known-errors.txt` copied into
its harness folder, because the file is data and the commit A copy lacks the culture line.

`checkpoints.trusted: false` shows in `verdict.json` on the passing runs too, so it carries no meaning for these rows.
The control's RED rests on the checkpoint comparison: 29 of 29 checkpoints unequal on the control against 29 of 29
equal on the fix.

## Presence rows (v0.1.2, the presence and screen stream)

Two verbs and three scenarios for the client-side presence work. None sends a command: the verbs read what the interface
reads and report it.

| Verb | Arguments | What it does |
|---|---|---|
| `presence-read` | `everyNFrames` (at least 1) | Reads the Who is on facts (`PresenceReader.Read`) and the colony snapshots (`ColonySnapshotReader.Read`) every n-th frame while playing. At each multiple of 600 timer ticks it writes a `presence` event with `refreshes`, `skipped`, `failed`, `colonies` and `rows`. `skipped` counts reads the reader declined (not in the interface), `failed` counts reads that threw. |
| `view-recall` | none | After each restore of the remembered view it writes a `view` event: `restored=map` or `none`, `mapId`, and a `reason` when nothing came back (`escape`, `nofile`, `Old`, `Gone`, `NotMine`, `Bad`). A world view is never restored, so `restored=world` does not occur. |

Scenarios: `presence` is the `joinpoint` scenario (a console join point every 1800 ticks) plus `presence-read 1` and
`view-recall` on B. `presence-rejoin` is the `rejoin` scenario and `presence-restart` the `restart` scenario with the same two
steps on B, so the return after the rejoin and after the server restart shows in the `view` events. `presence-rejoin` and
`presence-restart` run the server with faction memory on (`[identity] factions = "Remember"`, through the extra settings of
the run), as a real player on a memory-on server: a returning B gets its colony at the join, so the join-time restore finds a
map and reads `restored=map`. On the server default (memory off) a returning player starts as a spectator and picks the colony
a moment later, which the join-time restore cannot see; `presence-late` is that case (below). **A is put into the host faction by the console (changed after rig round 7, unproven until a rig run).** With memory on, a
fresh server has no colony and no member, and it refuses a non-admin's move into a faction with no member (`Refused: HarnessB tried to
enter faction 16. No members; an admin can use faction add.`): rig round 7 ended both rows `error plan` at B's first step
`join-faction`, 120 s timeout, and the view restore was never reached. The two rows now carry the rig action `faction add HarnessA
<host faction>` (a console action, sent in the rig's first loop pass, which runs only after both roles play), and B's `join-faction`
is `after 300` timers of its first playing frame, so the console has been executed when B asks. B's move into a faction that A holds
is accepted and recorded as a member, so the memory has B's colony when B returns: that is what the view restore after the rejoin
and after the restart needs (the retry after a `NotMine` restore is `presence-late`'s, on a memory-off server, where no add is needed).
The row still proves what it did: B comes back as a member and its view is restored (`restored=map`). In `presence-rejoin` B quits and
starts again as a new process, and the second plan of B has the two steps too, so the view after that restart is read.

**The two rows need a windowed B, and why.** The restore of the remembered view and the sampler that remembers it run in
`ViewRecallClient.Tick`, a top row drawer that starts with `if (Event.current.type != EventType.Repaint) return`. A batch client
(`-batchmode -nographics`) never draws, so `Tick` never runs: nothing is sampled, `Pending` is never cleared, `Restores` stays 0 and
the `view-recall` watcher never writes a `view` event. The first runs of these rows were batch runs and passed on their digests
alone, which a product with the presence memory deleted passes too; the memory file held only `leave` and `join` lines and no `view`
line. So since this round: (1) the rig refuses a run of `presence-rejoin` or `presence-restart` whose B is not windowed (`run` ends
with exit 3 and the text `presence-rejoin needs a windowed B ... run it with --windowed`); `--mixed` is A windowed and B batch, so
it does not help: `--mixed` makes only A windowed, and the option that gives B a window is `--windowed` (both instances windowed;
the owner window is needed, as for every windowed run, see "Two runs at once"); (2) a verdict rule judges the evidence: after each of B's
returns (its `rejoin` or `connect` step, and each process start after the first) the first `view` event must read `restored=map`; a
missing `view` event or another value (`restored=none` with its reason, `restored=world`) fails the row, reason `view`, exit 5, with
the text of the first violation (`ViewRestoreCheck`); a run whose plan did not reach every return is `inconclusive`, reason `view-unreached`, never this failure (the returns it did reach are judged: one that restored nothing still fails with `view`);
(3) B has a view worth restoring before it leaves: at timer 3,000 it binds its oldest human (`bind-thing viewer Human <map> oldest`),
moves the camera away from the default (`view-map <map> 40,40`: cell 40,40 is inside the smallest map and away from every map's
center) and selects the colonist (`select-thing $viewer`), so the memory holds a camera and a selection and a restore that brings back
only the map would still read `restored=map` (the event does not say which parts came back; the digests and the memory file's
`view=map,...` line are the other evidence). Command lines:

- `run presence-rejoin --seed mf --windowed`
- `run presence-restart --seed mf --windowed`

Controls are compiled in only when the build gets the property, and are out of every normal build. A control build must never be
packaged or uploaded: `tools/package-mod.sh`, `tools/workshop-release.sh` and `workshop_bundler.sh` refuse to run while the
environment variable `HarnessControl` is set (MSBuild reads an environment variable as a property), so never export it:

- `/p:HarnessControl=presence-advance` defines `HARNESS_CONTROL_PRESENCE_ADVANCE`. B adds one tick to its first map once, from outside the game's tick, after timer 900.
- `/p:HarnessControl=recall-direct` defines `HARNESS_CONTROL_RECALL_DIRECT` in the client build (`Source/Client/Multiplayer.csproj`). The restore of the view then writes the game's current map field directly instead of calling the setter, so no viewed-map update is sent. Build the client itself with the property; the driver needs no change for this control.

| Row | Command | Expected verdict | Control build | Expected on control |
|---|---|---|---|---|
| R-PRES1 | `run presence --seed mf` | pass; B's `presence` lines: `failed=0`, `refreshes` over 1000; `comparedTicks` of the order of the baseline pair run; no `differs` line | `presence-advance` | fail, `check`, both roles: B's digest differs from A's at the first compared window after the advance |
| R-PRES2 | `run presence-rejoin --seed mf --windowed` (a windowed B is required: a batch B is refused) | pass; B's `view` event after the in-process rejoin and again after the process restart: `restored=map` (a missing event or another value fails the row, reason `view`); digests equal after the return | none: see the paragraph below | n/a |
| R-PRES3 | `run presence-restart --seed mf --windowed` (a windowed B is required: a batch B is refused) | pass; `restored=map` after the reconnect that follows the server restart (a missing `view` event or another value fails the row, reason `view`); the `view` event follows the reconnect | none (read only on the restart; R-PRES2's control covers the setter) | n/a |
| R-PRES4 | `run presence-late --seed mf --windowed` (a windowed B is required, as for R-PRES3) | pass; `presence-late` is `presence-restart` with the server's faction memory off: after the server restart B reconnects as a spectator, the join-time restore reads `NotMine`, B joins its colony by hand (`join-faction`) within the retry window, and B's `view` events after the reconnect read `none` with `reason=NotMine` first and `map` last (the retry of the restore ran once, from the faction change; `none` only fails the row, reason `view`; `map` first means join-faction beat the join-time restore, so the retry was not exercised and the row is `inconclusive view-unreached`). The rig does not read the memory file, so that the sampler did not overwrite the remembered view is not checked by the row; check the file's `view=map,...` line by hand if needed | none (read only, as R-PRES3) | n/a |

R-PRES1 `presence` needs no window. R-PRES2, R-PRES3 and R-PRES4 need the owner window, because B is windowed. The lead runs them, one at a time. A restore needs a
remembered view in the memory file of the server and account; a return with no file reports `restored=none` and
`reason=nofile`.

**Why no control of the restore's setter can fail on this rig.** The restore calls the game's `Game.CurrentMap` setter,
and the setter is patched (`MapSwitchPatch`) to send the viewed-map update, a `PlayerCount` command that moves
`AsyncTimeComp.CurrentPlayerCount` on every PC. The `recall-direct` build writes the map index without the setter, so the
update is not sent. Four facts of the code keep a row from telling the two builds apart:

1. On seed `mf` the game has one map and B views it before and after the return. The restore then does not change the map
   (`Find.CurrentMap != map` is false), so the setter is not called on either build, and the two builds run the same path.
2. (Historical, before the viewer count fix of 0.1.3.) `CurrentPlayerCount` is not saved (`AsyncTimeComp.ExposeData` writes
   the map ticks, the speed and the random state only). A rejoin reloaded B's game from a join point, so B's PC counted only
   the `PlayerCount` commands it saw after that point. A's PC also reloaded at that join point and dropped to 0, so both roles
   lost the counts set before it and held different numbers after the next view commands. Since the fix every running client carries its counts across its own reload and a joiner replays a baseline, so the
   roles agree (see "After the fix" in the R-VTR section).
3. (Historical, same fix.) `VTRSync.lastMovedToMapId` is a static that `Rejoiner.DoRejoin` does not reset, and the setter
   reported the map the freshly loaded game points at as the previous one, so a restore that changed the map could send a
   command whose previous map was not the one the other PCs counted. Since the fix the server ignores the reported previous
   map and uses its own record, so this no longer moves a count.
4. The reads that exist cannot see the difference: `viewers` reads the count and carried the instability of the historical facts 2 and 3, the
   `view` event says `restored=map` on both builds because the control still moves the map index, and the digests do not
   hold the count.

The row therefore checks the restore itself (the `view` event) and the digests, and has no control. R-PRES1's control
`presence-advance` is unaffected. A control would need a read of the server's own record of the player's map
(`ServerPlayer.currentMapId`, which the players command prints), which this harness does not read. The read key `viewers`
stays for a row that holds a PC to its own earlier reading.

## Rows added on `fix/v013-rows-a` (v0.1.3, protocol 5712)

The rows of this section were built after the product work they cover had merged. They run on rig A. None needs
`--debugmode` unless its own entry says so. The scenarios are in `Source/Harness/RowsAScenarios.cs`.

### The viewer count after a rejoin (R-VTR1, R-VTR2)

**The question.** `AsyncTimeComp.CurrentPlayerCount` (the players looking at a map, moved by `CommandType.PlayerCount`) is not
saved and the server does not replay it to a joiner. Two planners read from the code that a PC which reloaded from a join point
holds 0 for a map that the other PCs hold at 1 or more, and that the count sets `VTR` (1 when the count is above 0, else 15), the
tick interval of every thing on the map: a pawn ticked every tick on one PC and every 15th tick on another draws a different number
of random numbers, so the map's random state would diverge. Nobody has run it. These rows observe today's product.

**The rows.** Both rows are `--seed two-colony` (A views map 0, B views map 1), and also run on `--seed mf` (one map; both roles
view it, so the expected count is 2) and on `--seed plain`. The read is the existing key `viewers <mapId>`. Timers count from the
seed's start.

| Row | Command | Plan |
|---|---|---|
| R-VTR1 `vtr-rejoin` | `run vtr-rejoin --seed two-colony` (14,000 timers) | At 3,600 both roles record the raw `viewers <map> *` of every map (before the rejoin: raw numbers only). A console join point at 3,800. B `rejoin` at 4,600 (800 timers after it, `JoinPointGap`), then reads the map its reloaded game points at (`expect-read current-map - *`, a raw reading: the check line `current-map -: expected *, read map=<id>,world=<0|1>` is the observation of which map B landed on, taken before any speed or view step of B), takes its speed and its view again, then reads the clock after a settle (`world-ticks`, 300 timers after its view steps: its own view command executes some timers after the step, and the check line says when B was back). At 10,600 both roles record the raw readings and check them against the number of players really looking: `viewers 0 1`, `viewers 1 1` (`viewers 0 2` on a one map seed). At 11,800 A moves to B's map (`view-map`); at 12,400 both roles read `viewers 0 0` and `viewers 1 2`. B's end check is `expect-no-error unknown`, as the other rows where B restarts. |
| R-VTR2 `vtr-rejoin-long` | `run vtr-rejoin-long --seed two-colony` (`RowsAScenarios.LongWindow` timers longer, 41,800 in all) | The same readings at 10,600, no move, and the same readings again after the window. The digest compares the whole run. |
| R-VTR3 `vtr-restart` | `run vtr-restart --seed two-colony` (the run ends 1,020 timers after the role signal `returned`, so its length depends on how long the restart and the return take; `RestartReadAt` plus the tail, 12,800 timers, only sizes the default `--ticks`, `MinTicks` and the planned minutes) | `pass`, unproven. A views map 0 and B views map 1, both at speed 3. A console join point at +1,200. At +3,000 both roles record the raw `viewers <map> *`. At +4,000 both roles `mark restart`: the rig first waits for the console join point to complete (`Join point completed`; within the phase limit: a stop before it aborts the join point and the replay then runs from the seed, the shape of `vtr-restart-nojp`, which no check flagged on rig B in the final round of 2026-12-04; a join point that never completes ends the run `inconclusive joinpoint-order`), then stops the server after both marked and starts it again, both roles connect again (B joins its faction again), send their speed and view again, and replay from the join point to the stop tick. When every role plays again the rig raises the role signal `returned` (`JoinOrderCheck.ReturnedSignal`); each role marks it and, 300 timers later (`SettleTimers`, a `timer +=` step, not a fixed timer: on a slow rig the restart came after every fixed timer was due, A read before its own view command ran and before B was back, and the row failed `viewers-agree` falsely, rig B in the final round of 2026-12-04), reads `viewers 0 1`, `viewers 1 1` (`viewers 0 2` on a one map seed), then runs the end check 600 timers later. The digest window after the return is about 1,000 timers, enough for the control's `repeat-a`, which comes within a few ticks of the join point. **The verdict is the digest comparison over the whole run, the repeated timers included: `firstDiff` null and `repeatsUnchecked` 0.** The `viewers` readings pass on the control as well and tell nothing: the replayed counts come right from the commands after the join point whatever the history before them. | Control `c9c2db60` (the server drops every stored `PlayerCount` on load): `desync digest repeat-a` in `m0` within a few ticks after the join point is **expected (not run)**: a role's second pass of a timer differs from its first, because the replayed time ticked the viewed maps at the rate of an unwatched map, so a pawn's job started on another tick and the job counter and the map's random state differ. The evidence is rig round 7: the runs `presence-late` and `dlc-hold3` (both restarted a server that had dropped 4 stored viewer count commands) ended `repeat-a`, and the run `presence-restart` on bec2f98 (before `0e267a26`, nothing dropped) is green over 18,066 compared ticks. What the rows prove: the rig's restart is a clean stop, so the stored log is balanced and nothing is closed; the rows prove that the commands are kept, not the closes (those are unit tests: `StandalonePersistenceTest`, `ViewerBaselineTest`). A single start from a seed can log `Closed 1 open views` for a `PlayerCount` that the seed's stored log holds; that is the close, not an error. |
| R-VTR3 `vtr-restart-nojp` | `run vtr-restart-nojp --seed two-colony` | As `vtr-restart` without the console join point (and so without the wait for it; the readings after the return follow the `returned` signal the same way): there is no join point, so the replay after the restart starts at timer 0 and covers the first view reports of both roles (the shape of the run `presence-late`, where the control wrote `Dropped 4` and A diverged at the first map tick after its own view report). | `pass`, unproven; the control `c9c2db60` is expected (not run) to give `desync digest repeat-a` as the first row does (`presence-late` of rig round 7 is that shape). |

**After a server restart (fix/v013-vtr-restart, R-VTR3).** A standalone server that loads its stored log used to delete every
`PlayerCount` command from it (`ViewerBaseline.DropPlayerCounts`, 0e267a26), and every client that reconnected replayed the time
since the last join point with all counts at 0 (VTR 15 instead of 1): a history other than the one played live, which the
desync monitor cannot see because the clients agree with each other. The server now keeps the stored commands byte for byte and
appends one closing `PlayerCount` (from the id to no map) per viewer that the log leaves open (`ViewerBaseline.ClosingPayloads`),
at the loaded tick, stored and relayed like any command: a clean stop leaves the log balanced (the leave commands of
`DisconnectAllForStop` are in it) and adds nothing; a crash or a cut adds the closes, and the server logs `Closed N open views at
the loaded tick` only then. The server's count of an id is never below a client's (a move into a map the client does not hold
counts nothing there, both clamp at 0 on a leave), so the closing commands always bring a client to 0, and one that finds 0 changes
nothing (`ViewerBaselineTest`). The rows R-VTR3 are the proof over a restart; see the table above.

**After the fix (fix/v013-vtr).** Rig round 4 read `viewers 0` as 0 on both roles after B's rejoin, where A still looks at map 0:
every client reloads at a join point and the count is in no save, so each client held 0 for every map afterwards, and B's first
view command carried the map its reloaded game pointed at (A's map) as the previous one, which every client applied as a decrement.
Now the server rewrites the previous map of every `PlayerCount` to its own record (a move to where the player already is is
dropped), a join point's log starts with one baseline `PlayerCount` per viewer (stored, not sent), every client carries its counts
across its own reload, and a client that has finished a join sends one `PlayerCount` for the map it looks at. The rows should
read `viewers 0 1` and `viewers 1 1` at 10,600 on both roles, and `viewers 0 0`, `viewers 1 2` at 12,400 (R-VTR1); R-VTR2 reads
the same numbers at 10,600 and after the window, with equal digests. A reading of 0 for a map that A views is a regression.
A `PlayerCount` command adds no entry to the sync window (`ViewerBaseline.RecordsCommandRandomState`), so a joiner that
replays the baseline and a client that carried its counts hold the same window after the join point: the join point window of
the joiner has `diverged=false` and no "Random state from commands doesn't match" line appears.

**Hosting is not carried, and its hand check.** The reload that hosting makes (`HostUtil.CreateGameData`, which calls
`SaveLoad.SaveAndReload(carryViewerCounts: false)`) carries no counts. A game hosted from a replay or a multiplayer save holds
counts that the replay built, while the new server starts every player's record at none and a joiner starts at 0, so carrying
them would leave the host at numbers nobody else has. The host therefore starts at 0 and, once the server runs, reports the map
it shows (`VTRSync.ReportViewAfterJoin`, called once after `StartLocalServer`), which counts it on that map. The reloads of a
running game (the join point, the harness's `reload` and `roundtrip`) carry. The rig runs on a standalone server and cannot
reach this path, so it is a hand check on two game windows: host from a multiplayer save in which a view moved after the save's
last join point (for example, host a game, let a second player open the world map after a join point, save from the Escape menu,
quit); load that save and host it; add a joiner. Expect no desync and no "Random state from commands doesn't match" line, and
equal `viewers` readings (the host's map and the joiner's map each count their own viewers) on the host and on the joiner.

**Known limits.** A replay (and a desync replay) starts from the live client's join point snapshot, which holds no viewer
baseline, so its counts start at 0 and a replayed section that had viewers runs with the wrong VTR; replays have no sync check.
The remaining hostile limit: a modified client can report a map id that does not exist yet (the server accepts any
map id in a world-addressed report), and the next join point's baseline then counts it where live clients do not. Do not mix this build with an earlier 5712 dev build (such as a2950c1): an older client records a command random state for
`PlayerCount` and its sync window differs from this build's.

**Two checks, named apart, and one proof.**

- **The proof, `joinpoint-order`.** The defect is only exercised when B reloads from a join point taken after its counts were set. A
  rejoin before the console join point completes is served the older world, which is the seed plus the whole command log, so B
  replays every count and reads the true numbers, and the row would pass with the defect never tested. The rig keeps the order of the
  plan's console join point (`sent`), the server's `Join point started`, `Join point completed` and `Join point aborted` lines and
  B's `rejoin` step event (`JoinOrderCheck`, `Rig.joinOrder`). The run ends **`inconclusive`, reason `joinpoint-order`**, with the
  detail that says which line was missing, when no `Join point started` line follows the plan's `sent`, no `Join point completed` line follows that start before B's `rejoin` step (a join point that was in flight when the console command was refused with "Join point creation already in progress" completes after `sent` without being the plan's),
  or a `Join point aborted` line does (a join point is aborted when its issuer rejoins: do not point the console join point at B). The
  gap of 800 timers makes the completed order the normal case (15 to 27 s at the rig's pace); the check is what makes it a fact, and it
  overrides a failed check, because without it the readings say nothing about the defect.
- **(a) `viewers-agree`: A's and B's raw readings are equal to each other.** Both roles take the same raw readings (`expect-read viewers
  <map> *`, whose check text holds the number) in the same order at the same timers, and the rig compares them reading by reading
  (`ViewerAgreeCheck`). The run ends **`fail`, reason `viewers-agree`**, with the first difference (`viewers 1, reading 4: a reads 2,
  b reads 1`), how many differences are a 0 against a number above 0 and how many exact count checks failed too. **This going red means
  the two PCs hold different simulated state** (a count): the suspected defect. It is not by itself a desync: a count of 2 against 1
  gives the same `VTR` (1) on every map, so no random stream moves. Only a 0 against a number above 0 changes `VTR`, which the
  detail counts.
- **(b) the exact count: each reading equals the number of players really looking at the map.** The plan's `expect-read viewers <map>
  <n>` checks, per role. This going red with (a) green means both PCs agree on a wrong number (the count was already off before the
  rejoin, or the first view command after it moved the wrong map: it reports the map B's reloaded game pointed at as the previous one).
  It fails the run as `fail`, reason `check`, when (a) holds.

**What the rows can and cannot show.** Of the two rows, only R-VTR2's digest compare shows an actual desync: `desync` with `digest` and the first
differing window, when a different `VTR` made one PC draw different random numbers on a map for 30,000 timers. R-VTR1 shows a
difference in a count; R-VTR2 shows whether it matters. Run R-VTR2 after R-VTR1.

**Expected verdict on today's product (not run; honest).** On today's product, expected red on (a) if the defect is real; green means the defect is not
real or the row did not reach it, and these events tell which: the rig's order check (a run that did not reach the defect is
`inconclusive joinpoint-order`, never green), the `world-ticks` settle line of B (when B was back), and the raw `viewers` lines of both
roles at 3,600 (before the rejoin) and at 10,600 (after it). A reading of the code with the defect assumed predicts that after the
reload B's current map is the issuer's (A's map), so B's first view command moves a count from A's map to its own, and A's PC
counts that move too: the numbers can differ in the count of B's map (2 against 1) while no map reads 0 on one PC and above 0 on the
other. If that is what the lines show, (a) is red with `0 of them a 0 against a number above 0`, R-VTR1 says the count is not
exact, and R-VTR2's digest decides the desync question. That reading is a prediction of the code, not an observation. A pass of both
rows with the order proven is the evidence that the planners' reading of the code was wrong.

**The wrong product, the read, and the control.** The wrong product is a PC whose count differs from the others' after a rejoin;
the read is `viewers`, taken on both roles at one timer; (a) compares the roles with each other and (b) holds each to the number the
plan's views fix. A correct product holds the true count on every PC (the server replays the counts, or the save carries them), so
every check holds. The control that must read RED is the product of this branch as it stands (the row is its own control when the
defect is real); the build with the fix (Task V1 of the scale plan, the server replays a viewer baseline at a join point) has not
merged on this branch and must pass both rows. What proves the check ran: per role, one `check` line with the raw number and one
with the exact check for each map and timer (the raw lines are what (a) compares); the `world-ticks` settle line; and the verdict's
`joinpoint-order` result: the server log's `Join point completed` line before B's `rejoin` step.

**What the rig operator reads.** `check` events of `expect-read viewers`: `viewers <map>: expected <n>, read <m>`, and the raw lines
`viewers <map>: expected *, read <m>` of both roles at 3,600, 10,600 and, on R-VTR1, 12,400. Residual risk: B's return takes up to
about 4,800 timers; a return later than `ReadAt - SettleTimers` reads after A's move in R-VTR1 and its reading differs by design
(the row then fails on a correct product: rerun, or take `--ticks` larger and the timers of this row from the constants).

### Forged faction ids and the join point list (R-FID1, F4)

The server judges a player's move into a faction by the list of the world's factions that the last join point upload carries
(`FactionIdRules`: verdicts Known, New, NotPlayer, Stale, TooHigh). The row shows the four things the rule must do, on a real game.
It is `second-colony` with B's forged moves in front of the creation, on `--seed mf` (any multifaction seed).

| Verb or key | Takes | What it does |
|---|---|---|
| `forge-set-faction` | `npc`, `stale` or `high` | Sends the move packet (`ClientSetFactionPacket`, the one the sidebar's Join button sends) for this player into an id that a modified client could send. `npc`: the lowest id of a faction that is not a player faction (an NPC faction that exists). `stale`: the highest id below the world's faction id counter (`UniqueIDsManager.nextFactionID`) that no faction holds. `high`: the counter plus 20,000. The verb changes no local state and writes a `forge-faction` event (`kind`, `id`, `counter`, `own`). With no id of the kind (a world with no gap below the counter has no stale id) it sends nothing and writes a `precondition` event (name `forge-<kind>`, scope `leg`, text `forge-stale: no faction id below the counter N is free: ...`): the leg did not come about, the run ends `inconclusive` (reason `precondition`) when every other leg passes, and a failing other leg still fails it. The verb is in `Source/HarnessDriver` and nowhere else: no file of the client, the common library or the server names it, and a game without the harness driver cannot send it. |
| `own-faction` | `-` | Read key of `expect-read` and `wait-read`: the faction id this PC's player holds as the server last set it (the session's `myFactionId`). |
| `current-map` | `-` | Read key of `expect-read` and `wait-read`: `map=<id>,world=<0|1>`, the id of the map the game's own pointer is at (`Current.Game.CurrentMap`, `none` when the player has no map) and 1 while the planet view is shown. A pure read. `vtr-rejoin` reads it on B right after the rejoin, before B's speed and view steps, so the run folder says which map B's reloaded game pointed at. |

| Row | Command | Expected on the v0.1.3 server | Control |
|---|---|---|---|
| R-FID1 `faction-ids` | `run faction-ids --seed mf` (9,000 timers; the long limits of `second-colony`) | `pass`, or `inconclusive` (`precondition`, `forge-stale`) on a world with no free id below the counter (see Limits (a): the row finds its own stale id by reading the world's factions, the highest id below the counter that no faction holds). Two console join points at 1,500 and 1,800 give the server the list. B's first step is its record of its faction (`*>f0`), and it waits for the rig's `faction-list` signal (an `event` step): the rig sends it to the roles once the server logged a `Join point faction list:` line (or an `Ignored the faction list` line), or, when the server logs none, 600 timers after the rig sent the last console join point (counted from the send, not from the plan's tick: the console join points run only after both roles play, so on a run whose B joined late the clock is already far past the plan's ticks when they go out, and the old count opened the gate in the same loop pass as the sends, 4 s before the server's first list line: rig round 7, rig B, which then saw 0 `Refused:` lines; a server that sends no list is the control; B then forges anyway and the log check says what is missing). The gate is the rig's, not B's timer, because a B that joins late (rig B) finds its absolute timers past and the console join points run only after both roles play. Then B forges `npc`, `stale` and `high` at 2,150, 2,250 and 2,350 (or at once, one after the other, on a late B); at 2,650 it reads `own-faction` against `$f0` (unchanged: every move was refused). B then founds a colony as in `second-colony` (accepted: an honest new colony above the counter), and its own faction at the end differs from `$f0`. The colony is founded after timer 2,650, not at the start: B's `select-tile` and `create-faction` wait behind its forged steps and its read of `own-faction` at 2,650, so the `tile` event comes late (about 2,700 timers in, then the map generates, and the `colony` event follows); the run's `colony` event starts the join point of the creation. The server log is judged at the end (the verdict reason `log`): at least one `Join point faction list:` line before the first refusal, exactly three `Refused: ... tried to move ...` lines with three different ids, and a last list line after the last refusal whose player-colony count is the earlier line's plus one and whose next id is higher | a 0.1.2 server: it reads no list, so it logs no `Join point faction list:` line (the check says so) and accepts the NPC and the stale id and the high one (up to 100,000 above the highest colony it knows): the log has no list line and no `Refused:` line, which is how the control fails (the log check, reason `log`). B's `own-faction` stays `$f0` with a v0.1.3 client, which refuses to install an NPC, unknown or world-less faction, and it changes at the first forged move only with a 0.1.2 client (the read at 2,650 then fails too). A 0.1.2 client against a v0.1.3 server sends no list: the server keeps the old rule, so the list line is missing and the row fails the same way |

**The wrong products it catches.** (1) A server that does not refuse an NPC faction's id: one refusal is missing (log). With a v0.1.3 client B's `own-faction` never
changes, because the game refuses NPC and unknown ids itself, so products (1) to (3) are caught only by the log check; a 0.1.2 client
shows them in the read as well. (2) A server that does not refuse an id below the counter that the list does not hold: the same with the
stale id. (3) A server whose ceiling is too loose: the `high` id is accepted. (4) A server that refuses the honest colony: B's last read
equals `$f0`, and the list line after the creation is missing. (5) A client that sends no list, or a server that does not read it: no
`Join point faction list:` line. (6) A faction list that does not hold the fork's colonies as player factions: the player-colony count of the
last list line does not grow (`went from 2 to 2, expected 3`). That is also how the row settles the open question whether the fork's
colonies are listed as player factions: the count grows by one when it is so, and the row fails with that text when it is not.

**Refusal count and the first list (rig round 7, unproven until a rig run).** The log check expects the plan's three forged moves
minus the legs that did not run: a leg whose `forge-*` precondition fails is `inconclusive` and is subtracted (`FactionListCheck.SkippedLegs`).
So the expected `Refused:` lines are three on a seed that has a free id below the counter and **two on `mf`, where the stale leg has
no free id** (round 7 expected 2, which is right; it found 0 because of the gate, not the count). A forge that reaches the server
**before its first list** is neither refused nor ignored: the server then keeps the earlier bound (an unknown id up to 100,000 above the
highest colony it knows is accepted), logs nothing for an accepted move, and no `Refused:` and no `Ignored the faction list` line
appears. Round 7 shows exactly that: 0 `Refused:`, 0 `Ignored` lines, and B stayed in its faction 17 only because the v0.1.3 client
refuses to install an NPC, unknown or world-less faction itself. Since `fix/v013-faction-forge-2` (CHANGELOG, docs/hosting-unraid.md
"trust rule"), a player in a faction the list marks as no colony and the server does not know as one (a move accepted before the
first list) is held as a spectator for the session when the server takes a list (log line `Moved <name> out of faction <n> to the
spectator faction`), and before the first list nothing is held and commands pass. The row therefore needs its forges after the first
list: with the gate waiting for the server's list line they are refused (`Refused:`) and no `Moved ...` line appears; a run in which
a `Moved ...` line follows the first list line means a forge got in before the list, which is the gate's fault and not a product
failure.

R-FID1 against a v0.1.3 server does not exercise the game's fail-closed path (the server refuses the move first), the command
drop, the move of a held player to the spectators, or the restart with a saved list. A control run against a 0.1.2 server
exercises the client path: the game gets the forged move and must log the warning and stay in its colony.

**What proves the check was exercised.** The `forge-faction` event of each forged move (the kind, the id and the counter), B's two
readings of `own-faction` in the `check` lines, and the log check's own counts: the verdict's findings and detail name the violation,
and a run that passes read at least two list lines and three refused-move lines (the rig keeps exactly those server lines,
`FactionListCheck.Wanted`).

**Limits.** (a) The `stale` move needs a free id below the counter: only a removed faction leaves a gap (`FactionGenerator` is the only
source of ids), and a fresh `mf` world may have none. The verb reads the world's factions itself (the highest id below the counter that no
faction holds, which is an id the join point list does not hold either) and, with none (no free id), ends that leg `inconclusive`: the `precondition`
event `forge-stale` says `no faction id below the counter N is free`, the other two legs still run and still decide (the log check
expects one refusal fewer, `FactionListCheck.SkippedLegs`), so a failing `npc`, `high` or honest colony still gives `fail`. The row cannot
make a gap deterministically without a product change: no harness verb removes a faction, and a debug action that does would be a new
verb and a world change on both clients, which this round does not do. To exercise the stale leg, take a seed that has lived long enough
to have temporary factions come and go and pass it with `--seed`. (b) The rule is judged on the server
that received the move. B forges for itself; a move of another player needs an admin. (c) The row reads the log lines of the standalone
server only: a hosted game logs none. (d) The refusal lines come through a rate limit of ten a minute (`LimitLog`); three
forgeries are far below it. (e) The list is not persisted: a server restart returns to the old rule until the first join point.

### Held caravans (R-CAR1 to R-CAR5)

v0.1.3 holds a colony's caravans, and its transport pods and shuttles in flight, while all of the colony's home maps are held by the
server's pause (`HeldCaravans`, `HeldCaravanRule`). The hold is whole or not at all: it is active only when the one hook at the world
pawn tick (`WorldPawns.WorldPawnsTick`) was applied (`HeldCaravans.PawnHoldActive`); with the flag false nothing is held. The flag is the hook AND NOT the saved verdict `MultiplayerGameComp.heldPawnTickBypassed`: once the runtime check finds another mod bypassed the pawn tick, the verdict latches for that game (it is saved, a join point carries it, a new game starts clear). Nobody had run
this against the real game. The rows below are the first to. They run on rig A with the solo frame (the admin puts A into its colony
first, `[offline] holdMaps = true`, `mapSpeed = "Owners"`, the quit save of A), on `two-colony-trade` with the facts of that seed
(`facts <run> two-colony-trade`; the rows read `aTile` and `caravan`). `car-hold` and `car-hold-join` need `--debugmode` because `form-instant`
(the control caravan) is a debug button; `car-hold-member` forms no caravan and needs none.

| Key | Takes | Reads |
|---|---|---|
| `held-active` | `-` | `1` when `HeldCaravans.PawnHoldActive` is true, else `0`. A row that passes with the hold inactive proves nothing, so every row checks it first and **fails when it reads 0** |
| `held-objects` | `-` | the count of caravans and pods in flight that the hold stops now (`HeldCaravans.IsHeld`), `none` without a world |
| `held-maps` | `-` | the map ids marked held on this PC (the server's pause), sorted, joined by commas, or `none` |
| `caravan-pos` | `caravanId` | `tile=<n>,next=<n>,left=<cost>`: the tile, the next tile of the path and the movement cost left to it, which falls every tick the caravan walks; `none` without the caravan |
| `caravan-food` | `caravanId` | the food level of each member, four places, joined by `/` |
| `caravan-health` | `caravanId` | `hediffs=<n>,sev=<total>,hp=<total health percent>` over the members. The read of the summary health fills only deterministic caches of the same value the game computes at its next draw (`summaryHealth`, the missing-part ancestors of the hediff set); it draws no random number and changes no state a digest hashes |
| `caravan-rot` | `caravanId` | `n=<items that rot>,rot=<total rot progress>` over what the caravan carries |
| `pods-progress` | `-` | `n=<pods of the player colonies in flight>,pct=<traveled share of the first>`, or `none` |
| `pods-state` | `-` | `leaving=<n>,flying=<n>,ids=<id/id>,fac=<faction/faction>,held=<n>,incoming=<n>`: where the launched transporters are. `leaving` counts the `FlyShipLeaving` things on every map (a launched pod rises on its map for `LeaveMapAfterTicks`, 220 map ticks by default, 37 timers, and only then makes the world object in `FlyShipLeaving.LeaveMap`), `flying` the `TravellingTransporters` of any faction with their ids and factions, `held` the ones the hold stops now, `incoming` the skyfallers that are not leaving (pods that arrived and are landing). `-` is an empty list, `none` without a world. A pure read |
| `caravan-path` | `caravanId` | the walking ticks left on the caravan's path, a whole number: the cost left to the next tile plus `Caravan_PathFollower.CostToMove` of each later node; `0` when it does not move, `none` without the caravan. An estimate (the cost reads the viewed map's weather clock), used as a bound |
| `caravan-rest` | `caravanId` | the ticks the caravan can walk before its night rest, a whole number, from the world's clock (the game's start tick plus the world ticks, not the viewed map's clock); `0` during the rest (22:00 to 6:00 at the tile's longitude, 20,000 ticks a day); `none` without the caravan. A caravan whose pawns need no rest does not rest, so a `0` can be too cautious: the row then ends inconclusive, never red |
| `caravan-rotting` | `caravanId` | the number of items the caravan carries that rot (items, not whether the tile is cold enough for them to rot) |
| `colonists` | `mapId` | the free colonists spawned on the map (`MapPawns.FreeColonistsSpawnedCount`: no prisoners, guests or animals), a whole number, `none` without the map |

All are pure reads, except that `caravan-path` only caches: no command, no send, no random number (`Source/HarnessDriver/HeldReads.cs`). `Caravan_PathFollower.CostToMove` evaluates `caravan.ImmobilizedByMass`, whose cache writes `cachedImmobilizedForTicks` with the viewed map's `TicksGame`; the stamp changes only when mass crosses capacity in the window, which does not happen to a held caravan and is slight for the control. Every text has no space, so a kept
reading (`*>name`) can stand as the expected text of a later read.

**Preconditions and what `inconclusive` means here.** A position that is equal in a window says something only if the caravan would have
moved in it without the hold, and a position that differs after the release says something only if the caravan can walk. The rows read
that with `precondition` (see the verb table: an unmet one ends the run **`inconclusive`, reason `precondition`**, never pass and never
fail, and the `precondition` event line names the precondition and what it read). The preconditions, all at the baseline timer unless
said, with `N` = `CarMoveMinTicks`, 3,000 world ticks, one tile at difficulty 1:

| Name | The read | Why the checks need it |
|---|---|---|
| `b-colonists` | `colonists <bMap> >=2` (at 3,600) | forming the control caravan from B's only colonist would leave its map with none (a prisoner or a guest is no colonist: the first form counted `Human` things) |
| `held-pos-real`, `held-food-real`, `held-health-real`, `held-rot-real` | each baseline key of the held caravan is `!none` | a stale fact or a caravan that merged reads `none` twice, and `none` equals `none`: every held-versus-kept equality would pass |
| `control-pos-real`, `control-food-real` | the same for the control | the same |
| `held-path-left` (a `leg` precondition) | `caravan-path <caravan> >=N` | with no path left the caravan would stand whether or not the hold works, and after the release it could not walk |
| `held-not-resting` (a `leg` precondition) | `caravan-rest <caravan> >=N` | in the night rest the caravan stands: an equal position would be vacuous, and the release window would see no movement |
| `control-path-left`, `control-not-resting` | the same for B's control caravan | the control that proves the world moves must itself be able to walk |
| `control-moved` (a `leg` precondition) | at the end of the window: `caravan-pos <control> !<its baseline>` | observed, not predicted: a control that did not walk makes the equal position of the held caravan mean nothing |
| `rot-items` (a `leg` precondition: the other legs still decide) | `caravan-rotting <caravan> >=1` | the rot leg is empty when the seed's caravan carries nothing that rots; the row then cannot pass. It counts items that rot, not whether they do: cargo on a cold tile (or that never rots) leaves the leg as empty as no cargo does, and the row passes with a weaker rot leg |

What the preconditions rest on, in numbers (the seed's two colonies lie 8.2 tiles apart; a tile costs `DefaultTicksPerMove` 3,300 ticks at
terrain difficulty 1; speed 3 is six world ticks a timer): the held caravan is ordered 30 timers before A's quit step (`CarGotoAt`), so it
walks until the hold is on (B plays, so the hold begins when A's presence is lost, after the quit and the exit of the process; the bound of 2,000 timers after the quit step is an assumption of the first run, not a measurement: it needs only to leave `N` of path and the baseline at 6,600 to fall inside the hold): 12,180 ticks of its 27,060 (8.2 x 3,300), leaving 14,880, more than
`N`. The control is ordered at `CarControlGoAt`, 100 timers (600 ticks) before the baseline. Its walk is short on this seed: rig round 4
(`car-hold` and `car-hold-join` on `two-colony-trade`) read `control-path-left` 2,100 and 2,116 with the order 400 timers (2,400 ticks) before
the baseline, so its whole path is about 4,500 ticks and the first form of the precondition (`>=N`, with N = 3,000) could never hold. The order
now comes 100 timers before, which leaves about 3,900 at the baseline, and the control's own bound is `CarControlMinTicks`, 2,400 (1,500 under
that): it proves the control is walking with path left when the hold is judged. The control proves the world moves (its food, its position, the
clock), not that a far walk is left, which is why its bound stands under `N`; it still walks out of path about 650 timers into the window, and the
reads at the end of the window do not need it to walk further. The window
is 1,200 timers, 7,200 ticks, which is more than `N`. The release window is 3,900 timers, 23,400 ticks: a whole night rest (20,000) and a
walk after it, wherever in the day the release falls. On roads or easy terrain (a path costing under about 0.58 of the difficulty 1 figure)
the held caravan has too little path left, `held-path-left` reads below `N`, and the run ends inconclusive: the seed's caravan path is not
known from the repository, so this is read, not assumed.

**Which preconditions are `leg` and why.** A precondition at run scope may only be a fact about the seed, the rig or the world clock,
read before the row's own action can change it; a reading of what the product did is a check or, at most, a `leg` precondition (an unmet
one decides nothing while another leg fails, and only a run that would pass becomes inconclusive). `held-path-left` (the path of the held
caravan is read inside the hold: a product whose hold drops the path reads 0 there, and the release leg `!$r0` fails on it),
`held-not-resting` (read inside the window) and `control-moved` (a frozen world or a wrongly held control would not move, and the food and
clock checks fail on it) are therefore `leg` preconditions. The ones that stay at run scope are facts of the seed or the clock:
`b-colonists`, the `*-real` readings of the baseline, and `control-path-left` and `control-not-resting` (the control is the colony that
stays: nothing holds it). After an unmet precondition both roles run to the end: nothing stops early, so a seed that cannot carry the row
costs the whole run (10 to 18 minutes) before the verdict says so.

| Row | Command | Expected on today's product | Control |
|---|---|---|---|
| R-CAR1 and R-CAR2 `car-hold` | `run car-hold --seed two-colony-trade --debugmode` (27,600 timers, about 10 to 15 minutes) | `pass`, unproven until a rig run. A sends the seed's caravan home (`caravan-goto $caravan $aTile`) at 4,170 and leaves with the quit save at 4,200. B checks it has a second colonist, forms a control caravan from one (`bind-thing`, `form-open`, `transfer-count`, `form-instant`, `caravan-of`) and sends it toward A's tile at 6,500. At 6,600 B checks `held-active` is 1, `held-maps` is not `none` and `held-objects` is at least 1, the preconditions above hold, and keeps the position, food, health and rot of A's caravan (`*>hp hf hh hr`) and the position and food of the control (`*>cp cf`). At 7,800 the held caravan's four readings equal the kept ones, the control's food differs and `world-ticks` has moved (checks), the control's position differs (`control-moved`, a precondition) and `held-objects` is still at least 1. After A's return A reads, relative to its own return and not to a fixed timer: 600 timers after it plays `held-active 1`, then `held-objects 0` (the lift), a position `*>r0`, and 3,900 timers later a position `!$r0` (the caravan walks again). B reads at the end (300 timers before it) `held-objects 0` and the caravan off its held position. The digests are compared the whole run, including A's rejoin. B's `wait-read held-objects - 0 released` writes the `readmatch` event with the timer the hold ended at. A's second plan ends with `expect-no-error unknown` | a build without the pawn hook (the transpiler's count wrong, or `HeldCaravanRule.Holds` false): `held-active` reads 0 and every role fails the first read. A build that holds the object but not its people: the food, health or rot reading differs (`caravan-food 5000: expected ...`). A build that holds the people but not the object: the position differs. A hold that never lifts: `held-objects` is not 0 on A and B and A's position does not change |
| R-CAR3 `car-hold-join` (plan-away's `away-caravan-join`) | `run car-hold-join --seed two-colony-trade --debugmode` (32,100 timers, 11 to 18 minutes; A stays away 300 s) | `pass`, unproven. As `car-hold` up to the baseline at 6,600. A console join point at 6,800 (during the hold), B `rejoin` at 7,600 (800 timers after it, the rig proves the order: `inconclusive joinpoint-order` otherwise), B takes its own map's speed (never A's), its own view and a clock read a settle after. Then the liveness reads (`world-ticks !$w0` and the control's `caravan-food !$cf`: with the world stood still between the baseline and the reload every equality below would hold on its own), `held-active 1`, `held-maps` not `none`, `held-objects` at least 1, and the four readings of the held caravan equal to the baseline. The release as `car-hold`. This is the row that shows the held set comes from state the join point carries, nothing from a viewer's map, for a client that was in the game when the hold began and reloads in process: a joiner who connects fresh to a held world is not shown | none exists: no build derives the held set from the viewer's map (`Find.CurrentMap`); a build that does would fail the readings after the rejoin (`held-objects: expected >=1, read 0`), which the plan-walk tests model. The row is unproven until a rig run |
| R-CAR4 `car-hold-member` (plan-away's `away-caravan-member`) | `run car-hold-member --seed two-colony-trade` (24,100 timers) | `pass`, unproven. At 6,600 B checks the hold is on and `held-maps` reads A's map (`0`). At 6,900 B joins A's faction (`join-faction`) and views A's map; 300 timers later `held-maps` still reads `0` and `held-objects` is at least 1 (the maps stay held until a player starts one); B presses the speed on A's map (the return speeds); 300 timers after, `held-maps` reads `none` and `held-objects` `0`; a position `*>r0` and 3,900 timers later `!$r0` (the caravan walks). A's own plan after its return reads the flag and `held-objects 0` only: the caravan has arrived by then | none exists: no build holds by "the owner who formed it"; the partial rule is the unit test `HeldCaravanRuleTest`. The row is unproven |
| R-CAR5 `car-pods` (pods in flight) | `run car-pods --seed two-colony-trade` (28,100 timers; no `--debugmode`) | `pass`, new and unproven; `inconclusive precondition` (`pods-in-flight`) when the pods are not in flight when the hold begins (rig round 4: they were still rising on A's map): see "R-CAR5 `car-pods`" below | pods left out of `HeldCaravans.IsHeld`, or no pawn hook (`held-active` reads 0) |

**The wrong product, the read that sees it, and what proves the check ran.** (a) The hook not applied: `held-active` reads 0; the event of
the failed check names it, and the other checks would pass vacuously without it. (b) The object ticks while held: `caravan-pos` differs
over a window in which `held-objects` reads at least 1 on the same PC at both ends. The people tick while held: `caravan-food`,
`caravan-health` or `caravan-rot` differ. A control that does not move would let a frozen world pass the held readings, so the
control caravan of the colony that stays (B) must change its food in the same window, `world-ticks` must have moved, and the control's
position must have changed (`control-moved`). The raw readings are in the `check` lines (`*>` keeps a reading and holds); the
`precondition` lines carry what each precondition read. (c) The hold lifts when A returns (or B starts A's map): `held-objects` reads 0
and the caravan walks again. (d) The pods wait and then land: `car-pods`, below. (e) The digests: the rig compares them every window, through
the hold and A's return (and, in `car-hold-join`, B's reload).

**R-CAR5 `car-pods` (pods in flight when the colony becomes held): new, unproven.** `run car-pods --seed two-colony-trade`
(28,100 timers; no `--debugmode`: it forms no caravan). The first form of this row (`car-pods`, removed and rebuilt here) was written
off as impossible on the claim that the hold begins 1,000 to 2,000 timers after A's `quit-save`, a figure no run backed and the server code
does not support. The code says (`Source/Common/Standalone/JoinPointRequestLimiter.cs`, `OfflinePolicy.cs`):

- When A is the last player, `HandleQuit` calls `OfflinePolicy.BeginLeave` before it answers: the colony is marked leaving and
  `IsColonyHeld` is true at that moment, and its maps get a pause with the reason `leave` (`Reconcile("quit")`, L417 and R30 go out then).
  When another player plays, `HandleQuit` answers `NotNeeded` before `BeginLeave` and the hold starts only when A's presence is lost,
  after the whole quit and the exit of the process: that is the frame of `car-hold`, which is why the pods cannot use it.
- The pause itself is sent by `BeforeAdvance`, in the next tick that carries no other command, or after `PassOverTicks` (300, a
  constant, not a setting) busy ticks. A launch command is an earlier command, so it executes before the pause; the pause follows within a
  few timers when the rig sends nothing else (rig round 4: 9 timers after the launch, 54 map ticks).
- **A launched pod is not in flight yet.** `FlyShipLeaving` (the pod as a thing on the map) is a `Skyfaller`: it rises for
  `LeaveMapAfterTicks`, 220 map ticks by default (37 timers), counted on the MAP's ticks, and only then `FlyShipLeaving.LeaveMap` makes the
  `TravellingTransporters` world object (the game's code, read with a decompiler; the mod patches that method for the faction, `SyncMethods.cs`).
  A map that is paused while the pod rises keeps it as a thing on the map, and `Find.WorldObjects.TravellingTransporters` holds nothing. The
  hold of pods in flight (`HeldCaravans.IsHeld`) is about the world object, so a pod still rising belongs to its paused map and waits
  with it. The first form of this row quit in the pass of the launch, so the pause came 54 map ticks in, inside the 220.
- A flight of the seed's 8.2 tiles lasts `distance / 0.00025` ticks, about 330, which is 55 timers at the 6 world ticks a timer of speed 3
  (`TravellingTransporters.TravelSpeed`; the launch range, 40 tiles in the vanilla defs, which the decompile does not hold, only
  lengthens a flight). Pods that leave when the pause is a few timers away are in flight when the hold begins. The destination is B's tile:
  `launch-pods` needs a map to land on (the arrival action `TransportersArrivalAction_LandInSpecificCell.StillValid` requires the map's
  tile to be the destination, else the pods form a caravan, which is another row), so B's tile, 8.2 tiles away, is the farthest the seed
  allows. The seed's two colonies and the pods are the facts `aFaction bFaction aMap bMap aTile bTile pod2 pod2Item yardX yardZ`
  (`facts <run> two-colony-trade`; the pod rows read them).

The plan (a solo row: A is the last player when it quits): B plays, then leaves first (`quit-save` at 4,200 in the plan's timers), so A is
the last player. A launches `pod2` to B's yard at 5,700 and a watcher (`wait-read pods-progress - !none pods-left`) waits for the flight: the `readmatch`
event (the timer, and `n=<count>,pct=...` as the value) is the event that the pods have left, and the step after it writes the
transporters' state (`expect-read pods-state - *`: ids, factions, `held`) and runs `quit-save`; the pause then comes about 9 timers into
the flight. Then nobody plays and the server clock stands (`ClockStep` advances only with a playing player), so no map ticks. B returns first, 30 s after A's exit,
and reads before it presses any speed: the state of the transporters in the join point world it loaded (`expect-read pods-state - *`, an
event: rising, in flight, or landing), `held-active` is 1, `held-maps` is not `none`, `held-objects` is at least 1, and it keeps the
pods (`pods-progress`, `*>p0`) and the clock (`world-ticks`, `*>w0`). It presses its own map's speed (600 timers later), and 1,200 timers
after that the clock has moved (`world-ticks !$w0`: the world ticks while A's colony is held, so a frozen world cannot pass), `held-objects`
is still at least 1 and `pods-progress` equals `$p0`. A returns 200 s after B plays and lifts the hold (as in `car-hold`: `held-active` 1
then `held-objects` 0 on A); at the end both roles read `pods-progress` `none`, `held-objects` 0 and `thing-cell $pod2Item !gone` (the pods
arrived after the release, on B's yard). The digests are compared the whole run.

- **The precondition, at run scope, a fact of the run's timing: `pods-in-flight`** (`pods-progress - !none`, read on B before it presses a
  speed). Every map is paused then and the world has not ticked since the pause, so the reading is what the pods were when the hold began,
  whatever the hold rule does with them. `none` means the pods were not in flight when the hold began: still rising on the map (the rig round 4 case: the form that quit in
  the pass of the launch), landed, never launched, or lost by the join point. The `pods-state` event of B's first step and of A's step
  before its quit say which, and the row proves nothing. **That makes the run `inconclusive`, reason `precondition`,
  with the reading in the detail, never a pass and never a fail.** The current form quits only when the pods are in flight, so the rising case does not recur. To tell the rest, read the server's pause line (`L425`: `Offline: sent a
  pause for map <id> of faction <f> at tick <t> (leave).`, with `L422` before it when the pause waited) against the timer of A's launch
  (the plan's `PodsLaunchAt`, 5,700, plus the seed's start timer, which is the condition of the `launch-pods` line in A's plan file): the pods
  are in flight when `<t>` is less than about 55 timers after it. If the line shows a late pause (`L422` present: a busy server, `PassOverTicks`
  reached) rerun; if it shows an early one and the pods still read `none`, the launch did not run (look for an error line in A's events).
- **Checks** (they can fail): `held-active` 1, `held-maps` not `none`, `held-objects` at least 1; `world-ticks` moved over the window;
  `pods-progress` equal to its first reading while held (a product that lets the pods fly while their colony is held fails here, and the
  precondition is not what hides it: it is read before the world ticked); the pods arrive after the release (`none`, `held-objects` 0,
  the item not `gone`).
- **Expected on today's product: `pass`, unproven in this form.** Rig round 4 ran the first form once: `inconclusive` (`pods-in-flight`,
  `pods-progress` read `none` on B), see the next bullet. The assumptions the next run settles are that the pause reaches A's map before the
  pods have flown their 55 timers (it came 9 timers after the quit step in round 4, so with the quit at the flight it comes 9 timers into it),
  that landing on B's paused yard after the release is valid (the item stood at 127,142 at the end of round 4, near the yard target 125,143,
  so landing after the release worked), and that the pods are still in `TravellingTransporters` after the quit's join point and B's reload
  (a join point that forgets them reads `pods-in-flight` `none` with `flying=0` and `leaving=0` in `pods-state`, and the row is then
  inconclusive).
- **Rig round 4, the first form: what happened.** A launched at plan timer 44495 and quit in the same pass; the server sent its pause at
  tick 44504 (9 timers, 54 map ticks, later) and the join point ran 44514 to 44566; B loaded it at 44650 and read `pods-progress` `none`,
  `held-objects` 1 (A's caravan, not the pods) and, at the end, `thing-cell` at 127,142. The pods were never in flight: they were still
  `FlyShipLeaving` things on A's paused map (54 of 220 ticks risen), `TravellingTransporters` was empty in the join point, and they rose, flew
  and landed after A's return released the hold. The item's landing proves they were not lost. Nothing is a product defect: the hold stops
  the world object when there is one, and a map's own things wait with the map. The other pod rows on the seed agree on the timing (launch
  to landed about 95 to 110 timers: rising 37, flight 55, landing). What proves it in a run folder is `pods-state` on B's first read:
  `leaving=1,flying=0` for the first form, `flying=1,held=1` for the form that waits for the flight. **`inconclusive` here means the
  hold began after the flight ended or the pods were not in the world B loaded: nothing about the hold was judged.**
- **Control build:** a build without the pawn hook (`PawnHoldActive` false: `held-active` reads 0, the first check fails) or with the
  pods left out of `HeldCaravans.IsHeld` (`pods-progress` differs over the window: it fails on `$p0`).
- **Event lines that prove the check ran:** A's `readmatch` event with `signal=pods-left` (the timer the pods were in flight at) and its
  `check` line of `pods-state` (`flying=1`, the ids and factions), B's `check` line of `pods-state` before its `precondition` event
  `pods-in-flight` with its reading, the `check` lines of the reads above, A's `launch-pods` and `quit-save` step events, and the server's
  `L425` line (and no `L422` line before it). A run in which A never quits (no `readmatch pods-left`) ended on the rig's limit because the pods
  never left the map: look at A's `launch-pods` step and its events for an error.

**Limits, said plainly.**
- The rot leg needs a seed caravan that carries something that rots (`rot-items`, a leg precondition). The control caravan carries no
  perishable and its rot is not read. Health changes only if a member has a hediff that progresses; a healthy crew keeps `hediffs=0` in
  both builds, so that leg catches a hold that leaves members bleeding only when the seed's caravan has an injured or ill member.
- A's return time varies with the rig: the delay is 200 s (`CarReturnDelaySeconds`; 300 s for `car-hold-join`), after which A loads and
  takes the speed that starts its map 600 timers after it plays. The steps of A after its return are relative to it, so a late return no
  longer runs two of them in one pass. The runs are sized for the paces of 30 to 53 timers a second (`CarHoldRunTicks` and its kin; the
  rows' plan tests hold the arithmetic). A rig slower or faster than that reads `held-objects` not 0 at the end: rerun with a longer
  `--ticks` before calling it a finding.
- The night rest hides movement for up to 20,000 ticks. The baseline preconditions use the world's clock to see it before the window;
  the release window is long enough to hold a whole rest. A caravan whose pawns need no rest reads `caravan-rest` 0 only by the clock,
  which makes the run inconclusive and never wrong.
- The desync report's line `Held caravans active|||<flag>` (`SaveableDesyncInfo`) shows the flag of the PC that wrote the report; no row
  reads it, because a report exists only after a desync. `held-active` reads the same flag in a live game.
- R-CAR3 and R-CAR4 were first left out with the sentence that the plan named only five checks; that was wrong: `plan-away.md` ("Rig
  rows", Task A5) defines both, and they are built here against the merged code. They need no product change.

## Colony difficulty rows (v0.1.3)

Nine rows for the feature "each colony has its own storyteller and difficulty" (R-CD1 to R-CD6 of its plan; R-CD7 to R-CD9 are
the rows its final check asked for: the sync flag, the game without colonies and the load-time pin). They are in `Source/Harness/ColonyDifficultyScenarios.cs`; the verbs and read keys are in
`Source/HarnessDriver/ColonyDifficultyVerbs.cs`, their pure rules in `Source/HarnessShared/DifficultyRig.cs`. Nothing of them
has run on a rig yet: every sentence below that says what a row sees is a design, not a result. Unproven until a rig run.

**Seeds.** `cd-change`, `cd-refusals`, `cd-rejoin`, `cd-maps`, `cd-storyteller` and `cd-draft` run on `two-colony-trade`
(async time, multifaction, two colonies, both on Peaceful and Cassandra: `EconSeedRules`) and read the facts `aFaction bFaction
aMap bMap`. `cd-new-colony` runs on `mf` (B, a spectator, makes the second colony live, as `second-colony` does) and
`cd-plain` on `plain` (no colonies). `cd-plain` and `cd-world-pin` (on `two-colony-trade`) send a debug action and need `--debugmode`; every other row needs none.

**A slow rig B starts b late on `two-colony-trade`.** The plans assume b plays about 2,000 timers after the seed's start
(`ColonyDifficultyScenarios.ActAt` 3,600). On rig B (`phaseScale` 5.0, `affinity = 0`, `BelowNormal`) b's catch-up on this
seed takes 270 to 295 s and ends near timer 57,500, past the first step at 42,795, so b ran its whole plan in about 2 s after A's
`set-world-classic-mortars` and `set-classic-mortars` (the cd-world-pin, cd-plain and cd-draft runs of 2026-12-05, and the
cd-change and cd-draft runs of 2026-12-04). The rows then gave a false `inconclusive precondition` or a false `fail check`.
The late-start guard (`inconclusive late-start`, above) now ends such a run `inconclusive late-start`; read b's `playing
timer=` in `events.log` against the plan's first timed step, and rerun the row on a rig where b plays in time (rig A: b played
at 41,082 against 42,795). The other `two-colony-trade` rows (`cd-storyteller`, `cd-maps`, `cd-rejoin`, `cd-refusals`,
`cd-change`, `car-*`) share the risk on rig B.

**How a row decides.** The rig compares the digests and each role's own checks; it does not compare the two roles' check texts
(the operator does). So every reading that must be the same on both roles is checked on each role against a constant that both
share (a def name, a dial the plan sets, a dial a built-in def fixes), and a reading the plan cannot know in advance is kept
with `*>name` and compared with the same role's later reading. A step never waits for a signal (a plan is one sequential cursor:
an `Event` step that sorts before later timer steps would stop them all if its signal never came). The two watchers of the rows
(`cd-new-colony`, `cd-draft`) are pre-bound to a reading no colony or pawn can answer (0), rebind their name to the timer when
they fire, and the end read compares the constant with the name, so a watcher that fired makes the end read fail whatever the
state is by then. `ColonyDifficultyScenariosTest` runs every plan on a model of the product (correct, and once per wrong product
named below) and walks the two watcher rows through the plan cursor: the plans are right on the model, which says nothing about
the game.

### Verbs

| Verb | Takes | What it does |
|---|---|---|
| `difficulty-set` | `factionId difficultyDef [field=value ...]` | Builds the draft as the colony window builds it (`DifficultyCopy.Of` of the colony's live dials under `DraftSync`, which is the product's own build with sync off), sets the named dials on it (the table below; a number is any float, so a row can send one past its range, and a flag is `true` or `false`), and sends the synced `ColonyDifficulty.Apply` with the colony's own storyteller def. In a game with colonies the faction must be this PC's player's own colony (a plan typo cannot pass as the forged row). The `difficultyDef` is any def name (`Peaceful`, `Rough`, `Extreme`, `Custom`); a built-in def is rebuilt from the def by the product, so the dials sent with it are ones the product must drop. It writes `difficulty-send` (`verb`, `faction`, `def`, `storyteller`, `dials`, `sent`: the hash of the sent dials). |
| `forge-difficulty-set` | `factionId difficultyDef [field=value ...]` | The same command for any colony, as a modified client could send it. The sender's own faction is the issuer the server stamps. |
| `storyteller-set` | `factionId StorytellerDef` | `Apply` with the colony's own difficulty def and dials and another storyteller def. |
| `forge-admin-apply` | `factionId difficultyDef` | The admin command `AdminApply` from a player who is not an admin. The command is host only; the rig's server has no admin account, so the server drops it. |
| `forge-difficulty-mode` | `free\|locked` | The host-only `SetColonyDifficultyMode` from a non-admin; the server drops it. |
| `difficulty-draft` | `factionId` | Opens the real colony difficulty window for the colony (its constructor builds the draft with sync off), reads the draft (the window's private `draftValues`, by reflection), and closes the window. The step fails when the draft differs from the colony's live dials (the build ran with sync on, so the copy stayed empty) or when `Multiplayer.dontSync` is set after the build or after the close. A batch client opens and closes the window but never draws it: the draw's own switch (the picker) is a windowed hand check. Writes `difficulty-draft` (`faction`, `equal`, `dontSyncAfterBuild`, `dontSyncAfterClose`). |
| `set-classic-mortars` | none | Makes the game's difficulty the custom one (`new Difficulty` of the def with `isCustom`, which the rows read as `Custom`; a game whose custom def is named otherwise is refused with the name) and sets `classicMortars` on it, on every PC, through the debug action `harnessclassicmortars` (as `allow-violent-quests` does for its dial): the server relays a debug command by its dev mode check and every PC runs it. The 0.1.2 path a host takes for this dial is host only and the rig has no admin. The custom difficulty is part of it because a built-in one is rebuilt from its def at every load. Needs a playing client and the server's debug mode. |
| `set-world-classic-mortars` | none | Gives the world default (the spectator's storyteller) a custom difficulty with `classicMortars` on and pins every colony to it, on every PC, through the debug action `harnessworlddefault`: the state an admin's change of the world default leaves (`AdminApply` of the spectator assigns it and then calls `ColonyDifficulty.PinEveryColony`, which the action calls too). The rig has no admin and `AdminApply` is host only, so this stands in for it; it is not a test of `AdminApply`. The world default must be custom: a built-in difficulty is rebuilt from its def at a load, which loses the value before the load step could copy it. Needs a playing client and the server's debug mode. |

### Read keys

A colony in a subject is a faction id or `$name`, the word `spectator` (the world default's faction) or the word `newest` (the real
colony with the highest faction id on the reading PC, which is the colony `cd-new-colony` makes). A read of a colony that does
not exist is `none` (`-1` for `cooldown-left`), never an exception.

| Key | Subject | Reads |
|---|---|---|
| `storyteller-def` | colony | The colony's storyteller def name. |
| `difficulty-def` | colony | The colony's difficulty def name (`Custom` for a custom difficulty). |
| `dial` | `<colony>:<field>` | One dial by its field name from the table below: a float as the shortest text that reads back (`0.1`, `1`, `2.5`, `-7`), a flag as `true` or `false`, `null` for `overrideAnomalyThreatsFraction` when unset. |
| `dial-line` | colony | Every dial of the table in its order as `name=value` joined by `;`, then `playstyle=` and the Anomaly playstyle def. For the operator's eye. |
| `dial-hash` | colony | The 16 hex digits of the FNV-1a hash of that line: the short text a row keeps with `*>name` and compares after a reload. |
| `comps` | colony | The class names of the storyteller's comps, in order, joined by `,`. |
| `cooldown-left` | colony | The ticks left of the colony's one-day cooldown as this PC counts them; `0` without a record. |
| `last-change` | colony | The world tick of the colony's last accepted change, or `none`. |
| `difficulty-mode` | `-` | The world's mode, `free` or `locked`. |
| `same-difficulty` | `<colony>:<colony>` | `true` when the two colonies' storytellers hold the same `Difficulty` object (the old shared-object bug), `false` otherwise, `none` when one has no storyteller. |
| `difficulty-aliases` | `-` | The number of pairs of faction data (colonies and the spectator) that hold the same `Difficulty` object: 0 on a correct build. |
| `colonies` | `-` | The number of real colonies on this PC. |
| `threat-ratio` | `<mapId>:<mapId>` | The threat points of the first map (`StorytellerUtility.DefaultThreatPointsNow` with the map's owner pushed as the faction, as the spectator for a map no colony owns; `AsyncTimeComp.PreContext` also swaps in the map's own clock and random state, which this key does not, so it reads at the world's time and the row's inequality does not depend on that) as a whole percent of the second map's, or `none`. A read that restores, not a pure one: it pushes the owner (`Map.PushFaction`, which sets the world comp's and the map's faction) and pops it in a `finally`; `DefaultThreatPointsNow` itself writes nothing (its one random draw is the constant range 1 to 1 and returns early; `GlobalPointsMin` uses `Rand.RangeSeeded`, a push and pop of the random state; the wealth cache is not refilled in the interface, `Determinism.cs` `WealthWatcherRecalc`). Only for the eye now: R-CD5 decides on `threat-points`. |
| `dont-sync` | `-` | The real `Multiplayer.dontSync` on this PC. |
| `refusals` | reason | How many colony difficulty refusal warnings this client has logged since it started, under a reason: `any` (every one), `forged` (the issuer check: `Colony difficulty: refused a command from faction N, the owner's faction is M.`), `cooldown`, `range`, `multifaction`, `locked`, `nothing` (the reason of `Colony difficulty: refused a command from faction N: <reason>`; `RefusalLines`). Every PC logs the line when the command is refused, so both roles read the same count. It is a count of the process (a client that restarts counts from 0 again; whether B's `rejoin` restarts the process was not checked, and no row reads it after a rejoin). The driver also writes one `refusal` event per line (`keys`, and the line as text). It proves a command arrived and was refused for the reason named, as a refused command and a lost one leave the same state. |
| `threat-points` | mapId | The threat points of the map under its owner's dials (the same push and pop as `threat-ratio`, and the same restore) as a whole number (`DifficultyRig.WholePoints`; `nomap` for a map this PC does not have). By the game's formula the value is `Clamp(colonist and wealth points x threat scale x adaptation x the days factor, GlobalPointsMin(), 10000)`, where `GlobalPointsMin` is `Rand.RangeSeeded(35, Difficulty.MinThreatPointsCeiling, TicksGame / 2500)`, a value from 35 to the ceiling, which is a curve (35 at day 12 up to the dial `minThreatPointsRangeCeiling`, 70 by default in the class, 45 in the game's `Peaceful` and `Easy` defs, at day 35) and never exceeds that dial. So a row compares it with the ceiling dials, not with absolute numbers. |
| `threat-probe` | mapId | The same as `threat-points` with the storyteller's difficulty swapped, for the one call, for a copy (`DifficultyCopy.Of`) whose threat scale is `DifficultyRig.ProbeThreatScale` (5, the range maximum); the live difficulty is put back in the same `finally`. The points the map would have under its owner's other dials and the largest scale the picker sends: a reading that is the same whether or not the colony's own threat scale landed, so a row uses it as a precondition (a seed fact) and its claims stay able to fail. |

**The dial table** (`DifficultyRig.Dials`; a test checks it against the product's range tables and the decompile transcription).
Floats: `threatScale`, `wastepackInfestationChanceFactor`, `cropYieldFactor`, `mineYieldFactor`, `butcherYieldFactor`,
`fishingYieldFactor`, `researchSpeedFactor`, `questRewardValueFactor`, `raidLootPointsFactor`, `tradePriceFactorLoss`,
`maintenanceCostFactor`, `scariaRotChance`, `enemyDeathOnDownedChanceFactor`, `nomadicMineableResourcesFactor`,
`lowPopConversionBoost`, `overrideAnomalyThreatsFraction`, `anomalyThreatsInactiveFraction`, `anomalyThreatsActiveFraction`,
`studyEfficiencyFactor`, `childAgingRate`, `adultAgingRate`, `colonistMoodOffset`, `foodPoisonChanceFactor`,
`manhunterChanceOnDamageFactor`, `playerPawnInfectionChanceFactor`, `diseaseIntervalFactor`, `enemyReproductionRateFactor`,
`deepDrillInfestationChanceFactor`, `friendlyFireChanceFactor`, `allowInstantKillChance`, `adaptationGrowthRateFactorOverZero`,
`adaptationEffectFactor`, `fixedWealthTimeFactor`; read only: `minThreatPointsRangeCeiling`. Flags: `allowBigThreats`,
`allowViolentQuests`, `allowIntroThreats`, `predatorsHuntHumanlikes`, `allowExtremeWeatherIncidents`, `noBabiesOrChildren`,
`babiesAreHealthy`, `childRaidersAllowed`, `peacefulTemples`, `allowCaveHives`, `unwaveringPrisoners`, `allowTraps`,
`allowTurrets`, `allowMortars`, `classicMortars` (a pinned dial: every colony holds the world default's), `fixedWealthMode`, and
`childShamblersAllowed` (the one dial the game does not save: a reload gives `true`).

### Rows

Run each as `mp-harness run <row> --seed <seed> --build <7 characters>` (`cd-plain` and `cd-world-pin` also `--debugmode`). The expected verdict
of every row is `pass`, with digests equal. A control build is the branch head with the one product edit named, built from a
scratch branch with `build.sh` and run with the same command; it must make the row `fail` with a `check` that names the read.
The edits are written against the product files of this branch's head. A control is never packaged.

| Row | Seed | What it plays | Wrong product it catches, and the read that sees it | Control build | In the events |
|---|---|---|---|---|---|
| R-CD1 `cd-change` | `two-colony-trade` | B holds its map at speed 0 from ActAt - 300 to ActAt + 3,300 (the clocks differ by about 3,000). The seed's state is read first (both colonies Peaceful and Cassandra, no cooldown, free, more than one colony, no shared object, and the world default's classic mortars off as a `precondition`, kept as `$wdMortars`). A applies `Rough`; B applies `Custom` with `threatScale=2.5 cropYieldFactor=0.5 colonistMoodOffset=-7 allowTraps=false childShamblersAllowed=false classicMortars=true`. At ActAt + 1,500 both roles read constants: A is `Rough` with the def's threat 1, mood 0, crop 1, scaria 0.6, traps true; B is `Custom` with 2.5, 0.5, -7, false; B's `childShamblersAllowed` is `true` (the unsaved dial: the command's `false` must not be kept) and both colonies' `classicMortars` equal the world default's reading kept at +100 (the pinned dial: the command's `true` must not be kept; the target of the pin is the world default's value, not the constant `false`); the storytellers and the world default are as the seed had them; no two colonies share an object; each colony has a last-change tick and a cooldown and the spectator none. | A change that lands on the sender's PC only (the PCs disagree: the other role's reads of the colony fail); a pin that is missing (`classicMortars` reads `true`); an unsaved dial taken from the command (`childShamblersAllowed` reads `false`); a change that moves another colony's or the world default's dials (`dial $bFaction:...`, `difficulty-def spectator`, `same-difficulty`). | (a) In `ColonyDifficulty.Apply` run `Assign(...)` only `if (TickPatch.currentExecutingCmdIssuedBySelf)`: the role that did not send reads the old def. (b) Remove the `PinWorldWideDials(normalised, ...)` call of `Apply`: `classicMortars` reads `true`. | `difficulty-send` (`sent` is the hash of what the verb sent), then the `check` lines at +100 and +1,500 on each role; the `chat` events hold the line "changed the difficulty of" once per change on each role (not a check: read it by eye). |
| R-CD2 `cd-refusals` | `two-colony-trade` | After the seed baseline (and `refusals any` 0 on both roles), with the hash of each colony's dials kept: (1) B forges a change for A's colony; (2) A sends `forge-admin-apply` for its own colony and B `forge-difficulty-mode locked`; (3) A applies `Rough` (accepted: the hash and the tick are kept); (4) A applies `Extreme` at once (the cooldown); (5, 6) B applies `Custom threatScale=9` and, 400 timers later, `Custom colonistMoodOffset=-50` to its own colony (past their ranges); (7) B applies `Custom threatScale=2` to its own colony (inside its range). After each, both roles read the colony's def, its dial hash and its last-change tick: unchanged (after (7): changed). The refusals are proved to have arrived: the refusal line of each is a warning on every PC, and both roles read `refusals` as 1 `forged` after (1), then `any` 1 after (2) and (3) (the server drops (2), which sends nothing to a client, and (3), the host-only mode switch), `cooldown` 1 and `any` 2 after (4) with the cooldown ticks above 0, `range` 1 after (5) and 2 after (6), `any` 4. After (2) the mode reads `free`. After (4) the hash and the tick are those of (3). (7) is the proof that the refusals were refusals and not a dead channel: B's own change, in range, is accepted and read on both roles (def `Custom`, `threatScale` 2, a last-change tick, a cooldown above 0, no new refusal), which shows that B's commands arrive, that none of B's refusals spent a cooldown (a spent one would have refused (7)) and that nothing else blocks B; A's colony is as after (3). Timers: A's accepted change at +1,500 starts its one-day cooldown (60,000 world ticks), so (4) at +2,100 is inside it; B has no record until (7) at +3,600. | (1) No issuer check: A's colony becomes `Extreme` (and `refusals forged` reads 0). (2) The admin command or the mode switch not host only: the def or the mode moves. (4) No cooldown: A's second change applies (and `refusals cooldown` reads 0). (5, 6) No range check: B's colony becomes `Custom` (and `refusals range` reads 0). A command that never arrives (a lost send of B's): every state read stays as it should, but the refusal counts read 0 and (7) is not applied, so the row fails; before this round it passed. A product that applies on the sender's PC alone shows as a read that differs between the roles. | (a) Make `issuerIsColony` of `Apply` `real` (drop `SessionIssuer.Allows`). (b) In `ColonyDifficultyRule.Check` drop the `LastChangeTick` branch. (c) In `DifficultyRanges.Check` return `null` first. (d) Drop `.SetHostOnly()` from the `AdminApply` registration in `SyncMethods.cs`. (e) Drop `.SetHostOnly()` from the `SetColonyDifficultyMode` registration. For (d) and (e) the rig server must be started from the control build's client: the host-only set of the server comes from the `ServerInitData` that a client uploads when the server starts (not verified). | One `difficulty-send` per send (seven), one `difficulty-mode-send`, `check` lines at +700, +1,300, +1,900, +2,500, +3,000, +3,400 and +4,200, and the `refusal` event lines on every PC (`keys=any,forged`, `any,cooldown`, `any,range` twice); the server logs nothing for (2). |
| R-CD3 `cd-new-colony` | `mf` | B, a spectator, picks a tile and runs `create-faction`; A (the host colony) applies `Extreme` at +1,500. The seed holds one colony: that is a fact of the seed, so the rig refuses a seed with another count at plan build (`ColonyDifficultyScenarios.Refusal`, exit 3 at the start) and no step reads the count before the end (a read after B's own creation reads 2, a read before it races the creation: the first form of this row read `colonies` 1 at +600 and ended inconclusive on every correct run). A watcher on both roles reads `difficulty-aliases` each frame from timer 600 (name `aliased`, pre-bound to the constant 0 of `job-count NoSuchJob`). At +9,400 both roles cancel it and read: `colonies` is 2 (the creation landed; a creation that did not fails here; the plan-walk model reads `colonies` as 2 only after B's `create-faction` has run, and the row is one of the model's passing rows), `difficulty-aliases` equals `$aliased` (0 unless the watcher fired), `difficulty-def newest` and `dial newest:threatScale` equal the world default's reading kept at +600, `same-difficulty newest:spectator` is `false`; A also reads its own def `Extreme`, its threat differs from the world default's and `same-difficulty newest:$aFaction` is `false`. | The new colony sharing the `Difficulty` object of the spectator or of the colony in context at the creation (the shared-object bug): the watcher fires (the count of sharing pairs is above 0 from the creation until something replaces one object, which A's own change does for A), or `same-difficulty` reads `true`. | Reverse the product hunks of 441b0461 (`FactionWorldData.cs`, `FactionCreator.cs`; `DifficultyCopy` stays): `git show 441b0461 -- Source/Client/Comp/World/FactionWorldData.cs Source/Client/Factions/FactionCreator.cs > c.patch`, then `git apply -R c.patch` on the branch head (checked to apply). | `readmatch` for `difficulty-aliases` (the timer it fired at) on the control and none on a correct build; the `check` of `colonies - 2`; B's `create-faction` events. |
| R-CD4 `cd-rejoin` | `two-colony-trade` | A applies `Custom` with 10 dials changed, B applies `Rough threatScale=4 cropYieldFactor=0.3` (a built-in def with a custom threat sent: the product rebuilds it from the def). At +1,200 both roles read constants (A's ten dials; the unsaved `childShamblersAllowed` is `true` and the pinned `classicMortars` `false`; B's `threatScale` is the def's 1, crop 1) and keep the dial hash of both colonies. A console join point at +1,700 makes every client save and reload; B `rejoin`s at +1,800. At +3,200 both roles read the same constants and the same two hashes. | A live object that a reload does not reproduce: a built-in difficulty that keeps the dials sent with it (B reads 4 live, 1 after: the constant fails at +1,200 and the hash at +3,200), an unsaved dial that a command sets, a table of last changes that is lost. The world-wide dial is not tested here: R-CD4's custom change sends `classicMortars=true` and reads `false` before and after the reload, which proves the pin at the command (`PinWorldWideDials` in `Apply`); a build with no load step reads `false` after the reload too, so only R-CD9 sees the load step. | In `DifficultyNormalizer.Normalize` return a copy of `sent` for a built-in def instead of the rebuild from the def. | Two `dial-line` checks per role and phase, whose texts the operator compares across roles; B's end check is `expect-no-error unknown` (its restart repeats known startup lines). |
| R-CD5 `cd-maps` | `two-colony-trade` | The clocks differ as in R-CD1. At +100: both colonies are on the seed's `Peaceful` (`precondition`), both ceiling dials (`minThreatPointsRangeCeiling`) are kept, and the percent of A's map to B's is read for the eye. A applies `Custom threatScale=5` (the range maximum). At +1,500 both roles read A `Custom` with threat 5 and B `Peaceful` with 0.1, then the points of the two maps by the game's formula, whatever floor each map drew. Preconditions (`precondition`, seed facts that do not depend on what the product did: `threat-probe` is the map's points with the owner's other dials and a scale of 5 whatever the colony's own): A's probe is above both ceiling dials (so a scale of 5 can show above the floor: a small map ends the run `inconclusive` with the reading), B's ceiling dial is 45 (`ceiling-b-is-peaceful-45`: the value the game's `Peaceful` def sets, `Difficulties.xml`; the field's default of 70 is what the first form assumed, and rig round 4 read 45 on the seed with every claim held, so the row ended `inconclusive`) and B's probe is under 2,250 (50 times 45, so B at 0.1 stays under the ceiling: the formula's own bound; the claims read the ceiling the PC holds, `$ceilB`, and not this constant). Claims (`expect-read`): A's points are above both ceiling dials (the scale landed and the points follow it), B's are at or under B's ceiling dial (a Peaceful 0.1 puts them on the floor; a map read under A's dials would be far above it) and below A's. No absolute bound is used: the old `>200` and `<50` failed on a correct product whenever the floors drew badly (A reading 50 to 99 against a B floor of 35 to 70). | A colony's dial that does not land on the Difficulty its map reads (A's points stay at the floor, or B's stand above its ceiling), a change that does not reach the colony on the role that did not send (that role reads A's dial 1 and points at the floor). NOT seen: a map tick that pushes the wrong faction (the key pushes the owner itself, as `PreContext` does, so it reads what it set): see BLOCKED. | The control of R-CD1 (a) (`Assign` only when `currentExecutingCmdIssuedBySelf`): the role that did not send reads A as Peaceful, so its A points stay on the floor and the claim `above both ceiling dials` fails with the preconditions held: `fail`, not `inconclusive`. | `precondition` events (`ok=true` on a correct run: the probe readings are in their text), `check` lines of `threat-points`, and the start reading as the check text of the +100 `threat-ratio` read. |
| R-CD6 `cd-storyteller` | `two-colony-trade` | A runs `storyteller-set` to `Randy`. Both roles keep the comp list of A's and B's storytellers and the hash of A's dials before. At +1,000: A's storyteller is `Randy`, B's `Cassandra`, A's comp list differs from its old one, B's is as before, A's dial hash and difficulty def are as before. A console join point at +1,700, B `rejoin`s at +1,800, and at +3,200 every one of those reads is the same again. | A comp list that was not rebuilt on the live PCs (reads the old list after the change and the new one after the reload); a def change that moves the dials; a change that reaches B's colony. | In `Assign` skip `teller.Notify_DefChanged()`. | `check` lines for `comps` at +100, +1,000 and +3,200 on both roles. |
| R-CD7 `cd-draft` (the sync flag) | `two-colony-trade` | `dont-sync` reads `false` on both roles; A runs `difficulty-draft` for its colony (the window opens, the draft is built and compared with the live dials, the window closes); `dont-sync` reads `false` again. A's pawn (`bind-thing pawn Human $aMap oldest`) is read by a watcher on both roles at +480 (the Goto count above its base, pre-bound as in R-CLAIM4), A orders it with `order-pawn` at +500, both roles cancel the watcher at +1,200 and read that it fired. | The interception's flag left set after the draft build (an ordinary synced order of that client then runs on its PC alone: B's watcher never fires and B's end read fails; A's `dont-sync` reads `true` and the verb step fails first), and a draft built with sync on (empty copy: the step fails with the unequal draft). The claim "the real `Multiplayer.dontSync` is the flag the real interception reads, and it is restored". | In `DraftSync.Run` set the flag and return the build without the restore: `Multiplayer.dontSync = true; return build();`. | `difficulty-draft` (`equal`, `dontSyncAfterBuild`, `dontSyncAfterClose`) on A, `order` on A, and the `readmatch` of B's watcher at about the order's timer. Residual risk of R-CLAIM3 and 4: a natural Goto of the pawn in the window fires the watcher, so look for a `readmatch` timer before A's `order-pawn` step. |
| R-CD8 `cd-plain` (a game without colonies) | `plain`, `--debugmode` | Both roles bind their colony (`bind-colony a`) and read the preconditions with `precondition`: the seed's difficulty is `Rough` (a built-in def), `classicMortars` is `false`, the mode is `free`; a seed that differs ends the run `inconclusive` with the reading. A runs `set-classic-mortars`, a harness debug action (`harnessclassicmortars`, run on every PC inside the command; it is not the game's own Options path) that makes the game's difficulty the custom one and sets classic mortars on it; both roles read `difficulty-def` `Custom` (a switch that did not land fails here) and `classicMortars` `true`, and keep the dial hash. A sends `difficulty-set $aFaction Extreme`, which must refuse in a game without colonies: at +1,400 both roles read `refusals multifaction` and `refusals any` as 1 (the command arrived and was refused for that reason: a lost command reads 0), and the def (`Custom`), the hash, `classicMortars`, the last-change tick (`none`) and the cooldown (0) are unchanged. A console join point at +1,900 and B's `rejoin` at +2,000; at +3,200 `classicMortars` still reads `true`, the hash is the one kept, the def is `Custom`, the storyteller is the one at the start, the mode is `free` and no change is on record. Why a custom difficulty: the game rebuilds a built-in one from its def at every load (`Storyteller.ExposeData` makes `new Difficulty(difficultyDef)`), so on `Rough` the host's classic mortars read the def's `false` after the reload with the product's load step and without it, and the row would fail on a correct product and read the same on its control (the review's C-1); a custom difficulty is saved whole (`Scribe_Deep` `customDifficulty`), so a surviving `true` is the product leaving it alone. | The load step that undoes the host's classic mortars at every join point in a game without colonies (the final check's I-1: the spectator's stale `false` is copied back, the setting reverts on every client): `classicMortars` reads `false` at +3,200. A new command that does something there: the def moves off `Custom` or `refusals multifaction` reads 0. The 0.1.2 host-only path itself (the three field syncs) is not driven: see BLOCKED. | (a) Drop the guard `if (!MultifactionOn()) return;` in BOTH `ColonyDifficulty.PinAfterLoad` and `PinEveryColony` (`PinEveryColony` has the same guard: with only the first dropped nothing changes, and the row stays green on a build that is wrong only in the first): the host's `classicMortars` reads `false` at +3,200. (b) In `ColonyDifficultyChecks.Problem` drop the first `if (!multifaction) return ...NotMultifaction`: the command is no longer refused for that reason, `refusals multifaction` reads 0 (and the def moves to `Extreme` if it applies). | `set-classic-mortars` (the debug action `harnessclassicmortars` is relayed), the `precondition` events (`ok=true` on a correct run: read them to see the row looked), the `check` lines at +800, +1,400 and +3,200, and the `refusal` event line (`keys=any,multifaction`) on both roles at about +1,000. A restarted client counts refusals from 0; no row reads `refusals` after B's `rejoin` (`cd-plain` reads them before it), and whether `rejoin` restarts the process or returns in it was not checked. |
| R-CD9 `cd-world-pin` | `two-colony-trade`, `--debugmode` | The load-time pin of the world-wide dial for a colony on a built-in difficulty (claim 2 of the brief, third part). At +100 `precondition` on both roles: both colonies are on `Peaceful` and read `classicMortars` `false`, and the spectator reads `classicMortars` `false` and a difficulty that is not `Custom` (all the row needs of it: it replaces the spectator's difficulty with the custom one, so what the seed's spectator was is no fact it relies on; the first form asked for `Peaceful`, which the seed's spectator is not known to be, and would have ended inconclusive on a correct product). A runs `set-world-classic-mortars`: the world default becomes a custom difficulty with classic mortars on and both colonies are pinned to it. At +800 both roles read the world default `Custom` with `classicMortars` `true`, and both colonies still on `Peaceful` with `classicMortars` `true` (the live pin). A console join point at +1,700 makes every client save and reload, B `rejoin`s at +1,800: the game rebuilds both colonies from their built-in def (`classicMortars` off), so at +3,200 the same six reads hold only if the load step (`ColonyDifficulty.PinAfterLoad`) pinned them again. | A load step that does not pin the world-wide dial: the colonies read `false` after the reload on both roles (the reads before the join point pass: only the reads after it see this). The case the old R-CD4 text claimed and could not see (R-CD4 sends a command whose pin happens at the command, so a build with no load step reads `false` there too). | In `ColonyDifficulty.PinAfterLoad` remove the call `PinEveryColony(AllStorytellers(world), data.storyteller)` (the guard stays): the six reads at +3,200 fail on both roles for the two colonies. | `set-world-classic-mortars` (the debug action is relayed), the `precondition` events at +100 (`ok=true`), the `check` lines at +800 and +3,200 on both roles. The state is a stand-in for an admin's change (see the verb): the row proves the load step, not `AdminApply`. |

### What the rows do not cover, and what stays a hand check

BLOCKED (needs something a harness-only branch cannot give):

- **The old host-only path is closed** (the three storyteller field syncs and `Difficulty.CopyFrom` arriving as commands change
  nothing in a game with colonies). Hook it needs: an admin session on the rig server (the server drops a host-only command from a
  non-admin before any client sees it, so a row passes on a build without `HostOnlyDialGuard` too), or a product counter of the
  guard's refusals. No hand check a person can do: a player's client has no way to send a storyteller field sync (that takes a
  modified client or a harness build that sends it), so this item waits for the hook; the Options entry in a game with colonies
  opening the colony window is covered by hand check 1.
- **Locked mode refuses a player's change.** Hook it needs: an admin (the mode is switched by a host-only command), or a seed
  hosted with the mode locked: `HostUtil` takes `settings.colonyDifficulty` for a new world, but the seed verb's `Mp.Host` never
  sets it, so a harness-only seed (say `mf-locked`: `SeedCommand`, the seed verb's optional argument, `Mp.Host`) plus an operator's
  `mp-harness seed` run would make one; it is not built here. Its plan would be `difficulty-set` for the own colony, then
  `refusals locked` 1 and the unchanged reads of R-CD2 with `difficulty-mode - locked`. Hand check: on a hosted game the admin
  locks the mode, a player changes their colony in the window: the button is greyed with the lock text and a forged change is
  refused. The rule itself is covered by `ColonyDifficultyRuleTest`.
- **An admin's change itself** (`AdminApply` of a colony and of the world default). It is host only and the rig's server has no admin, so no row sends it. R-CD9 covers what it leaves behind (the world default's value reaching every colony through a join point and a rejoin) by setting that state with `set-world-classic-mortars`; the command's own checks (no issuer check, no mode check, no cooldown, the cooldown record left alone, the announcement) stay a hand check on a hosted game: as the admin set classic mortars on the world default in the Factions window, check the reinforced-barrel recipe ingredients on both PCs, take a join point, rejoin B and check them again. The hook it needs on the rig: an admin session on the rig server.
- **A map's own tick follows its owner's dials** (the final check's per-map claim; plan R-CD5's raids). `threat-points` pushes the owner's faction itself (not the map's clock and random state, which
  `AsyncTimeComp.PreContext` also swaps in), so a map tick that pushed the wrong faction reads the same: it needs the points an incident
  computed inside the map's own tick. The hook: `IncidentDiagnostics.Record` already sees `parms.points` and the context faction of
  every incident, but `IncidentTally` keeps neither (a row holds the def, the target kind, the relation and the context's name), so
  a pure read cannot get them. The smallest product change is a `points` field and a `context faction` field on the tally row
  that a read key `incident-points <mapId>:<IncidentDef>` returns, with `queue-incident` (a debug verb that exists) firing a forced
  raid on A's map at a threat scale of 5. Hand check on a hosted game: with dev mode, queue a raid on a Peaceful colony's map and on an
  Extreme colony's map (Dev: Do incident), read the points in the letters: the Extreme colony's are far higher, whoever opened the debug menu.

Hand checks (a windowed client, a person):

1. The picker's draw: in the colony window click another built-in difficulty; the draft's dials change and no command is logged
   (`DraftSync` in the draw). `difficulty-draft` covers the constructor's build only.
2. The "Reset..." menu of the custom section (final check M-1), the window and the Factions window at 1280x720, a refused change
   that tells its sender (the message), the chat line "changed the difficulty of" once per PC.
3. An admin's change of any colony and of the world default: accepted, no cooldown spent, announced.
4. A mod's picker that edits the live storyteller is reverted by the field watch in a game with colonies; a mod storyteller with
   unsaved comp state after a def change.
5. The temporary maps and caravans follow the world default (a visitor on a hard colony's map faces that colony's dials).
6. Each BLOCKED item above carries its own hand check (Locked mode, an admin's change itself, a map tick's own faction push); the old
   host-only path has none a person can do and waits for its hook.
7. A plain game (`cd-plain` reaches Custom through a harness debug action that every PC runs inside the command, so it sees the state a
   host's 0.1.2 field syncs leave but not the guard `HostOnlyDialGuard.Refuses`, which is false in a game without colonies): as the host
   of a game without colonies open Options, change the difficulty to Custom and tick classic mortars; both PCs show it, and it survives a
   save and a reload.

Assumptions that a first run settles, in the order they could break a row on a correct product: the two debug actions (`harnessclassicmortars`, `harnessworlddefault`) are relayed by the server in debug mode and run on both PCs (a game with no world default makes the second log an error, which ends the run `inconclusive` as an unknown error); the window opens and closes on a
batch client (`Dialog_FormCaravan` does, so it should), and the window's private field is still `draftValues`
(`difficulty-draft` says so when it is not); the spectator and both colonies of `two-colony-trade` read the seed's Peaceful
and Cassandra at the start (R-CD1 and R-CD2 read the world default by keeping it, not by a constant); the new colony of
`cd-new-colony` has landed by timer 9,400 (a creation that is later fails `colonies - 2` with its text; raise the ticks); the
threat points of A's map stand above the ceiling dials once its threat scale is 5 (they do for a colony of a few colonists: a small map ends R-CD5
`inconclusive` with the reading, which is a precondition and not a fail).

## Quest generation context (v0.1.3 quests for the owning colony)

The plan of this stream (`plan-quest-owner.md`) rests on one reading of the code that no run had confirmed: in the world tick the
repeater runs every colony's own storyteller turn, so a quest the storyteller comps make is made with that colony as
`Faction.OfPlayer`, never with the spectator. Row R-QCTX1 observes it on the unchanged head. It needs only the recorder below, so
it is built before the product tasks. The verb `quest-subquest`, the debug action `harnessspectatorsubquest` and the rows R-QCTX2 and
R-QCTX3 came with Tasks C2 and C3 (below). Every row of this section is unproven until a rig run.

### The recorder and its read keys

A recorder in `Source/HarnessDriver/QuestContextVerbs.cs` (the reads are in `QuestContextReads.cs`, the `Mp` partial that holds every
mod type) puts a Harmony postfix on `QuestGen.Generate` and a prefix, with a finalizer, on `Storyteller.StorytellerTick`. The postfix notes, for
each quest, the faction in force (`Faction.OfPlayer`: a colony, the spectator, or none) and the kind of generation. The storyteller
patch only counts the depth of `StorytellerTick` (the repeater calls it once for the world tick and once for each colony). The
recorder is installed only on a PC whose plan reads one of the keys below (`HarnessBoot`), it reads state and draws no random number,
sends nothing and is not saved. It is in the driver and nowhere else: a test checks that no file of the client, the common library or
the server names it. The numbers count from the start of the process (a PC that reloads or restarts counts from zero again).

The kind of generation is one of `story-world` (inside a storyteller turn of the world tick), `story-map` (inside a storyteller turn of
a map's tick), `world` (the world tick, outside a storyteller turn: a quest part, a game component), `map` (a map's tick, outside a
storyteller turn: an item, a hack, a quest part on a site map) and `cmd` (neither tick: a command, a debug action, a load). Every
quest made in a world or map tick also writes one `quest-gen` event (`root`, `quest`, `faction`, `mode`, `spectator`, `tick`), so
the run folder names each root and the faction it was made for.

| Key | Subject | Reads |
|---|---|---|
| `quest-gen-faction` | quest root | The faction id that was in force when the newest quest of the root was generated on this PC (a colony id, the spectator's id, or `none` for no faction or no such quest). |
| `quest-gen-mode` | quest root | The kind of generation of that quest (see above), or `none`. |
| `quest-gen-spectator` | `-` | How many quests this PC generated in a world or map tick with the spectator in force. |
| `quest-gen-story` | `-` | How many quests this PC generated in a storyteller turn of the world tick (`story-world`), whoever was in force. |
| `quest-gen-story-spectator` | `-` | How many of those were made with the spectator in force. The plan's premise says 0. |

`quest-gen-spectator` is the plan's own key and is kept raw, not checked against 0: a sub-quest of a relic hunt or of an Archonexus
quest (route E), a quest made by an item on a site map (route I) and the monolith's quests (route J) are generated under the spectator
today, by the plan's own table, and are not the premise failing. `quest-gen-story-spectator` is the number the premise is about.

### R-QCTX1 (observation, Step 0 of the plan)

| Row | Command | Expected on the unchanged head | Control |
|---|---|---|---|
| R-QCTX1 `dlc-qctx1` (observation) | `run dlc-qctx1 --debugmode` (own seed `dlc-day6`, own length 160,000 timers, the default speed 3; `--mode Log` as for the other v0.1.3 observations; `--speed 4` of the `dlc-day6` seed recipe above is refused by `run`, which takes 1 to 3) | `pass`; `inconclusive` when no storyteller turn of the world tick made a quest | none: it observes the existing behaviour and can fail the day the premise is false |

Both roles play to the end. At timer 159,600 each role runs, in this order:

1. `precondition quest-gen-story - >=1 storyteller-made-a-quest`: at least one quest was generated in a storyteller turn of the world
   tick on this PC. A run in which none was looked at nothing.
2. `expect-read quest-gen-story-spectator - 0`: none of them was made with the spectator in force.
3. `expect-read quest-gen-spectator - *`: the raw count of every world and map tick generation under the spectator, kept in the check
   line for the operator and compared between the roles.

The digests of the two roles are compared as for every row.

| Verdict | What it means | What the lead does |
|---|---|---|
| `pass` | The precondition held on both roles and no quest of a storyteller turn was made under the spectator: the plan's premise holds (every colony's storyteller makes its own quests with that colony in force). | Go on to Task C2. Read the `quest-gen` events for any root with `spectator=true`: they are the routes E, I and J of the plan and show which of them a natural run reaches. |
| `fail`, reason `check`, text `quest-gen-story-spectator -: expected 0, read N` | A quest was generated in a storyteller turn of the world tick with the spectator in force: **the premise is false**. | Stop. Report that the plan's facts are wrong and the audit's larger fix (pick the colony before the storyteller runs) is back. The `quest-gen` events with `mode=story-world` and `spectator=true` name the roots. |
| `inconclusive`, reason `precondition`, text `storyteller-made-a-quest: quest-gen-story -: expected >=1, read 0` | No natural quest came from a storyteller turn of the world tick in the run, or the recorder was not installed (look for a `hookerror` event, `quest-gen recorder install: ...`). The run proves nothing. | Run again with more `--ticks`, or on another build of the seed. The Deserter row of Stage 2 (R-ROY-INTRO) gives a guaranteed sample later. An unmet precondition outranks a failed check, so a run with no sample is never a `fail`. |
| `desync` or `error` | As for any row. | As the rig reference says. |

There is no control build: the row observes the existing behaviour and can fail on the day the premise is false, which is its job.
What it cannot show: the Anomaly monolith and gravship quests (route J) stay on the spectator by design, a world with Royalty only
reaches the Royalty quests, and a hand check has to confirm the Quests tab of each colony.

### R-QCTX2 (a sub-quest made in the spectator's context belongs to the parent's colony)

| Row | Command | Expected on the fix | Control |
|---|---|---|---|
| R-QCTX2 `dlc-qctx2` | `run dlc-qctx2 --seed dlc-two-colony --debugmode` (8,000 timers; the default speed 3; `--mode Log` optional) | `pass`: both roles read the owner of the child and the faction in force at its generation as A's id, the generation mode `cmd`, and the digests are equal | a build whose `QuestGenContext.EnterParent` returns `new ParentScope(previous, false)` first, or the tree before Task C2 with these harness files (the by-name lookup then skips the missing method): `quest-gen-faction TradeRequest` reads the spectator's id on both roles and the row **fails**. Before calling an `inconclusive` control red, read the log for `harnessspectatorsubquest ... found false` and `quest-generate-skip`: a child that the spectator context refuses ends the run `inconclusive`, not red. `quest-owner` may still read A, because a child that names a map of A's is stamped by that map; the faction read is the one that is red. B's colony never reads as the owner: the owner read is `$aFaction`, so a child that went to B fails it. **The expected verdict of this control is the red read plus these errors, not `fail check` alone** (rig round 7, build `6df9f69`, unproven until the next control run): both roles read `quest-gen-faction TradeRequest` as the spectator's id (17 there) and `quest-owner` as `none`, and four quest nodes of the child's generation throw a NullReferenceException on A (`QuestNode_GetNearbySettlement`, `QuestNode_TradeRequest_RandomOfferDuration`, `QuestNode_TradeRequest_GetRequestedThing`, `QuestNode_GetMapWealth`: with `EnterParent` doing nothing there is no parent scope for them to read), so `expect-no-error unknown` adds them and the verdict is `inconclusive error-unknown` (exit 2, `10 checks failed`) with the failed reads inside the reason. The harness has no list of expected errors for a control run (`known-errors.txt` is for errors of a correct build, and listing these four there would hide them on the branch head too), so read the control by its check lines: red is `quest-gen-faction` expected 16 read 17 on both roles; a control with no read of 17 or with `found false` or `quest-generate-skip` in the logs did not exercise the spectator context. |

Steps (Start is the seed's start timer, the times are of play): at +3,600 both roles run `quest-subquest PollutionDump TradeRequest` (stores the roots, sends nothing; storing needs no parent, and the debug action runs on every PC, so every PC must hold the roots before A sends), then A runs `quest-generate PollutionDump 500points` (the root of the hand-off rows, which the sweep showed `allowed`: an open offer that A owns). At +3,900 both roles hold the leg precondition `parent-made` (`quests PollutionDump >=1`). At +4,100 A runs `quest-subquest PollutionDump TradeRequest send`. At +4,900 both roles hold the leg precondition `child-made` (`quests TradeRequest >=1`) and read `quest-owner TradeRequest` = `$aFaction`, `quest-gen-faction TradeRequest` = `$aFaction` and `quest-gen-mode TradeRequest` = `cmd`; the same three reads again at +6,100.

| Verdict | Meaning |
|---|---|
| `pass` | The child was generated for A and owned by A on both PCs. |
| `fail` (checks) | A read differs: the faction in force at the generation was not A (the context did not push the parent's colony), or the owner is not A. |
| `inconclusive`, reason `precondition` | `parent-made`: the debug generator made no PollutionDump (the verb of `quest-generate` writes a `quest-generate-skip` event). `child-made`: the child was refused (`TradeRequest` needs a trading faction, a tree that marks it `[not now]` is the other cause) or the action logged its error (`harnessspectatorsubquest: ... found false`). `parent-owned`: A holds no open parent quest of its own. The row proves nothing. |
| `desync` or `error` | As for any row. |

Unverified until a run: that `TradeRequest` generates with a `points` slate alone in this seed (it did in the sweeps, through the debug node, which sets the
same slate), and that a second run on a seed that already holds a `TradeRequest` still reads the newest one (the reads take the newest open quest of the root).
What it does not show: that the part patches call the scope, that `QuestGenContext.Enter` pushes and layer 3 (the map owner) works (the wiring tests of Task C2 pin them; the row tests the parent scope only, because A already holds the context when the generate patches run) and a relic hunt's own sub-quests (a hand check).

### R-QCTX3 (the world tick after Tasks C2 and C3, with a mid-run join)

C3 changes the simulation of every colony's storyteller turn (the quest check cache is reset before each turn), so this row looks at a long run.

| Row | Command | Expected | Control |
|---|---|---|---|
| R-QCTX3 `dlc-qctx3` | `run dlc-qctx3 --debugmode` (own seed `dlc-day6`, 160,000 timers, planned 2 minutes more for the join point and the rejoin; `--mode Log` optional) | `pass`: no quest of a storyteller turn was made under the spectator before the join point, after the rejoin and at the end; the storyteller made a quest on both roles; the digests of the whole run are equal | none for the digests (a divergence is what it looks for). The spectator reads fail on a tree that has the premise false, as R-QCTX1 does. **B's rejoin waits for the join point (changed after rig round 7, unproven until a rig run):** the first form put `rejoin` on a timer 100 timers after the console join point. In round 7 the rig sent the join point 145 timers late (its loop saw the clock then) and a join point takes 15 to 27 s to build, so B rejoined before it was done, was served the old base save, replayed about 90,000 ticks without a beat and the 60 s hang rule ended the run (`error hang`). Now the plan asks the rig for the join point order (`JoinPointBeforeRejoin`, as the viewer rows) and B's `rejoin` step is on the rig's `joinpoint-done` signal, which the rig raises once the server logged `Join point completed` for the join point it sent (`JoinOrderCheck.Done`, rig line `join point done signal at clock ...`). The step is the one event step of the row besides the end: the plan is one sequential cursor, so a join point that never completes holds B at the step and the run ends `inconclusive slow` (or `error hang` or `paused`), never as a pass. `DlcRowsScenariosTest` names this one exception; `QuestSubquestRowsTest` proves the order (the before read, the rejoin on the signal, the after read). |

Steps: both roles run as in R-QCTX1 (the seed's frame). At +79,000 both read `quest-gen-story-spectator -` = 0. A console join point at +80,000 makes every client
save and reload, B runs `rejoin` once the rig signals that the join point completed (and sets its speed again). At +84,000 and 400 timers before the end both read it again; at the end each role holds
the run-scope precondition `storyteller-made-a-quest` (`quest-gen-story - >=1`). The raw counts are not compared; the end checks read only 0 and at least 1. The error
check at the end leaves out the known join point errors (`expect-no-error unknown`). Verdicts: `pass`; `fail` (a spectator read is not 0: the premise is
false, as in R-QCTX1); `desync` when the digests differ (a PC simulated a quest check differently); `inconclusive` with reason `precondition` when no storyteller turn made a quest in the
run (the row only proves something when a storyteller quest was made; run again with more `--ticks`, the join point is at +80,000); `error` as usual.

### R-ROY-INTRO (Royalty's opening quests are offered once to every colony, on that colony's own days)

Stage 2 of the quest owner plan replaces the vanilla opening quest comp for the World target of a multifaction game: each colony is offered
the hunted noble (`GiveQuest_Intro_Wimp`, day 8, three colonists, no colonist with a title) and the deserter (`GiveQuest_Intro_Deserter`, day 26,
not on an extreme biome; the extreme-biome skip applies to both quests) once, at the first storyteller interval at or after its own home map's day. The record is `once-fired`; a quest of the
script that the colony already owns counts as fired (the old save's backfill).

| Row | Command | Expected on the fix | Control |
|---|---|---|---|
| R-ROY-INTRO `dlc-roy-intro` | `run dlc-roy-intro --seed dlc-two-colony --debugmode` (`dlc-two-colony`, Royalty loaded, 21,700 timers; `--mode Log` optional) after the seed check below | `pass`: A is offered the noble at day 8.5 and B (two colonists) is not; B is offered its own after its third colonist, A still has one; no deserter at day 25.5; A has the deserter at its day 26.5, made for A, and B none; then B has its own; at the end one of each; both PCs read the same and the digests are equal; unproven until a rig run | the tree with Task O3 reverted (the vanilla comp): a jump of the map clock never meets the exact interval, so no noble and no deserter is offered and the row **fails** at the first noble read (+6,500); a second control is O3 with the record shared (a world-level `Has`): B's noble never arrives and the row fails at +9,300 |

Seed check (do it before the first run; the row cannot check the seed's pawns before it starts): `dlc-two-colony` must have Royalty loaded, A with
at least three free colonists and B with exactly two. The row reads these as run-scope preconditions at +3,600 (`once-fired` of the deserter `0`,
`free-colonists` A `>=3`, B `2`, `home-extreme` of both colonies `0`, `empire-hostile` of both colonies `0`, `empire-favor` `1`, `title-holders` of both colonies `0`), so a seed that differs ends the run `inconclusive`, never a pass; a seed with B at three or more cannot run this
row (the colonist count is part of the row) and needs a derived seed.
**`dlc-two-colony` cannot run this row: B has three free colonists (round 9: `b-has-two` unmet, `inconclusive precondition`). A derived seed `dlc-two-colony-b2` is not made by a script: the other derived seeds (`derive-ri2-seed.ps1`, `derive-clock-gap-seed.ps1`) change one number in the save, and removing a pawn is not that (the pawn, its thing id, its relations, its apparel and the colony's records all name it), and the harness has no verb that removes a colonist from the plan, so no tool of the repository derives it without a product change. Make it by hand once: start the pair on `dlc-two-colony` with the windowed rig and dev mode on, as B destroy one of B's three colonists with the dev gizmo (Destroy, which is a synced debug action and leaves no corpse), check that `free-colonists` reads 2 for B (and still 3 or more for A), take a console join point, export it with `export-seed --saved <server Saved dir> --out <zip> --colonies 16:0,18:1`, and store it as `seeds\dlc-two-colony-b2` (the same hand steps as the `dlc-two-colony-qcd-old` seed of R-QCD3). Then run the row with `--seed dlc-two-colony-b2`. The row's plan does not name the seed (`SeedOf` takes the one it is run on), so no code change is needed once the seed exists; until then the row cannot pass.** The two quest roots `Intro_Wimp` and `Intro_Deserter` are the quest scripts of the two
incident defs and are not read from the game here: a game that names them otherwise makes the `expect-quest` reads count 0 and the row fail, so confirm them
against the game's Royalty defs at the seed check. The seed's maps are about 5.2 days old (313,546 and 314,863 ticks), so the row's first jump is forward.

Steps (Start is the seed's start timer, the times are of play): +3,600 the seed check and the noble reads at 0. +3,800 both roles store day 8.5 (`set-map-ticks 510000`),
+3,900 both colonies send it, +4,200 each holds the leg precondition `clocks-wimp` (A's `home-age` at least 510,000), +6,500 reads: `Intro_Wimp` A 1 and B 0, `once-fired` A 1 and B 0.
+6,700 B runs `add-colonist`; +7,100 the leg precondition `b-got-third`; +9,300 B has 1 and A still 1. +9,500 to +9,600 day 25.5 is stored and sent by both; +11,000: `Intro_Deserter` 0
anywhere and `once-fired` 0. +11,200 day 26.5 is stored; A sends at +11,300; +13,900 A has 1 and B 0, the quest was generated for A (`quest-gen-faction` A, `quest-gen-mode` `story-world`);
B sends at +14,100; +16,700 each has 1, the newest generation was for B and `quest-gen-story-spectator` reads 0 (the guaranteed sample for R-QCTX1's question: a quest made in a world tick
storyteller turn under a colony, never the spectator). +19,900 still one of each. The clock jump writes `mapTicks` of the home map directly; it is the one way to reach day 26 without
1,500,000 ticks, and stamps made before it read old (the row reads only quests and the record).

| Verdict | Meaning |
|---|---|
| `pass` | Each colony was offered each quest once, on its own days, on both PCs. |
| `fail` (checks) | A count or a record read differs: a colony was offered a quest early, twice or never, or the second colony's quest was used up by the first. |
| `inconclusive`, reason `precondition` | The seed check (`royalty-active`, `a-has-three`, `b-has-two`, `a-biome-not-extreme`, `b-biome-not-extreme`, `empire-not-hostile-to-a`, `empire-not-hostile-to-b`, `empire-gives-favor`, `a-no-title`, `b-no-title`) or a leg precondition (`clocks-*`, `clock-a`, `clock-b`, `b-got-third`, `home-map`) did not hold: the row proves nothing. |
| `desync` or `error` | As for any row. |

R-ROY-LATE (a colony founded after day 26, and the old save's backfill) has no rig row: the rule's table covers both as unit tests and the hand check is to load a 0.1.2 world past day 26
and read that a colony without the quest is offered it once at its next storyteller interval and a colony that already has it is not.

### R-DBGT1 and R-DBGT2 (a synced "Do incident" fires at the command's target, not at the target of the PC that runs it)

Vanilla's private `DebugActionsIncidents.GetTarget` reads the executing PC's view, so a PC that was in the world view or had no
map (a joiner, since every map command leaves such a PC in the planet view) fired a map incident at the world and did nothing
(`Incident target is null or not allowed.`), where the sender's PC fired it at the map. `DebugIncidentTargetPatch` answers from the
command instead. The reading that found it is `investigation-mono3-desync.md` of the v0.1.3 notes (R-MONO3 rig B, timer 55105).

| Row | Command | Expected on the fix | Control |
|---|---|---|---|
| R-DBGT1 `dlc-debug-target` | `run dlc-debug-target --seed dlc-two-colony --debugmode` (6,000 timers; `--mode Log` optional) | `pass`: both roles read one trader on A's map 600 timers after A's command, and the digests are equal | the build before this fix (the tree at `02c0af17`) with these harness files: B reads 0 traders (its `Do incident` fired at the world), the check fails and the digests differ from A's command timer on (map 0's things, ids and random state; level 1 `letters` one lower on B). **Unproven: not run on a rig.** |
| R-DBGT2 `dlc-debug-target-world` | `run dlc-debug-target-world --seed dlc-two-colony --debugmode` (6,000 timers) | as R-DBGT1 | as R-DBGT1: B is in the world view over its own map, the view that fired the incident at the world there. **Unproven: not run on a rig.** |

Steps (times of play): the seed's frame (both roles dev mode, A views its map 0, B joins and views its own map). At +3,000 B runs
`world-view nomap` (R-DBGT1: the joiner's view, no current map) or `world-view on` (R-DBGT2). At +3,600 A runs
`devaction doincident TraderCaravanArrival` (a map incident that sends a letter and spawns a trade caravan). At +4,200 both roles
read `traders $aMap` = 1. Verdicts: `pass`; `fail` (the read, on the role whose command did not fire at the map); `desync` when the
digests differ. B's `world-view` steps send the usual view commands and may queue a world travel join point.

The sweep behind the fix (debug actions that read the view inside the command, 1.6.4871; the mod syncs them all through
`DebugSync.HandleCmd`):

- Fixed with the same rule: `DebugActionsIncidents.GetTarget`, which every "Do incident", "Do incident x10" and
  "Do incident w/ points" action calls inside the command (it is the only `WorldRendererUtility.WorldSelected` read inside a debug
  action's body; the raid actions use `Find.CurrentMap`, which is the command's map).
- Map commands, not fixed because nothing to fix: the ~120 reads of `Find.CurrentMap` in the debug action classes are the command's map
  (`AsyncTimeComp.ExecuteCmd` sets the map index); `UI.MouseCell` is the sender's cell (`MouseCellPatch`); `Find.Selector` is the one
  thing the command carries; `GenWorld.MouseTile` is the sender's tile (`MouseTilePatch`); the world selection is the one object the
  command carries. The camera reads (`Find.CameraDriver`: `SetRootPosAndSize` in the map regeneration actions, the camera config
  action, the sound at the camera position) move or read the local camera only and change no simulated state.
- UI only, never run inside a command: `DebugActionNode.VisibleNow` and `ActiveNow`, `DebugActionAttribute.IsAllowedInCurrentGameState`
  (the node graph is built whole inside the command), `Dialog_DebugOptionLister.DebugToolMap`, the labels of the incident nodes.
- Global commands that read the sender's view (sent from the world view; `AllowedGameStates.Playing` or no state): `Add Game
  Condition` chooses the map or the world from `Find.CurrentMap` on each PC, which no global command sets, so a PC that views a
  map and a PC that views none diverged (`End game condition...` needs a current map off the world view, so it is always sent as
  a map command); `Remove Game Condition`, `Transfer`, `Change map`, `Do next gen step`, `Regenerate current map` (and stepped),
  `Generate map with caves`, `Generate pocket map` and `Force reform in current map` read `Find.CurrentMap` the same way (the
  list is checked against `DebugActionsMapManagement.cs` of 1.6.4871: every `Playing` action there that reads `Find.CurrentMap`
  or `Current.Game.CurrentMap`; `Run map generator` and `Generate map` only set it). **Closed for a sender that has a current
  map** (`DebugCommandScopePolicy`, wired in `MpDebugAction.Action`): these actions go out as a map command with the sender's
  current map even from the world view, so `ExecuteCmd` sets the map index on every PC and the sender's own result equals
  vanilla's (the command rebuilds the node graph whole and applies none of the node's visibility or state filters; `WorldRenderModePatch`
  and `MapSwitchPatch` are not touched). **A sender with no current map** (a spectator or a joiner) is refused for every one of
  these actions but `Add Game Condition`: nothing is sent and the player reads "Open a map first: this action works on the map
  you are viewing." (`DebugCommandScopePolicy` returns `Refuse`; a global command would have run `Regenerate current map`,
  `Transfer` and the others on the map each receiver views, which destroys or regenerates another player's map). **Closed for `Add Game Condition` from a sender with no
  map as well:** it stays a global command (the world on every PC), and `DebugSync.HandleCmd` pins the map index to -1 by
  field around the node's `Enter` for every global Tree command whose path `DebugCommandScopePolicy.ReadsCurrentMap` lists, then
  puts the index, `wantedMode` and `WorldRenderModePatch.LastRenderMode` back in the `finally` (for Add Game Condition: no
  `MapSwitchPatch` report, no false Planet transition or `WorldTravel` autosave request). With `Find.CurrentMap` null
  the action takes its `else`
  branch (decompile of 1.6.4871: `Find.World.GameConditionManager.RegisterCondition`), so every PC adds the condition to the
  world whatever it views. The other nine can reach a global command only by a harness direct send (`Mp.SendDebugTree`, the
  scopes that call `SendCmd`): on a null map `Remove Game Condition`, `Transfer`, `Regenerate Current Map` (and Stepped)
  throw a `NullReferenceException` on their first read, `Do Next Gen Step` and `Generate Pocket Map` read it as null
  (`DebugDoNextGenStep` ignores its map, a pocket map takes a null source), `Force Reform` returns, and `Change Map` opens
  a lister: the same on every PC, caught and logged as any command exception. `Generate Map With Caves` skips its
  `Parent.Destroy` and generates a map from the command's own Rand on every PC. It and `Generate Pocket Map` set
  `CurrentMap` inside the window, so every PC clears its selection and moves its camera, and a PC that views a map (or none)
  sends a viewer move to the new map that it does not view; `Change Map`'s lister option is a later global Lister command
  that is not pinned and moves every PC's view. All of these are synced and the same on every PC (no desync), but they leave
  viewer-count and UI traces, so a row should not send them global.
- The mod's own actions (`SpawnCaravans`, `Set faction (rect)`, the shuttle and mesh actions) read only the mouse cell and tile, the
  map and the selection that the command carries.

### R-DBGT3 `dlc-debug-global` (a debug action that reads the sender's current map runs on the sender's map from the world view)

| Row | Command | Expected on the fix | Control |
|---|---|---|---|
| R-DBGT3 `dlc-debug-global` | `run dlc-debug-global --seed dlc-two-colony --debugmode` (6,000 timers; `--mode Log` optional) | `pass`: both roles read the Aurora condition on A's map (`map-condition $aMap:Aurora` 1) and none on B's (`map-condition $bMap:Aurora` 0) 600 timers after A's click, and the digests are equal | the **hybrid control**: the product tree before the fix with this row's harness files (see the control build below): A's click is a global command, so B adds the condition to the map it views (its own): B reads `$aMap` 0 and `$bMap` 1, the checks fail and the digests differ from the command's timer on. **Unproven: not run on a rig.** |

**The control build of R-DBGT3.** `ca25f75b` is the last commit before the product fix (`bdbeab5b`) but it has no row `dlc-debug-global` (the row is `362a08ec`, which comes after the fix on the branch), and `c9c2db6` is the merge that contains the fix, so a run on either is not the control (round 9 ran `c9c2db6` and read `pass`). The control is the pre-fix product tree plus the row's harness commit, built like any commit by `tools/harness/build.sh` and run with `--build`. The row commit touches only harness files, tests and docs, so it applies to the old tree without a conflict (checked: the result builds with 0 errors). In a clone of the repository (never the working tree of a branch you keep):

```text
git worktree add --detach ../ctl-dbgt3 ca25f75b
(cd ../ctl-dbgt3 && git cherry-pick 362a08ec)         # the row on the pre-fix product tree; note the new full sha (git -C ../ctl-dbgt3 rev-parse HEAD)
# then, from the MAIN checkout (its git-ignored tools/harness/local.conf holds the root and clone settings; the old tree has none):
wsl -e bash tools/harness/build.sh <full sha of the new commit> --repo /mnt/d/<path of ctl-dbgt3 as a WSL path>
run dlc-debug-global --seed dlc-two-colony --debugmode --build <short sha>
```

`--repo` is passed to `git -C` inside WSL, so it is a WSL path (`/mnt/d/...`), not `D:\...`; never run the old tree's own `build.sh`. Expected on the control: `fail`, reason `check` (or a digest `desync`): B reads `map-condition $aMap:Aurora` 0 and `$bMap:Aurora` 1 (the world-view click was applied to B's own map). `tools/test/control-build-test.sh` is about something else (the `HarnessControl` MSBuild switch of the other controls, which the packaging scripts refuse); this control needs no switch, only the older product tree. The second run, on the fix head, must read `pass`.

Steps (times of play): the seed's frame (A views map 0, B joins and views its own map). At +3,000 A runs `world-view on` (the world
view over its own map, which keeps its current map). At +3,600 A runs `devaction addgamecondition... Aurora permanent ui`, the click of the
debug window on the node (`DebugActionNode.Enter`), so the click goes through the same `Enter` and the same `MpDebugAction` wrapper as a player's click (the other
devaction scopes send the command themselves). At +4,200 both roles read `map-condition` on both maps. Verdicts: `pass`; `fail` (a
read, on B in the control); `desync` when the digests differ. A sender with no current map stays a global command and has no row here
(`world-condition` covers its result). The duration is the vanilla child `Permanent`: rig round 8 (D4) used the 1 hour child (2,500 map ticks), which had ended before the read (600 timers at 6 map ticks a timer is 3,600 ticks), so both roles read `$aMap` 0; a timed child would have to exceed (read minus click) x 15 ticks, the Ultrafast rate (`DebugGlobalRowTest`).

### R-QCD (the rare quest cooldowns are a colony's own)

Stage 3 of the quest owner plan gives the quests that wait out a cooldown (`QuestScriptDef.minRefireDays`: the two Sanguophage quests, the orbital
fugitive, the survey site, the gravship wreckage) and the Anomaly distress signal a stamp per colony in the colony stamp table (`quest:<script>` and
`incident:<incident>`, a world clock tick, written where a quest enters the quest manager and where the world's storyteller fires the incident), and the
Ideology epic quest gate a per colony view of the quest manager. The rows use `SanguophageShip` (Biotech, 200 days, `rootMinPoints` 300; the rows
generate it at 500 points, a child of the debug node: its children are 35, 70, 100, 150, 200, 350, 500, 700, 1000 ... points, so `600points` skipped the root in rig round 9; `QuestGenerateArgs.DebugPointsChildren` pins the list) and `RelicHunt` (Ideology). A script that the debug generator refuses on the seed ends the run `inconclusive` through the **run** precondition `root-made` (look for a `quest-generate-skip` event): a unmade quest is the rig's, so the checks that rest on it must not decide (as a `leg` precondition they gave `fail check` in round 9, though the unmet precondition should read `inconclusive`). The same holds for `weight-baseline`, `b-root-made`, `relic-made` and `old-quest-present`.

| Row | Command | Expected on the fix | Control |
|---|---|---|---|
| R-QCD1 `dlc-qcd1` | `run dlc-qcd1 --seed dlc-two-colony --debugmode` (Biotech loaded) | `pass`: before A generates, both roles read B's `quest-weight` as `positive` (run precondition `weight-baseline`: `SanguophageShip` has no earliest day and needs 300 points, the row asks for 500, so a `zero` there means another term of the weight is off on the seed and the run is `inconclusive`, not a false fail); after A's generation both roles read A's owner, A's `quest-cooldown` above 0 (kept as `aLeft`), B's `0`, A's `quest-weight` `zero` and B's `positive`; after B generates its own quest both read B's cooldown above 0, A's cooldown unchanged (`~$aLeft/1`) and both weights `zero`; the digests are equal | the tree with T3 reverted: B's weight reads `zero` after A's generation (the quest manager holds A's quest), so the row fails at the first B weight read. This control also carries the premise of the plan that the shared gate blocked B before the change (there is no row of its own for it: a row that reads `zero` for B cannot build on the head before Stage 3 and fails on the shipped head). The tree with T2 reverted: A's cooldown reads `0` and A's weight `positive` |
| R-QCD2 `dlc-qcd2` (join point) | `run dlc-qcd2 --seed dlc-two-colony --debugmode` (two minutes more than R-QCD1 for the join point and the rejoin) | `pass`: R-QCD1, then a console join point and B's rejoin from it (B's step waits for the rig's `joinpoint-done` signal, as `dlc-qctx3`), then both roles read the cooldowns and weights again: both colonies above 0, A's cooldown within one day of the kept reading, both weights `zero`; digests equal | not forceable by order alone: a smoke test of the saved rows, like R-QH4 |
| R-QCD3 `dlc-qcd3` (old world) | `run dlc-qcd3 --seed dlc-two-colony-qcd-old --debugmode` | `pass`: the seed is a world **saved by a 0.1.2 release build** with a `SanguophageShip` quest generated shortly before the save (`old-quest-present`); after the load both colonies hold the same stamp (`colony-stamp` not `none`, B equal to A) and `quest-weight` reads `zero` for both | the tree without step 4 of the old world repair: both colonies read `none` and `quest-weight` reads `positive` for both (the table is empty, so no colony is held back). **`dlc-qcd3` also accepts the seed `two-colony-012q`, the recipe of the row `upgrade-012` ("The upgrade row") with its optional hand step for the quest. The seed `dlc-two-colony-qcd-old` does not exist yet. The lead makes it from a build before Stage 3 (the integration head without it): load `dlc-two-colony`, A debug-generates a `SanguophageShip` quest (`quest-generate SanguophageShip 500points`), save, and store the save as `dlc-two-colony-qcd-old`. Until it exists this row cannot run and the unit tests of the repair step and the hand check carry the rule.** Unproven until a rig run |
| R-QCD4 `dlc-qcd4` (epic) | `run dlc-qcd4 --seed dlc-two-colony --debugmode` (Ideology loaded) | `pass`: A generates a `RelicHunt` quest; both roles read `epic-open` 1 for A and 0 for B | the tree without the epic gate's helper (a one line change makes `OpenEpicQuests` return the manager's list): `epic-open` reads 1 for both. **The rig cannot fire the comp** (it needs 30 days of settlement and a 40 day cycle), so this row proves the colony view, not the patch; the transpiler is proved by the wiring and stub IL tests of the epic gate, and `epic-gate-last` if a long run ever fires the comp |

Steps (times of play): the seed's frame; both roles read B's baseline weight at +3,500 (R-QCD1, R-QCD2); A generates at +3,600 (R-QCD1, R-QCD2, R-QCD4); both roles read at +4,000; B generates at +4,500 and both read at
+5,100 (R-QCD1, R-QCD2); the console join point of R-QCD2 is at +5,500 and the reads after B's rejoin are 4,000 timers later. R-QCD3 and R-QCD4 read once at +4,000.

| Verdict | Meaning |
|---|---|
| `pass` | Each colony's rare quest cooldown was its own on both PCs. |
| `fail` (checks) | A cooldown or a weight read differs from the table: B was held back by A's quest, or A's own quest left no cooldown. |
| `inconclusive`, reason `precondition` | `weight-baseline` (B's weight is not positive before anything was generated), `root-made`, `b-root-made`, `relic-made` (the debug generator made no quest of the script: Biotech or Ideology not loaded, or the script cannot run), or `old-quest-present` (the old seed holds no quest of the script). An unmet precondition outranks a failed check. |
| `desync` or `error` | As for any row. |

### The upgrade row (v0.1.3, `upgrade-012`)

The client side of the upgrade from 0.1.2 never ran in a game before this row. The server side was proven on copies of the real worlds
(`upgrade-rehearsal.md` of the ledger); this row loads a world that **a 0.1.2 build saved** on this build, with two PCs. It reads what the load
did to the colonies, takes a console join point and a gated rejoin, and reads again; the digests of the run cover the desync of the upgraded world.

**The seed `two-colony-012` is made unattended, by a 0.1.2 build and one tool step.** Its base is `two-colony-trade`, the seed that 0.1.2's own `qh-joinpoint` runs on (`GameStateScenarios.SeedOf` returns it
for every row of that class but `qh-refusals` and the quest sweeps; `Scenarios.Refusal` refuses `qh-joinpoint` on any other seed: the first recipe of this row named `dlc-two-colony` and was refused). The seed has
the same modset as `dlc-two-colony` (Royalty, Ideology, Biotech, Anomaly and Odyssey are loaded), Cassandra on Peaceful, classic mortars off, and the colonies `16:0,18:1`; its facts hold the four the row reads
(`aFaction`, `bFaction`, `aMap`, `bMap`). The build is `8ddd431` (the release candidate of 0.1.2,
equal to `lr-v0.1.2` b6e35b2d but for the changelog; its folder is in `builds\`). Its own harness (`git show lr-v0.1.2:docs/harness.md`) has the verbs
`devaction`, `quest-generate`, `psychic-ritual`, `allow-violent-quests`, the option `hosted --save-seed`, `export-seed`, and the rows `qh-joinpoint` and
`dlc-ano6`, but **no scenario that acts on a two colony seed and takes a console join point after it, and no verb that gives a colony another
storyteller or dial**. So the world is saved by `qh-joinpoint` (a 0.1.2 world, a console join point, a rejoin) and the difference between the colonies is
written by `derive-upgrade-seed`. Recipe (nothing runs on the rig meanwhile; `status` shows no slot held; no human is needed):

1. `mp-harness prepare-build 8ddd431`, then `mp-harness status`: it must print `build: 8ddd43162549a666bce44150bd2eac63db8ac0f3 0.1.2+8ddd431`. The tool's marker check proves "not saved by this tree's 0.1.3 line", not "saved by 0.1.2": it cannot tell a 0.1.2 save from a save of a build
   between 0.1.2 and the commit that added `colonyClockRules`. This line is the proof of the build.
2. `mp-harness run qh-joinpoint --seed two-colony-trade --debugmode --build 8ddd431` (both instances batch; 0.1.2's `--debugmode` is accepted because
   `qh-joinpoint` needs it). Its plan makes A generate a `PollutionDump` offer and hand it to B: that stays in the world and is harmless.
3. `mp-harness export-seed --saved <run folder>\server\Saved --out <scratch>\two-colony-012-raw.zip --colonies 16:0,18:1`. It prints
   `exported tick T, maps 0,1, N world and M map commands`. (Keep the run only when its verdict is `pass` or names no desync.)
4. `mp-harness derive-upgrade-seed --in <scratch>\two-colony-012-raw.zip --out <scratch>\two-colony-012.zip` (a tool of this tree, run with this tree's
   `mp-harness`, whatever game build is installed). It prints `derived <zip>: colony A Cassandra/Peaceful -> Cassandra/Custom, faction 18 Cassandra/Peaceful -> Randy/Rough, N command file(s) dropped`, and it refuses (exit 3, no file)
   a save whose shape it does not know. It does three things. It drops the command files (what 0.1.2's clients sent after the last join point: this build's sync table has
   moved since, audit U1 in the ledger's `audit-upgrade-path.md`, and the harness stamps a seed as this build's, so the server would replay them through the wrong handlers; the
   clients then replay the time up to the stop tick without the players' orders, as they do for every upgraded world). It edits colony B's storyteller and colony A's difficulty (below).
5. Make `seeds\two-colony-012\` with three files: `seed.zip` (the derived zip), `facts.txt` (a copy of `seeds\two-colony-trade\facts.txt`: the same colonies, maps and
   factions) and `seed.txt` (a copy of `seeds\two-colony-trade\seed.txt` with `name=two-colony-012`, `build=8ddd43162549a666bce44150bd2eac63db8ac0f3`,
   `modVersion=0.1.2+8ddd431`, `from=two-colony-trade`, `colonies=16:0,18:1`, and `derived=qh-joinpoint on 8ddd431, derive-upgrade-seed A Cassandra/Custom, faction 18 Randy/Rough`).
6. `mp-harness prepare-build <the build under test>` again, and copy the seed folder to rig B's `seeds\`.
7. Run the row: `mp-harness run upgrade-012 --seed two-colony-012 --debugmode`; with the optional seed below also `mp-harness run dlc-qcd3 --seed two-colony-012q --debugmode`.

The seed reader that `Scenarios.Refusal` uses (`SeedInfo.World`) looks into a world save of at most 96 MB (decompressed). A bigger one reads as unknown, and then the row's refusal lets the seed through: a seed whose
world is that large and was not derived fails the row's checks in the game (a false red, never a false pass) instead of being refused before the start. `derive-upgrade-seed` itself has no such limit.

**Optional hand step, the seed `two-colony-012q` for `dlc-qcd3`.** The row `upgrade-012` reads no quest. For the stamps of an old quest (R-QCD3) run the same recipe on `two-colony-trade` (Biotech is loaded, so
`SanguophageShip` exists) with
`--mixed --speed 1` in step 2 and, in A's window before the console join point (about 5,300 timers after the seed's start; B joins about 2,000 timers in), open the Debug actions menu,
"Generate quest...", `SanguophageShip`, `500 points` (the same action as `quest-generate SanguophageShip 500points`); name the seed `two-colony-012q`. `dlc-qcd3` accepts that seed
(`run dlc-qcd3 --seed two-colony-012q --debugmode`) and `dlc-two-colony-qcd-old`; its reads (stamps, weights) need only the four base facts that `two-colony-trade` holds.

**What the edit is.** Each colony's storyteller is a node of its own world data, saved by `FactionWorldData.ExposeData` (`lr-v0.1.2` `Source/Client/Comp/World/FactionWorldData.cs:33`,
`Scribe_Deep.Look(ref storyteller, "storyteller")`; a new colony takes the creating colony's storyteller, `:76`; the game's own storyteller, which is A's, is `savegame/game/storyteller`).
**0.1.2 can produce what the tool writes.** The host's storyteller window syncs the whole of a colony's storyteller state: `SyncStorytellerDef`, `SyncStorytellerDifficultyDef` and `SyncStorytellerDifficulty` (the `difficulty`
object itself, `ExposeValue`), all host only, watched in `StorytellerUI.DrawStorytellerSelectionInterface` (`lr-v0.1.2` `Source/Client/Syncing/Game/SyncFields.cs:214-216`, `:252-257`). A host can so pick the Custom difficulty
with its own dial values and set the storyteller of the colony it acts for (the faction's own `Find.Storyteller` in that context). The 0.1.2 harness has no verb for it, so the tool stands in.
The game's `Storyteller.ExposeData` (RimWorld 1.6.4871, decompiled with `ilspycmd` from `Assembly-CSharp.dll`, `RimWorld.Storyteller`) writes `def`, `difficulty` (the difficulty def's name), the incident queue and ticks, and then
either `customDifficulty` (`Scribe_Deep`, a whole `Difficulty`, only for the Custom def) or, for a built-in difficulty, the Anomaly values (`SetupNonCustomDifficultyAnomalySettings`):
`anomalyThreatsInactiveFraction`, `anomalyThreatsActiveFraction`, (`overrideAnomalyThreatsFraction` when set), `studyEfficiencyFactor`, `anomalyPlaystyleDef`, always written, even at the default value. The
`customDifficulty` node holds the `Scribe_Values.Look` calls of `Difficulty.ExposeData` in order, a value equal to the call's default left out, then `anomalyPlaystyleDef` (the list is `UpgradeSeed.SavedFields`; a test compares it with
`Source/Tests/Helper/DifficultyDecompile.cs`, and the decompile of 1.6.4871 (`Difficulty.ExposeData`, 50 value calls and the playstyle def) was compared with both). **No seed or run save under the harness folder holds a `customDifficulty` node** (all 2,481 world saves
of its seeds and run zips were scanned), so the template is the decompiled code and the unit tests, not a real save.
The tool writes: colony B `def` `Randy`, `difficulty` `Rough`, and the node `<studyEfficiencyFactor>1</studyEfficiencyFactor>` (a real Rough save writes the node, with 1: all 185 Rough nodes of the seeds do, the 34 Peaceful ones write 2; the node is set,
not removed). Colony A (the game's own storyteller): `difficulty` `Custom`, the four Anomaly nodes removed and a `customDifficulty` node written at their place. **The node is what the 0.1.2 UI leaves for a host who picked Custom:**
choosing the Custom def in the storyteller window runs `difficultyValues.CopyFrom(DifficultyDefOf.Rough)` (`RimWorld.StorytellerUI.DrawStorytellerSelectionInterface`, the radio button of the Custom def, in `Assembly-CSharp.dll` 1.6.4871, decompiled with `ilspycmd`), so the dials a host leaves alone are Rough's. Rough's values come from
the def data, `Data\Core\Defs\Misc\DifficultyDefs\Difficulties.xml` of 1.6.4871 (def `Rough`: threat scale 1, adaptation effect factor 0.9, nomadic mineable resources factor 0.5, scaria rot chance 0.6, mood 0, the rest the `DifficultyDef` defaults, no study factor so 1); `Source/Tests/Helper/DifficultyDecompile.cs` holds the same values and a test compares them. On top of them five dials of its own
(threat scale 0.4, crop yield 2, mood offset 7, research speed 1.5, trade price loss 0.25, none the value of a built-in def, all in the picker's ranges). The Anomaly fractions and playstyle are A's saved ones (0.08, 0.3, Standard), the study factor is 1 (A's Peaceful save had 2, which a host cannot reach on a Custom difficulty: the Anomaly settings dialog opens only at game start), and **classic mortars are on** (the call's
default is true, so the node is absent) while the world default (the spectator's storyteller) has them off. It writes only when both nodes are `Cassandra`/`Peaceful` with study factor 2, there is one `factionData`, A has no `overrideAnomalyThreatsFraction`, the world has no
`colonyClockRules`, and the world's `currentFactionId` is the first colony of the zip (0.1.2 saves the current faction's data as the game's own objects, so `savegame/game/storyteller` is that colony's; any other id is refused with its text). The edit **stands in for a host's change on 0.1.2**. Values read after the load: A `Cassandra` on `Custom` with the five dials, study factor 1, scaria rot chance 0.6, adaptation effect factor 0.9 and nomadic mineable resources factor 0.5 (a rebuild from the Custom def would read 0, 1, 1 and 1 for the last four); B `Randy` on `Rough` (1, 0, 1); the world default `Cassandra`/`Peaceful`. The test oracle of the node is a literal written by hand from Rough's def and the five dials, not from the tool's table.
The pin: A's saved mortars are on and the world default is off, so a tree with `ColonyDifficulty.PinAfterLoad` (`MultiplayerWorldComp.cs:80`, the one call) reads A's classic mortars **false** after the load, a tree without it reads true: the row's literal
`false` read at +100 fails there (the **control** below). **Of the mortar reads only the first read, at +100 after the load, can fail a tree without `PinAfterLoad`:** the reads after A's change and after the join point also pass through `ColonyDifficulty.Apply`, which pins by itself, and Rough has classic mortars off, so they are repeated checks of the pin's result, not the control. (`$wdMortars` equals the literal `false` whenever the precondition holds, so it adds nothing to it.) Nor can the 0.1.2 harness start the psychic ritual, mech boss summon, metalhorror and mechanitor complex waits with a join point after, and no read key of this tree reads their stamps (`colony-stamp` and `quest-cooldown` read the quest and incident rows only).
`dlc-qcd3` on `two-colony-012q` is refused when the seed's world holds `colonyClockRules`, as `upgrade-012` is; `dlc-two-colony-qcd-old` is a hand made seed and is not read.
What stays a guess until a rig run: that the game loads the written `customDifficulty` node without an error (no real node was available to compare), and that the pin turns A's mortars off (the unit tests carry the rule).

| Row | Command | Expected on the fix | Control |
|---|---|---|---|
| `upgrade-012` | `run upgrade-012 --seed two-colony-012 --debugmode` (11,300 timers, 8 planned minutes: the length of `dlc-qcd2`) | `pass`. At +100 both roles read, as run preconditions, the world default's `Peaceful`, `Cassandra` and classic mortars off; as checks colony A on `Cassandra`/`Custom` with the five dials the seed saved (threat scale 0.4, crop yield 2, mood offset 7, research speed 1.5, trade price loss 0.25) on top of Rough's values (study factor 1, scaria rot chance 0.6, adaptation effect factor 0.9, nomadic mineable resources factor 0.5), colony B on `Rough`/`Randy` with its three (each colony keeps its own: none is reset to the world default and none rebuilt from a def), classic mortars of both **false**, the world default's value and `$wdMortars` (A's saved Custom difficulty has them on, so this is the pin), no last change and no cooldown, the mode `free`. A applies `Rough` at +300: at +700 A reads `Rough`, a last change and a cooldown, `refusals cooldown` and `refusals any` are 0 (it applied at once), B is unchanged, mortars still false. A console join point at +1,900, B's rejoin once the rig saw it complete, and at +5,900 the same on both roles. The server log holds a `Join point faction list` line (`FactionListExpect(0, 0)`: it says a join point upload carried the list that `Saved/factions.bin` is written from; the file is not looked at, and B's first join also makes such a line, so this does not tell the console join point from it). | Control: (1) a tree that resets every colony to the world default at a load: B reads `Cassandra`/`Peaceful`, the checks fail. (2) A tree that counts a colony without a record as on cooldown: `cooldown-left` above 0 at +100 and the change is refused: `fail check`. (3) A seed saved by this tree's 0.1.3 line, or any seed whose world holds the marker `colonyClockRules` (a save of this tree's 0.1.3 line writes it every time, a 0.1.2 save never; it does not tell 0.1.2 from a build between 0.1.2 and the commit that added it, step 1 does): the plan is refused before a game starts (`Scenarios.Refusal`, read from the seed's world save by `SeedInfo`); a seed that `derive-upgrade-seed` did not edit (A not on `Cassandra/Custom` or B still on `Cassandra/Peaceful`) is refused too, and a world default that is not Peaceful and Cassandra with mortars off ends `inconclusive precondition`. (4) A client that sends no faction list in a join point: the server logs no list line and the end check fails. (5) A tree without `ColonyDifficulty.PinAfterLoad` (delete the one call, `MultiplayerWorldComp.cs:80`): A's classic mortars read `true` at +100, the literal `false` and the capture of the world default both fail there (only that read; the later ones pass through `Apply`). **Not covered:** the DLC waits (see above). Unproven until a rig run. |

`dlc-qcd3` stays the quest stamp row: it runs on `dlc-two-colony-qcd-old` or on the hand made `two-colony-012q`, not on `two-colony-012` (which holds no old quest, so its precondition `old-quest-present` would end it inconclusive).

### Which rows can only be inconclusive when a route was not hit

R-QCTX1 and R-QCTX3 (no storyteller turn made a quest in the run), R-QCTX2 (`parent-made`, `child-made`, `parent-owned`), R-ROY-INTRO (the seed check and the clock legs), R-QCD1 to R-QCD4 (`weight-baseline`, `root-made`, `b-root-made`, `relic-made`, `old-quest-present`). None of them can
turn an unmet route into a pass or a fail. R-HOLD2, R-HOLD3, R-QH1, R-QUEST1 and the quest sweeps are the regression rows for the unchanged map choice, stamps,
hand-off and owner record: run them on the branch head as well.

## Colony sitter rows (v0.1.3, R-SIT1 to R-SIT6)

The colony sitter lets a friend run an absent player's colony for a limited time (`/sitter <name> [hours]`, `/sitter take`,
`/sitter back`). The rows below are new and unproven until a rig run. They run on rig A on `two-colony-trade` (async time,
multifaction, two colonies), in the solo frame of the held caravan rows with the server's `factions = "Owned"` and
`holdMaps = true`, which the sitter needs (`SitterTexts.NeedsHold`). The admin adds `HarnessA` and `HarnessB` to their colonies at the
start (`faction add`, the rig's console). A grants B at 4,900 (`/sitter HarnessB 2`) and leaves with a quit save at 5,100; B stays
and takes the colony 2,400 timers after A's quit step, when A's exit and the server's pause have happened. The scenarios are in
`Source/Harness/SitterScenarios.cs`, the rules that need no game in `Source/HarnessShared/SitterRows.cs`, the driver side in
`Source/HarnessDriver/SitterVerbs.cs`. No row needs `--debugmode`.

### The verb and the read keys

| Verb | What it does |
|---|---|
| `sitter-try banish <pawnId>` | Sends the synced `PawnBanishUtility.Banish`, past the button and its confirmation. The pawn id may be a `$name` |
| `sitter-try abandon <mapId>` | Sends the synced `SettlementAbandonUtility.Abandon` (private in the game, found by name) for the map's parent |
| `sitter-try enter <caravanId> <mapId>` | The caravan's Enter order at the map's settlement (`Mp.EnterCaravan`): it reaches `Caravan_PathFollower.StartPath` with the enter arrival action, where a sitter's refusal stands. It finishes at once; the existing `caravan-enter` waits for the caravan to be gone and so cannot be used on a refused order |
| `sitter-try settle <caravanId> [force]` | Sends the synced `SettleInEmptyTileUtility.Settle` for the caravan, where it stands. Vanilla's body crashes the game on a tile that has a settlement or a map (the button is disabled there; the synced command refuses it, `SettleGuard`), so for the player who runs the caravan's colony (no sitter, the caravan's faction is the player's own) a tile that is not valid or has a map ends the step with the run-scope precondition `settle-tile` (text: the game's reason) and sends nothing: the run ends `inconclusive`, never a crash. The optional `force` skips that test and sends the settle from any tile: the rig uses it once, from B's settlement tile, to show that the product's guard refuses it (the caravan stays, no map is made, one `guard` line on each client). A sitter's or a stranger's settle is always sent, whatever the tile, because the sitter guard or the owner check refuses it before the body and the row counts that refusal |
| `bind-settle-tile <name> <caravanId> [rock [teleport]]` | Binds `$name` to the valid empty settlement tile that the caravan reaches soonest by the game's own arrival estimate (`CaravanArrivalTimeEstimator`: terrain and night rest), among the ten nearest within 6 tiles, ties by the lowest id (none is a step error). With the optional third word `rock` only a tile with plain rock counts, and the search reaches 14 tiles instead of 6 (such tiles are rarer): hilliness SmallHills or more (`HillinessForElevationGen`) and not Impassable, not a water biome, and none of the tile's mutators sets the hilliness for ore generation or is `MineralRich`, so the ore of a settled map (scattered on natural rock with the storyteller's `nomadicMineableResourcesFactor`) is the ordinary one. The choice reads only the world grid and the caravan's tile and draws no random number, so it is the same on both roles; no such tile within reach is a step error (`no valid empty tile with plain rock within 14 tiles`). The ranking, the `settle-walk` precondition and the event are those of the plain form; the event also carries `filter` (`rock` or `none`) and `tile-kind` (biome/hilliness/mutators). Any other third word is refused when the plan is parsed (`bind-settle-tile: the filter must be rock`). A fourth word `teleport` (only after `rock`) says the plan will send the caravan with `caravan-teleport` instead of walking it: the verb then writes no `settle-walk` precondition, whatever the estimate (rig run X1: the nearest tiles were 42,339 and 54,163 ticks away). The event's `filter` then reads `rock,teleport`. The event `settle-tile` also carries `eta`; when `eta` is longer than the 30,000 timers R-SIT3 gives the walk (rig round 10: the estimate was 23,092 ticks against the earlier 20,000, so a healthy run ended `inconclusive`, though the walk took about 70 s of play; 30,000 is that estimate and a quarter) the verb writes the run-scope precondition `settle-walk` and the row ends `inconclusive`. The tile has no settlement on it or next to it, so it is at least 2 tiles from every settlement. `select-tile` measures from map 0, not from the caravan. Writes the event `settle-tile` (`name`, `tile`, `from`, `eta`). Follow it with `caravan-goto` and `wait-caravan` |
| `caravan-teleport <caravanId>` | The caravan's own debug command "DEV: Teleport to destination" (the synced, debug-only lambda of `Caravan.GetGizmos`: its tile becomes the destination of its path and it stops there), clicked as the gizmo is. The caravan must be on its way (`caravan-goto` first; no destination is a step error) and this PC must show dev gizmos, which needs dev mode and god mode (`god-mode on` before and `god-mode off` after; without it the step errors with that reason). The server needs its debug mode. Finishes at once; `wait-caravan` sees the arrival. The caravan id may be a `$name` |

`sitter-try` finishes at once and writes the event `sitter-try` (`kind`, `args`). A refused command changes nothing, so nothing is
waited for; the row reads what happened. The kinds past the buttons are the commands a modified client could send.

| Key | Takes | Reads |
|---|---|---|
| `sitters` | `-` | the saved sitter table of this PC as `player:faction` pairs sorted by player id and joined by commas, or `none` |
| `sitting` | `-` | the faction id of the colony this PC's player sits in the saved table, or `none` |
| `pawn-alive` | `pawnId` | `1` while the pawn exists, is not dead and still belongs to a player colony (its faction or its host faction is a player's); `0` for a pawn that was banished, killed or is no colony's; `none` when no map, world pawn or caravan holds it |
| `sitter-guards` | `-` | `ok` when `SitterGuard.MissingGuards` is empty, else the missing guards joined by commas |
| `sitter-refusals` | `any`, `banish`, `abandon`, `enter`, `settle`, `owner` or `guard` | how many refusal lines this process has logged: `any` counts the sitter's (`Sitter: refused <what> for a sitter in faction N.`), the kind keys count the sitter's lines of that command only, `owner` counts the owner check's (`<what>: refused a command from faction N, the owner's faction is M.`; an owner line counts under `owner` alone, so a command refused to a non-owner in phase 1 and again to the sitter in phase 2 reads 1 under its kind, not 2: rig round 6), `guard` counts the Settle tile guard's lines (`Settle refused: tile N ...`), under no other key. A row that sends a refused command proves with it that the command arrived on this PC and was judged exactly once |
| `sitter-messages` | `-` | how many live on-screen messages carry the sitter refusal text (`A colony sitter cannot do this.`). The game drops an identical message of the same frame, so this proves that the actor saw it; the line count above proves it was judged once |
| `chat-lines` | a text, `_` for a space | how many chat lines this PC received that contain the text (letters, digits and `_ ( ) . , ' : / -`) |
| `log-warnings` | `faction-context` | how many warning lines of that kind this process has logged (`log-warnings <key>`; the key of the line `Couldn't set the faction context for map gen at N: ...` of `FactionContextSetters`, logged when no faction was found for a map generation). `0` is a count, never `none` (`none` only before the driver's watch exists). Counted by the same log watch as the refusals above (`ErrorWatch`, `LogWarnings`), from the start of the process, and written as the event `log-warning` (`keys`, the line). A new key is a new entry of `LogWarnings` |
| `map-size` | a map id | the map's cells as `<x>x<z>` (`120x120`), or `none` for a map that does not exist (`map-size <mapId>`) |

`own-faction` (above) is the key for the faction this PC holds; no new key was added for it. All keys are pure reads. The log lines
are counted by the same watch that counts the colony difficulty refusals (`ErrorWatch`, `SitterRows`); a count starts at the start of
the process, so A's second plan counts from its own start.

### Rows

| Row | Command (ticks) | Expected | Control |
|---|---|---|---|
| R-SIT1 `sitter-take` | `run sitter-take --seed two-colony-trade` (26,850 timers, about 20 to 30 minutes) | `pass`, unproven. Both: `sitter-guards` is `ok`, `sitters` is `none`. B: `owner-away` (precondition: `held-maps` reads A's map, so the colony is away), `/sitter take`, then `own-faction` and `sitting` read A's faction, `sitters` is not `none`, `held-maps` lists both maps (A's map stays held until B presses the speed on it, B's own colony is held from the take on), B presses the speed on A's map, `held-maps` reads B's map only and A's map clock rises (`map-ticks`). B types `/sitter back`: its faction, `sitting` and `sitters` read B's own, `none`, `none`, and `held-maps` lists both maps again (A's colony, which nobody of it is in, and B's own colony, which stayed held while B sat and starts again only when a player of it plays and starts a map: the server tells B "It is paused. Unpause it when you are ready."; rig round 6 read A's map alone here and failed); B presses the speed on its own map and `held-maps` reads A's map only. A returns after that: `own-faction`, `sitters`, `sitting` read its own, `none`, `none` and `held-maps` is `none` at the end on both. The digests are compared the whole run | Server-only control: the build with the `IsMemberOf` seam reverted: B's take moves him but A's map stays held and B's speed is refused (`TimeDenial.Held`), so `held-maps` stays `0,1` and `map-ticks` equals its first reading |
| R-SIT2 `sitter-back` | `run sitter-back --seed two-colony-trade` (23,670 timers) | `pass`, unproven. B takes and plays A's map; A returns during the sit. At the end B reads its own faction, `sitting` and `sitters` read `none`, `held-maps` is `none` (B's map runs again); A reads its own faction and `none` for the table. `wait-read own-faction - 18 back` writes `readmatch` with the timer B was moved back at (compare it with A's `playing` event: the plan is that the move comes within seconds). A leg precondition `mail-live` reads `chat-lines (a_member_was_back) >=1` on A: the live mail line reaches a member who is online at that second, otherwise the mail waits in the mailbox (the server tests cover it); an unmet leg makes an otherwise passing run `inconclusive precondition`, never a fail. R-SIT2 therefore cannot go red for a mail the server never sends: it is a precondition and not a check because the live line only reaches a member who is online at that second, so its absence is not proof of a missing mail (the server tests cover the mail itself) | Server-only control: the poll that ends a sit when a member returns reverted: B stays in A's colony, `own-faction` reads A's faction, and `sitters` is not `none` |
| R-SIT3 `sitter-refuse` | `run sitter-refuse --seed two-colony-trade --windowed` (60,970 timers: A's second plan walks the caravan to the nearest settle tile first, 30,000 timers; A leaves with `quit-save anyway`: the seed's caravan puts the leave list in front of the quit save and a windowed instance leaves that window to a person, so in rig round 8 A never left and phase 2 never began (`error plan`, `b step 37 (sitter-try): no caravan`); both instances windowed, so it starts only inside the owner window: `sitter-try enter` builds float menu options and a batch client has no GUI text, `Verse.Text` throws, so the run refuses a batch B; rig round 6 ended `error plan` at that step; needs the fact `caravan`: `facts <run> two-colony-trade`) | `pass`, unproven. Phase 1 (both present): B, who is no sitter and no owner, sends `sitter-try banish` for A's oldest human and `sitter-try abandon` for A's map: the owner check refuses both: `pawn-alive` still `1`, `colonists` of A's map is not `none` (it counts the viewer's own free colonists, so B reads 0 there until it sits A's colony; a gone map reads `none`), `sitter-refusals owner` is exactly 1 and then 2, `any` is 0, on both roles. Phase 2 (B sits A's colony: the preconditions `sat-in` and `caravan-real` hold): banish, abandon, the caravan's Enter order at B's own map (if the settlement offers the caravan no Enter option, `sitter-try enter` writes the run-scope precondition `enter-option` with the labels it found, and the run ends `inconclusive precondition` instead of a run error) and the settle each leave `pawn-alive` `1`, A's map and the caravan standing; `sitter-refusals` of the kind is exactly 1 and `any` counts 1, 2, 3, 4; `sitter-messages` is 0 before and exactly 1 after the first, read 200 timers after the refusal (the actor sees the message once; a message lives about 13 s, 200 timers are about 7 s at the slowest pace). Phase 3 (A returns): first A proves the product's guard: it keeps `caravan-pos` and `next-map-id` (`*>c0`, `*>m1`), sends `sitter-try settle $caravan force` from B's tile, and 900 timers later reads `caravan-pos` still `$c0`, `next-map-id` still `$m1` and `sitter-refusals guard` 1 (the line `Settle refused: tile N ...` of the guard; it counts under no other key: `any` stays at the baseline A kept right after its return); a client that crashed instead of refusing is at the main menu and fails every read after it. The seed's caravan stands on B's settlement tile, where Settle cannot work, so A first walks it to a valid empty tile (`bind-settle-tile settleTile $caravan`, `caravan-goto`, `wait-caravan`: the valid tile with the shortest estimated walk, at least 2 tiles from every settlement; the seed run's own walk from A to B took about 2,700 timers, `arrived=14837` being the timer of the arrival, not the length of the trip), then A's own `settle` works (`caravan-pos` reads `none` and `next-map-id` reads above the kept `$m1`: a new map), then `banish` (`pawn-alive` `0`) and `abandon` (`colonists` of the home map reads `none`) work in a multifaction game, each step waiting for the result of the one before it (a `wait-read` signal), and `sitter-refusals owner` reads 0 on A and `any` reads what A kept right after its return (`*>r0`: A's rejoin replays B's four phase 2 refusals into A's counter, as round 10's log showed, so `any` is 4 there, not 0); B reads the same three results at the end. The phase 2 settle is sent from the settlement tile on purpose: the sitter guard refuses it before the body, and the row counts that refusal (`sitter-refusals settle` 1) | Client control: the build with the sitter refusals (task B7) reverted: the banish happens, `pawn-alive` reads `0` in phase 2 and the row fails on it. A second control with the owner check of `PawnBanishUtility.Banish` reverted fails phase 1 the same way. Not run: the forced settle of the first step of phase 3 is the control. On build 401300c (no `SettleGuard`) it is the crash of rig round 9: both clients log one `Exception from long event` from `<Settle>b__1` and go to the main menu, so the reads after it fail. On a build with the guard each client reads one `Settle refused: tile 17 ...` line, the caravan stays on the tile and no map is made |
| R-SIT4 `sitter-grant` | `run sitter-grant --seed two-colony-trade` (23,670 timers) | `pass`, unproven. Chat only: A's `/sitter HarnessB 999` is clamped and says so (`The longest sit on this server is 48 hours, so the sit is 48 hours.`, once) with the accounts-off warning (once, the harness server has no accounts); the second grant of the colony is refused (`This colony has a sitter already.`); B receives the grant (`lets you run`); B's `/sitter end` for its own colony that has no grant is refused (`This colony has no sitter grant.`); once B sits, `/sitter HarnessA 2 <A's faction id>` is refused with `A sitter cannot let anyone sit.` (the colony id is what carries the command past the member lookup to the sitter rule: without it a sitter, who is in no colony of his own, is answered with the Spectators text), `/faction invite HarnessA` is refused with `You are not in a colony of your own.` (count 1), and the plain `/sitter HarnessA 2` gets the same Spectators text (count 2). Each other count is exactly 1 on the PC that was answered; `SitterServiceTest` runs the same three commands against the service and compares the row's texts with its answers | Server tests carry the proof; no control. The default `sitterMaxHours` of 48 is the clamp in the text |
| R-SIT5 `sitter-join` | `run sitter-join --seed two-colony-trade` (35,330 timers; the rig proves the join point completed before B's rejoin: `inconclusive joinpoint-order` otherwise) | `pass`, unproven. B sits, one banish is refused (`sitter-refusals banish` 1), a console join point is taken, B `rejoin`s in process. After the load B's `sitting` and `sitters` are recorded in the events (`*`, not judged: a standalone server sends its whole table to every joiner, so the reading is the server's and says nothing about the saved lists), B takes the colony again (the grant stays, the connection was lost), then `sitting` equals the reading before the reload, `sitters` is not `none`, `sitter-guards` is `ok`, and the banish is refused again (`pawn-alive` `1`, `sitter-refusals banish` 2 on the same process). The digests are compared through the reload | A build whose guard reads no table lets the banish through and `pawn-alive` reads `0`. The row proves the refusals after a reload and a retake; it does not prove the saved lists: the server's table replaces them at the join and again at the retake, so a build without the saved lists passes. They are covered by unit tests only (`SitterSimRulesTest`). B has no read before the server's resend: the server sends the whole table with the init data of the join (`PlayerManager.SendInitDataCommand`), and the row's first read comes after B's settle and view steps, so the resend has been applied by then |
| R-SIT6 `sitter-guards` | `run sitter-guards --seed two-colony-trade` (6,000 timers, about 4 minutes) | `pass`, unproven. Both roles read `sitter-guards` `ok`, `sitters` and `sitting` `none` and their own faction. `SitterGuard.MissingGuards` lists a guard whose target the game no longer has, and each one is also logged as one error line (`Sitter guard ... is not applied: ...`, in each player's game log, Player.log). That line is a known error of this row only (`RowKnownErrors` in `Source/Harness/KnownErrors.cs`: the row's own failed check is the verdict, so the error is not an unknown one), and the end check, which counts every error, fails on it too. Every other row, the server and the replays still treat the line as unknown | A build in which one guard's target is renamed (the `StartPath` lookup, for example): the verdict is `fail check` with the detail `sitter-guards - ok: read Caravan_PathFollower.StartPath` (and the end check's error count) on the roles that lack the guard |

**Preconditions.** `owner-away` (A's colony is held when B takes it) and `sat-in` (B sits) are run-scope facts of the rig and of what
the row does not test (R-SIT1 tests the take); an unmet one ends the run `inconclusive`, reason `precondition`, never a fail.
`caravan-real` reads the seed's caravan before the refusals that name it. `enter-option` (R-SIT3, written by `sitter-try enter` itself) is a run-scope precondition: the settlement of the other colony offered no usable Enter option, so the refusal the row counts was never put to the product. `mail-live` is a `leg` precondition (it only makes R-SIT2 inconclusive, never red).

**The model walk.** The plans are walked through `PlanCursor` against a model of the game (`SitterRowsTest`); each wrong product is a
model that must fail: a hold that never lifts, a banish that goes through for a sitter, a refusal judged twice, a refusal that shows no
message, a settle that goes through, a missing owner check, an owner whose own commands are blocked, a missing guard, a clamp that is
not said, and a take that never happens.

**Limits, said plainly.**
- The trade window (`MpTradeSession.TryExecute`), the gift pods, the ship launches, a quest shuttle's loading and a royal permit are
  refused for a sitter in the product, and the unit tests run them. No row sends them: a trade needs a trader, the ship and the
  gravship need a seed that has them, the quest shuttle needs an Odyssey quest, and a permit needs Royalty. They are hand checks
  on a rig PC: the sitter's trade window, gift launch, shuttle loading and permit show the refusal text and change nothing.
- The settle edge cases of `CommandOwners.OfMap` (a site shared by two colonies, a party of slaves) have no row.
- The expiry of a sit by the clock is not a row: the limit counts hours, so its proof is the fake clock in `SitterServiceTest`.
- The refused message is shown to the actor only. Only B is present during a sit, so no row can show that another PC shows nothing;
  the unit test of the guard covers it.
- A's return time varies with the rig: the delays (260, 200, 300, 200 and 420 seconds) are sized for paces of 30 to 53 timers a
  second and a load of up to 90 s (`SitterRowsTest` holds the arithmetic). A rig outside that gives `owner-away` or an early return of A
  (R-SIT3 and R-SIT5 then read the sit ended): rerun with a larger `--ticks` and tell the lead.
- The accounts-off warning shows in R-SIT4 because the harness server has no accounts.

## Map generation owner row (v0.1.3, `mf-mapgen-dials`)

The row for the release-blocker fix "a new map is generated under the world data of the colony that owns it" (branch
`fix/v013-mapgen-owner`). The defect: map generation runs in a long event after the command or tick ended, and nothing restored the
issuing colony's storyteller there, so every client generated the map under the dials of its **own local** colony. Two colonies with
different dials built the same new map differently on different clients: a desync. The row is **unproven until a rig run** that
passes.

**What the row counts: ore, not hives.** `GenStep_RocksFromGrid` (a step of `Base_Player`, the generator of a settled map) scatters
the ore lumps through `GenStep_ScatterLumpsMineable` with `useNomadicMineables` true; for a map that is not the starting map
(`!map.IsStartingMap`, true for every settlement made after the game began) it multiplies the lump count by
`Current.Game.storyteller.difficulty.nomadicMineableResourcesFactor`, the storyteller of the owner while the fix holds and of the
local colony without it. Factor 0 gives no lump; factor 2 on a tile with hills gives about twice the ordinary count (8 to 15 blotches
per 10,000 cells by hilliness). There is no random draw that can decide whether the first lump appears. The `MineableSteel` share of
the lumps is about 42% (commonality 1 of 2.4), so a hilly map has several.

**History of the row (rig runs X1 to X6), in one paragraph.** X1 (`allowCaveHives`, walked caravans) ended `inconclusive`: Peaceful has
the dial off and the nearest cave tiles were 42,339 and 54,163 ticks away. X3, X3b and X4 (dials set, teleport) read 0 hives on the fix
and on the control, on both tiles every time: a hive count is a random draw per tile (`RoundRandom(caveCells / 1000)`, the first draw
of a seeded step) and the same tiles draw the same number on every rerun, so a rerun can never help. Row3 then made the maps 250 by 250
with a verb that wrote `Find.World.info.initialMapSize` on each role; X5 and X6 desynced with no product defect: that write is local
and not in the command log, so B's rejoin replayed the settles at the seed's 120 (**Law 2**: a write outside the command log is not in
a replay), and the rejoin had also been sent before the console join point existed, so B was served the seed save and replayed
about 90,000 ticks. The verb is gone; no verb of this row writes world state locally. The rejoin now waits for the rig's join point
signal, and the row counts ore.

| Row | Command | Expected | Control build |
|---|---|---|---|
| `mf-mapgen-dials` | `run mf-mapgen-dials --seed two-colony-trade --debugmode` (20,500 timers, 6 minutes more than the guard's formula for the join point and B's reload, and a tail of 1,800 timers after the last reads, as dlc-quest-cooldown has, so B's reload reaches them before the end; needs the facts `aFaction bFaction aMap bMap caravan`: `facts <run> two-colony-trade`; B needs two colonists; a tile with plain rock within 14 tiles of each caravan, which a seed made on a hilly world gives) | `pass`: the digests equal (`firstDiff` null) and no check failed. Both colonies start on Peaceful (factor 1: the preconditions `a-factor-not-0-at-start`, `b-factor-not-2-at-start`, so each change is a real change). A (`+300`) sends `difficulty-set <aFaction> Custom nomadicMineableResourcesFactor=0` and B sends `difficulty-set <bFaction> Custom nomadicMineableResourcesFactor=2`; at `+1,500` both roles read A's factor 0 and B's 2. The world default's factor is kept at `+100` and read equal at the first claims (A's change moved only A's colony). B forms a caravan from its oldest colonist (`form-open`, `transfer-count`, `form-instant`, `caravan-of`: the held caravan rows' steps; `--debugmode` for the debug button). At `+1,800` B binds the nearest tile with plain rock for its caravan (`bind-settle-tile bRock $bcar rock teleport`), orders it there (`caravan-goto`, `wait-caravan`), and 120 timers later teleports it with the game's own debug command (`god-mode on`, `caravan-teleport $bcar`, `god-mode off`) and settles (`sitter-try settle`, the synced settle of the owner). Each travel has 3,000 timers. **B settles first**; A waits until its own client has B's map (`wait-read next-map-id >$m0`), keeps the next id, and 600 timers later binds its own tile (`bind-settle-tile aRock $caravan rock teleport`), orders and teleports its caravan there and settles. A must not bind earlier: both caravans start on the same tile (17 on the seed), so an early bind picks the tile B settles and A's settle is refused (review F1); a tile with a map and the tiles next to B's settlement are not valid, so A's pick is another tile. Both roles keep `$m0` (the first map id made, B's) and `$m1` (the next, A's), wait 2,000 timers after A's map exists (`signal-after 2000 quiet`; the digests are compared the whole run, so a desync in that time fails the row) and, at one timer 4,000 after the two travels, read the same four things: `thing-count $m1:MineableSteel` is `0` (A's map, made under A's factor 0: no lump; a client that built it under B's factor counts some), `thing-count $m0:MineableSteel` is not `none` (B's map exists), the world default's factor equals its first reading, and `log-warnings faction-context` is `0`. The leg precondition `b-map-has-steel` (`thing-count $m0:MineableSteel >=1`) says B's map has ore: with none, a run that otherwise passes ends `inconclusive` (nothing was proven), never `pass`; the `rock` filter makes that unlikely. Then the join leg: a console join point 300 timers later and B's `rejoin` on the rig's join point signal (`Event(JoinOrderCheck.DoneSignal)`, `JoinPointBeforeRejoin`, as dlc-qctx3 does), and 3,000 timers after the join point both roles read the ore of both maps again (by the ids the seed implies, the first two after its own: no bind survives the reload) and `log-warnings` again (B's restarted process counts from 0). B ends with `expect-no-error unknown`, as the other rows with a rejoin | The same row with the fix reverted, **not run**: this branch with the one line `MapGenContext.Applies` (`Source/Client/Factions/FactionContextSetters.cs`) changed to `false`, which skips all of the fix's map generation code and leaves `925d3127`'s behaviour (the fork at `925d3127` has none of the rig pieces, so the control is a build of this branch; the product fix is `53579752` of `fix/v013-mapgen-owner`). Expected there: A's client builds B's map under its own factor 0 and B's client builds A's map under its own factor 2. A reads `thing-count $m0:MineableSteel` 0, so `b-map-has-steel` is unmet on A; B reads `thing-count $m1:MineableSteel` above 0 and the claim `0` fails; the two clients' maps differ, so the digests differ (`firstDiff` set) and the rig's read comparison reports `thing-count` differing between the roles. Build it as the other controls in this file are built (`mp-harness prepare-build <hash>` and `--build <hash>` of the commit that holds the one-line change). The branch head itself is the green run |

The tile filter: `bind-settle-tile ... rock` keeps a tile whose hilliness is SmallHills or more (a flat tile has next to no rock to
scatter ore on) and not Impassable, not a water biome, and none of whose mutators changes the ore: a mutator that sets the
hilliness for ore generation (Odyssey: `hillinessForOreGeneration`, three of them) or `MineralRich`. The event `settle-tile` names the
tile (`tile-kind`: biome/hilliness/mutators), so a run that ends `inconclusive` on `b-map-has-steel` can be explained.

Rebased on the product with the pods and shuttle setter (`988a8268`). Legs of the final check that are not built (`final-check-mapgen-owner.md`, section 7), and what each needs:

- **Site visit, goodwill equal on every client and B's dropped.** Needs a verb that creates a site with a part that has
  `considerEnteringAsAttack` (a harness-only synced command; the debug "spawn world object" cannot set the site parts), then a caravan
  walk to it (`caravan-goto` exists) and the Enter click (`caravan-enter` takes a map's own settlement only, so it needs a form for a
  site). `goodwill factionId:otherFactionId` already reads the numbers. This is the leg that makes the `log-warnings` count the
  discriminator for the site flow.
- **Pods to a site or settlement (`988a8268`).** `launch-pods` exists, but the seed's pods belong to A's gift rows and no seed has
  pods on B's map with an NPC settlement or site in range. Needs the site verb above (or an NPC settlement in range of the seed) and a
  pod-loading step for B.
- **Camp for B.** The expected result is the warning on A and the arbiter until the camp route is fixed (F-B), then green. Needs a
  verb that forms a camp (the caravan's "Make camp" action, the synced `CaravanFormingUtility` path; there is none) and the same
  `log-warnings faction-context 0` read, which would be red now.
- **A third dial set at the world default.** The row keeps the world default's factor and requires it unchanged, but the default
  stays the seed's own: the only command that changes it is `AdminApply`, which the rig's server drops (no admin account;
  `forge-admin-apply` shows that). Needs an admin account on the rig server or a harness-only debug action that sets the spectator's
  dials, as `set-world-classic-mortars` does for classic mortars.
- **The arbiter's log.** The plan reads the log of the role's own process only. Needs a check in the rig's verdict that scans the
  server process's log (the arbiter runs there) for `Couldn't set the faction context`, as `ServerErrors` collects its errors.
- **Per-map state hashes on all three.** The digests are compared on A and B for the whole run and the ore counts are read, but the
  server takes no part in the read comparison; the verdict's server digest would need the same lines.
- Escape ship, gravship and peace talks legs: no verb forces a site's escape ship, a gravship landing or the peace talks outcome.

What the row does not claim and what is not checked:

- The `log-warnings` count is a guard, not the discriminator, for this flow. A settle's map generation finds the new home through
  `MapGenFactionPatch` (the home is added inside the command), so the line `Couldn't set the faction context` is not expected on the
  unfixed build either. The line belongs to the site visit flow, which this row does not drive.
- The map ids are read from `next-map-id` (the id a map takes is the next one), so `$m0` is B's map and `$m1` A's only when no other
  map is made between the reads. A third map (a camp, a pocket map) would move them and the ore reads would be of the wrong map: a
  `thing-count` of `none` for a missing id, or a red `0`.
- The map of a new settlement starts at the speed its map clock gets; the row has no `resume-paused` watcher for the new maps.
  No reading needs the map to tick. The new maps are the world's initial size (120 by 120 on this seed), which the `map-size <mapId>`
  read shows; the row does not change it.
- If the seed has no tile with plain rock within 14 tiles of a caravan, `bind-settle-tile` fails the step (`no valid empty tile with
  plain rock`, a run `error plan`). Then use a seed made on a hillier world; no other seed was checked.

## DLC small fixes rows (v0.1.3)

The rows that settle on a real game what the unit tests of the DLC small fixes cannot: the ritual obligations of a new colony and
of a colony from an older game, the funeral clock, the orbital scanner's signal, the Archonexus block, the orbit block, The
Gravship scenario at colony creation, pocket maps, the growth vat and the patches that can fail without a sign. They are in
`Source/Harness/DlcRowsScenarios.cs`; the read keys and verbs are in `Source/HarnessDriver` (`PatchReads.cs` and one file per
topic), their pure rules in `Source/HarnessShared` (`PatchRows.cs` and one file per topic). Nothing of them has run on a rig:
every sentence below that says what a row sees is a design, not a result. Unproven until a rig run. The plan this stream
builds on is `plan-dlc-small.md`; the product changed after it was written (a review, a fix round, a final check and its
fixes), so each row says where it differs from the plan's row and why.

**How a row decides.** As the colony difficulty rows: every reading that must be equal on both roles is checked on each role
against a constant both share or a reading the role kept itself (`*>name`); state that must be equal between the two PCs is also
compared by the verdict's own read comparison (a `read` event at one tick, `ritual-read`). No step waits for a watcher's signal (a
plan is one sequential cursor: an `Event` step that sorts before later timer steps stops them all if its signal never comes).
`DlcRowsScenariosTest` checks the shape every plan shares (the plan cursor's rule, the timers, the end check, the facts and the
seed refusal), and each row has its own test file that runs the plan on a model of the product (correct, and once per wrong
product the row names): the plans are right on the model, which says nothing about the game.

**Preconditions and what `inconclusive` means here.** A row ends `inconclusive` (reason `precondition`) when a fact it rests
on did not come about, never `pass` and never `fail`. A run-scope precondition is only a fact of the seed, the rig or the world
clock, read before the row's own action; a reading of what the product did is a check or a `leg` precondition (see the
`precondition` verb). Each row below names its preconditions and the check or event that proves the checks were exercised.

### Verbs

| Verb | Takes | What it does |
|---|---|---|
| `ritual-read` | none (a tick step: `when tick == N do ritual-read`) | Writes read events (`what` `ritual.f<factionId>`, `phase.m<mapId>`) for every real player faction and every map: the ids of the pawns that hold a Scarification obligation and a Blinding obligation (`s=4+17 b=4+17`, a dash for none), the funeral and corpse obligations with their saved stamps (`f=4@120000 c=-`) and the map clock's position in its game day (`repair-phase`). Both roles run it at one timer, so the verdict compares what the two PCs hold (`Verdict.ReadDifferences`): a role that has a different obligation list fails the run there. It reads no `Faction.OfPlayer` and writes no game state. |
| `forge-quest-accept-soft` | `root` | `forge-quest-accept` for a root whose quest may not exist. With an open quest of the root (not yet accepted, not ended) it sends the same forged `Quest.Accept` and writes the same `quest-handoff` event. With none it sends nothing and writes a `precondition` event (name `quest-open`, scope `leg`, `ok=false`), so the run ends `inconclusive` (reason `precondition`) when no check failed, instead of `error` for a step that threw. The pattern of `forge-set-faction`. |
| `quest-subquest` | `parentRoot childRoot [send]` | Reproduces route E of the quest owner plan at the generation entry. In the command (the debug action `harnessspectatorsubquest`, run by every PC) the spectator is pushed as the faction in force, the parent's scope is opened as the part patches open it (`QuestGenContext.EnterParent`, found by name: a build without it leaves the context as it is) and the first child quest is generated with `QuestUtility.GenerateQuestAndMakeAvailable` and a `points` slate. It does **not** run the part patches (`QuestPart_SubquestGenerator`, `QuestPart_AddQuest`): their wiring tests cover them. The action takes no arguments, so every PC runs the step first **without** `send` (it keeps the two roots and sends nothing) and the PC that sends adds `send`; that step needs an open quest of the parent root that this PC's colony owns, else it writes a leg `precondition` `parent-owned` (ok false) and sends nothing (the run ends `inconclusive`). Writes a `quest-subquest` event (`parent`, `child`, `send`). Needs a playing client and the server's debug mode. Driver only: no file of the client, the common library or the server names it. |
| `set-map-ticks` | `ticks [send]` | Writes the map clock of a colony's home map, for the rows that need a colony's own day 8 or day 26 without playing 1,500,000 ticks (R-ROY-INTRO). The debug action `harnesssetmapticks` runs on every PC and takes its value from the PC, so every role runs the step without `send` first (it stores `ticks` and sends nothing) and the colony that is to jump adds `send`: the command writes `mapTicks` of the first home map (lowest map id) of the command's own faction, so each colony writes its own and a role that does not send leaves its map alone. A leg precondition `home-map` fails when the sender has no home map. Harness only: it needs the server's debug mode; no file of the client, the common library or the server names it. |
| `add-colonist` | none | Sends the debug action `harnessaddcolonist`: one adult colonist for the command's faction next to a colonist of its first home map, made with the game's generator under the command's random state (the same on every PC). R-ROY-INTRO gives B its third colonist with it. A leg precondition `home-map` fails when the sender has no home map. Harness only: it needs the server's debug mode. |
| `forge-launch-orbit` | `podThingId` | The synced `CompLaunchable.TryLaunch` of the loaded pod with the arrival action the launch menu offers for a generated location in orbit (`TransportersArrivalAction_VisitSpace`), called without the menu, whose options are greyed while the server does not allow unsafe actions. The target is the lowest id of a map parent on a space layer (`isSpace`) that no colony calls home. It sends only when the launch can be made (the read key `orbit-launch` reads `ok`) and writes `forge-launch-orbit` (`pod`, `target` as `<id>@<tile>`); else it sends nothing and writes `forge-launch-orbit-skip` with the reason. |
| `forge-create-faction` | `name ScenarioDef` | The colony creation of the Create colony window with a scenario the window will not offer: the starting pawns page opens and makes its pawns, and its next action sends them (`FactionCreator.SendPawn`) and the synced `CreateFaction` with the scenario in the command, as a modified client would (the sidebar's own pick replaces a blocked scenario by Crashlanded: that is the interface's part of the block, and `create-faction --scenario TheGravship` would not reach the command's). It needs what `create-faction` needs (a spectator, a tile from `select-tile`, a free name), answers the work-type confirmation, and finishes when the command was sent, not when a colony exists: a refused creation makes none. Writes `forge-create` (`name`, `scenario`, `timer`). |
| `vat-enter` | `pawnId vatId` | The growth vat's Load option for the pawn (`Building_Enterable.SelectPawn`, a synced method: the pawn walks to the vat and enters), when the vat accepts it (powered, empty, the pawn a colonist under 18). With no vat, no pawn or a refusal it sends nothing and writes a `precondition` event (name `vat-enter-possible`, scope `leg`, `ok=false`) with the reason (`no-vat`, `no-pawn`, `cannot-enter:<the vat's reason as one token>`): the run ends `inconclusive` when no check failed. Writes `vat-enter` (`pawn`, `vat`) when sent. |
| `gizmo-click-soft` | `thingId labelWord` | `gizmo-click` for a command that may not be offered. With the command present and enabled it is the same click; with none, or a disabled one, it clicks nothing and writes a `precondition` event (name `gizmo-present`, scope `leg`, `ok=false`) with the reason, so the run ends `inconclusive` when no check failed instead of `error` for a step that threw. |
| `devaction harnessportalstamp` | none | The synced debug action `harnessportalstamp` (a harness-only action of the driver, run by every PC inside the command; it needs the server's debug mode): the free colonist with the lowest thing id on the command's faction's first home map gets `canSleepTick` set 100,000 ticks ahead of that map's clock. A sends it (`devaction harnessportalstamp`, no argument). Row `portal-stamp`. |
| `devaction harnessportalmove` | none | The synced debug action `harnessportalmove` (harness-only, debug mode): the same pawn is despawned (`pawn.DeSpawn()`) and spawned (`GenSpawn.Spawn`) at the first walkable cell from the centre of the newest pocket map, the two calls of `JobDriver_EnterPortal`, with no world in between (`TimestampFixer`'s world legs do not run; a direct move is the case the product's spawn postfix rebases). Inside the command, on every PC, it takes the stamp's distance from the pawn's map clock before the despawn and after the spawn, and the two maps' clocks, and keeps them for the keys `portal-move`, `portal-raw`. No Rand, no send. A sends it (`devaction harnessportalmove`). Row `portal-stamp`. |

### Read keys

| Key | Subject | What it reads |
|---|---|---|
| `patch` | `ideo-recache`, `ideo-tracker`, `layer-key`, `ritual-clock`, `scanner-clock`, `archon-pair` or `orbit-pair` | `ok`, or `off:` and the evidence that did not hold, joined by `+` (`registered`, `replaced`, `original-gone`, `flag`, `whole`, `registered-guard`, `registered-cancel`). For a transpiler: the patch is registered on the method, the body the game runs now (`PatchProcessor.GetCurrentInstructions`, every registered transpiler applied) holds as many replacing calls as the original body held reads (`PatchProcessor.ReadMethodBody`) and none of the original reads, and the product's own applied flag where it has one (`IdeoDialogBlind.RecacheApplied` and `TrackerApplied`, `LocationGeneratorLayerKeyPatch.Applied`). The four transpilers are the two ideoligion dialog reads (`ideo-recache`: `Ideo.RecacheColonistBelieverCount`, `ideo-tracker`: `FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns`), the location refill keyed by the layer's id (`layer-key`: `WorldComponent_LocationGenerator.WorldComponentTick`) and the ritual obligation clock (`ritual-clock`: the four-argument `RitualObligation` constructor). `scanner-clock` is the postfix on `CompOrbitalScanner.ReceiveSignal` being registered (its `Prepare` is false when the private field is gone). `archon-pair` and `orbit-pair` are the product's `Whole` verdict of the pair (the guard and the cancel are applied together or not at all) and that the cancel prefix and a guard postfix are registered. It is a pure read: the second run of the transpilers on a list they are given changes nothing the first run did not (they set their own flag to what that run found), and a transpiler that finds the wrong count logs its one error line once more. |
| `ritual-gaps` | a colony: a faction id, `$name`, `spectator` or `newest` (the highest real colony id) | `none` when every Scarification and Blinding ceremony of the colony's ideoligions has an obligation for every colonist that should hold one; `no-ritual` when the colony's ideoligions have neither precept (a preset without them, or classic mode); `nobody` when it has one and no colonist should hold an obligation (a reading that proves nothing: a row cannot pass on it); else `Scarification=<covered>/<should>,Blinding=<covered>/<should>`. The colonists that should hold one are judged by the game's own triggers (`RitualObligationTrigger_Scarification` and `_Blinding`, `Recache`): a pawn of the colony (humanlike, a slave only when secure, no subhuman, no prisoner) with the ideoligion, for Scarification fewer scars than `RequiredScars`, for Blinding an eye left. It judges the colony named, not `Faction.OfPlayer`. |
| `ritual-gap-count` | a colony | The same as a number: the colonists that should hold an obligation and do not; `-1` for `no-ritual` and `nobody`; `none` for a colony the PC does not know. A watcher and a precondition use it. |
| `once-fired` | `<factionId>:<IncidentDef>` | `1` when the once-only record (`ColonyOnceComp`, the world comp's `colonyOnce`) holds the incident for the colony, `0` when it does not, `none` without the world comp or when the game has no such incident def (a game without Royalty reads `none` for `GiveQuest_Intro_Deserter`). |
| `home-age` | a colony | The map clock (`mapTicks`) of the colony's home map that the once-only rule reads: the lowest map id that is a home of the colony and is not held; `none` for a colony the PC does not know or one with no such map. |
| `home-extreme` | a colony | `1` when the biome of the colony's home map (the one `home-age` reads) is extreme, `0` when it is not, `none` without such a map. |
| `empire-hostile` | a colony | `1` when the Empire is hostile to the colony, `0` when it is not, `none` without the Empire or for a colony the PC does not know. |
| `empire-favor` | `-` | `1` when the Empire allows royal favor rewards (`allowRoyalFavorRewards`), `0` when it does not, `none` without the Empire. |
| `title-holders` | a colony | How many free colonists of the colony hold the title Yeoman or a higher one (the noble's skip), a whole number; `none` without Royalty or for a colony the PC does not know. |
| `free-colonists` | a colony | The free colonists of the colony: alive, on a map, in a caravan or a transporter, counted by faction (no faction is pushed), a whole number; `none` for a colony the PC does not know. |
| `quest-cooldown` | `<factionId>:<QuestScriptDef>` | The days left of the colony's stamp for the quest script (`quest:<script>` in the colony stamp table), counted on the world clock and rounded down; `0` when the colony has no stamp, the stamp ran out, or the script is unknown. It reads the table directly, so a control build without the writers reads `0`. Read only. |
| `quest-weight` | `<factionId>:<QuestScriptDef>` | `zero` or `positive`: vanilla's own `NaturalRandomQuestChooser.GetNaturalRandomSelectionWeight` for the script at 600 points against the world's story state, judged under the colony (`MpScope.PushFaction`) as its storyteller turn is. It uses the game's public method, so a control build reads the shared gate: `zero` for both colonies once one of them has a quest of the script. `none` for an unknown script or colony. Read only. |
| `epic-open` | a colony | How many open epic quests (not yet accepted, or ongoing) `EpicQuestGate.OpenEpicQuests` returns under the colony: the colony's own relic hunts. The helper's telemetry is put back after the read. `none` for a colony the PC does not know. Read only. |
| `epic-gate-last` | a colony | How many epic quests the epic gate showed the colony at the comp's last scan (telemetry of the gate, never read by the simulation); `none` before the comp ran or on a build without the gate. Read only. |
| `colony-stamp` | `<factionId>:quest:<QuestScriptDef>` or `<factionId>:incident:<IncidentDef>` | The raw value (a world clock tick) of the colony's row in the colony stamp table, or `none`. The old world row reads it. Read only. |
| `colony-ticks` | a colony | The map clock of the colony's first home map (the lowest map id whose parent faction is the colony); `none` without a map. A map that is paused reads the same twice. |
| `repair-phase` | a map id | The map clock's position in its game day: `mapTicks % 60000`; `gone` for a map that does not exist. The daily repair of the ritual obligations runs at phase 30000 (`RitualRepairRule`). |
| `ritual-age` | a colony | How old the newest funeral obligation (`RitualObligationTrigger_MemberDied`, a member died) of the colony's ideoligions is on the world clock, `world clock - triggeredTick` read between ticks (the world clock is the comp's `worldTicks` there, which the product's stamp takes); `none` with no such obligation; `no-ritual` when the ideoligions have no such precept. A stamp on the world clock reads from 0 to the world ticks since it was made. A stamp on a map clock reads the gap: about -900,000 for a map 15 days ahead, about +900,000 for a map 15 days behind (more than the nine days, so the world's next ideo tick removes the obligation and the key reads `none`). |
| `ritual-corpse-age` | a colony | The same for the obligation of a member whose corpse was destroyed (`RitualObligationTrigger_MemberCorpseDestroyed`, the funeral without a body). |
| `ritual-corpse-skew` | a colony | The number of `ritual-corpse-age`, `0` when there is no obligation (or no precept): a check on the clock of a corpse obligation reads this one, so an obligation that was not made is the leg precondition's business (the row ends `inconclusive`) and not a failed check; a stamp on the wrong clock still reads far outside the window. |
| `clock-gap` | a map id | The map clock minus the world clock (`mapTicks - worldTicks`); `gone` for a map that does not exist. Negative for a map behind the world. |
| `scanner-signal` | a thing id (the orbital scanner) | `none` for a thing that is not a scanner or is gone; `unpowered` for a scanner without power (its `CompTick` then pushes the stamp back each tick and no signal arrives); `idle` while no signal is on its way (`locateSignalTick` 0 or less); else the ticks left on the scanner's own map clock, `locateSignalTick - mapTicks` (what the signal arrives after, and what its inspect string shows). A stamp that was made on another clock reads shifted by the gap between the clocks. The private field is read by reflection. |
| `orbit-launch` | a thing id (a loaded pod) | `ok` when a forged launch of the pod to the orbit target can be made now: the pod is a spawned thing with a launchable comp that `CanLaunch` accepts, a target exists, and it is in range of the pod's fuel (`TraversalDistanceBetween` against `MaxLaunchDistanceAtFuelLevel`); else `no-pod`, `no-launchable`, `cannot-launch:<the game's reason as one token>`, `no-location` (no orbit layer in the world, or no generated location on it) or `out-of-range`. Both roles read the same. |
| `orbit-possible` | a thing id | `1` when `orbit-launch` reads `ok`, else `0`: a number a row keeps (`*>possible`) and compares with the count of cancel lines, so a launch that could not be made expects none. |
| `launch-state` | a thing id (a pod) | `gone` for a thing that is no spawned pod; else `spawned:<fuel>:<flights>`: the fuel of the pod's launchable (one decimal, `none` without a refuelable comp) and the flights of the player's pods (the leaving skyfallers on the maps and the travelling transporters on the world map). A launch that went out changes all three: fuel is consumed, the pod is destroyed, a flight starts. |
| `colony-pawns` | a colony | The free colonists of the colony on the maps and in caravans (humanlike, in the faction, no guest or prisoner, a slave only when secure, no subhuman); `none` for a colony the PC does not know. |
| `creation-refused` | a scenario def name | How many times this PC logged the refusal of a creation that names the scenario (`Colony creation was refused: the scenario <def> is not allowed while the server does not allow unsafe actions.`, matched by the log watch: `LogMarks` now holds the prefix `Colony creation was refused: `). Every PC logs it once for a refused command. |
| `pocket-speed` | `-` | `none` without a pocket map; else `<pocket>/<source>`: the `TimeSpeed` names of the desired speed of the newest pocket map (the highest map id with `IsPocketMap`) and of the map it came from (`PocketMapParent.sourceMap`), for example `Superfast/Superfast`, `Paused/Paused`, `Paused/Superfast` (a pocket map that started paused under a running source); `-` for a source that is gone. |
| `pocket-clock` | `-` | `none` without a pocket map (or one with no record: a role that joined after it was made); else `ticks=<delta>,date=<delta>` of the newest pocket map against its source **at the moment the map was made**: the map clock minus the source's, and the absolute tick (game start tick plus map clock, `GameStartAbsTickPeek`: what the hour and the season read) minus the source's; `same` for zero. A driver Harmony postfix on `PocketMapUtility.GeneratePocketMap` (`PocketClockRecorder`, installed when the plan reads `pocket-clock`) stores the text by the pocket map's id; the read returns it. A live comparison hundreds of timers later is not a claim the product makes: an empty pocket map has nobody awake, so async time runs it at 12 ticks a timer against its source's 6 (rig round 8: `ticks=3534`). |
| `pocket-count` | `-` | The pocket maps in the world, as a whole number. |
| `next-map-id` | `-` | The id the next map will get (`UniqueIDsManager.nextMapID`, read without taking one), as a whole number. It never falls when a map is removed: a row keeps it (`*>idBefore`) before a map is made and reads `>$idBefore` after, which proves a map was made even when it is gone again. |
| `portal-gap` | a map id | The newest pocket map's clock minus the clock of the map (`mapTicks` difference, a whole number, positive for a pocket map that ran ahead); `none` without a pocket map, `gone` for a map that does not exist. A live read, so the two roles may read it a few ticks apart: a leg precondition (`>=2000`), never a compared check. |
| `portal-move` | `-` | `none` before `harnessportalmove` ran on this PC; `kept` when the stamp's distance from the pawn's map clock (`canSleepTick - mapTicks`) is the same after the move as before; else `off-by=<after - before>,gap=<new clock - old clock>`. A stored answer (taken inside the command), so it cannot move after the move. A build that does not rebase a direct move reads `off-by=-<gap>,gap=<gap>` on both roles. |
| `portal-raw` | `-` | `none`, or `before=<n>,after=<n>,gap=<n>`: the three numbers `portal-move` is made of. A row records it with `*` so the verdict compares what each PC saw in the command. |
| `vat-state` | a thing id (a growth vat) | `none` for a thing that is no growth vat; `unpowered` for a vat without power; `empty`; else `occupied:<pawn id>`. |
| `vat-occupied` | a thing id | `1` when the vat holds a pawn, else `0` (also for a missing vat): a row keeps it (`*>entered`) once the child entered and compares the growth session with it, so a child that never entered expects no session and the leg precondition says why. |

### Rows

| Row | Seed and command | Plays | Wrong product it catches | Control build (RED) | Events that prove it ran |
|---|---|---|---|---|---|
| R-PATCH `dlc-patches` | `dlc-two-colony`, `run dlc-patches --seed dlc-two-colony` (no `--debugmode`: it only reads; 6,000 timers) | At 3,600 both roles check `patch <name> ok` for the seven names. No precondition: an off patch must fail the row (a check), not make it inconclusive. | A transpiler that found another count in a game update and changed nothing (`off:replaced+original-gone`, and its product flag false), a patch whose class was never registered (`off:registered+...`), a pair taken off because a method is gone (`off:whole`). It makes every other row of this section meaningful: they fail with the reason `patch ... off` and not with a reading that looks like a product defect. | One-line changes, each RED on the one read it names: in `RitualObligationClock` change the expected count `1` to `2` (`patch ritual-clock` reads `off:replaced+original-gone`); in `IdeoDialogBlind.ReplaceDialogRead` change `found != 1` to `found != 2` (both ideo reads `off:replaced+original-gone+flag`); remove the `[HarmonyPatch]` line of `IdeoTrackerDialogBlind` (`ideo-tracker` reads `off:registered+replaced+original-gone`); in `UnsafeActionPairTargets.cs` rename `Quest.Accept` in the `ArchonexusPair` target to a method that does not exist (`archon-pair` reads `off:whole+registered-guard+registered-cancel`). | seven `check` lines per role (`verb=expect-read`, `text` = `patch <name>: expected ok, read <text>`; rig round 6 read `ritual-clock` `off:replaced` on an applied patch because the driver looked `ClockStamps.WorldClock` up by name and Harmony takes the parameterless overload of that name, while the transpiler emits the `(TickManager)` one: the lookup now names the parameter type, and a test lists every other by-name lookup of `PatchReads.cs`, each checked to have one overload); the game log of the failing build holds the product's own error line for the same patch (`IdeoDialogBlind (...): expected 1 read ...`, `RitualObligationClock (...): expected 1 TicksGame reads, found N`, `LocationGeneratorLayerKeyPatch: expected 1 call ...`, `ARCHON-MOVE: the guard and its cancel are both off ...`). |
| R-IDEO-NEWCOLONY `ritual-new-colony` | `mf` (one colony, B a spectator, as in the colony difficulty row for a new colony), `run ritual-new-colony --seed mf` (12,000 timers, planned 3 minutes more for the map generation). A differs from the plan's row: a row of its own with the preset fixed in the plan instead of `second-colony --ideo`, and the new colony's map is left paused. | B makes the second colony from `Blindness_Cult` (memes PainIsVirtue and Blindsight, which the ritual defs list for the two ceremonies; that the generator then makes both precepts is unverified) and never speeds its map up. At 9,200 both roles: leg preconditions `colony-made` (`colonies - 2`) and `ritual-present` (`ritual-gap-count newest` is not -1); the kept `colony-ticks`; checks `patch ideo-recache ok`, `patch ideo-tracker ok`, `ritual-gaps newest none`, `ritual-gap-count newest 0`. At 9,800 the leg precondition `colony-stood-still` (the map clock equals the kept one) and `ritual-gaps newest none` again. `ritual-read` at 9,300 and 9,900. | The creation never calls `Ideo.Notify_GameStarted` for the new colony (the missing N1 call, or the call made with the issuer's faction pushed, or off because an ideo patch is): the new colony has no obligations, and nothing ticks on its map to make them later, so both reads fail with `Scarification=0/N,Blinding=0/N` on both roles. A PC that makes them and one that does not: that role's reads fail and the `ritual-read` texts differ. A preset with neither ceremony fails the row with the reading `no-ritual` (change `RitualPreset`): a leg precondition does not turn a failed check into `inconclusive`, so the preset is the one thing the first run settles. | The branch head with the three lines of the call in `FactionCreator.InitNewGame` removed (`if (ModsConfig.IdeologyActive && ...) foreach ... IdeoDialogBlind.NotifyGameStarted(ideo)`), or the parent of `9c8679e4` (the repair of `2500b587` would heal a colony only at map tick 30000, and this map never ticks): `ritual-gaps newest` reads `Scarification=0/N,Blinding=0/N` on both roles. | the `precondition` events (`colony-made`, `ritual-present`, `colony-stood-still`, all `ok=true`: read them to see the row looked), `check` lines of `ritual-gaps` at 9,200 and 9,800 on both roles, B's `colony` event, and the `read` events `ritual.f<id>` at 9,300 and 9,900. |
| R-IDEO-REPAIR `ritual-repair` | `dlc-two-colony` (any two-colony seed whose colonies lack obligations: facts `aFaction bFaction aMap bMap`), `run ritual-repair --seed dlc-two-colony` (13,500 timers, planned 4 minutes more for the join points). A new row: the plan's N2 had no rig row. **Rig round 6 ended `inconclusive precondition` (`a-colony-has-gaps: ritual-gap-count 16 expected >=1, read -1`): the seed's colonies have no ritual to repair.** `-1` and `ritual-gaps` `no-ritual` mean the colony's ideoligion holds no Scarification or Blinding ritual precept (the seed's ideoligions hold only the stance precepts `Scarification_Horrible` and `Blinding_Horrible`). None of the 67 seeds under the rig's `seeds` has one (every `Precept_Ritual` of every world save was listed: Funeral, FuneralNoCorpse, Festival, AnimaTreeLinking, ChildBirth, Conversion, Execution, LeaderSpeech, RoleChange, ThroneSpeech, TreeConnection, Trial, TrialMentalState, TrialPrisoner, GladiatorDuel), and no step can make one: `create-faction` gives a colony its obligations (the N1 call), which is what R-IDEO-NEWCOLONY proves. The row needs a seed whose two colonies hold an ideoligion with both ritual precepts (a preset such as `Blindness_Cult`) and no active obligations: a colony made by `create-faction` on a build without the N1 call (the v0.1.2 release head `7d384d03`) and saved as a seed, unverified. Until that seed exists the row stays blocked, not failed. | A reads at 300 the run-scope preconditions `a-colony-has-gaps` and `b-colony-has-gaps` (`ritual-gap-count` of each colony at least 1: a seed fact, read before the row acts) and `a-phase-early` (A's `repair-phase` under 28,000). Watchers: A `near-repair` (phase from 28,000) then `healed-a` (A's gap count 0); B `healed-b`. The rig sends a console join point 2 seconds after A's first readmatch (`near-repair`: just before A's repair tick) and 2 and 45 seconds after B's first (`healed-b`: just after B's colony was repaired; the server skips a join point while another is in progress). Every client saves and reloads at a join point. At 12,600 both roles check `patch ideo-recache ok`, `patch ideo-tracker ok`, `ritual-gaps` and `ritual-gap-count` of both colonies (`none`, 0). `ritual-read` every 1,500 timers from 900 compares what the two PCs hold, with each map's phase. | No repair (the missing N2 postfix, or its patch not applied): the gaps remain after more than a day and a half of the maps, and both roles fail the end reads. A repair on one PC only (a PC that did not run it after a join point reload, a repair keyed on a clock that differs between the PCs): that role's reads fail and the `ritual-read` texts differ at the first read after the repair; the digests differ too if the obligations reach it. A seed with no gap (already repaired, a game from the fixed build, a preset with no ceremony: the count reads -1): `inconclusive` (reason `precondition`, `a-colony-has-gaps`). A seed whose A map is past phase 28,000 at the start: `inconclusive` (`a-phase-early`): use another seed, there is no verb that moves a map clock onto a phase. | The branch head with the body of `RitualObligationRepair.Postfix` returning at its first line (or the parent of `2500b587`): both colonies keep their gaps and both roles fail the end reads with `Scarification=0/N,Blinding=0/N`. | `precondition` events (`ok=true`), the `readmatch` events (`near-repair` then `healed-a` on A, `healed-b` on B), the rig's `console joinpoint after a's readmatch` and `after b's readmatch` lines and the server's `Join point started/completed` lines, the `check` lines at 12,600, and the `read` events `ritual.f<id>` and `phase.m<id>` (the operator reads from them where each join point fell against phase 30,000). |
| R-IDEO3 `ritual-funeral` | `dlc-two-colony-gap` (derived from `dlc-two-colony` by `tools/harness/derive-clock-gap-seed.ps1`: the world 700,000 ticks on and A's map 1,300,000, so A's map is 646,313 ticks ahead of the world and B's 652,370 behind it), `run ritual-funeral --seed dlc-two-colony-gap --debugmode` (11,000 timers). A new row: the plan dropped it as a row for the festival obligation, which is consistent; the funeral and the corpse obligation are the real mismatch (the stamp is made on a map clock, the judge reads the world clock), and the row reads both sides of the gap that the seed holds. Round 6 tried the game's own time jump (`incrementtime`) and it moved no clock, see its line in the devaction table. | Run scope (seed facts): `a-no-funeral` and `b-no-funeral` (`ritual-age` of each colony reads `none`; `no-ritual` means the ideoligion has no funeral precept) and the two gaps, `a-map-ahead` (`clock-gap` of A's map at least 540,001) and `b-map-behind` (B's `clock-gap` at most -540,001): a plain seed ends the run `inconclusive` there. A map far ahead: A kills its oldest human (`damagetodeath`, a pawn tool: pinned first), leg precondition `a-funeral-made` and, on both roles, the check `ritual-age` 0 to 20,000; A reads the corpse's cell (`*>deathCell`), destroys what is on it (`destroy at`), leg precondition `a-corpse-obligation-made` and the check `ritual-corpse-skew` 0 to 20,000. A map far behind: B kills its oldest human on its own map, which the seed holds 15 days behind the world, leg precondition `b-funeral-made`, the check `ritual-age` of B's colony 0 to 20,000, and 900 timers later `ritual-age` is not `none` (the obligation is still there) and `patch ritual-clock ok`. `ritual-read` compares the funeral stamps (`f=`) and the corpse stamps (`c=`) of both PCs after each step. | A funeral or corpse obligation stamped on the map clock (the K2 transpiler missing or off): on A's ahead map the age reads about -646,000, on B's map behind about +652,000, and the next ideo tick removes it (`none`): the age checks and the late read fail on both roles. A stamp that differs between the PCs (read from a clock only one PC has): the `ritual-read` texts differ. A seed whose ideoligion has no funeral precept, or colonies that already hold a funeral obligation: `inconclusive` (run scope). A seed with no gap: `inconclusive` (run scope, `a-map-ahead`, `b-map-behind`). A kill that made no obligation (the map is not the colony's, a pawn that is no colonist): `inconclusive` when no check failed (legs). | The branch head with `ClockStamps.WorldClock` returning `tm.TicksGame` (or the parent of `5e92adeb`, the K2 commit, with the later `fe7260a6` fix): the ages read -646,000 and +652,000 and fail. | the `devaction` events (the two kills, the destroy), the `precondition` events (`ok=true`), the `check` lines of the five age reads and the late one, and the `read` events `ritual.f<id>` with the stamps. |
| R-ODY9 `dlc-scanner` | `dlc-two-colony-gap` (the seed of R-IDEO3), `run dlc-scanner --seed dlc-two-colony-gap --debugmode --mixed` (9,000 timers; A windowed because the scanner's gizmo needs the game's textures, as the monolith gizmo rows do). A differs from the plan, which dropped the row: the world's tick calls `ReceiveSignal` at random, so no step can make the case the postfix is for, and the debug gizmo calls it in a map command where the clocks agree. The row runs on a seed whose clocks differ and proves the postfix does not shift a stamp that a map command made and (a check) that the postfix is applied. It no longer proves that the signal arrives on the map clock: that needs a map clock that moves 8 to 10 days, and `incrementtime` moves none under async time (a hand check). | A finishes all research, turns god mode on and builds an `OrbitalScanner`; both roles bind it. Leg preconditions: `scanner-built`, `scanner-powered` (it needs a power source in reach of the map's power net, as the seed's beacon has: unverified) and `scanner-idle`. Run-scope precondition `a-map-ahead` (`clock-gap` of A's map at least 540,001: the seed holds A's map 646,313 ticks ahead of the world; a plain seed ends the run `inconclusive`). A clicks the scanner's `Find Signal` gizmo (the synced debug call `CompOrbitalScanner.ReceiveSignal` in a map command). Both roles check `scanner-signal` reads 470,000 to 600,000 (the game draws 480,000 to 600,000 ticks of the map clock) and the gap is still there; 900 timers later they read the window again and `patch scanner-clock ok`. | A postfix that moves a map command's stamp by the gap (rebasing from the world clock): the remaining time reads about -166,000; a stamp that is too far (the sign of the rebase wrong): 1,240,000 and more. A postfix that is not applied: `patch scanner-clock` fails (but the stamp itself reads right: the world-tick case is not made by this row). A seed with no gap: `inconclusive` (run scope). A scanner with no power or no scanner: `inconclusive` when no check failed (legs). | The branch head with `OrbitalScannerClock.Postfix` calling `Move(__instance, Multiplayer.AsyncWorldTime.worldTicks, comp.mapTicks)` (the world clock as the context clock): the signal reads about -166,000 on both roles. | the `gizmoclick` event (`Find Signal`), the `precondition` events (`ok=true`), the `check` lines at +1,500 and +2,400. |
| R-IDEO2-BLOCK `dlc-archon-block` | `dlc-two-colony`, `run dlc-archon-block --seed dlc-two-colony --debugmode` (8,000 timers; the server does not allow unsafe actions, which is the default of every row that does not name `NeedsUnsafeActions`). The plan's row changed for the product as it is now: the block applies in every multiplayer game and its guard and cancel are one pair (`archon-pair`); the reads are written so a quest that was never made cannot fail a check. | A reads at the start the run-scope precondition `unsafe-actions-off` (a fact of the rig's settings) and runs `quest-generate EndGame_ArchonexusVictory_FirstCycle 1000`. At +300 both roles: leg precondition `quest-made` (`quests <root> 1`), the kept count `*>made`, check `patch archon-pair ok`. A runs `forge-quest-accept-soft` at +600 (a forged accept, as a modified client sends it). At +1,200 and +1,800 both roles check `cancels ARCHON-MOVE $made` (the cancel line was logged once per quest on this PC), `quest-state <root> !Ongoing` and `window Dialog_ChooseThingsForNewColony 0`. | The accept is not refused in the command (the cancel missing, off or after the owner stamp): the quest is `Ongoing`, the colony-move dialog opens on every PC (window count 1) and no cancel line is logged: all three reads fail on both roles. The pair taken off by a game update: `patch archon-pair` reads `off:whole...` and the three reads fail. A PC that logs no cancel: that role's `cancels` read fails. A quest that the debug generator did not make (the root is special and its `CanRun` may refuse; the verb writes `quest-generate-skip`) or that is not exactly one: `inconclusive` (`quest-made`, `quest-open`), and no check fails: nothing was refused and nothing was let through. Unverified until a rig run: that the debug generator makes this root with no wealth. | The branch head with `ArchonexusAcceptCancel.Prefix` returning `true` first (or the parent of `4caf73ac`, the A2 commit): the quest reads `Ongoing`, the window count 1 and the cancel count 0 on both roles. | the `quest-generate-skip` event (if any), `quest-handoff` (`verb=forge-quest-accept-soft`) on A, the `precondition` events (`quest-made`, `unsafe-actions-off`, `ok=true`), the `check` lines at +1,200 and +1,800 on both roles and the `logmark` line `Unsafe action ARCHON-MOVE was cancelled: the server does not allow it.` once per PC. |
| R-ODY12 `dlc-orbit-block` | the seed of the gift rows (`two-colony-trade` with the facts `aFaction bFaction aMap bMap pod2`, loaded pods on A's map; Odyssey on, so the world has an orbit layer with generated locations: unverified), `run dlc-orbit-block --seed two-colony-trade` (8,000 timers; no `--debugmode`). A new row: the plan had none (no verb picked an orbit destination) and said so. | Both roles keep `launch-state` of `pod2` and `orbit-possible` (`*>before`, `*>possible`), check `patch orbit-pair ok` and `patch layer-key ok`, and hold the leg preconditions `pod-ready` and `launch-possible` (`orbit-launch ok`). A runs `forge-launch-orbit $pod2` at +100. At +700 and +1,500 both roles check `launch-state` equals the kept text (no fuel used, no pod lost, no flight) and `cancels ORBIT-TRAVEL` equals `$possible`. The multifaction flag is on, so the block applies (`OrbitTravelRule.Applies`). | The launch is not refused in the command (the cancel missing, the pair off, a prefix order that lets a gift prefix go first): the pod is gone, fuel is consumed, a flight is started and no cancel line is logged: both checks fail on both roles. Half a refusal (fuel taken, pod kept): the state text differs. A launch that could not be made (no orbit layer or location in the seed, out of range of the pod's fuel, a pod that cannot launch): `inconclusive` (`launch-possible`), no check fails: nothing was sent, nothing was refused. | The branch head with `OrbitTravelCancel.Prefix` returning `true` first (or the parent of `edc94c52`, the O2 commit): the pod leaves, `launch-state` reads `gone` and the cancel count 0. | the `forge-launch-orbit` event (`target` as `<id>@<tile>`) or `forge-launch-orbit-skip` (the reason), the `precondition` events (`ok=true`), the `check` lines at +700 and +1,500 on both roles and the `logmark` `Unsafe action ORBIT-TRAVEL was cancelled: ...` once per PC. A landing on a colony's own home map in orbit is allowed (the product spares it): no seed has a colony in orbit, so that half is a hand check, `inconclusive` here by construction (see "What stays a hand check"). |
| R-ODY10 `dlc-gravship-block` | `mf` (one colony, B a spectator), `run dlc-gravship-block --seed mf` (12,000 timers, planned 3 minutes more for the map generation of the honest creation). A new row: the plan had none (the rig had no verb that names a scenario in the command). | Both roles: the run-scope precondition `unsafe-actions-off` at 600. B forges the creation naming `TheGravship` at 1,200 (`forge-create-faction HarnessColonyG TheGravship`). At 2,000 both roles check `creation-refused TheGravship 1` and `colonies - 1`. B creates a colony as every row does (`create-faction HarnessColonyB`, Crashlanded, its map left paused) at 2,600. At 9,400 both roles check `colonies - 2`, `colony-pawns newest 3` and that the refusal line is still counted once. | The creation is not refused in the command (the check missing in `CreateFaction`): no refusal line (`creation-refused` reads 0) and a Gravship colony is made, so the end count of colonies is 3. The issuer's pawns are not dropped on refusal (`pawnStore.Remove` missing): the honest colony starts with the six pawns of both creations (`colony-pawns` reads 6). The honest creation does not land in the row's time: `colonies - 2` reads 1 (raise `--ticks`, as for the colony difficulty row for a new colony). | The branch head with the block at the top of `FactionCreator.CreateFaction` (`if (ScenarioGuard.Refuses(...)) { ... return; }`) removed (or the parent of `54c45517`, the S1 commit, with the later `bfa09823`): the refusal line is missing and the colony count is 3. With only `pawnStore.Remove(playerId);` removed: `colony-pawns newest` reads 6. | the `forge-create` event, the `logmark` line `Colony creation was refused: the scenario TheGravship ...` on both roles, the `check` lines at 2,000 and 9,400, B's `colony` event of the honest creation. The count of starting pawns (3) is vanilla's default for Crashlanded, unverified until a run. |
| R-ANO12 `dlc-pocket` | `dlc-two-colony`, `run dlc-pocket --seed dlc-two-colony --debugmode` (9,000 timers). The plan's row changed for the product as it is now (the pocket map also takes its source's clock and its date, M10 and the final fixes M2) and extended to three legs. The def name is `Labyrinth` (a child of the debug action "Generate pocket map", normalized `generatepocketmap...`): unverified until a run, the verb's refusal lists the children. **Rig round 8 (D1) read all three pockets made and the speeds right, and failed only the clock reads and the end error check, both harness: the clock was compared live ~590 timers after creation (the empty pocket map runs at 12 ticks a timer against the source's 6: `ticks=3534`; leg 2 read `same` only because both clocks were paused), now it is the difference stored at creation (`PocketClockRecorder`); and vanilla's debug action `Generate Pocket Map` passes no portal, so every Undercave's cave exit logs `Pocket map exit could not find map portal to connect to` (a `known-errors.txt` line, `any`), and the row ends with `expect-no-error unknown` so leg 0's `TempTerrainManager` NullReferenceException still fails it. The `Same` claim is about creation, UNPROVEN until a rig run. Product note: the pocket map's clock then runs ahead of its source's (12 against 6 ticks a timer while it is empty), which the `portal-stamp` row now uses.** **Rig round 6 ended `inconclusive error-unknown` and the row was not settled; the cause is found (the dead map tick) and the row changed, UNPROVEN until a run.** The debug Labyrinth removes itself (its map component deletes a pocket map with no abductor obelisk and no colonist at the first map tick that is a multiple of 300), and the product kept ticking that disposed map for the rest of the timer (6 to 7 ticks at Superfast): `TempTerrainManager.Tick` read `t.Map` of a wall (null after the removal) on each of those ticks with Odyssey. The fix stops the batch after a tick that removed the map (`TickPatch.TickTickable`) and skips, for a map that is gone (disposed or no longer in `Find.Maps`, `AsyncTimeComp.MapGone`), the map sessions, the storyteller, the story watcher, the quest tick, `MapPostTick`, and (checked again after `MapPostTick`) the post tick visuals, the manager updates and the nothing-happening cache (`AsyncTimeComp.Tick`). The row now makes two Labyrinths in leg 0 (A running at speed 3, at +0 and +7: each removes itself at its own first map tick that is a multiple of 300, so one removal is very likely not on the last tick of its timer's batch) and expects `next-map-id` above its kept value (the map was made) and `pocket-count` back at 0 at +400 timers plus the end `expect-no-error`; the legs 1 to 3 use the debug Undercave (`Undercave`, which does not remove itself) because the Labyrinth is gone before they read. The control for leg 0 is the branch head with the client hunks of the fix reverted (the `TickPatch.TickTickable` break and the `AsyncTimeComp.Tick` `!MapGone` guards), keeping the harness and the driver (`a671472c` has no `next-map-id`): red on the `NullReferenceException` in `TempTerrainManager.Tick` on both roles, up to 6 lines per removal, found by the end `expect-no-error`. A green control is still possible (a removal that happens on the last tick of its batch has no further tick to fail on): rerun it before reading the build as clean. | Leg 0: A, with its map running (speed 3), makes two Labyrinths (+0 and +7); at +0 (before the action) both roles keep `next-map-id` (`*>idBefore`) and at +400 read `next-map-id` `>$idBefore` (a map was made; at least one: the row does not count both) and `pocket-count` 0 (vanilla removed it). Leg 1: A makes an Undercave pocket map at +600; each role looks at its own map again 300 timers later (the debug action sets every PC's current map to the new map); at +1,200 both roles hold the leg precondition `first-pocket-made` (`pocket-count 1`) and check `pocket-speed Superfast/Superfast` and `pocket-clock ticks=same,date=same`. Leg 2: A pauses its map (speed 0; A's map has no resume watcher in this row), makes another Undercave, and both roles check `Paused/Paused` and the same clock (`second-pocket-made`); A resumes. Leg 3: B, whose colony was made at tick zero (a start tick of its own), makes an Undercave from its own running map: `Superfast/Superfast` and the same clock (`third-pocket-made`). The digests are compared the whole run. | A pocket map that starts paused (0.1.2): legs 1 and 3 read `Paused/Superfast`. A pocket map that starts at one fixed speed: leg 2 reads `Normal/Paused` (leg 1 passes on a fixed speed that happens to be the source's, which is why the paused leg is there). A pocket map on the context's clock: every leg reads `ticks=-N,date=-N`. A pocket map on the source's clock but the world's start tick (the labyrinth's long event, outside any map bracket): only leg 3 sees it, as `date=<delta>`, because A's colony shares the world's start tick. No pocket map made (wrong def name or label): `inconclusive` when no check failed; here the reads then fail too, as `none`. The plan's last claim, a pawn that moves into the pocket map keeps sane stamps, is the row `portal-stamp` (below): a harness debug action does the despawn and spawn of `JobDriver_EnterPortal`, so no `pocket-enter` verb is needed. | The branch head with the client hunks of the dead map tick fix reverted (leg 0: the `TempTerrainManager.Tick` NRE), the parent of `bb927e43` (M1, the speed), the parent of `9d5b4f4e` (the clock) and the parent of `51795380` (the date): each is red on the legs named above; or the branch head with `MapSetup.CreateAsyncTimeCompForMap` giving `TimeSpeed.Paused` to every map. | the `devaction` events (`generatepocketmap...` four times from A and once from B: two Labyrinths, three Undercaves), the `view-map` steps, the `precondition` events (`ok=true`), the `check` lines at +400, +1,200, +2,400 and +3,600 on both roles. |
| v0.1.3 `portal-stamp` (direct map to map move, `feat/v013-portal-stamps`) | `dlc-two-colony`, `run portal-stamp --seed dlc-two-colony --debugmode` (9,000 timers; Anomaly for the pocket map, as in the pocket row). Unproven until a rig run. | A makes an Undercave pocket map at +0 (every role looks at its own map again at +300). At +2,400 both roles hold the leg preconditions `pocket-made` (`pocket-count 1`) and `clocks-apart` (`portal-gap $aMap >=2000`: the empty pocket map runs at 12 ticks a timer against A's 6, so about 14,000 after 2,400 timers; a gap under 2,000 ends the row `inconclusive`, because a missing rebase cannot be told from noise). A sends `devaction harnessportalstamp` at +2,500 (the first colonist's `canSleepTick` is 100,000 ahead of A's clock) and `devaction harnessportalmove` at +2,800 (that pawn is despawned and spawned on the pocket map). At +3,100 both roles hold the leg precondition `pawn-moved` (`portal-move !none`), check `portal-move` = `kept` and record `portal-raw` with `*`; at +3,700 they check `portal-move` = `kept` again. The digests are compared the whole run; the end check is `unknown` (vanilla's pocket exit line is known). | A product that rebases a direct map to map move reads `kept` on both roles: the stamp's distance from the pawn's map clock is the same before and after. A pawn that no one moved or no pocket map reads `none` (`pawn-moved` or `pocket-made` unmet: `inconclusive`). | `int/v0.1.3` without the fix (no rebase in the spawn postfix for a pawn whose `lastMap` is set): both roles fail `portal-move` at +3,100 and +3,700 with `expected kept, read off-by=-<gap>,gap=<gap>` (the gap is the two clocks' distance, thousands of ticks), `portal-raw` agrees on both roles and the digests stay equal: a check failure, not a desync. | the `devaction` events (`generatepocketmap...` once, `harnessportalstamp`, `harnessportalmove`), the `precondition` events (`ok=true`: `pocket-made`, `clocks-apart`, `pawn-moved`), the `check` lines `portal-move` at +3,100 and +3,700 and `portal-raw` at +3,100 on both roles. |
| R-BIO-VAT `dlc-bio-vat` | `dlc-two-colony`, `run dlc-bio-vat --seed dlc-two-colony --debugmode --mixed` (9,000 timers; A windowed for the vat's gizmo). The plan's V1 to V3 (the vat tasks of the plan, not the viewer-count rows `vtr-rejoin` and `vtr-rejoin-long`, which exist), changed where the cursor rule or the unverified points asked for it. | A (god mode, all research) builds a `GrowthVat` at +300 and a `VanometricPowerCell` at +400 with `build-free` and both roles bind the vat at +600 (a build is a synced command, so two `build-free` steps in one timer both chose the first free cell, 58,60, and in god mode the second placement wiped the first: rig round 6 ended `error plan` at the bind, `no spawned GrowthVat`; each step now waits for the command of the one before it). Leg preconditions at +900: `vat-built`, `vat-powered` (the cell must reach the vat: placed at the first free cells from the map's centre, in reach of the seed's power net: unverified), `vat-empty`. A runs `vat-enter $child $vat` at +1,000; at +1,900 both roles keep `vat-occupied` (`*>entered`) and hold the leg precondition `child-in-vat` (`occupied:<child>`). A clicks the vat's debug gizmo `DEV: Advance 1 year` (`gizmo-click-soft ... year`) three times, 300 timers apart: three years from a child of nine to twelve cross the growth birthday of 10, from ten to thirteen the one of 13, so a growth moment letter comes whatever the child's age (the plan's one click may cross none: unverified). At +3,200 and +3,800 both roles check `growth-session $child $entered`. Dropped from the plan: its `growth-option` reads (A 1, B 0), the owner rule of the colony bar option, which R-BIO2 proves and the vat does not touch. | A growth moment session that reads the pawn's `Map` instead of `MapHeld` (the v0.1.0 fix `52d6104b` undone): a child in a vat has no `Map`, so no session starts and `growth-session` reads 0 on both roles (and the session code logs an error, which the end check sees). A child that never entered (a vat that is unpowered, not built, or that refuses the child: a colonist under 18 is needed): `inconclusive` when no check failed, because `$entered` is 0 and no session is expected; the legs say which. | The branch head with the three `MapHeld` reads of `GrowthMomentSession` (`Create`, `IsActive`, `GetSessionFor`) put back to `Map`, or `git revert 52d6104b` on a scratch branch (whether it applies to the current file is unverified; the hand edit does the same): no session on both roles. | `built` events for the vat and the cell, `vat-enter` (or the `vat-enter-possible` precondition with its reason), `gizmoclick` events (`DEV: Advance 1 year`, or the `gizmo-present` precondition), the `precondition` events, the `check` lines at +3,200 and +3,800. After the row has run green on the branch head and red on the control build, the friends' guide line "do not put a child aged 6, 9 or 12 into a growth vat" is the lead's to remove (the guide is outside the repository). |

The patch reads of the other rows are checks inside those rows where a silent patch failure would otherwise read as a product defect
(each row says which); this row is the one place that names all of them.

### The rows in one place

All run on rig A after a build of the branch head (the row names are in `Scenarios.AllNames`; `mp-harness run <row> ...`). "Control" is the one-line change that must make the row RED; each is named in full in the row's own line above.

| Row | Command | Expected | Control build |
|---|---|---|---|
| `dlc-patches` | `run dlc-patches --seed dlc-two-colony` | pass: seven `patch ... ok` on each role | `RitualObligationClock` expecting 2 reads: `off:replaced+original-gone` |
| `ritual-new-colony` | `run ritual-new-colony --seed mf` | pass: `ritual-gaps newest none` on both roles | the `NotifyGameStarted` loop of `FactionCreator.InitNewGame` removed |
| `ritual-repair` | `run ritual-repair --seed dlc-two-colony` | pass, or `inconclusive` (`a-colony-has-gaps`, `a-phase-early`) on a seed whose colonies hold their obligations | `RitualObligationRepair.Postfix` returning at its first line |
| `ritual-funeral` | `run ritual-funeral --seed dlc-two-colony-gap --debugmode` | pass; ages 0 to 20,000 on both roles | `ClockStamps.WorldClock` returning `tm.TicksGame` |
| `dlc-scanner` | `run dlc-scanner --seed dlc-two-colony-gap --debugmode --mixed` | pass: remaining 470,000 to 600,000 at +1,500 and +2,400 | `OrbitalScannerClock.Postfix` taking the world clock as the context clock |
| `dlc-archon-block` | `run dlc-archon-block --seed dlc-two-colony --debugmode` | pass; `inconclusive` (`quest-made`) when the debug generator makes no quest | `ArchonexusAcceptCancel.Prefix` returning `true` first |
| `dlc-orbit-block` | `run dlc-orbit-block --seed two-colony-trade` (the seed with the gift rows' pods) | pass; `inconclusive` (`launch-possible`) with no orbit location or no range | `OrbitTravelCancel.Prefix` returning `true` first |
| `dlc-gravship-block` | `run dlc-gravship-block --seed mf` | pass | the block at the top of `FactionCreator.CreateFaction` removed |
| `dlc-pocket` | `run dlc-pocket --seed dlc-two-colony --debugmode` | pass | `MapSetup.CreateAsyncTimeCompForMap` giving `TimeSpeed.Paused` to every map |
| `portal-stamp` | `run portal-stamp --seed dlc-two-colony --debugmode` | pass: `portal-move kept` at +3,100 and +3,700 on both roles; `inconclusive` (`clocks-apart`) when the pocket map did not run apart | `int/v0.1.3` without the stamp rebase on a direct move: `fail`, `off-by=-<gap>,gap=<gap>` on both roles, digests equal |
| `upgrade-012` | `run upgrade-012 --seed two-colony-012 --debugmode` (a world saved by 0.1.2 and edited by `derive-upgrade-seed`; "The upgrade row") | pass; `inconclusive` (`precondition`) when the world default is not Peaceful and Cassandra; refused when the seed was saved by this tree's 0.1.3 line or not derived | a tree that resets every colony to the world default at a load (B reads Cassandra/Peaceful), a tree without `PinAfterLoad` (A's classic mortars read true) |
| `dlc-bio-vat` | `run dlc-bio-vat --seed dlc-two-colony --debugmode --mixed` | pass; `inconclusive` when the child never enters the vat | the `MapHeld` reads of `GrowthMomentSession` put back to `Map` |

**Against the plan.** `R-IDEO-NEWCOLONY` is a row of its own (the plan edited `second-colony`); `R-IDEO2-BLOCK`, `R-ANO12-POCKET` and `R-BIO-VAT` follow the plan with the changes in their lines. The plan's V1 to V3 are the vat tasks (not the viewer-count rows, `vtr-rejoin` and `vtr-rejoin-long`, which exist and are not repeated). New rows the plan did not have: `dlc-patches`, `ritual-repair`, `ritual-funeral`, `dlc-scanner` (the plan dropped it: the world's tick cannot be made to call the scanner), `dlc-orbit-block` and `dlc-gravship-block` (the plan had no row: no verb picked an orbit destination or named a scenario in the command).

**Where the rig's own limits meet the rows.** A leg precondition ends a run `inconclusive` only when no check failed. Each row that has one is written so a fact that did not come about leaves no check failing (the reads compare with a reading kept once the fact came about, or read a number that is 0 when there is nothing), except where a row says otherwise: `ritual-new-colony` with a preset that has neither ceremony fails with `no-ritual` and the preset is the one thing the first run settles.

### What stays a hand check, and what is BLOCKED

- **BLOCKED, ODY-9, the scanner's world-tick case.** `OrbitalScannerWorldComponent` calls `ReceiveSignal` in the world's tick at random (`Rand.MTBEventOccurs`). No existing synced method calls it there (the debug gizmo is a map command, where the two clocks agree). The hook: a debug-only synced world command that calls `CompOrbitalScanner.ReceiveSignal` in the world tick's context (a new sync handler: a product change, so not built here). Hand check meanwhile: a powered scanner on a map behind the world (`dlc-timejump` leaves the maps behind); when the world's own random signal comes (or with the hook), the inspect string's remaining time and the arrival agree, on both PCs.
- **ANO-12, a pawn that walks into the pocket map.** The row `portal-stamp` covers the move itself (a despawn and a spawn on the pocket map by a synced debug action, the two calls of `JobDriver_EnterPortal`). What stays by hand: the job itself (a colonist ordered into a real portal walks to it and enters) and the other direct moves (`SkipUtility.SkipTo` of the labyrinth and the metal hell, the gravship): take a colonist with a cooldown on its ability and a sleep stamp through each from a map whose clock differs from the destination's, and check the cooldown and the sleep timer read sane.
- **A map that removes itself in its own tick, at a faster speed (the dead map tick fix).** The rig row `dlc-pocket` leg 0 covers the debug Labyrinth only. Hand checks, both with Odyssey and with no error in the log of any PC: (1) a real labyrinth exit (the warped abductor obelisk, the pawns teleport out and `LabyrinthMapComponent` deletes the pocket map) at Superfast; (2) the void-node metal hell close at the end game (`CompVoidNode` embrace or disrupt, `CloseMetalHell` from a thing tick). Before the fix each logged `NullReferenceException` in `TempTerrainManager.Tick` once per extra tick of the closed map (the metal hell even at Normal).
- **ODY-12, a landing on a colony's own home map in orbit.** No seed has a colony whose home map is in orbit (the Gravship scenario's start). Hand check: host from a single-player Gravship-start save, send a shuttle down, land it back at the orbit home with unsafe actions off: the option is live and the landing works. `dlc-orbit-block` is `inconclusive` there by construction (a home map is no target of its forged launch).
- **ODY-12 and the layer key, two clients.** The refill of the generated orbit locations (`WorldComponent_LocationGenerator`) fires at the same world tick on both PCs: remove a generated orbit location on a game with unsafe actions on, and watch the log of both clients for the refill line at one tick. `patch layer-key ok` only says the key is replaced.
- **IDEO-2, the open ideo dialog.** `Dialog_ConfigureIdeo` opens only after an Archonexus accept that the server allowed (`allowUnsafeActions` on): accept the quest on one PC with the dialog left open and check that both PCs' ritual obligations and believer counts read the same after the next game day (`ritual-read` reads them).
- **The interface half of A1, O1 and S1** (the greyed Accept button, the dead orbit options, the red Gravship scenario in the list with its tooltip) has no rig verb: look at the Quests tab, the pod and shuttle menus and the Create colony list with unsafe actions off and on.
- **IDEO-4, where the join points fall in `ritual-repair`.** The join points are keyed on a watcher's first sighting, not on a tick; the `read` events `phase.m<id>` at the nearest `ritual-read` timers say how close to phase 30,000 each fell. A join point taken at the exact tick of the repair needs a rig action keyed on a read (the hook: a `ConsoleAfterRead` rig action, which the rig does not have).
- **The startup log, as a second view of the patches.** `dlc-patches` reads the patches; the log of a build whose patch failed also holds the product's own line: `IdeoDialogBlind (Ideo.RecacheColonistBelieverCount): expected 1 read of the ideo dialog, found N` (and the same for `FactionIdeosTracker.RecalculateIdeosBasedOnPlayerPawns`), `LocationGeneratorLayerKeyPatch: expected 1 call of object.GetHashCode in WorldComponent_LocationGenerator.WorldComponentTick, found N`, `RitualObligationClock (RitualObligation constructor): expected 1 TicksGame reads, found N`, `OrbitalScannerClock: CompOrbitalScanner has no field locateSignalTick`, `ARCHON-MOVE: the guard and its cancel are both off because ...`, `ORBIT-TRAVEL: the guard and its cancel are both off because ...`, and a `FAIL:` line of the startup patch check for a class that got no patch. They are written before the plan's `mark start`, which the rig's error check counts from, so only the `patch` reads see them in a run.
