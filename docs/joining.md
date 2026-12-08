# Joining a Multiplayer server

This guide is for a friend who joins the owner's dedicated server. The mod comes from the Steam Workshop. You
subscribe once and Steam keeps the mod up to date. The owner sends you the link to the Workshop item, the server
address, your name and the server password. What happens at login depends on one server setting. The login window
shows what this server needs.

- Accounts on (`accounts = true`): you choose your own password at your first login and use it from then on.
- Accounts off (`accounts = false`): there is no personal password. You type the server password at
  each login, unless the game remembers it (see section 3), and the name comes from the Multiplayer settings.

If you have no Steam, skip sections 1 and 2 and use Appendix A.

## 1. What you need

- RimWorld 1.6 on Steam.
- The Prepatcher mod. Subscribe to it on the Workshop.
- The link to the Workshop item "Multiplayer (LordRevan)", from the owner.
- The server address, as `host:port`.
- Your name and the server password. With accounts on you need the server password once, to set up your own
  password. With accounts off you need it at every login, unless the game remembers it. The login window shows which
  case applies.

### Starting the world from a single-player save

The owner's first-run window can start the world of the server from a single-player save instead of a new colony
("Use an existing save"). Friends see nothing different: they join the server as before and make their own colonies when the
server allows it. The save's own colony belongs to the owner, who must be the host or an admin of the server.

## 2. Install the mod, once

1. Open the link from the owner and press Subscribe on "Multiplayer (LordRevan)". In the game's mod list the mod
   shows as "Multiplayer". Its package id is `LordRevan.Multiplayer`.
2. If you subscribed to the upstream Multiplayer mod, unsubscribe from it. Two copies of the mod cannot both be
   active.
3. If the game's `Mods` folder holds a `Multiplayer` folder from an older zip install, delete that folder. At its
   start the game also offers to remove it.
4. Start the game, open Mods and activate Multiplayer. Put it below Core, the expansions and Prepatcher. Mod sync
   sets the rest of the list at your first join. Your Multiplayer settings carry over by themselves.

## 3. Connect

Start the game, press Multiplayer and open the Direct tab. Type the address into the field and press Connect. A
shortcut that starts the game with `-connect=<host>:<port>` joins at start.

After your first clean join to a server, the main menu shows `Join <server name>` under Multiplayer. It joins with the
login the game saved for that server. Hold Shift to see the login window first. The server browser opens on the Direct
tab from then on.

What the game shows at login depends on the server.

The login window has a box `Remember on this computer`, and it starts ticked. While it is ticked, a login that the
server accepts is saved, and the next time you connect to this server the game logs in by itself, with no window. Untick
it before you press Connect if you want the window to ask every time. The game keeps a key that works for this server
only and keeps no copy of the text you typed, so a saved login reveals nothing that works on another server. Your
password never crosses the network: the game proves that you know it, and it checks that the server holds it too.

Accounts on: at your first login the game opens the login window. Choose `Set up my login`, type your name and the
server password, and choose your own password of 12 to 128 characters. Use a phrase of several words that you use
nowhere else. The window does not fill in the server password from an earlier saved login, so you type it once. On later
visits the game logs you in by itself, or, if you unticked the box, the window shows `Log in`: type your own password,
not the server password.

If the game leaves the join with the line "The server did not prove that it holds this password. The game left without
logging in.", the server you reached does not hold your password. Check the address and tell the owner. The same line
appears when you try `Set up my login` on a server that has no server password.

Accounts off with a server password: the window is headed `Enter the server password`. It has one field, Server
password, and no Set up my login link. Type your name and the server password the owner sent you. If the game answers
"This server has no personal passwords", join again and type the server password in that window.

Accounts off without a server password: no window opens. The game joins with the name from the Multiplayer settings
(Options, Mod settings, Multiplayer, the `Username` field), so set that name there before you connect.

### Loading screen words

The connecting window says what the game is doing in these words:

| Step | What you read |
|---|---|
| Waiting for the server to prepare the world | `Waiting for the server to prepare the world.` After 5 seconds the line adds the seconds waited, for example `(12 s)`. After 30 seconds a second line says `This is taking a while. A big world can take a minute or more.` After 120 seconds it says `Still waiting. Cancel and try again, or tell the owner (Make a report is in the Escape menu).` |
| Downloading the world | `Downloading the world: 18.2 of 31.0 MB (58%), about 12 s left.` Megabytes are 1,000,000 bytes. The time left shows once the speed is known. Before the size is known the line reads `Downloading the world: 4.1 MB so far.` |
| Catching up | `Catching up with the server: 50 of 200 ticks (25%).` This is the window that stays after the download while your game runs the commands up to the server's tick. |
| Your last join | A second line, `Your last join to this server took 41 s.`, shows from the second join on. The game keeps the time in a small file in its own cache folder, one for each server and account. It stays on your PC. |

Cancel works in every step.

### The line under the server name

Under a LiteNet server's name, in the Join entry of the main menu and in the Direct tab, the game shows one line that says what
the server tells a stranger before you join. It asks when the line is on screen, waits at most two seconds and asks again at most
every 30 seconds. In the Direct tab it waits until you have stopped typing for a second, so it asks about the address you
finished and not about each letter. The line reads one of these:

- `Checking the server...` while it asks.
- `Up, same build, 3 online.` The count shows only when the owner allows it; otherwise the line reads `Up, same build.`
- `Up, but on another build (0.1.1). Update before joining.`
- `The server is starting.`
- `No answer. The server may be off, or too old to answer.` A 0.1.1 server gives this answer too, and so does a server whose
  owner turned the answer off.

The server tells a stranger only its state, its build and, if the owner allows it, how many players are in. It never tells the
name of a player, a colony, a server or a game, the mod list, the date of the world, who is an admin, how you log in, or
whether it has no admin yet (a server that is waiting for its first admin reads as starting). A Steam entry shows no line. The server limits the answers per address, and friends who join through one tunnel may share that limit, so a line can read `No answer` for a moment on a busy evening. The
line is no part of joining: if it never fills, the Join button works as before.

## 4. When the server runs another build

Steam updates the mod by itself, and a friend usually never sees these windows. When your build and the server's build
differ, the game shows one of two windows. When the two RimWorld versions differ, it can also show a message box.

- The protocol window opens when the server's protocol number differs from your game's. It shows its text in the
  window itself.
- The join window opens when the protocol numbers match and only the builds differ. It has the tabs General, Mod list,
  Files and Configs and a row of buttons at the bottom. `Connect anyway` is off there. The General tab shows both
  builds but does not explain them. Hold the pointer over `Connect anyway` to read why.

There are four cases.

Your game is older. With an older protocol, the protocol window says: "The server runs a newer build of the mod. Steam
has not updated yours yet." and has the button `Update now`. With the same protocol and a lower mod version, the join
window shows `Update now` as the first button of its row, and the tooltip of `Connect anyway` says the same text. Press
`Update now`. The game asks Steam to update the mod, and a message box says: "Steam is updating the mod. Start RimWorld
again in a minute and it joins the server." Press OK and the game closes. Start RimWorld again after a minute. At that
start the game joins the server by itself. If Steam has not finished, a message box at the main menu says: "Steam has
not finished updating the mod. This game has <your build> and the server runs <server build>. Press Update now to close
the game again and let Steam finish." Press `Update now` again. If it keeps naming the same two builds, tell the owner.
Once Steam has said that it has no other build (the last case below), the windows of that game session offer no
`Update now` for the server's build, and the protocol window shows the game's usual text with both versions.

Your game is newer. With the same protocol, the join window has no `Update now` button, because there is nothing to
update, and the tooltip of `Connect anyway` says: "The server has not been updated to your build yet. Try again in a
few minutes." With a newer protocol, the protocol window shows the game's usual text with both versions. Wait until the
owner has updated the server.

The game cannot tell which build is newer. This happens with the same protocol, for example for two builds of the same
mod version. The tooltip of `Connect anyway` says: "Your build of the mod differs from the server's." If the join window
has the button `Update now`, press it and follow the same steps as for an older game. If, at the next start, a message
box at the main menu says "Your build of the mod differs from the server's.", Steam has finished and has no other
build to give: tell the owner.

Right after the owner updates the server, the server may refuse you with: "The server runs a new build of the mod and
waits for an admin to join once. Try again in a few minutes." The owner's first join on the new build ends that. Try
again a few minutes later. "The server has no mod reference yet. An admin must join first." means the same: the server
waits for an admin's first join, which on some servers is needed after every restart.

After either text, the window offers `Keep trying`. Press it, and the game tries again every 30 seconds for up to 15
minutes and joins by itself once the owner has joined. `Stop` ends the count. A connection failure, a server that is
still starting and the server's limit on connects keep the count going; any other refusal ends it. `Keep trying` works
when the game logs in by itself: with a saved login, or on a server without a password. A login you type with
`Remember` ticked is saved for this. After a login typed with `Remember` unticked, the window offers no `Keep trying`,
so try again by hand.

The server runs another RimWorld version. A server runs one RimWorld line, 1.6 or 1.7, and its players must run
the same line. A Multiplayer build is made for one line. When the server's protocol number belongs to another line, the
protocol window shows this text and no `Update now`, because updating the mod cannot change the line: "This server runs
RimWorld 1.7, and your Multiplayer build is for RimWorld 1.6. Updating the mod does not change that. To join this
server, start RimWorld 1.7. Choose RimWorld's 1.7 version in Steam under Properties, Betas." Both builds and both
protocols follow on a second line. A 1.7 game that loaded the mod's 1.6 build gets: "This server runs RimWorld 1.7.
Your game runs RimWorld 1.7 too, and it loaded the Multiplayer build for RimWorld 1.6. Close RimWorld, let Steam finish
updating the mod, and start RimWorld again." When the protocols match but the two RimWorld versions are of different
lines, the join stops before the join window with a message box titled "Another RimWorld version": "This server runs
RimWorld 1.6.4871 rev1190, and your game runs RimWorld 1.7.5014 rev77. The two versions cannot play together. To join
this server, start RimWorld 1.6. Choose RimWorld's 1.6 version in Steam under Properties, Betas." In Steam, open the
Properties of RimWorld, then Betas, pick the version the text names, let Steam finish, and start RimWorld again. A
standalone server without a RimWorld version of its own yet refuses such a game with a text of the same shape, for
example "This server runs RimWorld 1.6, and your game runs RimWorld 1.7.5014 rev77." and the same Steam step.

When a join fails and you cannot tell why, or the game shows the Desynced window, press `Make a report`. The Desynced
window has the button next to `Open desync folder`, and it turns on once the desync file is written. Every
Disconnected window has the button above the close button. The game writes `report-<date>-<time>.zip` to the `MpLogs`
folder (in the RimWorld save data folder), opens that folder and copies one summary line to the clipboard. Send the
zip and the line to the server owner. The game keeps the newest 10 reports.

The zip holds `report.txt` (the time, both builds, the server's host without its port, the refusal reason and the
server's text, and the tick of a desync), `logs.txt` (the game log), `metadata.txt` (the mod list and the Harmony
patches) and, for a desync, the newest desync file of this game run as `desync/Desync-<n>.zip`. A desync file that
cannot be read or rewritten is left out, and `report.txt` says so. The zip holds no password, saved login or key.

The game log is the one the desync file holds. The game redacts the game folder, your home folder, your Steam id and the
graphics details in it. The game also removes the port from the address of the server you were on, and from any IPv4
address, bracketed IPv6 address, `localhost` or host name with a dotted ending (such as `play.example.net`) that is
followed by a port. Another form of address keeps its port. This applies to `logs.txt` and to the log inside the desync
file (`local_logs.txt`). The other files of the desync file (the traces, the metadata, the incident tally and the
replay) are copied as the game wrote them. The log still holds your player name and your mod list, so read the zip
before you post it anywhere public.

### The plain-language card

The General tab of the mismatch window opens with a card that says what you need to do, in order, and only the steps
that apply:

1. Update the mod to the server's build. The button is `Update now`.
2. Get the server's mods (`Get 2 of the server's mods.`). The button is `Get the server's mods`. When Steam is not running
   the button is off and its tip says why. A server whose list is not pinned by a verified admin and that misses
   Workshop mods shows `Subscribe to 2 of the server's mods.` with the Subscribe button instead.
3. Sync your mods with the server's list. The button is `Sync with server`. It is off, with the same tip as the button
   at the bottom, when the server does not hold the list.
4. Fix your files and restart. The button is `Fix and restart`.
5. Restart the game.

When nothing is needed the card reads `Nothing is needed. You can join.` Each button on the card is the same button as
the one at the bottom of the window or on the mod list tab: it opens the same window, and it is off exactly when that
button is off. The card never offers an action the buttons lack.

The tabs stay, and so does the row of buttons at the bottom. The tables of builds, files and configs sit under the tick
box `Details for the owner`, off by default. The game remembers the box in the Multiplayer settings of your PC. The
card shows no time estimate, because Steam gives no download size before the download.

## 5. The build id, mod sync and other differences

Hold the pointer over the Multiplayer button on the main menu. The tooltip shows the build id of your game. The owner
can tell you which id the server runs. "Connect anyway" is off for a build difference on purpose.

When the server pins its mod list, the join window shows the button `Get the server's mods` in two places: as a step of the
card on its General tab (`Get 2 of the server's mods.`) and on the `Mod list` tab under `Refresh`. When the server has
a verified planned list with Workshop mods you lack, the window that says the server refused you shows
`Get the server's mods` too, unless that window already offers a login button. For the world's missing mods, a server
that does not pin its list shows `Subscribe to missing` in that place on the `Mod list` tab instead
(`Subscribe to missing (N)` when some missing mods are not on the Workshop): it subscribes on the Workshop, and you
press "Sync with server" once Steam has downloaded them. `Get the server's mods` opens a window that lists what it
downloads and what happens next. `Get the mods` subscribes to each missing mod on the Workshop and waits for Steam,
with a row per mod that shows its progress. When the server pins its mod list (the owner's `[mods] pin = "On"`), the
join window's button then runs Sync with server by itself: it copies the mods, sets the order and settings, restarts
the game and joins again. When the Sync window names a problem, it does not start; read the last paragraphs of this
section. With a planned list, which is the owner's next list, and in the window that says the server refused you, it
only downloads, and your active mods stay as they are. A failed download stops everything before Sync and names the
mod. If Steam shows no progress for 5 minutes, the window offers `Keep waiting`. A mod without a Workshop id shows
`No Workshop id. Ask the owner.` In the join window the button is off without Steam running, and when no missing mod
has a Workshop id. The window that says the server refused you shows the button only while Steam is running. When
your mods already match, Steam is running and the server has a verified planned list (its Workshop ids came from
an admin's game) with Workshop mods you lack, the game offers once per game start to download them in the background,
and you can press `Not now`.

If the window shows other differences (mods, files or configs) on a server of the owner's build, press "Sync with
server". The window lists each mod with its state (matches, Steam has another version, missing). Sync copies your Steam
copy of each listed mod into your `Mods` folder under the same folder name, so Steam's later updates change only the
Workshop folder and the server's list keeps working. It then applies the server's mod order and settings (a copy of
each settings file it replaces stays beside it with the ending `.mpbak-<date>`; a settings file of a listed mod that
the server has no settings for is set aside the same way, so the mod uses its defaults as on the server), restarts the
game and joins again. A file that already has the server's contents is left alone. The copies replace the Steam copies
in every game on this PC, including single player. The game makes each copy in a folder named `MpModSync` next to
`Mods` and moves it in when it is complete, so a copy that fails leaves the old one as it was. If a copy fails, the
window says which mod and why; press Back and sync again.

The window also names a problem a sync cannot fix. A different RimWorld version switches Sync off: update the game, or
ask the owner to re-pin the server on your version. Your own copy of a mod in the `Mods` folder with another version
is named with its folder; remove or rename that folder and sync again. Mods that the owner dropped from the list leave
their frozen copies in your `Mods` folder. They do no harm, and you can delete them. RimPy lists a frozen copy and the
Steam copy of one mod under the same package id, so its duplicate warning for these is expected.

"Connect anyway" is off on this server, because it can start a desync. If a mod says "Ask the owner: Steam no longer
has the version the server uses", Sync changes nothing: post the window in the channel and the owner moves the list.
After a clean join the game offers once per game start to freeze your Steam copies the same way.

"Sync with server" is on only on a server of the owner's build that holds the list; on a game hosted by a friend it is
off. "Fix and restart" stays for the order and settings only and copies no mods.

## 6. When the connection ends

The game reconnects by itself for 15 minutes. After that, press Reconnect.

If your game drifts away from the server's, the chat says "Your game drifted from the server's at tick N" and the game reloads itself from the server's world, usually within a minute and at most a few minutes. Orders you give in the seconds before the reload are not sent. Keep the game open. A server can turn this off, and after a few reloads an hour (a limit the server owner sets) it only tells you; then leave to the main menu and join again.

### Back where you were

After a heal reload ("Your game drifted from the server's"), an automatic reconnect, a press on Reconnect, or a fresh
join to the same server with the same name, the game puts you back on the map you had, with the camera position and zoom
you had. If you had one colonist selected and that colonist is still there, the colonist is selected again. A message in
the top left says what happened: `Back where you were: Home.`, with `Ann is selected.` when a colonist came back, and after
a reconnect `Reconnected after 40 seconds.` in front.

What does not come back:

- The world view. If you looked at the world map, you come back on a map. The restore of the world view would ask the
  server for a join point, so it is left out.
- The time speed. A join leaves the colony as the server left it, often paused, on purpose. When your colony is paused
  you read `Your colony is paused. Press play to go on.` When the server holds it you read `Your colony is held.`
- The open tab (Work, Restrict and the like).
- A view older than 24 hours, a map that no longer exists, a colonist who is gone or has died, and everything for a
  player without a colony (a spectator).

On a server that does not remember your colony, you join as a spectator and pick your colony afterwards. The game then
waits for that for 60 seconds: when you pick your colony in that time, your last view comes back at that moment, once.
Until then the game does not save a new view, so the view you remembered is not lost.

Press Escape within 3 seconds after the join to skip the restore.

The restore changes the map you look at the same way a click on another map does, so the other players see that you are
on that map. It sends nothing else. The game keeps the remembered view in a small file in its own cache folder, one for
each server and account, and the file stays on your PC. A second PC has no file and joins as before.

## 7. Notes and mail

Type `/note <text>` in the chat to leave a note that every other friend reads the next time they join. Type
`/mail <name> <text>` to leave mail for one friend. At your own join the chat shows the notes and mail that came while
you were away. `/notes` lists the notes and `/mail` lists your mail. The server owner can read stored mail.

### While you were away

When you join 10 minutes or more after you last left, one window opens by itself, `While you were away`, if there is
something to show. It has three blocks, and a block shows only when it has content:

- From the server: the `[Back]`, `Notes since you left` and `Mail for you` lines the server sent at the join, which scroll
  out of the chat within a minute, and the plan and board lines of the social features.
- Your colony: the choice letters waiting, whether the colony is held, the colonists now and before, the new entries in
  History, and the colony's age in days.
- Other colonies: one card for each, comparing it with what your game saw when you left: colonists, graves, held or
  playing now, new in the world or gone, or `No change since your visit.`
  The server's own summary adds to a card when the colony's players joined again or called for help since your visit
  (`Joined 2 times since your visit.`, `Distress calls: 3 (last: raid).`) and shows when its players were last seen. When the
  server's `[Back]` lines are missing, the same summary tells what the world did: rollbacks, a changed mod list, a new build.

The tick box `Do not open this window at a join` turns the automatic opening off for good. It is the setting
`showAwayWindow` in your Multiplayer settings, on your PC only. The Who is on window and the Factions window have a
`While you were away` button that opens the window again for the last join of this session. The History button opens the
History tab.

Your game saves what it needs for the cards when you leave and every 5 minutes while you play. A PC with no file has no
earlier visit: the colony blocks then say `No earlier visit on this PC.` and the window opens only for the server's own
lines, for waiting choice letters or for a held colony. The window never reads the colonies' wealth and changes nothing in the game.

### Friends, play dates and the board

These commands work on a standalone server that has the notes module on. Everyone may use them. The texts are plain text that the
server relays; nothing here reads or changes your colony's game.

#### /knock and /discord

`/knock <name> [text]` asks a friend to play. A friend who is online reads `[Knock] ben would like to play: text.` A friend who is
not online and has linked a Discord id is pinged on Discord, if the owner sends `knock.sent` to a Discord webhook. Any other
friend gets the knock as mail, which shows at the next join. You are told which of the three happened. You can knock one friend
once in 30 minutes, six friends an hour, and a friend can be knocked four times an hour by everyone together.

`/discord <id>` asks to link your Discord user id (17 to 20 digits; in Discord turn on Developer Mode, right click your name, Copy
User ID). The server owner has to approve the link before anyone can ping you: the reply says `Waiting for the owner.` and
`/discord` alone says `Linked.`, `Waiting for the owner.` or `Not linked.` The id stays on the server and is never shown to anyone,
and an id that another account has asked for is refused like a wrong one. `/discord off` unlinks. Asking again for the id you
already have changes nothing.

#### /plan, /in and /out

`/plan` lists the open play dates, numbered. `/plan <when> [note]` makes one, `<when>` being `in 3h`, `in 90m`, a weekday and a
time as in `sat 20:00` (the next such day), or a date and a time as in `2026-12-05 20:00`. The time is always UTC and every text
shows it with the time left, because the server cannot know your zone. A play date is at most 14 days ahead; you can have two open
and make or cancel three an hour; the server holds five. The note is at most 60 characters. `/in [n]` and `/out [n]` answer the
next play date, or number n; `/plan cancel [n]` is for the one who made it, or an admin. At join you read up to three open play
dates with who is in, and a line that says to answer with `/in` or `/out` if you have not. One hour before and at the start the
server tells the players online, and pings on Discord the friends who answered in and have an approved link (at most the first
ten of them). A play date is removed six hours after its start.

#### /need, /spare and /board

`/need <text>` and `/spare <text>` put a line of at most 60 characters on the board. You can have three open lines, the board holds
40 and a line stays 14 days. `/board` lists the lines numbered with the colony and the age. `/board remove <n>` is for the poster
or an admin, `/board done <n>` is for the poster and keeps the line a day as filled. At join the server says how many open lines
other players have. In multifaction games the Factions window shows the same board with a small editor and buttons; the buttons
act on the post's own id, so they stay right while others post.

#### /distress

`/distress` asks the friends who are online for help: `[Distress] ben's colony asks for help.` When a big threat (a raid, a siege,
manhunters, mechanoids, an infestation) starts on your colony's map, your game also tells the server by itself, and the friends
read `[Distress] ben's colony is under attack: a raid. Ask in chat if you can help.` A colony is announced once in five minutes,
three times an hour, and the server announces eight in an hour in all. A colony whose players are all offline has no game to tell
the server, so it sends no call; a held colony cannot be attacked at all.

#### /chronicle

Once a week the server writes the week: who played, how many joins and hours, which colonies were attacked and how often, how many
colonists fell, how many play dates were held, board lines posted and rollbacks. `/chronicle` shows the last chronicle and the
week so far, and the Chronicle button of the Factions window opens them. The counts of threats and of fallen colonists are what
the players' games report, so treat the chronicle as a friendly summary and not as a record. A chronicle holds no pawn name and no
text a player wrote.

## 8. Leaving the game

Quit through the menu. Press Esc, then choose "Quit to main menu" or "Quit to OS". The game shows the window "Saving
the world for the server". Let it finish before you do anything else.

Before you leave, the game lists what keeps moving while you are away: your caravans and their food, transport pods in
flight, your people on a map that is not your colony's, and open trades, caravan forming or splitting, rituals and
other open dialogs. "Leave anyway" goes on and "Stay" returns to the game. A second press of the window's X or Alt+F4
while the list shows also leaves. When nothing keeps moving, no list shows and the leave goes on as before.

When your server holds colonies that are away, your caravans and transport pods in flight wait with your maps, and they
start again when your colony is played: press play to start your colony, and your caravans start with it. A caravan of a
friend's held colony shows a lock on the world map. Quests with a timer keep running while you are away. A new server
starts with these colony holds on; an older server whose owner has not switched them on keeps absent colonies running.

### Letting a friend run your colony

You can let a friend run your colony while you are away, for a limited time, on a server that has sitters on (the host sets
`sitterMaxHours`; 0 means off).

1. Before you leave, type `/sitter Sam 12` in the chat, with your friend's name and the hours. Leave the hours out for 24. The
   server answers with the end time. A sit is never longer than the server's limit (48 hours unless the host changed it), and
   the server says so when it cuts yours. A colony has one sitter at a time, and a friend can sit one colony at a time.
2. Leave the game as usual. Your colony is held, as in section 8.
3. Your friend types `/sitter take` when nobody from your colony is in the game (the take is refused while a member plays), or picks
   your colony in the Factions window. The game moves them into your colony. They press play on a map to start it, and run it.
4. The sit ends when the time is up, when a member of the colony types `/sitter end`, when your friend types `/sitter back`, or as
   soon as one of you joins the game again. Your friend is then back in their own colony, and you get one mail that says how
   long they ran it and how many threats and deaths your colony's machines reported. `/sitter list` shows the grants you gave
   and received and the time left. A grant that was never used is told only when it ran out.

A friend can still keep the colony alive and use everything it owns: orders, bills, zones, drafting, caravan orders, research,
royal permits on the colony's own map. A sitter cannot give the colony away or act against another colony. A sitter cannot:

| Group | What is refused |
|---|---|
| Giving goods or silver | trade, gifts to a faction, tribute, a ransom, the price of an AI core request, a trade request, gear dropped on another colony's map |
| Giving people or quests | hand over a quest, banish, release a prisoner, free a slave, claim a pawn, abandon, settle |
| Sending things away | pods or a shuttle sent to give things to another faction or colony or to attack, a caravan ordered to attack a settlement or to enter another colony's map, the loaded quest shuttle sent away, loading a quest shuttle |
| Starting what cannot be undone | launch the ship to the stars, launch a gravship |
| Acting on another colony | change the relations between colonies, use a royal permit on another colony's map |
| Changing the colony's settings | change the colony's storyteller or difficulty (the button in the Factions window is greyed for a sitter) |

A quest shuttle can leave by itself, so what is loaded into it can be gone: a sitter cannot load one, press its autoload toggle
or order a colonist to board it. Without the Odyssey expansion, a shuttle a Royalty permit calls counts as a quest shuttle too.
The shuttle of your own colony and transport pods are judged at their launch. A sitter can still release the colony's
animals. When a sitter does something from the list, nothing happens and nothing is spent, and the sitter sees a message
that names the owner. The `/sitter take` message lists the same refusals.

If a later game or mod update changes something a guard hooks into, each player's game log (Player.log, not the
server's log) shows one error naming the guard (`Sitter guard ... is not applied`). The guard then fails closed for a
sitter: the matching action of a sitter is refused until the guard is fixed. Owners are never affected.

With accounts off on the server, anyone who joins under your friend's name gets the grant. The server says so when you give it.
Turn accounts on if that matters, or only grant a name you trust.

## 9. History and letters

Your History tab lists what happened to your caravans, pods and quests while you were away. It also lists news about
the whole world, such as an aurora, for every player. A friend's messages still pass on your screen as they happen.
When a letter offers a choice, the first answer counts on every PC, and a second answer from you or a friend does
nothing. A choice letter that nobody answered stays in the History tab; each colony keeps at most 1,000 of them, and
the oldest go first. The tab refreshes about once a second. News from before this update that names a friend's caravan
shows only in their tab while that caravan exists, and in every tab once it is gone. The pin button does nothing on world
news and on news from before this update.

### Gift letters and handed-over quests

When a friend lands pods on your map with "land in existing map", the game now asks them first, "Add a note to the gift?".
They may add up to 120 characters or send without a note. You get a letter, "A gift from <colony>", that lists what
came (up to six kinds, then "and N more kinds") and shows their note. The letter is in your colony's stack and archive
only. If the pods cannot land where they were aimed and take the game's default landing, the note and the letter are
dropped.

A friend may also give you an open quest. You get a letter, "<colony> gave you a quest", with the time left, and the
quest row in your Quests tab shows "Handed over by <colony>". The quest stays an open offer with its remaining time,
counted on your own map's clock. Only your colony may accept it; the Accept button of every other colony is greyed with the
reason. You can let it expire like any offer. A colony can have at most 3 handed-over offers waiting, and a quest can be
handed over once.

Royalty's two opening quests, the hunted noble (day 8, with three colonists) and the deserter (day 26), come once to each
colony, on that colony's own days, counted on its home map's clock. The noble needs three colonists and nobody with a royal
title; neither quest comes to a colony on an extreme biome, and a colony the server holds waits. A colony founded in a world
that is already past those days is offered them when it starts, unless it was created from tick zero.

A quest that another quest starts, such as a sub-quest of a relic hunt or a follow-up of a refugee quest, belongs to the
colony of the first quest. A quest that an item or a hack on a site map starts belongs to the colony working there.
Each shows in that colony's Quests tab and is made with that colony's difficulty settings, except that a quest from an
item or a scanner on a site map still takes its threat points from the default settings.

The rare quests that wait out a cooldown (the Sanguophage quests, the orbital fugitive, the survey site, the gravship
wreckage and the Anomaly distress signal) wait per colony, on the world clock: a quest offered to another colony does not
delay yours. A colony's open relic hunt no longer stops the other colonies being offered one.

### Threat and death reports

When a big threat starts on your colony's map, or one of your colonists dies, your game sends the server one short line (for
example `/distress raid 1234` or `/report death 42`). It sends nothing while it catches up after a join, while it is not playing,
or when you are a spectator; every game of a colony sends the same line and the server keeps one. The lines feed the distress call
for your friends and the weekly chronicle, and change nothing in the game.

## 10. Who is on

The `Who is on` button in the chat window (above the Factions button) and at the top of the Factions window opens a table
with one row for each colony: your colony first, then the colonies with someone online, then the others.

| Column | What it shows |
|---|---|
| Colony | The colony's name and colour, and the players who are on it. A colony with nobody on says `nobody is on`, and when it was last seen: `last seen 1 hour ago`, or `not seen yet` for a colony the server never saw. A server without the summary page, and a first visit, show nothing there, and the window then says `left 12 minutes ago` when your game watched the last player leave in this session. |
| Looking at | Where each player looks: `your colony`, another colony's name, or `the world map`. |
| Speed | `paused`, `normal`, `fast`, `superfast`, `ultrafast` of the colony's first map, or `held` with a lock. |
| Date | The game's date on that map. |
| Clock | `same day`, `3 days ahead` or `1 day behind` compared with your colony. |

The top line reads `World clock: day 45`. The clock of a colony is the clock of its first map, and it does not move while
nobody plays the colony, so a colony can be days ahead of or behind yours. Everyone sees every colony's date and the days
ahead or behind. A colony that nobody plays keeps the tick it had when its players left, and the window never ticks it.

Hold the pointer over a player in the chat list to read the colony's speed and clock. The window only reads. It closes
with the X.

### Colony difficulty

Each colony has its own storyteller and difficulty, the dials of the game's storyteller picker. Raids, quests and
events on a map follow the dials of the colony that owns it, and the other colonies keep their own. The Factions window
shows the dials under each colony's name, as in "Storyteller: Cassandra Classic. Difficulty: Rough.", and every player
sees the line of every colony. A game without colonies (multifaction off) has none of this and works as before.

To change your colony's dials, press "Colony difficulty" on your colony's row in the Factions window. In a
multifaction game, the Options "Change storyteller" page opens the same window. The window edits a copy of the dials.
Change what you want, then press "Apply to <colony>" to send it, or "Reset my changes" to drop your changes. Nothing
changes for anyone until you apply. The button is greyed when your colony cannot change its dials now, and its tooltip
gives the reason. If the server is set to locked, only an admin can change the dials.

A colony can change its dials once a day of world time (60,000 ticks). A new colony can make its first change at once. A
refused change says how long is left, and a change that is refused after you pressed Apply shows you the reason. Every
change is announced in chat to everyone, with the name of the player who made it, so everyone can see who changed what.
The announcement changes nothing in the game and nothing in a save.

Classic mortars is the same for the whole world. The Anomaly playstyle is copied from the world default when a colony
is made and never changes. A new colony starts with a copy of the world default, which is at first the storyteller the
world was created with and which an admin can change.
Caravans, temporary maps and world events follow the world default.

## Appendix A. Without Steam

Use this only if you cannot subscribe on the Workshop. The owner sends you a zip file of the mod,
`rimworld-mp-mod-<version>-<build>.zip`, and its checksum file `<zip>.sha256`. Sections 3 to 9 apply to you as
written, except section 4: a zip install has no `Update now` button. When the server runs another build, ask the
owner for the zip of that build and install it again as in A2.

### A1. Check the file

Compare the zip with the checksum the owner sent.

- Windows (PowerShell): `Get-FileHash .\<zip> -Algorithm SHA256`. The hash it prints must equal the one in the
  checksum file. PowerShell prints capital letters and the checksum file holds small letters, so compare them without
  regard to letter case.
- Linux and macOS: `sha256sum -c <zip>.sha256` in the folder that holds both files. It must print `OK`.

### A2. Install

If the game's `Mods` folder already holds a `Multiplayer` folder from an older build, delete that folder first.
Unpacking over it would leave files of the old build in place.

Unpack the zip into the game's `Mods` folder, so that `Mods/Multiplayer/About/About.xml` exists. The package id of the
mod is `LordRevan.Multiplayer`. A zip copy and a Workshop copy must not both be active, so unsubscribe from the
Workshop item or keep it inactive. The upstream Multiplayer mod uses the package id `rwmt.Multiplayer` and must be off
as well.

### A3. Mod order

Put Multiplayer below Core, the expansions and Prepatcher.
