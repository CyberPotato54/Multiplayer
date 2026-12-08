# Changelog

This fork's releases. The fork starts from upstream Multiplayer 0.11.5 (rwmt/Multiplayer, April 2026).

## v0.1.3 (protocol 5712), 2026-12-08

The protocol number moved from 5711 to 5712, so the server and every player update together. A game of 0.1.2 is refused
with the Update text. The number changed for two reasons: the join point upload carries the world's faction list after the
world, and the first-run settings and the settings packet gain the colony difficulty rule.

**Fixed**
- Multiplayer now checks which RimWorld it runs on before it loads anything. This build is made for RimWorld 1.6. On a
  game of another line, such as 1.7, it stays off: it loads and patches nothing, and the main menu shows one short note,
  "Multiplayer (LordRevan) 0.1.3 is made for RimWorld 1.6, so it stays off on RimWorld 1.7." The game and your other mods
  carry on as usual, and on RimWorld 1.6 nothing changes.
- A returning player who picks their colony after joining gets their last view back (the map, camera and selected colonist),
  within a minute of the join, on a server that does not remember colonies. The game waits for the pick once and does not
  overwrite the remembered view meanwhile.
- A map that a player is looking at is counted as watched again after someone rejoins. After a rejoin (or any join
  point, which every player's game reloads at) every map counted as unwatched until players moved, so a map you were
  watching could run its things at the slow rate of an unwatched map, and a player who rejoined was counted on no map
  or on the wrong one. The server now keeps who looks at which map and tells a joining player. A running game keeps its
  counts through its own reload, a game you host starts its counts fresh and reports the map it shows, and a game that
  has just loaded says which map it shows. After a server restart, the players who reconnect replay the time since the
  last join point with the viewer counts it was played with, as before the restart. A 0.1.2 game is refused by this
  server (protocol 5712), and a 0.1.2 server keeps the old count after a rejoin.
- The commands players gave before a server upgrade are no longer replayed by the new build. The server keeps the
  commands of the time since the last join point in `Saved/`, and a command names its action by a number that moved in
  this build, so a player who joined after `rwmp upgrade --warn` (or after a crash) could replay a 0.1.2 command as a
  different action, once. The server now writes `Saved/build.txt` (the build and protocol) with the command log. When a
  start finds another build's record, or none (a 0.1.2 log), it sets aside the players' commands, keeps its own (also its
  time commands, such as the pause when the last player left and the offline holds), logs
  one line and keeps the set-aside commands as `Saved/*.otherbuild`. The world is the last join point, and the server
  still resumes at the tick of its last command-log save: a player who joins replays the time between the two without
  the players' orders, so the colonists run unattended for that span. Let a join point come (or run `/joinpoint`) before
  `docker stop` to keep that span short.
  The faction memory (`factions.toml`, also when the memory is off) and the map claims (`mapowners.toml`) forget the
  colonies and maps that those commands made, a map claim by such a colony and an open dispute by one, so a new colony
  does not meet a stale owner. A claim made in that span on a colony or map the world already had is kept. The server
  can tell the two apart only when the join point came with a faction list; a stored log of 0.1.2 has none, so after an
  upgrade from 0.1.2 a first claim on an existing colony made in that span is forgotten too, with the map claims that
  colony made in the span, and the player claims them again.
- An accepted quest no longer reads as not accepted after its map is removed or the quest changes clock, when the map's
  clock was far ahead of the world's. A quest that an earlier build already left in that state is repaired at its next
  tick, as long as it is still live. A quest that the earlier build had already cleaned up or ended stays as it is.
- The time left of a choice letter is the same in the map view and the world view, and the colonist bar badge shows the
  same hours as the letter. A letter still leaves the stack by the clock of the view you are in.
- An invite with an IPv6 address now offers Update now, and the join text that the game saves across the restart holds
  the address in square brackets. A saved login for an IPv6 server is kept, and the game still reads a text that 0.1.2
  wrote without brackets. The memory file of a player on an IPv6 server (the camera and selection memory) restarts fresh
  once, and is rebuilt at the next join. Going back to 0.1.2: a game of 0.1.2 cannot read the bracketed text and does not
  join from it (it never could for an IPv6 server), and it no longer finds the saved login of an IPv6 server, which 0.1.3
  saves under the bracketed text.
- The dev quest and incident menus and tables, and a ritual window opened from the social card's role change menu or a
  psylink target's menu, no longer change what the game remembers of an earlier "can this quest or incident happen now"
  check. The game keeps that answer for the current tick, and a check made on your game only could make the storyteller
  skip the random draws the other players' games made at the same tick, so the games could drift apart. The menu still
  gets its answer. This was found by reading the game's code and is covered by a test, not seen in a played game.
- A dev-mode incident ("Do incident" and its variants) sent while another player was in the world view, or had just joined,
  ran on the wrong target on that player's game: it fired at the world there and at the map on the sender's game, and the
  games desynced. The incident now takes the target from the command (its map, else the selected world object, else the
  world) on every player's game. This was seen on the two-client test rig (rows dlc-debug-target and dlc-debug-target-world).
- With Odyssey, leaving a labyrinth at a speed faster than Normal, or the metal hell closing at any speed, no longer
  logs errors for the map that just closed.
- The dev-mode actions that read the sender's current map (Add Game Condition, Remove Game Condition, Transfer, Change map,
  Do next gen step, Regenerate current map and its stepped form, Generate map with caves, Generate pocket map and Force reform
  in current map) sent from the world view ran on each player's own map, so the games desynced. A sender who has a current
  map now sends them as a command of that map, as when the sender views it. A sender with no map is told "Open a map first"
  and nothing is sent, except for Add Game Condition, which is sent to the world and is added to the world on every
  player's game, whatever map each player views. This was seen on the two-client test rig (row dlc-debug-global).
- A dev-mode action that removes the map it runs on (Regenerate current map, Generate map with caves) no longer runs the map
  manager updates on the removed map afterwards.
- With Anomaly, the pit gate's collapse after the dreadmeld dies no longer comes early, or at once with your colonists still
  inside, when the undercave's time ran slower than the surface's (for example when the undercave was paused during the
  fight while the surface kept running). The collapse now comes 25,000 to 27,500 ticks of the pit gate's own time after the
  dreadmeld dies. The time left that the warning shows, its red stage and the undercave's shaking and falling rocks now
  follow the pit gate's own time too, so they match the real time left. This was found by reading the game's code, is
  covered by a test, and was seen on the two-client test rig (row dlc-mono3, both players read the same collapse stage).
- Two caravans settling the same tile at once, or settling a tile another colony just settled, no longer sends every
  player to the main menu. The second settle is refused on every player's game with one log line, the player who pressed
  Settle reads "This tile can no longer be settled.", and the first colony keeps the tile. Before, the second command
  also stayed in the server's log, so a player who rejoined replayed it and was sent to the main menu again. The Settle
  button already refused such a tile, but it checked only on the clicking player's game at click time. A normal settle
  on an empty tile is unchanged. The same crash was in 0.1.2.
- Setting up a camp on a tile that another colony settled a moment earlier no longer hands that colony's settlement to the
  caravan's colony. The camp is refused on every player's game, and the player who pressed the button reads "A camp can no
  longer be set up on this tile." Set up camp also refuses a caravan of another colony in a game with separate colonies.
- Two players creating a colony on the same tile at once no longer put the second colony on the first one's map. The second
  creation is refused on every player's game, the pawns it sent are dropped, and its player reads "This tile can no longer be
  used for a new colony. Pick another tile." The same goes for a tile that still has another colony's camp map open: the
  game accepted such a tile, and the new colony started on the camp's map with no map of its own. The Create colony button
  now says "A map is already open on this tile." and the command refuses it too.
- Players on different maps could end up with a pawn or creature in the air one cell apart while it flew (a fleshbeast
  coming out of a pit gate, a colonist using a jump pack, a jumping mech). The game moves a flying pawn or creature from cell
  to cell only when it draws it, so only the player looking at that map saw it move, and anything that read its cell in the
  meantime could decide differently. This is how RimWorld itself works; it never showed in a single game, and multiplayer
  exposed it. The cell is now moved by the game's tick, so every game agrees at every moment of the flight, and a save loaded
  in mid-flight (a save from 0.1.2 too) puts the flyer at the same cell on every player's game, even on a map that is paused.
- In a game with several colonies, a new map no longer comes out different for different players when the colonies use
  different difficulty settings. Settling a tile, entering a site, attacking a settlement and landing a gravship made the
  map with each player's own colony's settings (cave hives, peaceful temples, children, enemy breeding), so one player's
  game could build hives where another's built none and the games went out of sync. The map is now made with the settings
  of the colony that owns it (the settling colony; the world default for a site or an enemy settlement, and the visiting colony for an escape ship), the same ones it
  is played with afterwards. Entering a site no longer changes goodwill differently for different players: a second
  colony's game used to take its own colony's goodwill instead of the visiting caravan's. The same goes for transport pods and
  shuttles landing at a site or a settlement. A game with one colony is unchanged.
- A peace talks that ends in a disaster (the raid that attacks the caravan) no longer puts the games out of sync in a game with
  several colonies. The raid map was made with each player's own colony's settings and goodwill, and another colony's game could
  not find the caravan. It is now made for the colony of the visiting caravan, with the world default settings, the same on every game.
- Setting up a camp in a game with several colonies no longer sets the camp map up differently for different players. Only the game
  of the colony that camped found its caravan; the others set the map up for their own colony. The camp is now made for the
  camping colony, with that colony's settings, the same colony that plays it afterwards.
- The labyrinth that an abductor obelisk opens (Anomaly) no longer makes the games of a multi-colony game build it for different
  colonies. It is made for the colony whose map holds the obelisk, with the world default settings.
- Which settings a new map follows, in a game with several colonies: a colony's own map, a camp (it becomes its colony's map) and a
  settled tile follow that colony's settings; a site, an enemy settlement, the raid map of a peace talks disaster and the labyrinth
  follow the world default; an escape ship follows the visiting colony, because the game hands it to that colony before it makes it.
- The outcomes of peace talks in a game with several colonies (backfire, success, triumph) now change the goodwill of the colony whose
  caravan went to the talks. They changed the goodwill of the spectator colony, which nobody plays.
- A colonist who walks through a portal (a pit gate, an undercave exit, an ancient hatch), is skipped to another map (the
  labyrinth, the metal hell) or flies on a gravship from a map that stays (a grav anchor) now keeps their ability cooldowns,
  sleep timing and prison escape timing. Each map counts its own time, so a colonist who came back from a map that had run ahead
  could not use an ability or sleep for as long as the gap. Their timers now move to the clock of the map they arrive on, as they
  already did for caravans and pods. A gravship that leaves its map behind takes no clock with it, so its colonists' timers stay
  as they were, as before. The game also keeps a move that was still pending when a join point saved and reloaded everyone. A
  game with one map is unchanged, and an older save loads as before.

**Server and hosting**
- The server no longer logs `No handler for packet Client_Cursor in state ServerLoading` when a player rejoins: the
  cursor that the player's game was still sending is dropped without a line. Other unexpected packets are still logged.
- `rwmp check` now shows whether the desync healer is stopped by the heal-storm breaker and until when, on a
  `desync.healer` line that only reports and never fails. It says whether the healer is working, switched off by
  `heal = false`, not acting because the desync mode is not `Log`, or stopped.
- The server now checks the faction a player moves into against the list of factions in the last join point, which the
  upload carries after the world. A move into a faction that is not a player colony, or into an old number the world
  no longer holds, is refused. The server saves the list with the world (`Saved/factions.bin`) and loads it at start,
  so the refusals hold after a restart. A server with no list yet (a new world before its first join point) keeps the
  earlier bound until then. A server that has just loaded another world (a rollback or a restored checkpoint) uses the
  list saved with that world, or, if it has none, the earlier bound until the next join point. A list whose next
  number cannot be right for the list it came with is ignored with a log line; the server trusts the issuer of a join
  point for the list as it does for the world, so a false list lasts until the next join point. A new colony is
  accepted as before. A list comes from one client, so it can only refuse moves and hold the players of a faction the
  server does not know as a colony; it never moves the members of a colony the server knows and never changes the
  faction memory. The server knows a colony from the host and spectator factions, a map an admin assigned or a vouched
  member claimed, and a colony an admin or the console put a member into (`factions.toml` now marks those members; an
  older file counts every member as a claim). A player in an unknown faction that the list marks as no colony (a move
  accepted before the first list) is held as a spectator for the session when the server takes a list and when they
  join. Before the first list nothing is held and commands pass; after it, a player still in a faction that stopped
  being known during the session has their commands dropped (one log line each) until the next list moves them. Their
  record stays, so a false list loses nothing, and an admin can remove a forged membership with `faction remove` and
  any map it claimed with `offline unclaim`. A game that is told to move into a faction that is not a colony stays
  where it is (one warning in its log) instead of throwing and leaving the server, and a game that joins when the
  server holds it in such a faction starts as the spectator.
- After a desync heal, the server's `syncstats` line no longer shows the healed player as diverged once its first window
  after the reload matches. `at` keeps the tick of the first difference of the latest divergence.
- A failure while the server moves held players after a join point's faction list no longer leaves the new world stored
  with the old command log. The failure is logged and the join point finishes.

### Colony difficulty

- A colony's own players can now change its storyteller and difficulty. The Factions window has a "Colony difficulty"
  button on the colony's row, and in a multifaction game the Options "Change storyteller" page opens the same
  window. The window edits a copy of the dials, and nothing changes for anyone until "Apply to <colony>" sends it. A
  game without colonies (multifaction off) works as before and has none of this.
- A colony can change its dials once a day of world time (60,000 ticks). A new colony can make its first change at
  once. A refused change says how long is left, and the greyed button shows the same reason as its tooltip. A change
  that is refused anyway, for example because a colony-mate changed the dials in the same moment, is also shown to the
  player who made it.
- Every change is announced in chat to everyone, naming the player who made it. The announcement is only a chat line:
  nothing is simulated and nothing is saved.
- Classic mortars is the same for the whole world, and the Anomaly playstyle is copied from the world default when a
  colony is made. A colony's own maps follow its dials, while caravans, temporary maps and world events follow the
  world default (at first the storyteller the world was created with; an admin can change it). A new colony starts
  with a copy of the world default.
- The server's `colonyDifficulty` key sets the mode of a new world: `"free"` (the default, each colony changes its own
  dials) or `"locked"` (only an admin changes them). An admin can switch the mode in the Factions window later, and can
  change any colony's dials and the world default with "Admin: change" and "Edit the world default".
- In multiplayer, the Royalty ascent quest keeps being tried on later days if it could not start on its first day, as
  single player already does after loading a save, so every player's game agrees after a storyteller change.
- A world saved on 0.1.2 keeps every colony's storyteller and dials, except classic mortars: every colony takes that
  setting from the world default when the world loads. The mode is free, and no colony is on cooldown.
- Going back to 0.1.2: a 0.1.2 server ignores the `colonyDifficulty` key, so nothing needs to be deleted. The two
  new saved values are ignored, and each colony keeps its own saved dials.
- Going back to 0.1.2: roll back with `rwmp rollback-upgrade` or the `auto-upgrade` generation, which restore the world
  as 0.1.2 saved it. Do not run a world that 0.1.3 has played on a 0.1.2 server (for example by retagging the image and
  keeping the data): 0.1.3 keeps the DLC waits of each colony (psychic rituals, the mech boss summon and wave tier, the
  metalhorror implant) in values 0.1.2 ignores, so 0.1.2 would start every colony on the first boss tier and with
  those waits gone.

### Held caravans

- A held colony's caravans and transport pods in flight stop with its maps and start with them. A caravan, or pods
  and shuttles in flight, of a colony that has a map and whose maps are all held does not move, eat or arrive. Its people
  do not get hungry or bleed, and what they carry does not rot. The wait ends when a player of the colony plays again
  and starts a map, or an admin releases the colony and runs it. It needs `[offline] holdMaps = true` and a world
  created with async time. A colony with no map is never held, and a colony that still has a player is not held.
- Another colony sees a lock on a held caravan and on held pods in flight, and one line in the inspect panel. The leave
  list says that caravans and pods wait when your server holds colonies that are away.
- What still runs while a colony is held: quests with a world timer (an offer that expires, colonists lent to a faction
  that return at a set time), the other factions, the weather, the age on the character card, which follows the
  calendar, and anything that counts days since something happened (an ideoligion's "no human meat in 8 days" thought
  or a scheduled drug fires when the colony is released, because the calendar kept running). No new event is aimed at
  a held caravan, but an area effect that already exists on another colony's map, such as a toxic spewer, still reaches
  a held caravan standing in its range. Shuttles standing on a map and the gravship are not held. The biological age
  and the growth of a held caravan's people wait with it.
- The hold is whole or not at all. If an update of the game or another mod changes the world pawn tick that the hold
  hooks, held caravans are off for the game: one error line says so, nothing is held, and the lock and the leave list
  do not promise a wait. The desync report lists whether held caravans were active.
- Internal: that verdict is now saved state of the game (one flag in the multiplayer game component, written at the world
  tick where the check finds the pawn tick bypassed, default off). A player who joins later, or a second game in the same
  process, reads it from the save and agrees with everyone else, where a process-wide switch started on for them and cost a
  held caravan one tick on their game only. The hold is on only while the hook is in place and the flag is clear.
- No new setting: the hold is read from the record that the held maps already keep, and one flag in the save (off unless
  another mod bypassed the pawn tick).

### Colony sitter

- A member of a colony can let a friend run it while the colony is away: `/sitter <name> [hours]`. The friend types
  `/sitter take` when no member is in the game, and plays the colony until the time runs out, a member comes back,
  a member types `/sitter end` or the friend types `/sitter back`. `/sitter list` shows the grants. A colony has one
  sitter at a time, and a sitter runs one colony.
- A sitter keeps the colony alive but cannot give it away or act against another colony. A sitter cannot trade, give
  gifts, pay tribute, a ransom or an AI core request, hand over quests, send pods or a shuttle to give things or to
  attack, send away or load a quest shuttle, launch the ship to the stars or a gravship, enter another colony's
  map with a caravan, use a royal permit or drop gear on another colony's map, banish, release prisoners, free slaves,
  abandon, settle, attack a settlement, change the relations between colonies, claim pawns or change the colony's
  storyteller or difficulty (the Colony difficulty button is greyed for a sitter, and the change does not start the
  colony's one-day wait). The take message lists the same. A refused action does nothing and costs nothing. A sitter
  can still release the colony's animals.
- When the sit ends, the colony's members get one mail with how long it ran, and the threats and deaths the colony's
  machines reported.
- A sit whose time is up now ends at once when the server next sends the sitter table (for example when someone joins),
  not up to a second later. Before, in that second the sitter was still in the colony with no sitter limits.
- The server key `sitterMaxHours` in `[offline]` (0 to 336, default 48) is the longest sit; 0 turns sitters off.
  Sitters need `holdMaps = true` and `factions = "Owned"`. Grants are kept in `Saved/sitters.toml` across restarts,
  but nobody sits after a start: the sitter types `/sitter take` again. Lowering `sitterMaxHours` does not shorten a
  grant already given; 0 ends them all. After a rollback to an older world, check `/sitter list`: the grants of that
  time can come back.
- With accounts off, anyone who joins under the sitter's name gets the grant; the server says so when you give it.
- In a game with several colonies, banishing, abandoning (caravan items, pawns, a settlement or an escape ship),
  settling, attacking a settlement, launching the ship to the stars and starting its reactor now check that the
  command comes from the colony that owns what it acts on. The colony that holds a prisoner is the one that can
  banish him. Before, a modified game of another colony could do these. A co-op game with one colony is unchanged.
  On an escape-ship map where several colonies have colonists, only the lowest-id colony of them can start the
  reactor or launch the ship.
- If you host a save that a dedicated server made during a sit, the host clears the sitter's pair when it starts, so
  nobody is left sitting.
- A guard that cannot find its place in the game (a game or mod update) is reported once by name in each player's game
  log (Player.log), and that action stays refused for a sitter until it is fixed. Owners are never affected.
- Going back to 0.1.2: a 0.1.2 server refuses to start with `sitterMaxHours` in its settings: delete the key first. The
  example `settings.example.toml` has it commented out.

### DLC

- A funeral or corpse ceremony opportunity now lasts its nine days of world time, on the world clock. Before, a colony
  whose map ran more than nine days behind the world lost it at once, and a map ahead kept it longer. A game without
  async time is unchanged. An opportunity saved by 0.1.2 keeps the stamp it was saved with, so it stays off by the same
  clock gap, the same on every player's game, until it runs out.
- The orbital scanner's signal now arrives after its own 8 to 10 days on the scanner's map clock. Before, it was stamped
  on the world clock and a map that ran behind or ahead of the world got it late or early. A game without async time is
  unchanged. A signal that a scanner was already locating when the game was saved by 0.1.2 keeps its old stamp and
  arrives once, off by the clock gap, the same on every player's game.
- A colony created after the first now has its Scarification and Blinding ceremonies filled in from its first tick, when
  its ideoligion's ceremonies are active (a secondary ideoligion needs enough believers, as in vanilla). Before, they
  appeared only after a recruit, a death or another member event of that colony.
- A colony from an older game gets its missing Scarification and Blinding ceremonies back within one game day of its own
  clock, under the same condition. The repair runs once a day at the same map tick on every player's game, does not
  depend on any window a player has open, and does nothing for a colony whose ceremonies are already right.
- The Archonexus quests that found a new colony cannot be accepted while the server does not allow unsafe actions, in
  every multiplayer game, a co-op game with one colony included. The Accept button is greyed with the reason, and an
  accept that a modified game sends anyway is refused on every player's game and leaves the quest as it was. The server
  key allowUnsafeActions lifts it.
- Orbit travel is blocked only where it is needed. In a game with several colonies (multifaction), sending pods or a
  shuttle to a space site, to a site in orbit, to attack a settlement in orbit, or to land in an orbit map that already
  exists is greyed out in the launch menu and refused in a launch command, until the server allows unsafe actions. A
  refused launch uses no fuel and loses no pods or passengers. Gifts, trades and visits to a settlement in orbit make no
  map and stay live, and so does landing on a colony's home map in orbit, its own or another colony's, so a colony
  that lives in orbit can always return home. A game with one colony (co-op, multifaction off) launches to orbit as in
  0.1.2: the world refills its generated locations at a tick that used to differ on each player's game, and that tick
  is now set by the layer's id and is the same everywhere. If the game cannot be patched that way (the log says so at
  startup), the block stays on in every multiplayer game. The server key allowUnsafeActions lifts it.
- The Gravship scenario is greyed out in the scenario list of Create colony, with the reason, and a colony creation that
  names it is refused on every player's game, until the server allows unsafe actions. A pick made while it was allowed
  is dropped as soon as it is blocked, so the pages never carry it. A creation that names no scenario, which only a
  modified game sends, is refused too when the world's own scenario has the Gravship arrival or the pursuing mechanoids.
  Only the player who issued the creation sees the refusal message. The warning on The Anomaly now shows whatever the
  game language (the text is English).
- With async time, a pocket map (the labyrinth, the metal hell, an undercave) now starts at the speed and on the clock
  of the map it came from, and shows that map's hour and season. Before, it started paused and a colonist taken into it
  stood still. A source map that is paused gives a paused pocket map, and every other new map still starts paused. A game
  without async time is unchanged.
- In a game with several colonies (multifaction), only the colony that owns the void monolith's map can press the
  monolith's buttons and choose in its dialogs. The other colonies see those options greyed with the reason, and a
  click that a modified game sends anyway is refused on every player's game. Every other dialog on that map works as
  before.
- A void monolith level dialog, or a void node or Cerebrex core dialog, left open now keeps working after a save, a
  rejoin or a join point. Before, its buttons did nothing after a load.
- The monolith's level incident, its gray pall and the harbinger tree check now count their delay on the world clock.
  Before, with async time, a colony whose clock differed from the world's got the level incident and the gray pall at
  once, or only after the world's clock caught up. A game without async time is unchanged. A timer that was already
  running when a game saved by 0.1.2 is loaded, and that a map ahead of the world had set further off than its own delay
  allows, is shortened at the load to the longest that delay can be (36 hours for the level incident, 300 ticks for the
  gray pall, 8 days and 18 hours for the harbinger check), the same on every player's game. A timer that was not ahead
  is left as it was.
- The gray pall condition that the monolith brings now lasts its 1 to 3 days on the monolith map's own clock, and the
  same holds for any other condition that the world registers for a map. Before, with async time, its start was stamped
  on the world clock and judged on the map's clock, so a map behind the world kept the pall longer, and a map ahead of
  the world had it cut short by the gap, down to nothing when the gap was longer than the pall. A game without async
  time is unchanged. A pall already over a map when a game saved by 0.1.2 is loaded keeps the start it was saved with,
  so it ends off by the clock gap, once, the same on every player's game.
- A hypnosis now lasts on the victim's own map clock. The hour a revenant's hypnosis lasts is counted there, and so is
  the hypnosis of an unnatural corpse's attack, which lasts as long as the attack takes to kill plus 60 ticks and not an
  hour. Before, with async time, both were judged on the world clock, so a victim on a map behind the world was
  released at once and the attack looped, and a victim on a map ahead stayed hypnotised for the clock gap on top. A
  victim who is on no map is released at once, and a victim who is taken to another map in the middle of a hypnosis is
  judged on that map's clock for the rest of it. A game without async time is unchanged. A hypnosis saved by 0.1.2 needs
  no change: it was already stamped on the victim's map clock.
- Each colony now has its own 30 day wait between new metalhorror implants, counted on the world clock. Before, one
  colony's implant blocked the incident for every other colony, for 30 days of whichever clock was read. A world saved
  by 0.1.2 gives every colony the wait that was running, shortened to at most 30 days from the load.
- Each colony now has its own psychic ritual cooldown, counted on the world clock. Before, one colony's cast blocked the
  ritual for every other colony, and the length of the wait depended on which clock read it. The "can be cast again"
  message now arrives in the archive of the colony whose cooldown ended. Cancelling a ritual clears its colony's cooldown
  only, and the developer reset clears all of them. A world saved by 0.1.2 gives every colony the cooldowns that were
  running, shortened to at most each ritual's own length from the load.
- The mech boss summon wait (two days), its wave tier and the first summon letter are now each colony's own, and the wait
  counts on the world clock. Before, one colony's summon blocked every other colony's for the clock gap plus two days,
  and raised every colony's wave tier. The summon gizmo, the float menu and the debug reset of the wait all use the
  colony's own stamp. A world saved by 0.1.2 gives every colony the wave tier and the summon wait that were running,
  the wait shortened to at most two days from the load. The list of defeated bosses is still shared by every colony.
- A mech boss on its way now blocks the summon of the colony that called it and no other colony's. Before, any colony's
  boss quest kept every colony's Summon greyed out as "incoming" until its bosses had arrived, up to two days.
- A colony's mechanitor complex quest no longer waits for another colony's. Before, one colony's ancient complex or ship
  offer, accepted or not, stopped the offer for every other colony, and the 60 days between two offers were counted on
  mixed clocks. Each colony now sees only its own quests, and the 60 days between two offers are counted on the world
  clock from the moment the last one ended.
- Known limit: the list of defeated mech bosses is still shared between colonies, so a boss that one colony killed counts
  as defeated for all of them.
- Known limit: the Archonexus colony move stays greyed out in every multiplayer game, orbit travel in a multifaction
  game, and The Gravship scenario for a new colony (which exists only in a multifaction game), until the server allows
  unsafe actions. With unsafe actions allowed, the Archonexus move still runs its ideoligion dialog on one player's
  game only, and that game counts believers while the dialog is open, where a single player game waits for it to
  close.
- A quest that another quest starts is now made for the colony that owns the parent quest when the parent is ticked
  outside any colony's own game (on a temporary map, or in the world). It uses that colony's ideoligion, goodwill,
  threat points and quest checks. A sub-quest's timer now also waits while its colony has no home map. A quest from an
  item or a hack on a site map is made for a colony that has a colonist there. Before, both were made for the
  spectator faction and usually belonged to nobody. The threat points that an item or a scanner reads before it starts the
  quest are not changed.
- Each colony's storyteller now checks for itself whether an incident or a quest can run. Before, the second colony's
  check in the same world or map tick reused the first colony's answer.
- Royalty's two opening quests, the hunted noble (day 8, with three colonists) and the deserter (day 26), are now
  offered once to every colony, on that colony's own days (the clock of its home map; the noble comes once the colony
  has three colonists and its map is 8 days old). Before, the noble went to one colony at most and a colony founded
  later got neither. A colony of an older world that is past those days is offered the quest once, late, unless it
  already has it. A colony founded in a world that is already past those days is offered them when it starts, unless
  it was created from tick zero, because a new colony's map clock starts at the highest clock of the other maps.
- The rare quests that wait out a cooldown (the two Sanguophage quests, the orbital fugitive, the survey site, the
  gravship wreckage and the Anomaly distress signal) now wait per colony, counted on the world clock. Before, one colony
  being offered one delayed it for every colony.
  The quests that are about one place or one faction of the world (one open peace talks per faction, the endgame
  quests, the monolith) and the small damping of a quest that was just offered stay shared.
- A colony with an open epic quest (the Ideology relic hunt) no longer stops the other colonies' storytellers from
  offering one. Each colony's storyteller now looks only at its own epic quests, so every colony can have one open at
  the same time. A colony that has no open epic quest of its own is free at once, including in a world saved by 0.1.2.
- A world saved by 0.1.2 keeps the rare quest cooldowns it had: each colony starts with the wait that the old shared
  gate still showed, never longer than the quest's own, so nothing changes at the upgrade.

### Scale

- A new server starts with colony holds on, owners-only map speed and a 20 second wait rule: the example settings file,
  the Drop-in preset and the first-run window say so. A key that is missing from an existing settings.toml keeps its old
  meaning (off), and so does a file copied from the 0.1.2 example (`waitSeconds = 0`, `holdMaps = false`,
  `mapSpeed = "Everyone"`), so an upgraded server plays as before: its owner sets the three keys, one reload each, to
  switch the rules on. On a server that the first-run window made, only the wait rule is active at once: the hold and
  the owners-only speed are read but stay inactive until `factions` is `Owned` or `Remember`.
- A server whose settings.toml leaves `holdMaps` out logs one line at its start that says colonies whose players are
  away keep running, but only when the world was created with async time and the faction memory is on. `rwmp check`
  reports one line (`holds.hint`) with its own condition: `factions` is `Owned` or `Remember`, `multifaction` is on,
  and settings.toml has neither `holdMaps` nor a `preset`, or has `holdMaps = false` written. It cannot see the world's
  async flag, so it says "if your world uses async time and remembered colonies". Neither changes play, and the check
  line is never a failure.
- The first-run window now opens on the Drop-in play style instead of the values remembered from the host window. A
  click on another play style or any edited field still wins.

## v0.1.2 (protocol 5711), 2026-11-30

The protocol number moved from 5710 to 5711, so the server and every player update together. A game of 0.1.1 is refused
with the Update text. The number changed for three reasons: a sync handler registration moved (the call that adds a growth moment
session), the first-run settings upload gained a field (the play style), and two packets were added for the pages of the server
(the board, the chronicle and the colony cards).

**Session commands**
- The synced commands of shared sessions now refuse a sender whose faction does not own the session, in a game with
  several player factions. The check judges by the faction that the command itself carries, so every player's game
  refuses the same commands and writes one warning to its log. Before, the windows of other factions were read only, but
  a modified game could still send the commands.
- The rule covers growth moments (the choices, and the command that adds a session, which only the child's faction may
  send), caravan forming (a session opens only on a map that the faction is on), caravan splitting, transporter loading
  and trading. Opening a trade needs a negotiator of the sender's faction.
- A loading session opens only on the sender's own pods. A pod or shuttle that has no faction, such as a quest or permit
  shuttle, can be loaded by a colony that is on its map. The Load button is disabled with a reason when the pod belongs
  to another colony, or when your colony has nobody on the map of a pod with no faction.
- The window of a caravan split is now read only for other factions' players, as the forming, loading and trading
  windows are.
- Cancel stays open to every player, as before. Ritual, psychic ritual, map portal and persistent dialogs are not
  covered, because their windows are open to every player today.

**Faction ids on the server**
- The dedicated server refuses a move into a negative faction id, also in a hosted game. It refuses a move into an id
  that is more than 100000 above the highest colony it knows, with the line `The server does not know that colony. If
  you just created it, use Save in the Escape menu and tell an admin.` An honest new colony stays inside that bound.
- An account gets one join point for a new colony every 5 minutes. A second colony made sooner is entered, and the
  player is told to press Save.

**Desync healing**
- In `Log` mode, a player whose game differs from the reference is now told in the chat, has its orders dropped until
  the reload (speed changes still pass), and is reloaded from a fresh join point that the reference makes. Before, the
  server only wrote the difference to its log. The reference's world is kept.
- `[desync] heal` (default `true`) turns it off, and `healsPerHour` (default 3, from 1 to 20) caps the reloads of one
  account. After the cap the player is told and left as it is. A `reload` applies both.
- The server cannot tell which game drifted. With two players the reference itself can be the one that drifted, so the
  other player is reloaded onto a drifted world and the difference can return. With three or more players, when more
  than half of the players besides the reference differ, nobody is reloaded.
- `status.json` shows `desync.heal` and `desync.healed`.

**Joining**
- A server can publish one invite line. `publicAddress` under `[onboarding]` in `settings.toml` sets the address,
  `/invite` and Copy invite in the chat window give the line, and Paste invite in the Direct tab reads it. The line
  holds the address, the port, the build and the Workshop item, and no secret. A game on an older build is offered
  Update now before it joins, except on an IPv6 invite.
- `player invite <name> [hours]` at the control channel makes a one-time code for one name. The friend types it where
  the game asks for the server password, at Set up my login, and then chooses a personal password. The code is shown
  once, kept only as a verifier in `invites.toml`, and works once, for 24 hours by default and 168 at most. `player
  invite <name> cancel` ends it. A ban, a reset, a removal or a first password for the name also drops it.
- A clean join to a server with a planned mod list that has mods you lack and a freeze offer now asks once, with
  Download and freeze, Freeze only and Not now. Before, two boxes came one after the other.
- After a mod sync that could not start, Back shows the join window with fresh copy reasons. Before, they still showed
  the state from before the downloads.
- Get the server's mods and Refresh read the installed mods again when a mod reads as missing. Before, a mod that Steam
  had downloaded earlier in the session could still read as missing.

**Interface**
- A colony that the server holds while its players are away shows a lock on its time button in the colonist bar, on the
  speed buttons while you view its map, and on its icon on the world map. The tooltip names the colony and says that the
  server refuses orders until its players play again or an admin releases it.
- A badge beside the colonist bar counts the open choice letters of your colony (a growth moment, a ransom demand, a
  joiner and the like) and lists them in its tooltip with the time left.
- The Multiplayer settings have a Frozen mod copies window. It lists the copies that Sync with server made in your Mods
  folder. Remove unused moves the copies of mods that are not in your active list, and Remove all moves every copy that
  is not in use. A copy in your active list is never moved. The folders go to a dated folder in `MpModSync` beside the
  Mods folder, and nothing is deleted.

**Server and hosting**
- A player who comes back after at least 10 minutes reads up to three `[Back]` lines at the join: the last visit, who
  played since, and what changed (a new server build, a rollback, a changed mod list). `/seen` lists every account with
  its last visit. The server keeps this in `journal.toml` (200 entries, 30 days, mode 600).
- `[webhook]` takes `eventsAdd` and `eventsRemove`, which add to or trim the default event list without copying it.
  `mpctl webhook status` prints the resulting list.
- `checkpoint <label>` makes a join point with a name. Pruning keeps the five newest labelled generations beyond its
  usual tiers, `saves` marks them `K`, and `rollback <label>` goes back to one.
- `saves export [n|latest|label]` writes a tar.gz of a stored generation, with its settings and accounts, to `exports/`
  in the data folder. It runs from the console and the control channel only, because the archive holds the server
  secret. The server keeps the three newest archives, and the files are readable by the owner only. `rwmp export-latest`
  on the host asks the live server for one.
- `preset = "coop"` (Co-op night) or `preset = "dropin"` (Drop-in world) in `settings.toml` fills in the world rules,
  `pauseOnJoin`, `[lag] waitSeconds` and the `[offline]` keys that the file leaves out, and a key you write always wins.
  The first-run window has a Play style row that sets the same values. `status.json` shows the preset.
- `rwmp upgrade`, `rwmp trial` and `rwmp rollback-upgrade` on the host do the image update as checked commands. Each is
  a dry run until `--apply`. An upgrade backs up and verifies the data folder before it changes anything, stops at the
  first failed check and prints how to undo it. A rollback goes back only to the image and the backup of the last
  upgrade. No command deletes a backup or a data folder.
- `tools/release-check.sh` reads the version, the protocol and the build id from the source and checks that the docs,
  the compose file, the Unraid template and the tags agree. It prints the Workshop change note and the release order:
  the server first, then the Workshop upload within minutes.
- Going back to 0.1.1: a 0.1.1 server refuses a `settings.toml` that has `eventsAdd`, `eventsRemove`, `publicAddress` or
  a `[desync]` table, so delete them first. It ignores `preset`, so write the keys that the preset supplied into the
  file before going back. It ignores `invites.toml`, `journal.toml` and `exports/`, and it does not keep a checkpoint
  beyond the usual tiers.

**Fixed**
- A quest offer that no colony holds, but that the storyteller makes during a colony's tick, now gets its time window on
  the world clock that it expires by. Before, the window came from the colony's clock, so the offer could end early or
  late by the gap between the two clocks.
- When a colony's map is removed in a way other than abandoning it (a removed settlement or colony map), its open quests
  no longer wait for a tick that never comes. They move to the world's quests, as they do when a settlement is
  abandoned, and they keep their remaining time.
- A player who joins a running game no longer ticks quests that had already ended. Before, the joiner's copy of an ended
  quest was ticked and, about 30 game days after its cleanup, lost its parts, which the other players' copies kept.
- A bookcase or outfit stand without an owner no longer leaves a stale entry and a "Removing haul source that isn't
  registered" error when it is removed on another colony's tick.
- Creating a colony no longer moves the ideology's default drug policy to the top of the list on the creating player's
  game only. The drug policy list stays the same on every player's game.
- Workshop uploads keep the item public.
- A baby whose naming time runs out now gets its default name on every player's game, in its colony's own tick. Before,
  the placeholder name "Baby" stayed. A baby from an older game whose naming time had already run out gets its name soon
  after the game loads. A name that a player chooses before the time runs out is kept.
- A dev-mode command that the server refuses now shows one chat line that says why: dev mode is off on the server, or
  only an admin may use it.

**Known limits**
- The gravship launch and the void monolith's last step stay greyed out.
- The time left of a choice letter can differ between the map view and the world view when the two clocks differ.
- A player who joins late in another language keeps a baby's placeholder name.
- The text of the restart and join step cannot carry an IPv6 address.
- `rwmp` needs a drill on a staging server before its first use on the live one.

### Presence and screen

- **Who is on.** A window with one row for each colony shows who is on it, where they look, its speed, its date and how
  many days ahead of or behind your colony it is. It opens from the chat window and the Factions window, and the chat
  list tooltip shows each player's colony speed and clock. A colony with nobody on shows when it was last seen.
- **While you were away.** At a join 10 minutes or more after your last leave, a window lists what the server sent, what
  changed in your colony and a card for each other colony. It opens only when there is news, and a tick box turns that
  off. The Who is on and Factions windows open it again. The cards also show who joined again and who called for help since your visit.
- **Back where you were.** After a heal, a reconnect or a rejoin the game puts you back on your map with your camera and
  your selected colonist, and a message says so. The world view and the time speed do not come back. The restore changes
  the map you look at the same way a click does, so other players see where you are.
- **Clear words.** The mod mismatch window opens with a card of the steps you need, whose buttons match the ones under it.
  The joining screen names its steps with times and sizes and shows your last join time. The speed buttons and the lag
  square say what limits the game speed. A bar under the top row counts down a planned server stop, and the chat has a
  Server tab with its own 200 lines.
- No protocol change, two new client settings (`showMismatchDetails`, `showAwayWindow`) and no server setting. Going back
  to 0.1.1 needs no change.

### Social and Discord

- A distress call, a knock and a play date reminder sound the chat alert like a line from a player, also with the chat open. The
  replies to your own commands (`/plan`, `/need`, `/knock`, `/discord`) land on the Server tab of the chat, as the other server
  lines do.

- Ask for help. `/distress` tells the friends who are online that your colony needs them, and when a big threat starts on your
  colony's map your game tells the server by itself, so the friends read `[Distress] ben's colony is under attack: a raid.` The
  server announces a colony once in five minutes and keeps the count for the chronicle. The owner can send it to Discord with
  `eventsAdd = ["distress.called"]`.
- The line under the server name. The Join entry of the main menu and the Direct tab show whether a server is up, on the same
  build and, if the owner allows it, how many are in, without logging in and without waiting. The server tells a stranger only
  that, and nothing from a world or a player. `[social] statusReveal` sets it (`counts`, `state` or `off`).
- A status message on Discord. With `[social] statusMessage = true` the server keeps one message up to date with who is online,
  and edits it instead of posting a new one.
- Knock and play dates. `/knock <name>` asks a friend to play in chat, by a Discord ping (the friend links an id with `/discord`
  and the owner approves it) or as mail. `/plan`, `/in` and `/out` make and answer play dates (always UTC, shown with the time
  left), with a line at join and a reminder an hour before and at the start; the friends who are in are pinged on Discord.
  `knock.sent` and `plan.*` are in the default Discord events.
- A board for requests and offers. `/need`, `/spare` and `/board` put lines on a shared board, and the Factions window shows it
  with a small editor.
- A weekly chronicle. Once a week (Sunday 18:00 UTC by default) the server writes who played, which colonies were attacked and
  how many colonists fell, in chat, in the Chronicle window and, if the owner adds `chronicle.weekly`, on Discord.
- Protocol 5711: the page packets and the pre-login status request ride on it; a 0.1.1 server answers neither. Going back to 0.1.1
  means deleting the `[social]` table first.

### Owner safety and world tools

- The server names a stored generation before the risky steps, so the world from before a change is easy to find and is never
  pruned: `auto-heal` before a desync heal, `auto-pin` before a mod re-pin and `auto-upgrade` before `rwmp upgrade` stops the
  server. They show as tier `A` in `saves` and raise the event `rollback.kept`. At most three generations are kept this way,
  and they count in `maxTotalMiB` and `minFreeMiB`. The names are stored in `history/keeps.toml`.
- New command `checkpoint latest <label>` names the newest stored generation as a checkpoint at once, with no join point.
  The three `auto-*` labels are kept for the server.
- A heal-storm breaker stops desync healing for the whole server when games keep drifting: `stormHeals` reload requests in
  `stormMinutes`, a reloaded game that differs again twice, or a reference that the census doubts. It tells the owner (log
  line and the event `desync.storm`), tells the held players with one `[Server] ` line, and ends by itself after
  `stormPauseMinutes`. New command `heal [status|resume]` shows or ends a stop. The breaker does not pause the world clock.
  `status.json` shows the end as `desync.stormUntil`.
- `rollback <n>` and `rollback <n> --preview` show how far back the save is in game days and real hours, what each colony
  loses or gains, who joined since, and that accounts, notes and mail are not rolled back. A confirmed rollback is announced
  to the players with the loss (`[Server] rolling back to the save of ...`), and the returning players' `[Back]` line says how
  much play went back.
- New command `world audit [top N]` and `rwmp audit` show what makes the world big: exact sizes by part, map and colony, and
  an estimate of the largest kinds with one line of advice. The server runs one audit by itself at the 75 and 90 percent
  steps of the world size and raises `world.audit` (add it with `eventsAdd`). The files are in `audit/`.
- New command `mods diff` compares the planned mod list with the pinned one and with the classes in the stored world, and
  says DO NOT SHIP, CHECK FIRST or NOTHING FOUND. It writes nothing to the pin.
- The owner's first-run window can start the world from a single-player save ("Use an existing save"). The window marks a
  save made with other mods.
- `rwmp upgrade` makes the `auto-upgrade` keep first. If the keep fails it only warns, because the archive is the backup.

**Going back to 0.1.1.** The three new `[desync]` keys (`stormHeals`, `stormMinutes`, `stormPauseMinutes`) are inside the
`[desync]` table, which a 0.1.1 server refuses: delete the whole table first. A 0.1.1 server ignores `history/keeps.toml` and
`audit/`; the kept generations age out. Remove `eventsAdd` if it lists `world.audit`.

**Known limits of this part**
- A save made without multiplayer has one colony. It becomes the host colony; other players make their own colonies when
  they join, and the window cannot give them colonies of the save.
- `mods diff` cannot see def names: the server keeps def types with a count and a hash only. It checks package ids and
  class names.
- The heal-storm breaker cannot tell which of two players drifted. It ends the loop of reloads; it does not find the cause.
- `rwmp check` does not show a stopped healer; read `heal` or `status.json` (`desync.stormUntil`).
- The audit's colony sizes use an even share of the world and session saves.

### Game state

- Give a quest to a friend. An open offer that your colony owns has a "Give to another colony" button in the Quests tab. The
  other colony gets a letter, keeps the time left on its own map's clock and is the only one that can accept it. A quest can be
  given once, a colony holds at most 3 handed-over offers, and only offers whose parts the game can move safely are accepted;
  the reason names the first part that stops one. A site that is already placed stays near the giver.
- A gift by pod carries a note. When you launch pods onto a friend's map, a window asks "Add a note to the gift?" (120
  characters). The friend gets a letter "A gift from <colony>" with the contents and the note. The launch of pods and shuttles
  is now checked on every PC: a player can launch only their own colony's pods, and the sender of a gift is always the
  command's own colony.
- "My pawns". In a colony of two or more players, a colonist has a "Mine" button. Other players of the colony see "Claimed by
  <name>" and cannot order or draft that colonist from their game until they take the claim over. This is a courtesy, not
  a lock: a modified client or a mod with its own order command can still order a claimed colonist.
- Going back to 0.1.1: land your pods first (pods in flight that carry a note use the default landing there). The saved
  nodes for handed quests and claims are ignored, and a handed quest then stays with its new owner like any quest.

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
