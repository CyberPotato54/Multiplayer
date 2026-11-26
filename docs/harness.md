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

1. Build one commit: `wsl -e bash tools/harness/build.sh <full sha>`. It builds in a WSL clone
   and writes `<harness root>\builds\<short>\` with the mod (including the harness driver), the published standalone
   server, the published `mp-harness` and `build.txt`. `--force` replaces an existing build, `--root` and `--repo`
   move the folders. It throttles itself while a game or another busy process runs
   (`BUILD_THROTTLE_PATTERN`). `--repo` defaults to the
   repository that holds the script. WSL git cannot follow the link of a worktree made on Windows, so run the script
   from the main checkout, or give `--repo` with the main checkout's `/mnt/...` path.
2. Make the game copy once: `pwsh -NoProfile -File tools\harness\prepare-game.ps1`. It copies the Steam RimWorld install
   (without `Mods`) to `<harness root>\game\<version>`, adds Harmony and Prepatcher (commit `9fd1738`) and writes
   `harness.toml` when it is missing. It never starts the game and never touches the Steam folder.
3. Install the build into the copy: `mp-harness prepare-build <sha>`. It points `game\<version>\Mods\Multiplayer` at
   `builds\<sha>\mod`, so both instances of a run load one build.
4. Check the setup: `mp-harness selftest` (the registry guard, the process control and the slot locks on this PC) and
   `mp-harness status` (the limits, the game copy, the installed build, the guard and the registry; `--baseline`
   records the registry once the owner's game opens normally).

`harness.toml` keys:

| Key | Default | Meaning |
|---|---|---|
| `steamGame` | the template's path; set yours | The Steam install the copy is made from (`<Steam library>\steamapps\common\RimWorld`) |
| `maxInstances` | 2 | Most game instances at the same time |
| `priority` | `"BelowNormal"` | Process priority of game and server (`Idle`, `BelowNormal`, `Normal`) |
| `affinity` | 0 | CPU affinity mask of the instances; 0 sets none |
| `maxMinutes` | 15 | A batch run planned at most this long may start any time the guard allows |
| `ownerWindow` | `""` | Local time `HH:mm-HH:mm` (may cross midnight) for windowed, mixed and longer runs; empty means never |
| `busyProcesses` | the template's list; set yours | A run refuses to start while one of these runs |
| `concurrentRuns` | 1 | Runs that may run at the same time: 1, or 2 for two batch-only rig runs ("Two runs at once") |
| `phaseScale` | 1.0 | A number from 1 to 5 that multiplies the rig's phase limits (a role reaching `playing`, 120 s; a window that stands, 120 s) on a slower machine; the hang and paused limits keep their size, and so does the server's 30 s load limit (a server load that takes longer than that is not a slow machine's phase). `run.txt` records it as `phaseScale=`. |

Harness builds from before `concurrentRuns` refuse the key: `run` and `seed` stop with `harness.toml: unknown key
'concurrentRuns'`, and `status` and `prepare-build` stop on the same error. To run such a build, remove the line;
`concurrentRuns = 1` breaks it the same way. `prepare-game.ps1` writes the key as a comment only. `phaseScale` follows
the same rule: older builds refuse the key, and the template carries it as a comment.

Planned minutes are `ceil(ticks / 50 / 60) + 2` (S1's kinds are under "Planned minutes (G66)"). `--root <dir>` or the
variable `MP_HARNESS_ROOT` moves the harness root from its default (`RunLayout.cs`).

## Verbs and options

| Verb | What it does |
|---|---|
| `run <scenario>` | Runs a scenario with a server and two instances |
| `seed <name> [--force]` | Makes a seed replay zip with one instance (`plain`: multifaction off, async time off; `mf`: both on; `econ-a`: the economy colony A, `econ-a-sync` with async time off) |
| `facts <run folder> <seed name> [--export]` | Writes `seeds\<seed>\facts.txt` from the facts of the run's input seed and the run's `bind` events (roles `a`, `b` and `seed`); a run whose verdict is not `pass` is refused, as is a rig run without `verdict.json` and a seed run whose seed step did not finish ok. With `--export` it also writes the seed from the run's Saved folder (see the economy scenarios). It also sets the fact `beaconPowered` and the food facts (see the economy scenarios) |
| `status [--baseline]` | Prints the limits, the copy, the build, the guard and the registry; with `concurrentRuns = 2` also the slots and the registry session, and `--baseline` is refused while a session member lives |
| `selftest` | Checks the registry guard, the process control and the slot locks (Windows only) |
| `prepare-build <sha>` | Installs a built mod into the game copy; with `concurrentRuns = 2` it takes the exclusive slot and is refused while a run holds a slot |
| `modset import <name> [--workshop <dir>]` / `modset check <name>` | Copies the mods of a named mod set into the harness root and records their manifests; checks the copies against the manifests (see "Mod sets") |
| `clean [--older <N>d]` | Ends leftover processes of earlier runs; `--older` prunes old passing runs; refuses while a run holds the lock |
| `help` | Prints the usage |

Options of `run`: `--ticks N` (default 18000), `--speed 1|2|3` (default 3), `--mode Log|Report` (default `Report`),
`--seed <name>` (default `plain`), `--windowed` (both instances with a window), `--mixed` (A windowed, B batch),
`--password` (the server gets a password, nobody supplies it), `--debugmode` (the economy scenarios and `hosted`: the server
writes `debugMode = true` and `devModeScope = "Everyone"`, and `profile.debugMode` in `verdict.json` is true),
`--build <sha>` (rig scenarios: the run refuses unless that build is installed), `--exclusive` (with
`concurrentRuns = 2`: the run takes the exclusive slot), `--modset <name>` (rig scenarios and `hosted`: both instances
load the named mod set, see "Mod sets") and `--root <dir>`. The options that slice S1 adds are in
"`compare`, `export-seed`, `replay` and the new options". `--fuzz` belongs to slice S2 and prints so.
`--server-autosave M` (rig scenarios, 1 to 120) turns on the server's autosave of item 8a: the server's `settings.toml`
ends with the table `[history]` and `autosaveMinutes = M`, written after the scenario's own tables. The server then
starts a join point every M x 3,600 timer ticks, counted from the last completed one, and its timing line in
`server.log` names the cause `autosave`. The clients' own autosave stays as the scenario sets it (`autosaveInterval = 0`
in every scenario but `autosave`).

Scenarios: `pair-run`, `fault-trace`, `fault-count`, `joinpoint`, `autosave`, `rejoin`, `restart`, `lag-stall`,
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
| `run pair-run` | pass | pass, 342 s; B compared 571 of 571 windows |
| `run pair-run --seed mf` | pass | pass, 339 s; B joined through the `join-faction` verb, so no faction window could open; no window besides `Dialog_MessageBox` appeared |
| `run fault-trace` | desync (`monitor`, `client`) | desync, 96 s; first difference in the window at tick 2971; B's zip holds `local_traces.txt` and `host_traces.txt` |
| `run fault-trace --mode Log` | desync (`monitor`) | desync, reason `Trace hashes don't match` |
| `run fault-count` | desync | desync, `Wrong random state for the world` at tick 2971 |
| `run fault-count --mode Log` | desync (`monitor`) | desync, the same reason |
| `run joinpoint` | pass | pass, 344 s; 9 console lines and 9 `Join point started` lines, each within 0.031 s |
| `run autosave` | pass | pass, 341 s; 3 join points about 126 s apart |
| `run rejoin` | pass | `inconclusive` (`paused`) before the speed command after the return; rerun pending |
| `run restart` | pass | `inconclusive` (`paused`) before the speed command after the return; rerun pending |
| `run replay-twice` | pass | pass, 28 s; registry note `restored 8 values` |
| `run pair-run --password` | error (`window`) | error, 149 s; the detail names `LoginWindow` |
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
  and names `ConnectingWindow` last, also when the window limit fires on it first.
- The windowed rates of `--mixed` and `--windowed` are not measured yet.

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
leaves the window to a person. The `split-open caravanId` verb opens the game's split dialog for the caravan, as its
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
| `create-faction name [Def:count]` | the sidebar's flow; the item joins the first starting pawn's possessions (stacks of at most the def's stack limit) and travels in the synced `CreateFaction` command | `colony` |
| `resume-paused mapId\|world\|all speed` | finishes at once; a watcher sends `speed` again for the map (or the world) when its `DesiredTimeSpeed` reads Paused, once per pause; `all` (async seeds only, and no `speed 0 <map>` hold from the other role) keeps one watcher per open map, adding one for each map that opens later | `letterpause` (`map`, `mapTicks`, `timer`, `letter`) |
| Command | Seed | Expected |
|---|---|---|
| `run stock-read --seed two-colony-trade --debugmode` (`--mixed` adds `stock-open` on A) | `two-colony-trade` | pass; B's last `stock` line `settlements=1`, `groups` at least 6, `failed=0`; the `guard` count is reported |
| `run stock-paused --seed two-colony-trade --debugmode` (async seed only) | `two-colony-trade` | Beacon half on A: A makes a stockpile over its beacon's goods at 3,000 and deconstructs its `VanometricPowerCell` at 3,600; B checks `expect-stock <aFaction> 1 0` (the readout alone, which every build passes) at 4,100 only, and `expect-stock <aFaction> 1 1 1` at 4,100, 5,400 and 9,600. Readout half on B: B makes a stockpile over its survival meals at 3,000 and pauses its own map at 4,200; the join point comes at 4,500 and B's rejoin at 9,000, after which B holds its map at speed 0; A checks `expect-stock <bFaction> 1 0` at 4,100 (B's map still runs: the goods form of the stockpile verb counts, on every build), at 5,400 (after the join point) and at 9,600 (after the rejoin). A's watcher covers A's map only. The first player faction's counter is refreshed at load, so A is never the away colony. Pass: all seven checks true, digests equal, no new error line. Red: the build `8b9cd1ab2b3dc576d391ed18f4d9fb715781d212` holds the rig pieces of this row on next's product code (the harness verbs, the scenario and the `stock` event; `Mp.StockCounts` reports -1 for `beacons` and `unpowered`). On it the two checks at 4,100 that read the readout alone pass, and five fail: the three `1 1 1` checks of B (the dark beacon is skipped, and unpowered reads -1) and the 5,400 and 9,600 checks of A (B's paused map reads readout 0). Build and run it with `wsl -e bash tools/harness/build.sh 8b9cd1ab2b3dc576d391ed18f4d9fb715781d212`, `mp-harness prepare-build 8b9cd1ab2b3dc576d391ed18f4d9fb715781d212` and `mp-harness run stock-paused --seed two-colony-trade --debugmode --build 8b9cd1ab2b3dc576d391ed18f4d9fb715781d212`; the green run is the same command on the branch head |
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
| `inconclusive` | 2 | `coverage`, `paused`, `slow`, `stopped`, `owners-game`, `loglimit`, `error-unknown`, `error-one-sided`, `sim-error-one-sided`, joined with commas |
| `error` | 3 | `start`, `hang`, `window`, `plan`, `version`, `crash`, `replay-missing` |
| `fail` | 5 | `check` (a check event of the scenario had `ok=false`; the detail is `<role>: <text>` of the first) |
| refused by the guard | 4 | the lines of the refusal |

- The order is: findings (`desync`), the rig errors (`error`), `inconclusive`, a failed check (`fail`), `pass`. A run that
  ends `error` or `inconclusive` while checks failed keeps that result and its detail gains `; <n> checks failed`, so a
  check that failed because the run paused or hung never reads as a product failure. Only a run that ended cleanly,
  with every window compared and no unknown error, can be `fail`. A check line without `ok=true` counts as failed.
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
  no install happens while a run holds a slot. A workflow in a batch slot passes `run --build <sha>` on every run,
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

The list holds eight lines: the texture atlas failure and the missing shader on the null graphics device, the Prepatcher
reflection-only assembly, the resolution line `Resolution too small (0x0), resetting UI scale to 1.5.` (or `... to 1.`;
one line per start of a joining instance; the instances that host a seed do not print it), the server's `SendRaw()`
line when a client leaves, the control channel line, the `Verse.Text` line above and the server's `Faction memory:
Owned, and no colony has a member.` line, which an Owned server prints at each start or reload while no colony has a
member (a fresh Owned server at its first start; by design; the list cannot tell a first start from a
later one). The server writes the control channel line at every start on Windows: `Control channel not started: the
control channel does not run on Windows.` A run whose only unknown server error is a Windows line of this kind is
`inconclusive` and no harness bug: propose the line to the owner.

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

Options of `replay`: `--ticks N` (default 18,000), `--speed 1..4` (default 3), `--sample K`, `--twice` (the replay runs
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
`<Steam library>\steamapps\workshop\content\294100` unless `--workshop` says otherwise), checks that its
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
rwmt.MultiplayerCompatibility | T:\rwmp-probe\modsets\listB-src\MultiplayerCompatibility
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

- `expect-archive factionId kind target min [max] [since:<game tick>]` counts the entries of that faction's archive
  (its `factionData` entry, or the installed archive) of `kind` (`message`, `letter`, `dialog` or `any`) whose look
  targets name `target` (`caravan:<world object id>`, `map:<map uniqueID>`, `thing:<thingIDNumber>` or `any`). With
  `since:<n>` (always the last argument) it counts only the entries created at or after game tick n
  (`IArchivable.CreatedTicksGame`: a message's `startingTick`, a letter's `arrivalTick`, a dialog's `createdTick`), the
  rule of `archive-census` below. It holds when the count lies in min to max. A missing archive counts 0 and the text
  says so; a bad argument fails the step. It writes one `check` event, text like
  `faction 16 archive: expected 1 or more message naming caravan:13, found 0`, or with a bound
  `faction 17 archive: expected 0 to 0 message naming caravan:13 since tick 218542, found 0`.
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
(`world-view nomap`) before the command and keeps it that way. This is an open finding on any build: a synced
"Do incident" or "Add Game Condition" while players view different things diverges.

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
| `devaction label [child ...] [at x,z \| pawn id] [map id \| world]` | Runs one vanilla debug action as this PC's synced debug command. The node is resolved on the sender first: the top label without spaces and in lower case, with or without its `...` and its tool prefix `T: `; each child token by the same normalization, a trailing ` [...]` group dropped (`500points` names "500 points [not now]"). A path that does not resolve, that two children match, or that ends on a node with children fails the step before anything is sent (the refusal lists the first 12 children). World scope: an Action node, sent with no map; needs no current map. Map scope (the viewed map, or `map id`, which must be the current map): sent at `at x,z` or the map's center; refused in the world view. A pawn tool needs `pawn id`: the verb first pins the pawn with "T: Toggle Movement" (resending only when the pawn stands on another cell or 600 timers after a send, at most 20 sends), then sends the tool at the pawn's cell; the pin stays on. Writes `devactionsent` (and `devactionpin` per pin send) |
| `expect-quest root factionId\|any min [max] [map:id]` | Counts the quests of the QuestScriptDef whose colony is the faction, by the important quest gate's rule (`QuestOwners.ColonyOf`: W3's record when it is a real colony, else the first real colony owning a map parent its parts name, else the faction of its spawn parts' pawn; no colony in a game without multifaction; `any`: every quest), with `map:` only those with a part whose MapParent field holds that map. One `check` event |
| `quest-clock root mapId signal` | Watches the first quest of the root that appears after the step; when its offer expires, checks that it expired within 2 ticks of `acceptanceExpireTick` on the map's clock, and raises `signal` |
| `expect-no-error` | Drains the error queue and checks that no error was logged since the last `mark` step (since the process started without one, so every DLC plan marks `start` once it plays, the plan after a return too). Known errors count too |
| `expect-read key subject expected` | Reads one value on this PC and checks it textually; `*` as expected records the value in the check text and always holds; `*>name` does the same and also binds the value to `$name`, so a later `expect-read` can take `$name` as its expected text and the check fails when the two readings differ (`wait-read` does not take `*>`). Keys below |
| `wait-read key subject expected signal` | Raises `signal` (bound to the timer) the first time the read equals `expected`; writes `readmatch` |
| `view-map mapId [x,z]` | The player's map switch with a camera jump (the map's center without a cell) |
| `bind-thing name ThingDef mapId [newest\|oldest]` | Binds `$name` to the newest (default) or oldest spawned thing of the def on the map |
| `animal-column forage\|dig pawnId on\|off` | The Animals tab's checkbox: the column worker's `SetValue` |
| `fish-zone mapId cells` | Designates a fishing zone of up to `cells` cells, sets "Pause when satisfied" through the synced field and binds `$fishZone` |
| `fish-tab zoneId seconds` | Stands for an open fishing tab: every frame for that many seconds reads `PausedDueToResourceCount` and calls `RecheckPausedDueToResourceCount` on this PC; writes `fishtabend` |
| `save-menu name` | The Escape menu's save (`SaveGameWindow.Accept`, bound by name); writes `savemenu` with `file=yes\|no` 10 s later |
| `order-job pawnId JobDef targetId` | The player's job order |
| `gizmo-click thingId word` | Clicks the one command whose label holds the word; fails when it is disabled |
| `dialog-option windowType index` | Answers the topmost `Dialog_NodeTree` (option `index`) or `Dialog_MessageBox` (button A 0, B 1) |
| `expect-gizmo thingId word enabled\|disabled\|absent` | Judges the command; the text carries its `disabledReason` |
| `expect-option thingId pawnId word live\|dead\|absent` | Judges the float menu option the pawn gets on the thing's cell |
| `psychic-ritual spotId PsychicRitualDef` | Creates the fork's synced psychic ritual session at the spot and starts it with its default roles |
| `forge-pilot pawnId consoleId` | What a modified client could send while the server forbids gravships: `pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.PilotConsole, console))` from the interface, without the float menu option. The mod syncs that method, so it runs as a command on every PC, where cancel point C1 (GRAV-PILOT) sees it; the option's guard never runs. The thing must carry `CompPilotConsole` and stand on the pawn's map. Writes `forged` (`verb`, `pawn`, `job`, `target`, `timer`) |
| `forge-activate pawnId monolithId` | The job vanilla's `OrderActivation` orders (`Building_VoidMonolith.cs:571-579`): `ActivateMonolith` with the monolith as its only target (1.6.4871 sets no activation item there), sent through the same ordered job sync. `OrderActivation` itself is no sync method, so the verb never calls it: it would run on one PC and desync. Cancel point C2(b) (MONO-AWAKEN) skips it while the server forbids it and the next level is VoidAwakened. Writes `forged` |
| `queue-incident factionId mapId delayTicks IncidentDef` | Queues the incident for the map in the faction's own queue (its `FactionWorldData` storyteller) through the client's debug-only synced `QueuedIncidentDebug.QueueIncident`, so every PC queues the same entry. The game has no synced way to queue an incident and a local `Add` desyncs, so 5709 carries this one method; the server drops it without dev mode rights. It is a world command: the fire tick is the world's `TicksGame` plus the delay (0 to 600,000), and the client's Add prefix moves it onto the map's clock. The parms are the def's `DefaultParmsNow` for the map, forced. Writes `queueincident` with the queue's entry count before the send |

Read keys: `anomaly-level -` (level def), `forage id`, `dig id` (`true`/`false`), `thing-cell id` (`x,z` or `gone`),
`map-held id` (map id or `none`), `window TypeName` (count of open windows), `ransom-letters pawnId` (ransom demands
over every faction archive naming the pawn), `ransom-target n` (the kidnapped pawn of the n-th demand, oldest first, or
`none`), `goodwill a:b`, `world-ticks -` (`TicksGame/worldTicks`), `growth-session pawnId` (`1`/`0`, every map's and the
world's sessions), `fish-pause zoneId` (`pausedDueToResourceCount/lastPauseCheckTicks`, read from the fields; the map
digest does not hold them), `quests root` (count), `unsafe-actions -` (`on`/`off`: the server's allowUnsafeActions as
this PC's world holds it), `cancels id` (how often this process logged the cancel line `Unsafe action <id> was
cancelled: the server does not allow it.` of an unsafe action id such as `MONO-AWAKEN`), `job-count JobDef` (the spawned
pawns on every map whose current or queued job is of the def), `queue factionId` (the faction's own incident queue in
its order, each entry `def@target@fireTick` with `@tried` for an entry that tried to fire, the target a map id, `world`,
`caravan` or `none`, joined by commas; `empty`; `none` without the faction's data), `queue factionId:IncidentDef`
(the count of that def's entries: `1` while one waits, `0` once it has gone), `map-ticks mapId` (the map's own
`mapTicks`, or `gone`).

The cancel line is a `Log.Message`. The driver turns it into a `logmark` event (`LogMarks`), so `events.log` shows when
each PC logged it, and the read key `cancels` counts those lines. The error watch counts only errors, exceptions and
asserts, so `expect-no-error` holds with the cancel lines and needs no exclusion for them.

### The view rule

"Do incident" fires at `GetTarget()`: the world while `WorldRendererUtility.WorldSelected`, else `Find.CurrentMap`. The
world view is each PC's own and a map command does not change it, so a PC in the world view fires a map incident at the
world. Every DLC row therefore puts **every role** on its own map (`world-view off`, `view-map`) before a map-scoped
`devaction` of either role, and in the world view with no map (`world-view nomap`) before a world-scoped one.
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
| `incrementtime` | "Increment time..." (PlayingOnMap) | `1hour`, `6hours`, `12hours`, `1day`, `15days` | world |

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

Copy both seeds to rig B's `seeds\`.

### The rows

All rows run on `dlc-two-colony` but `dlc-seed` (two-colony-trade), `dlc-day6` (dlc-two-colony), `dlc-quest1`
(dlc-day6) and `dlc-save1` (`mf`); a row on another seed is refused. "Fix" is the integrated 5708 build, "control" is
`rig/dlc-ctl`.

| Row | Scenario | Expected on the fix | On the control |
|---|---|---|---|
| R-BIO1 | `dlc-bio1` | growth session for `$child`, then the kidnap: `growth-session 0`, `map-held none`, no error | fail: the session throws each map tick (error check) |
| R-BIO2 | `dlc-bio2` | `GrowthMomentWindow` 1 on A, 0 on B | fail: the window opens on both |
| R-ANO4 | `dlc-ano4` | the corpse's cell equal in both roles' check texts at each timer; digests equal | the corpse moves on B only |
| R-ANO6 | `dlc-ano6` (spike) | the ritual starts and ends with no error | the hold throws on a whole stack |
| R-MONO1 | `dlc-mono1` | B rejoins with the dialog pending; both reach Stirring | B's load fails |
| R-MONO2 | `dlc-mono2` | the sightstealer letter in both History views | the letter differs |
| R-MONO3 | `dlc-mono3` | digests equal through the pit gate | Map Rand differs |
| R-MONO-END | `dlc-mono-end` (windowed, operator) | Disrupted on both, credits on A only, no error | not run |
| Q1 spike | `dlc-timejump` | digests equal; the two `world-ticks` readings | n/a |
| R-RI2 | `dlc-ri2` | B's archive gets a letter, A's none | B gets none |
| R-QUEST1 | `dlc-quest1` | each colony has exactly one MechanoidSignal quest | the other colony has none |
| R-HOLD1 | `offline-hold` (unchanged) | its held hashes | passes |
| R-HOLD2 | `dlc-hold2` (repeat 3 times) | the quest's map is A's; B's held hashes equal | the pick may land on B |
| R-HOLD3 | `dlc-hold3` | the offer expires at its tick on B's map clock | expires early |
| R-ANIM | `dlc-anim` | `forage false` on both | B keeps `true` |
| R-FISH | `dlc-fish` | the `fish-pause` readings equal on both roles | A's tab rewrites the flags |
| R-RANSOM | `dlc-ransom` | one demand names the colonist; targets equal on both | the PCs pick differently |
| R-SAVE1 | `dlc-save1` | a join point follows the creation by itself (verdict join point count at least 1) | none |
| R-SAVE2 | `dlc-save2` | digests equal after the join point; `savemenu file=yes` | A's save differs |
| R-GUARD | `dlc-guard-off`, `dlc-guard-on` (windowed) | Activate disabled with the reason; enabled with the setting on | off half: enabled |
| R-UNSAFE-OFF-FORGED | `dlc-unsafe-forged` (rig A) | on the cancel signal `cancels MONO-AWAKEN 1`, `job-count ActivateMonolith 0` and `window Dialog_MessageBox 0`, 600 timers later the job and line counts again, and `anomaly-level Waking`, on both roles; digests equal; no error | not run (the read key `unsafe-actions` needs the 5709 game comp) |
| R-UNSAFE-RELOAD | `dlc-unsafe-reload` (rig A) | both flags read `off` after the reload; Activate disabled on A; the same three checks on both; after the join point and B's rejoin `unsafe-actions off` and `cancels MONO-AWAKEN 1` on both; digests equal; no error | not run (the same) |
| R-INCIDENT-OWNTICK | `incident-owntick` (5709) | the entry waits while B's map is paused, fires in B's map's tick after the resume; digests equal | see "Queued incident rows" |
| R-INCIDENT-HELD | `incident-held` (5709) | the entry waits through the hold and the join point, fires after B returns; B's held hashes equal | see "Queued incident rows" |

Not built: R-BIO1's return half (no caravan verb; Kidnap stands for the trip), R-TRADE (no writer of
`mindState.hasQuest`), R-GUARD's gravship half (needs an operator-made `dlc-gravship` seed: an Odyssey gravship start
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
  checks the Activate gizmo disabled and forges the activation, and both roles check the cancel as above. Each role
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

1. Whether the Animals tab has a table in batch mode (`animal-column` builds one with the tab's `CreateTable` if not).
2. The seed maps' fishable water and the Fishing research (`fish-zone` refuses without both); R-SAVE2 needs a river or
   coast map for the seasonal flood.
3. The monolith on map 0 of two-colony-trade (`bind-thing monolith` throws without it; then add it with
   `devaction spawnthing VoidMonolith at ...`); the corpse ThingDef (`UnnaturalCorpse_Human`); the `spawnthing` child
   label form; the ritual spot's label.
4. The monolith JobDef names (`InvestigateMonolith`, `ActivateMonolith` exist in `JobDefOf`); the persistent dialog's
   window type; the sightstealer letter def (`ThreatBig` is a guess).
5. Whether `SetLevel` raises the level's incidents; R-MONO-END's goodwill target (not checked yet).
6. The psychic ritual's default role assignment and the offering in the invoker's inventory; the ritual def
   (`SummonAnimals` is a guess).
7. The Q1 spike: whether a world "Increment time" keeps the world clock consistent (`world-ticks` before and after,
   digests). "Increment time" is a PlayingOnMap action, so it may be missing from the tree in the world view; then R-RI2
   is an owner check.
8. R-HOLD2 can pass on the control by chance (repeat it 3 times). Both hold rows generate `ThreatReward_Raid_Joiner`
   at `500points`, checked against the 1.6.4871 defs: it picks its map with `QuestNode_GetMap` (HELD-b), has listed
   map parts from generation (`QuestPart_PawnsArrive`, `QuestPart_Incident`; HELD-a) and an offer of 18,000 ticks.
   R-RI2's festival letter is a `NeutralEvent` letter; `expect-archive` cannot match a def, so the row counts any
   letter since the seed's start.
9. `expect-quest`'s colony for a quest that neither W3's record nor its parts give a colony (the text counts them as
   owner=none).
10. `quest-clock` reads the end in the first frame after the offer expires: at a high speed a frame holds several
    ticks, so a failure by a few ticks needs the row rerun at speed 1.
11. `expect-option` uses `FloatMenuMakerMap.GetOptions` for the pawn alone with the thing's map current.
12. The `*` readings (R-ANO4, R-FISH, R-RANSOM's second target, the time jump) are compared by reading both roles'
    check texts at the same timers: no verdict rule compares them yet.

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

1. Read the recorded queue: the entry is `ResourcePodCrash@<bMap>@F`. At ActAt + 3,000 A's map clock must be past F and
   B's map clock must still equal its ActAt reading (paused), below F. If A's clock is not past F the run does not test
   the skip (see the seed gap below): pause B's map longer before the queue and run again.
2. After the resume both roles' `map-ticks <bMap>` at `fired` are equal and at least F (a frame holds a few ticks at
   speed 3); `fired` comes after B's resume timer. The digests are equal.
3. Confirm the fire in both Player.logs: the incident tally's first-seen line `Incident ResourcePodCrash on a map of
   <B's faction> ran as ... (tick).`, and the pod's letter on B's map. A forced fire that fails (no drop cell) is
   dropped, since the entry has no retry window, and also reads 0.

**R-INCIDENT-HELD, `incident-held`** (18,000 ticks, dlc-hold2's frame: solo settings with `holdMaps = true`, B quits
with a quit save at 6,000 and returns about 60 s later). A hashes B's held map at 7,200 and 9,600, queues at 7,500,
checks `queue bF:ResourcePodCrash 1` and reads the queue at 7,800 (kept as `*>waiting`) and at 9,300 (expected
`$waiting`, so the check fails when it differs), around a console join point at 8,400. After B's return its map runs again; A and B's return plan wait for `fired` and record B's map clock; A marks
`settled` at the fire, so its end check leaves out the join point's reload. Operator steps:

1. The server log's join point lies between A's 7,800 and 9,300 checks, and both lie inside B's absence (as for
   dlc-hold2); else the 9,300 check is not after the join point: run again.
2. Both count checks read 1 and the 9,300 queue check holds (the verdict fails the run when the two queue readings
   differ): the join point carried the entry with its fire tick F. The held hashes are equal: nothing fired into the
   held map.
3. `fired` comes after B's return and its map's resume; `map-ticks <bMap>` at the fire is at least F and equal on A and
   on B's return plan; digests equal; the tally's `ran` line as in R-INCIDENT-OWNTICK.

**Seed gaps.** No seed fact holds the map clocks. `dlc-two-colony`'s map 1 was made by `second-colony`, and a new
colony map starts at mapTicks 0, so map 0 should lead map 1 by the world's age at that time; nothing checks it. The
OWNTICK row therefore records both clocks instead of assuming the lead (operator step 1). The HELD row's window
(B away from 6,000 past 9,600) is dlc-hold2's assumption, measured in wall time by the rig.

**On a control build** (5709 with lane I's three client commits reverted, this harness commit kept, since the verb's
synced method exists only from it): OWNTICK's count reads 0 by ActAt + 3,000 while B's map is still paused, because
the entry fired in A's map's tick or the world's. HELD's count reads 0 by 9,300: the world tick reached the entry and
the HELD-c rule dropped it.
