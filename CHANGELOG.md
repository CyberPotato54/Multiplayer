# Changelog

This fork's releases. The fork starts from upstream Multiplayer 0.11.5 (rwmt/Multiplayer, April 2026).

## v0.1.1 (protocol 5710), 2026-11-27

The login no longer sends a password. The protocol number changed, so the server and every player update together. A
game of 0.1.0 (protocol 5709) is refused before it sends a name.

**Login without passwords on the network**
- The game proves a password with a challenge and a proof (SCRAM-SHA-256 style). No password, server password, new
  password or device key crosses the network, and a recorded login cannot be replayed. The game also checks the server's
  proof. When it does not match, the game leaves with `The server did not prove that it holds this password. The game
  left without logging in.` The game also leaves on any join packet that arrives before the server has proved the
  password.
- A new password (a first set-up or a change) crosses the network sealed: a change with the account's current password,
  a first set-up with the server password. A person who knows the server password and records a first set-up can read
  that new verifier, and a verifier of the server password that leaks together with a recorded set-up does the same. The
  game refuses to set up a password on a server that has no server password.
- The server keeps verifiers for players' passwords and, once `settings.toml` holds `passwordVerifier`, for the server
  password. `players.toml` holds `scram-sha256$...` entries. The first start of 0.1.1 with accounts on rewrites the old
  entries and logs `Converted <n> password hashes in players.toml to login verifiers.` Nobody resets a password. A start
  with accounts off and a reload leave the old entries, so restart once after turning accounts on.
- A recorded login still allows offline guessing of a weak password. The strength rule makes that hopeless: the server
  password and every new own password need 12 or more characters and must not be a common password. An own password set
  before 0.1.1 that is shorter keeps working.
- The game traffic itself is not encrypted. After a correct login, a person in the middle who controls the connection
  can take over the session.
- The server makes `server-secret.bin` in the data directory at its first start (mode 600). Keep it in backups. A
  damaged one stops the start with a line that says so.
- Saved logins hold a key that works for one server only, in place of the typed password. The settings page counts and
  forgets them as before. A password saved by 0.1.0 is used once more and replaced by the key at the next accepted
  login. The set-up window no longer fills in the server password from a saved login, so a friend types it once.
- With accounts on, a mistyped password now counts on the name's lock record, because the device key opens only after a
  correct proof. A known device bypasses the lock of a name only with a correct password.
- The login window's advice line reads `Use 12 to 128 characters. A phrase of several words works well. Use a password
  that you use nowhere else.`
- Hosted games and the open bootstrap use the same login. The configurator sends the server password as a verifier,
  readable on the network: a person who records that upload and any later login with the server password can log in
  with the server password. The arbiter of a hosted game cannot join a hosted game that has a password, as before.

**The server password**
- `settings.toml` takes `passwordVerifier = "scram-sha256$..."` in place of `password`. `dotnet Server.dll
  --server-password` (`mpctl server-password` in the container) asks for the password without showing it and prints that
  line. It never writes the file and never shows the password again.
- A plain `password` still loads, so an update does not stop the server. The log says `settings.toml holds the server
  password in plain text. Replace it with passwordVerifier (dotnet Server.dll --server-password).` and, for a password
  of fewer than 12 characters or a common one, `The server password is shorter than 12 characters or a common password.
  Choose a new one.` Both keys at once, a verifier that does not parse and the placeholder stop the start.

**Quality of life**
- `server.started` names the build (`The server started on build <build>.`) and, while friends would be refused,
  adds `Friends can join after an admin's first join.` A new event `server.ready` (`Build <build> is ready. Friends
  can join.`) comes once per run, the first second friends would be admitted. The default webhook events cover it.
- When a server refuses a join because it waits for an admin's first join, the window offers `Keep trying`. Pressed,
  the game tries again every 30 seconds for up to 15 minutes and joins once the owner has joined. It works with a saved
  login and on a server without a password. A login typed with `Remember` ticked is saved at that refusal. After a
  login typed with `Remember` unticked, try again by hand.
- After a clean join to a standalone server over LiteNet, the main menu shows `Join <server name>` under Multiplayer. It
  joins with the saved login of that server. Hold Shift to see the login window. The server browser then opens on the
  Direct tab.
- The Desynced window and every Disconnected window have a `Make a report` button. It writes `report-<time>.zip` to
  `MpLogs` (the facts, the game log, the mod list and, for a desync, the newest desync file of this game run), opens the
  folder and copies one summary line to the clipboard. The game keeps the newest 10 reports. The zip holds no
  password, saved login or key. The game removes the port of the server you were on, and the port of any IPv4,
  bracketed IPv6, `localhost` or dotted host name address, from the game log and from the log inside the desync file.
  The game log may still hold your player name. The two lines
  that said "Tell the server owner" after automatic resync stops now say to make a report and send it.
- A player who is in the game now learns of a new planned mod list. When `modlist-planned.xml` is reloaded, or an
  admin's join verifies its Workshop ids, every playing player gets one chat line with the number of new and removed
  mods, and the webhook gets `mods.planned` (in the default events). The list at the start of the server is not
  announced, and neither is a list that matches the pin. This closes the 0.1.0 known limit that only a join told
  friends of a new list.
- `docker exec rimworld-mp mpctl status full` shows the host's state on one screen: the build and protocol, the uptime, the
  last join point, the pin, the planned list, accounts without a password, the history, desync incidents, the webhook
  host and the free space. An `Attention:` block names a setup that needs a look. `status --json` prints the same
  values as one JSON line for scripts. Both are for admins and the console. Plain `status` keeps its four lines for
  everyone.

**DLC fixes**
- A queued incident for a colony's map now waits in that colony's own queue. In a game with several colonies the world
  queued harbinger trees, void curiosity and the void monolith's level incidents in the spectator's queue, which never
  runs, so they never happened. From this version these Anomaly world events happen in a world with several colonies,
  each on its own colony, as in single player: the harbinger tree checks take the colonies in turn and skip a colony
  whose map is held, and void curiosity and the level incidents come to the monolith's colony.
- While a colony's map is held or paused, a second harbinger tree or void curiosity incident for that map is dropped
  when the first one is already due. Before, harbinger tree checks piled up and fired together at the map's first tick
  after the hold.
- An incident queued for a map that is gone is dropped. Removing a map clears its incidents from every colony's queue,
  also when a queue holds a damaged entry.
- At its first load on 0.1.1, a 0.1.0 world drops the colony map incidents that waited in the spectator's queue, since
  they never ran, and keeps one due harbinger tree or void curiosity incident per map. The log names both counts.
- When toxic wastepacks dissolve near another faction's settlement, the colony that left them there loses the
  goodwill, and a retaliation targets that colony. Before, the loss went to the spectator faction. Settlements of
  other colonies never take that loss. The nearest settlement of another faction takes it.
- A book ejected from a bookcase and apparel ejected from an outfit stand are forbidden, as in single player.
- Creating a colony no longer changes the world's list of custom xenotypes on one player's game only. The starting
  colonists keep their genes. Their custom xenotype stays out of the world's list, so wanderers and refugees do not use
  it.
- An open quest offer on a colony whose clock differs from the world's now shows and expires by that colony's clock.
  The Quests tab, the Accept button and the storyteller read the same time left as the colony's own cleanup.
- A quest offered from the world tick for a colony gets its full time on that colony's clock. Before, its offer window
  was counted from the world clock, so a colony ahead of the world got a shorter one.
- Open quest offers saved by 0.1.0 keep their old times, so after the update an offer on a colony ahead of the world
  can expire sooner than it showed.
- The error about removing an unregistered haul destination no longer appears for ruin sarcophagi, also when a colony
  claimed one. A building that leaves the map now also leaves the haul list of the colony it was registered with.
- Only the child's own player can make the growth moment choices, also when a game sends the command directly.

**Updating from 0.1.0**
- After the start, run `docker exec -it rimworld-mp mpctl server-password` with the current server password, put the
  printed line in `settings.toml` in place of `password`, then `mpctl reload`. Keep the server password in your own
  notes. `docs/hosting.md` and `docs/hosting-unraid.md` give the steps. Every swap changes the salt, whatever the
  password: the verifier has a random salt of its own, and the plain key was salted from `server-secret.bin`. On a
  server with accounts off every saved login then stops fitting: the game shows `The saved password was rejected and has
  been forgotten.` and each friend types the password once. A server with accounts on keeps its players' own saved
  logins, and a set-up needs nothing saved. The same happens when `server-secret.bin` is lost while a plain `password`
  is in use. If the command refuses the password because it has fewer than 12 characters or is a common one, choose a
  new password of 12 or more characters and give it to the players. With accounts off every player needs it, and with
  accounts on only a first login does.
- Before the start: if `settings.toml` has `hasPassword = true` with `password = ""` and accounts are off, set
  `hasPassword = false`. On 0.1.1 that pair refuses every login, with the start line `settings.toml has hasPassword =
  true and no password or passwordVerifier. Every login is refused. Set hasPassword = false or add passwordVerifier.`
  With accounts on it keeps meaning no server password: own passwords log in and set-ups are closed.
- Keep every `players.toml` and `settings.toml` from before 0.1.1 (backups, the tar made before the update) as private
  as the live file, or delete them once the upgrade is settled. The old `settings.toml` holds the server password in
  plain text. A copy of the old `players.toml` works as a login key for its accounts, and the rewritten file does not. A
  player who changes their password after the update makes old copies useless unless the holder also recorded the
  change and a later login.
- Going back to 0.1.0 means restoring the backup from before the update. A `players.toml` in the new form does not load
  on protocol 5709.

**Getting ready for RimWorld 1.7**
- The build knows its RimWorld line. This build is for RimWorld 1.6 and the protocol stays 5710.
- A server refuses a game of the 1.7 line with a text that names both lines: `This server runs RimWorld 1.6, and your
  Multiplayer build is for RimWorld 1.7. Start RimWorld 1.6 with a Multiplayer build for 1.6 to join this server.`
- The protocol window shows the line text and the Steam step for a server of another line, for example `This server
  runs RimWorld 1.7, and your Multiplayer build is for RimWorld 1.6. Updating the mod does not change that. To join
  this server, start RimWorld 1.7. Choose RimWorld's 1.7 version in Steam under Properties, Betas.` It offers no
  `Update now` then.
- The join stops with the message box `Another RimWorld version` when the server runs a RimWorld version of another
  line than the game's, before any other join window. The text names both versions and the Steam step.
- A standalone server takes its RimWorld version from its mod reference. A game of another RimWorld line never
  supplies, replaces or pins that reference: the server refuses it with a text that names both versions and the Steam
  step for RimWorld 1.6. A pinned reference of another line is not loaded, and the server waits for an admin as after
  a build change.
- The server marks a new data directory with `line.txt` (`1.6`) and refuses a folder of another line before it writes
  anything into it. Its line names both lines and points to "Going back to RimWorld 1.6" in `docs/hosting-unraid.md`.
  The carry options of the 1.7 server are ignored here. A folder with an unfinished carry (`carry.partial`) is refused.
- Release gate: this build reaches every friend on the Workshop before any server of the 1.7 line opens to them.

**Fixed**
- Under a decimal-comma culture, saved decimal numbers were written with a comma, for example `1,5` where other PCs
  wrote `1.5`. That PC's saves and join points differed from the others. They are now written the same way on every
  PC.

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
