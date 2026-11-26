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

What the game shows at login depends on the server.

The login window has a box `Remember on this computer`, and it starts ticked. While it is ticked, a login that the
server accepts is saved, and the next time you connect to this server the game logs in by itself, with no window.
Untick it before you press Connect if you want the window to ask every time.

Accounts on: at your first login the game opens the login window. Choose `Set up my login`, type your name and the
server password, and choose your own password. Use a phrase of several words that you use nowhere else. On later
visits the game logs you in by itself, or, if you unticked the box, the window shows `Log in`: type your own password,
not the server password.

Accounts off with a server password: the window is headed `Enter the server password`. It has one field, Server
password, and no Set up my login link. Type your name and the server password the owner sent you. If the game answers
"This server has no personal passwords", join again and type the server password in that window.

Accounts off without a server password: no window opens. The game joins with the name from the Multiplayer settings
(Options, Mod settings, Multiplayer, the `Username` field), so set that name there before you connect.

## 4. When the server runs another build

Steam updates the mod by itself, and a friend usually never sees these windows. When your build and the server's build
differ, the game shows one of two windows.

- The protocol window opens when the server's protocol number differs from your game's. It shows its text in the
  window itself.
- The join window opens when the protocol numbers match and only the builds differ. It has the tabs General, Mod list,
  Files and Configs and a row of buttons at the bottom. `Connect anyway` is off there. The General tab shows both
  builds but does not explain them. Hold the pointer over `Connect anyway` to read why.

There are three cases.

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

## 5. The build id, mod sync and other differences

Hold the pointer over the Multiplayer button on the main menu. The tooltip shows the build id of your game. The owner
can tell you which id the server runs. "Connect anyway" is off for a build difference on purpose.

When the server pins its mod list, open the join window's `Mod list` tab: the button under `Refresh` reads
`Get the server's mods`. The join window opens on its General tab, which does not show the button. When the server has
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
`No Workshop id. Ask the owner.` The button is off without Steam running, and when no missing mod has a Workshop id.
When your mods already match, Steam is running and the server has a verified planned list (its Workshop ids came from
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

## 7. Notes and mail

Type `/note <text>` in the chat to leave a note that every other friend reads the next time they join. Type
`/mail <name> <text>` to leave mail for one friend. At your own join the chat shows the notes and mail that came while
you were away. `/notes` lists the notes and `/mail` lists your mail. The server owner can read stored mail.

## 8. Leaving the game

Quit through the menu. Press Esc, then choose "Quit to main menu" or "Quit to OS". The game shows the window "Saving
the world for the server". Let it finish before you do anything else.

Before you leave, the game lists what keeps moving while you are away: your caravans and their food, transport pods in
flight, your people on a map that is not your colony's, and open trades, caravan forming or splitting, rituals and
other open dialogs. "Leave anyway" goes on and "Stay" returns to the game. A second press of the window's X or Alt+F4
while the list shows also leaves. When nothing keeps moving, no list shows and the leave goes on as before.

## 9. History and letters

Your History tab lists what happened to your caravans, pods and quests while you were away. It also lists news about
the whole world, such as an aurora, for every player. A friend's messages still pass on your screen as they happen.
When a letter offers a choice, the first answer counts on every PC, and a second answer from you or a friend does
nothing. A choice letter that nobody answered stays in the History tab; each colony keeps at most 1,000 of them, and
the oldest go first. The tab refreshes about once a second. News from before this update that names a friend's caravan
shows only in their tab while that caravan exists, and in every tab once it is gone. The pin button does nothing on world
news and on news from before this update.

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
