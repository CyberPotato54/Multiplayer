# Changelog

This fork's releases. The fork starts from upstream Multiplayer 0.11.5 (rwmt/Multiplayer, April 2026).

## v0.1.0 (protocol 5709), 2026-11-26

The first Workshop release:
[Multiplayer (LordRevan)](https://steamcommunity.com/sharedfiles/filedetails/?id=3845506957),
package id `LordRevan.Multiplayer`. Its build string is `0.1.0+` followed by the build id in
`deploy/release-build.txt`.

This upload replaces the first v0.1.0 upload to the same Workshop item, build 0.1.0+135baeb with protocol 5708. The
protocol number changed, so the server and every player update together. A server of this build refuses a game of
0.1.0+135baeb, and a 0.1.0+135baeb server refuses this build. Steam updates the mod by itself, and a game that is
behind the server gets `Update now` in the refusal window.

Server image: `ghcr.io/cyberpotato54/multiplayer:0.1.0` (linux/amd64 and linux/arm64), the dedicated server of this
build.
See `docs/hosting.md`.

It includes upstream's unreleased work since 0.11.5, credited to the RimWorld Multiplayer Team:
- faction colours (#951)
- the synced colonist bar order (#528)
- mod compatibility scores (#901)
- mod differences in the join window (#972)
- about 15 of their fixes

The sections from "Added" on list the first upload's changes against upstream 0.11.5, with the lines that this upload
changed brought up to date.

### New since the first upload (0.1.0+135baeb)

**Unsafe actions are enforced in every game**
- `allowUnsafeActions` is a shared world setting. The server sends its value to each player who joins and to everyone
  when a `reload` changes it, and the world save keeps it.
- While it is off, every game cancels the gravship launch and the void monolith's activation toward void awakening in
  the same way at the same tick: the pilot order, the launch ritual, the landing site picker and its confirmation, and
  the monolith's last activation step. A player with a modified client cannot get around it. Each game logs
  `Unsafe action <ID> was cancelled: the server does not allow it.`
- Turning it off ends a gravship launch that has not taken off. A map that waits for the launch confirmation or for a
  landing site stops waiting, and a launch ritual under way finishes without a launch. A gravship that has already
  taken off lands normally.
- At start the game checks that every cancel is in place and logs an error that names any that is not.
- A game of 0.1.0+135baeb would ignore the setting, so a server of this build refuses it by protocol number.

**One-click mods and the planned mod list**
- `Get the server's mods` on the join window's `Mod list` tab subscribes to the missing mods on the Workshop, waits for
  Steam with a row per mod, and then runs `Sync with server` by itself. When the Sync window names a problem, it does
  not start. The automatic Sync needs the server's `[mods] pin = "On"`. With the pin off, the `Mod list` tab keeps the `Subscribe to missing` button.
- The planned mod list: the owner copies an exported mod list (RimPy, `ModsConfig.xml` or an `.rml` file) to
  `/data/modlist-planned.xml`. The Workshop ids come from an admin's game and are kept in `/data/modlist-planned.ids`.
  Once every Workshop id came from an admin's game or the pinned list, friends get the planned mods at their next join:
  in the refusal window, in the join window of a server without the pin, or, when their mods already match and Steam
  runs, as a background offer. Their active mods stay as they are.
- `mods plan reload` reads the file again and `mods plan clear` removes it with its ids. `mods status` shows the planned
  list: its size, the mods with a Workshop id, whether it matches the pinned list, and the ids that did not come from an
  admin.

**Changed**
- The mod uses the game's own System.IO.Compression and no longer ships Microsoft's copy of the library.
- About.xml links the fork's repository, and the mod carries its Workshop item id.
- The server image builds for linux/amd64 and linux/arm64 from one Dockerfile.

**Fixed**
- A queued incident for a map fires only in that map's own tick, on that map's clock and random numbers. Before, the
  tick of another colony's map or of the world could fire it early, on the wrong clock. A paused or held map's
  incidents wait until it runs again. The queued map incidents of a 0.1.0+135baeb save are moved onto their maps'
  clocks once, at the first load. A removed map's incidents leave every colony's queue.
- Two colonies could desync over a colonist's joy activity. A queued incident for one colony's map could run in another
  map's tick and stamp stat values with that map's later tick. The game kept such values as fresh until an interface
  read on one PC replaced them. The game now recomputes a stat value stamped after its own tick, and interface reads
  leave the game's values alone.

**Security**
- Hosted games drop the command types that only the server sends. With one of them, a guest could give itself dev
  mode.

### Added

**Dedicated server**
- Standalone server in a locked-down container: uid 99, read-only, no capabilities, with digest-pinned base images.
- The world saves every minute, on stop and when the last player leaves. Quitting saves too. A damaged or
  half-written command log is repaired to a consistent point at start.
- World history: every join point is kept, with `saves` and `rollback <id> confirm`.
- Timed autosave, `shutdown <time>` with warnings, a console through `mpctl`, a status file, a health check, and
  webhooks in plain or Discord format.
- A data directory check at start, and timing lines in the log for join points, slow loops and clock stops.

**Accounts and control**
- Personal passwords (salted PBKDF2) and admins.
- Ban, unban and player commands, a join message, and settings reload by command or SIGHUP.
- Colony membership is remembered, with `faction` invites and leave.
- Mod pin: the server keeps the approved mod list, and only an admin can replace it.
- `allowUnsafeActions`, off by default: DLC actions that can't stay in step are greyed out, and every game cancels them.

**Separate colonies on one world**
- Each colony's speed is set by its own players. A colony is held while its players are away. An admin has `offline`
  and pause-all.
- A visit link gives two colonies one shared clock.
- Drop-pod goods belong to the map's colony. A stock view shows another colony's stockpiles.
- Letters, quests and news go to their colony. The History tab lists world news for everyone, and only the first answer
  to a letter counts.
- A new colony gets its own join point and a map size of 200, 225 or 250.
- `/note` and `/mail`.

**Joining and staying in sync**
- Reconnects by itself for 15 minutes. Resyncs by itself after a desync, at most three times.
- A server-side desync check reports to the players and keeps the evidence under `desyncs/`.
- Lag rule: the server stops waiting for a client that holds the clock, the chat names it, and the client catches up.
- A leave list shows caravans, pods and open dialogs before quitting. Dialogs that pause everyone have a Cancel button.
- Sync with server copies the server's Steam mods into `Mods`.
- The build is shown on the server list and the connect screen, with Update now.
- Own package id. With the original mod also active, the fork loads nothing and says so.
- Saved logins are encrypted with DPAPI on Windows. On other systems the file has mode 600.
- After Update now, the game joins the server by itself, or says Steam has not finished.
- Mods that list `rwmt.Multiplayer` as a dependency count it as met while the fork runs.
- A friend moving from the zip install gets their old settings carried over once and is offered removal of the old copy.
- Admins get the host's storyteller, dev mode and role text.

**Server owner tools**
- `mods status`, `mods pin`, `mods export` (writes `modlist.json`) and `mods plan reload|clear`. A `mods.mismatch`
  event names the first def type that differs.
- `syncstats`, history retention tiers, and the `[webhook]`, `[shutdown]`, `[onboarding]`, `[lag]` and `[offline]`
  settings tables.
- Webhook events, 12 entries by default, among them:
  - joins and leaves
  - desyncs
  - `note.posted`
  - `commandlog.failed` and `commandlog.recovered`
  - `joinpoint.stuck`
  - `world.size`
- `ServerProbe`, which checks that the server answers a joining game's handshake on its public address.

**Testing and release**
- `mp-harness` drives two real game clients against a server:
  - digests of the world compared tick by tick
  - save hashes and checkpoints
  - replay, rejoin, restart, join point, lag and DLC scenarios
  - verdicts judged by coverage and error rules
  Every release is qualified on it.
- The Workshop packager builds the content folder and the steamcmd VDF. The release scan checks licences, LAN
  addresses and email addresses.

### Fixed

About 65 bugs that players of 0.11.5 can hit. By type:

| Type | Bugs |
|---|---|
| desyncs | 25 |
| security | 14 |
| DLC (8 Anomaly, Biotech growth moments, fishing, ransom, the grav engine quest) | 11 |
| crashes, UI, joins and the server | 13 |

About 10 more were bugs in upstream's unreleased dedicated server. The worst:

- A friend who joined or reconnected desynced soon after.
  - Cause: map commands that arrived during the load were dropped or run twice, and a loaded log ran in a different
    order than live play.
- Memory grew with every join point, rejoin and resync, by up to 117 MB on a 250x250 map. The reload paths never
  disposed the game.
- Every save and reload grew immature plants by one step, so joiners drifted.
- After a rejoin in the same session, the storyteller picked a different incident on that PC. Tick caches were never
  reset.
- A server with a long mod list let nobody join. The mod list was read with a 32,767-byte limit.
- Two players answering one letter both took effect.
- An open void monolith investigation broke join points and joins.
- If the first player dropped during the join handshake, nobody could join until a server restart.

### Security

- Only logged-in players count toward max players.
- New connections:
  - a waiting room of 512 with 20 s, 180 s and 300 s deadlines
  - a per-address connection rate limit
- The shared password:
  - rate-limited, compared in fixed time and shared out per address
  - a reserve for known devices
- Per-player limits on rejoins, commands, chat, selections and pings.
- Packet buffers grow with the data that arrives.
- A server's config names can't write outside the client's temp folder. This bug was inherited from upstream.
- Without the mod pin, only an admin's join sets the admin-only and dev-only command lists.
- Faction ids below 0 are refused. Only the host or an admin moves another player.
- A held colony's assigned maps refuse orders from other colonies.
- Malformed input is refused or ignored: growth moment indexes, NaN frame times, oversized commands, uploads of more
  than 64 maps, and join point uploads from anyone but the issuer.
- Mod sync replaces only the copies it made.
- The server refuses the example settings' placeholder password and writes a bootstrap `settings.toml` with mode 600.

### Known limits

- The gravship launch and the void monolith's last step are greyed out until they stay in step.
- Friends learn of a new planned mod list at their next join only. A player who is in the game is not told.
