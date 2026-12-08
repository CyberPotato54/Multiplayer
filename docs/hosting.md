# Hosting the server with Docker

This guide runs the fork's dedicated server from the release image, on Linux with Docker or on Windows and macOS with
Docker Desktop. `docs/hosting-unraid.md` is the guide for Unraid and the deeper reference for everything here: every
setting, every log line and every recovery step.

You need:

- Docker Engine on Linux, or Docker Desktop. The image is built for `linux/amd64` and `linux/arm64`.
- Two files from this repository: `deploy/settings.first-run.toml` and `deploy/settings.example.toml`.
- RimWorld with the mod from the Workshop item, on the build that matches the image (see below).
- For friends outside your network: a UDP port that you can forward on your router.

## Getting the image

```bash
docker pull ghcr.io/cyberpotato54/multiplayer:0.1.3
```

The image's tag must match the build of the Workshop mod. Image `0.1.3` is the server of the Workshop build of version
0.1.3, which runs protocol 5712. Version 0.1.2 ran protocol 5711 and 0.1.1 ran 5710, and a client joins only a server of
its own build. The build string is `0.1.3+` followed by the build id in `deploy/release-build.txt`. The server logs its
build and protocol at every start, in a line that starts with `Build 0.1.3+`, and the tooltip of the Multiplayer button
in the game's main menu shows the client's. Use a version tag, never `latest`. When the Workshop mod updates, move to
the image with the matching tag (see "Updating and rolling back").

### Platforms

The tag holds one image for `linux/amd64` (x86-64 PCs and servers) and one for `linux/arm64` (64-bit Arm Linux).
Docker pulls the one that matches the machine, and both carry the same build, so the commands in this guide are the
same on both. To see which one you have:

```bash
docker image inspect -f '{{.Os}}/{{.Architecture}}' ghcr.io/cyberpotato54/multiplayer:0.1.3
```

There is no image for 32-bit Arm. To build the image yourself for another machine, pass the platform and the release
build id, from the repository root:

```bash
docker buildx build --platform linux/arm64 --build-arg MP_GIT_HASH=$(tr -d '\r\n' < deploy/release-build.txt) -t multiplayer:0.1.3-arm64 --load -f Source/Server/Dockerfile Source
```

The build needs BuildKit (`docker buildx version` prints a version). The compiler runs on your own machine's
platform, but a few steps of the last stage run inside the target platform's image. Docker Desktop runs them through
its built-in emulation. On Docker Engine on Linux, install the emulation once before building for the other platform:
`docker run --privileged --rm tonistiigi/binfmt --install arm64` (or `amd64` on an Arm machine).

## Preparing the data

The server keeps everything in `/data` inside the container: `settings.toml`, the world, the accounts and the world's
history. It runs as uid 99, gid 100, it must own `/data`, and it refuses to start without `/data/settings.toml`.

Make your first settings file from `deploy/settings.first-run.toml`. Copy it to a file named `settings.toml`. The server
password has at least 12 characters, and the server refuses to start with the placeholder `SET_ON_THE_SERVER`. Make a
password and keep it in your own notes, because the server does not keep it in readable form and never shows it again. A
random password on Linux or macOS:

```bash
tr -dc 'A-Za-z0-9' </dev/urandom | head -c 24; echo
```

Turn the password into the line that `settings.toml` holds. The command asks for the password without showing it and
prints a `passwordVerifier = "..."` line:

```bash
docker run --rm -it ghcr.io/cyberpotato54/multiplayer:0.1.3 --server-password
```

Put that line in `settings.toml` in place of the `password` line. The file holds no readable password then. A plain
`password` line still loads, and the server logs that it holds the password in plain text. A file with both keys stops
the start. Once the container runs, `docker exec -it rimworld-mp mpctl server-password` does the same.

Set the world rules in it now (`asyncTime`, `multifaction` and `timeControl`). They are fixed when the world is
created, and `docs/hosting-unraid.md` explains them under "The world rules come from settings.toml".

### Option A: a named volume

This is the choice on Docker Desktop for Windows and macOS, and it works on Linux too.

```bash
docker volume create rimworld-mp-data
```

A new named volume takes the image's `/data`: owner 99:100, mode 700. Copy `settings.toml` into it as uid 99, so the
server can read it. `docker cp` writes files as root, and the server cannot read a file that only root can read.
In bash, from the folder that holds `settings.toml`:

```bash
docker run --rm -i --user 99:100 -v rimworld-mp-data:/data --entrypoint sh ghcr.io/cyberpotato54/multiplayer:0.1.3 -c 'cat > /data/settings.toml && chmod 600 /data/settings.toml' < settings.toml
```

In PowerShell, from the folder that holds `settings.toml`:

```powershell
docker run --rm --user 99:100 -v rimworld-mp-data:/data -v "${PWD}\settings.toml:/in/settings.toml:ro" --entrypoint sh ghcr.io/cyberpotato54/multiplayer:0.1.3 -c "cp /in/settings.toml /data/settings.toml && chmod 600 /data/settings.toml"
```

Check the result. The file must belong to `99 100` with mode `-rw-------`:

```bash
docker run --rm --user 99:100 -v rimworld-mp-data:/data --entrypoint ls ghcr.io/cyberpotato54/multiplayer:0.1.3 -ln /data
```

Use the same command to replace `settings.toml` later, while the server runs, then apply it with
`docker exec rimworld-mp mpctl reload`.

### Option B: a bind mount on Linux

A folder on the host that your user owns, with the container running as your user:

```bash
mkdir -p ~/rimworld-mp/data && chmod 700 ~/rimworld-mp/data
cp settings.toml ~/rimworld-mp/data/settings.toml && chmod 600 ~/rimworld-mp/data/settings.toml
```

In the run line below, put `--user "$(id -u):$(id -g)"` before the image name and use
`-v ~/rimworld-mp/data:/data` in place of `-v rimworld-mp-data:/data`. You then edit `settings.toml` on the host. Do
not use a bind mount from a Windows drive with Docker Desktop: it keeps no owner or mode, so `settings.toml` and the
accounts file would be readable by anyone with access to the folder.

## Running the server

The hardened run line, for a named volume:

```bash
docker run -d --name rimworld-mp \
  --restart unless-stopped --stop-timeout 10 \
  --log-opt max-size=10m --log-opt max-file=3 \
  --read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777 \
  --cap-drop ALL --security-opt no-new-privileges=true \
  --memory 1g --memory-swap 1g --pids-limit 128 \
  -p 30502:30502/udp -v rimworld-mp-data:/data \
  ghcr.io/cyberpotato54/multiplayer:0.1.3
```

The same in PowerShell:

```powershell
docker run -d --name rimworld-mp `
  --restart unless-stopped --stop-timeout 10 `
  --log-opt max-size=10m --log-opt max-file=3 `
  --read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777 `
  --cap-drop ALL --security-opt no-new-privileges=true `
  --memory 1g --memory-swap 1g --pids-limit 128 `
  -p 30502:30502/udp -v rimworld-mp-data:/data `
  ghcr.io/cyberpotato54/multiplayer:0.1.3
```

| Option | Why |
| --- | --- |
| `--restart unless-stopped` | The server stops by itself at the end of the first-time setup and after a rollback, and Docker starts it again. Without a restart policy it stays down. |
| `--stop-timeout 10` | `docker stop` gives the server 10 seconds to save the command log and disconnect players. |
| `--log-opt max-size=10m --log-opt max-file=3` | Docker's default log driver does not rotate, so the log would grow without limit. |
| `--read-only`, `--tmpfs /tmp:...` | Only `/data` and a small `/tmp` in memory are writable. |
| `--cap-drop ALL`, `--security-opt no-new-privileges=true` | No Linux capabilities and no way to gain privileges. The server needs none. |
| `--memory 1g --memory-swap 1g --pids-limit 128` | Bounds on memory and threads. `docs/hosting-unraid.md` explains the numbers under "The container's restrictions". |
| `-p 30502:30502/udp` | The game port. The server uses UDP only. |

Read the log with timestamps:

```bash
docker logs -t rimworld-mp
```

The health check reports `healthy` within a minute of the start:

```bash
docker inspect -f '{{.State.Health.Status}}' rimworld-mp
```

Give the server a console command with `docker exec rimworld-mp mpctl <command>`, for example
`docker exec rimworld-mp mpctl player list`. `docs/hosting-unraid.md` lists the commands.

### With Docker Compose

`Source/Server/docker-compose.yml` holds the same restrictions with a bind mount `./data`, owned by uid 99. In
`Source/Server`:

```bash
mkdir -p data && sudo chown 99:100 data && sudo chmod 700 data
sudo cp settings.toml data/settings.toml && sudo chown 99:100 data/settings.toml && sudo chmod 600 data/settings.toml
docker compose up -d
```

The compose file names the image by its release tag. Its `build` section is optional and builds the same image from
the release tag's source, with the release build id in `deploy/release-build.txt`.

## First-time setup

A new server has no world and no admin. Keep the port closed to the internet until step 4 is done, and do steps 2 and
3 on your LAN.

1. **Start with the first-run settings.** With the `settings.toml` from `deploy/settings.first-run.toml` in `/data`,
   start the container. The log shows `Waiting for a client to upload world data.`
2. **Upload the first world.** In RimWorld, open Multiplayer, Connect, and enter the server's LAN address with `:30502`.
   Enter the server password from your notes. The bootstrap window lists the world rules from `settings.toml`. Press
   `Create game and upload save` and create the colony. The server logs `Bootstrap: wrote save.zip. Configuration
   complete; stopping server.` and exits with code 0. The restart policy starts it again, and the new run logs `Seeded
   Saved/ directory from save.zip`. Connect again: the world loads.
3. **Make yourself the first admin.** Set `accounts = true` under `[identity]` in your `settings.toml`, put it in
   `/data` again and reload. Then list your name and join:

   ```bash
   docker exec rimworld-mp mpctl reload
   docker exec rimworld-mp mpctl player add <your name>
   ```

   Join with that name. The game says that the name has no password yet: choose `Set up my login`, type the server
   password and choose your own password, a phrase that you use nowhere else. While you are in the game, run
   `docker exec rimworld-mp mpctl admin add <your name>`. The reply names the date your password was set.
   `players.toml` in `/data` now holds your account with `admin = true`. `docs/hosting-unraid.md` describes the file
   route as well, under "Accounts and admins".
4. **Switch to the play settings.** Make a new `settings.toml` from `deploy/settings.example.toml`: the same world rules
   as before, a new server password (make its `passwordVerifier` line as above), accounts on, colonies owned by their
   players, the colony holds (a colony whose players are all away is paused) and the mod pin on. Put it in `/data`,
   leave the game and restart the container with `docker restart rimworld-mp`. A reload is not enough here: it keeps the
   unpinned mod list of your earlier joins in memory. Then join first, so the server pins the mod list from an admin's
   join, and click Join on your own colony. `docker exec rimworld-mp mpctl mods status` shows the pinned list. Then open
   the port (see "Networking").

For each friend: `docker exec rimworld-mp mpctl player add <name>`, then send them the address, their name and the
server password. They choose their own password at the first login, as `docs/joining.md` says. When every friend has
a password, change the server password ("The server password's life" in `docs/hosting-unraid.md`).

**Open bootstrap.** `-e MP_REQUIRE_SETTINGS=0` lets the server start without `settings.toml`, and then the first client
to connect sets up the server, its password included. The game sends the server password as a verifier, and the server
writes `passwordVerifier` to the new `settings.toml`. The upload carries that verifier readable on the network: a person
who records it and any later login with the server password can log in with the server password. Use it on a LAN only,
never while the port is forwarded or reachable from the internet.

## Mods

The server holds one mod list for the world. Every player's game must match it: the same mods, the same versions,
the same order and the same mod settings. The list comes from your game.

**Before the first upload.** The game that creates the world in step 2 of "First-time setup" plays it with its own
active mods, and those become the world's mods. Set that list up first:

- Harmony, Core, the expansions and Prepatcher, then Multiplayer right below them.
- Multiplayer Compatibility, below Multiplayer. It depends on the original Multiplayer mod, and the Mods page counts
  this mod as that one.
- Only mods that work in Multiplayer. With Multiplayer active, the game's Mods page shows a score from 1 to 4 beside
  each mod, 4 being the best. Hold the pointer over a score to read what it means.

**Where the server's list comes from.** With the play settings (accounts on and `[mods] pin = "On"`), the first join
of an admin supplies the list when none is pinned, and the server pins it: it stores it in `modpin.bin` in `/data`
and keeps it across restarts. Until then the server refuses everyone else with `The server has no mod reference yet.
An admin must join first.` A player whose mods differ gets the join window with `Connect anyway` switched off.

```bash
docker exec rimworld-mp mpctl mods status
docker exec rimworld-mp mpctl mods export
docker exec rimworld-mp cat /data/modlist.json > modlist.json
```

`mods status` names who pinned the list and when, with the RimWorld version and the start of the list's hash.
`mods export` writes `modlist.json` to `/data`, with each mod's name, package id and Workshop id, and the last line
copies it out. `mods` alone lists the mods by name.

**What each friend does.** With the pin on (`[mods] pin = "On"` and accounts on), a friend whose mods differ gets
`Get the server's mods` on the join window's `Mod list` tab, under `Refresh`, for the missing mods of the pinned list.
The join window opens on its General tab, so tell friends to open the `Mod list` tab. The button opens a window that
lists what it will download and what happens next. `Get the mods` subscribes to each missing mod on the Workshop,
waits for Steam with a row per mod, and then runs `Sync with server` by itself: it copies the mods into the game's
`Mods` folder, applies the server's order and mod settings, restarts the game and joins again. When the Sync window
names a problem, it does not start. These frozen copies keep
their game on the pinned versions when Steam updates a mod. The one-click Sync needs the pin on. With the pin off, the
`Mod list` tab shows `Subscribe to missing` in that place for the world's missing mods, as before: it subscribes on
the Workshop, and the friend presses `Sync with server` after Steam has downloaded the mods. The window that says the
server refused a friend offers `Get the server's mods` only for a planned list (see below) and only while Steam is
running, and there it only downloads. The button is off without Steam running, and when no missing mod has a Workshop
id. A mod without a Workshop id shows `No Workshop id. Ask the owner.`, and a failed download stops everything before
Sync and names the mod. `docs/joining.md` section 5 explains the windows.

If you do not want the button, or a mod has no Workshop id, send the friends the list instead: `modlist.json`, or a
list saved from the game's Mods page. Each friend subscribes to every mod on it on the Workshop, joins and presses
`Sync with server` in the join window. The Sync window shows a listed mod that they lack as
`Missing: press Get the server's mods or Subscribe to missing on the Mod list tab`. A Workshop collection of the mods,
with the "required items" of each mod, also works.

**The planned list.** The pinned list is what the world runs now. A planned list is what you want it to run next, and
it lets friends download the new mods before you change the world. Drop it before the first upload, or before you
change the mods of a running world. Before the world exists, only a friend who already has a password can download
from it (see below).

- Export the list from RimPy, copy the game's `ModsConfig.xml`, or save a list on the Mods page as an `.rml` file. Copy
  it in as the server's user, so the server can read it. In bash, from the folder that holds it:

  ```bash
  docker run --rm -i --user 99:100 -v rimworld-mp-data:/data --entrypoint sh ghcr.io/cyberpotato54/multiplayer:0.1.3 -c 'cat > /data/modlist-planned.xml' < Use_me.xml
  ```

  With a bind mount (option B), copy the file into the data folder on the host as `modlist-planned.xml`. The server
  reads the package ids (and the names in an `.rml` file) and nothing else.
- `docker exec rimworld-mp mpctl mods plan reload` always reads the file. `docker exec rimworld-mp mpctl reload` reads
  it too, unless the reload fails because `settings.toml` or `players.toml` cannot be read or breaks a rule. A failed
  reload changes nothing, so it keeps the planned list it had. A restart reads the file too. `mods plan clear` removes
  the file and the Workshop ids that the server keeps for it.
- The file holds no Workshop ids. Your own game must connect once as an admin with these mods installed, active or not.
  The server then keeps their ids in `/data/modlist-planned.ids`. Friends can download only the mods that have an id.
  The list is verified when every id came from an admin's game or from the pinned list, and only a verified list
  offers friends the download. With accounts off, the ids come only from the game that uploads the world during
  setup, and the server does not use them for the friends' one-click download until an admin's join replaces them.
  That join happens after you turn accounts on.
- `docker exec rimworld-mp mpctl mods status` adds the planned list: how many mods it holds, how many have a Workshop
  id, whether it matches the pinned list, and the mods that still lack an id. When some ids did not come from an
  admin, it counts them. The log names a refused file and why.
- A planned list that names `rwmt.multiplayer` is read as this server's mod, `LordRevan.Multiplayer`, and the log says
  so.
- A friend gets the planned list after a successful login. With accounts on, that means a friend on the player list
  (`mpctl player add`). A friend who knows only the server password gets nothing.
- During setup, only a listed friend who already has a password can download from the list. Such a password exists
  only when accounts are on and `players.toml` was kept from an earlier world. The server checks it, sends the list
  and then refuses the friend as before. A friend who has never logged in has no password yet, so they cannot download
  from it during setup.
- After the world is uploaded, a friend who has never logged in chooses their password at their first join and gets
  the list then. While the server has no mod list yet (with the pin on, before your first normal join), the server
  refuses them with `The server has no mod reference yet. An admin must join first.` That refusal window carries
  `Get the server's mods` when an admin's join has already given the server verified Workshop ids. Any later join
  offers the list too.
- When a new verified planned list is ready, every player in the game gets one chat line that gives the number of new
  and removed mods, and the webhook gets `mods.planned`. The list is ready after you edit `modlist-planned.xml` and
  run `mpctl mods plan reload`, or when an admin's join gives the Workshop ids that verify it. The server says nothing
  about the list it read at its start. A friend whose mods already match is offered the list once per game start, when Steam is
  running and the list is verified and has Workshop mods they lack, as a background download that leaves their active
  mods as they are.
- With a planned list, `Get the server's mods` only downloads. The refusal window offers it for the planned list. With
  the pin on, the join window's button always serves the pinned list. With the pin off, the join window offers the
  planned list only when the world's list misses no mod with a Workshop id. The friend's active mods stay as they are
  until the pin changes and they press `Sync with server`.

**Changing the mods of a running world.** The world holds things from its mods. When a mod leaves the list, the game
drops what that mod added to the world at the next load, and some mods damage a world when they are removed. Adding
a mod is usually safe; read its Workshop page first. Then:

1. Take a backup (see "Backups").
2. Change the list in your game. To move to a newer version of a mod that you froze, first delete its frozen copy,
   the folder in the game's `Mods` folder that is named with its Workshop id. Export the new list, copy it to
   `/data/modlist-planned.xml` and run `docker exec rimworld-mp mpctl mods plan reload`. Join your game once as an admin
   so the server learns the Workshop ids, and tell the friends to join and download the mods early.
3. Run `docker exec rimworld-mp mpctl mods pin <your name>`.
4. Join with the new list within 10 minutes (`armMinutes` under `[mods]`). Your join replaces the pinned list, and
   every other player in the game is disconnected and told to restart with the new mods. Accept the offer to freeze
   your mod versions.
5. Each friend presses `Get the server's mods` at their next join. On this pinned server it subscribes to the new mods
   and syncs. When the pinned list matches the planned list, `mods status` says so, and `mods plan clear` removes the
   file. If you pin another list later and keep the file, the server stops offering the planned list to friends,
   because it was the world's list already, and the log says so. A changed file is offered again.

`docs/hosting-unraid.md` has the full reference under "After a mod update" and "How friends follow the list".

## Networking

The server uses one port, UDP 30502. No TCP port is needed.

- **Router:** forward UDP 30502 to the LAN address of the machine that runs Docker. Friends connect to your public
  address with `:30502`.
- **Firewall on Linux:** allow the port, for example `sudo ufw allow 30502/udp`. Docker publishes the port through its
  own rules, which some host firewalls do not see.
- **Docker Desktop on Windows:** allow inbound UDP 30502 in Windows Defender Firewall if Windows asks or if friends on
  the LAN cannot connect.

No password crosses the network. The game proves the password with a challenge and a proof, and a new password travels
sealed. Before it has a name, a connection may send only the protocol packet, then the login start and the proof on a
server with a password or accounts (or the username packet on a server with neither), each at most 64 KiB. A person who
records a login can still guess a weak password offline, so the server password and every new password need 12 or more
characters and must not be a common password (the Host window of a hosted game has no such rule). The game traffic
itself is not encrypted, and a person in the middle who controls the connection can take over a session after a correct
login. Every player should use a password that they use nowhere else. `SECURITY.md` lists the limits.

A game that a player hosts from the Host window uses the same login with the host's password. The arbiter, the headless
helper game of a hosted game, cannot join a hosted game that has a password. This was so before v0.1.1 too.

## Updating and rolling back

The image tag is the version. Five minutes before an update, run
`docker exec rimworld-mp mpctl shutdown warn 5m update` to warn the players. At zero, pull the new tag, stop the old
container, keep its log and start a new container from the new tag with the same volume:

```bash
docker pull ghcr.io/cyberpotato54/multiplayer:<new tag>
docker stop rimworld-mp
docker logs -t rimworld-mp > rimworld-mp-$(date +%Y%m%d-%H%M%S).log 2>&1
docker rm rimworld-mp
```

Then run the run line above with `<new tag>` in place of `0.1.3`. The world stays in the volume. Every player moves
to the matching Workshop build, and with the mod pin on an admin joins first, so the server pins the list on the new
build. After an update, the webhook says when friends can join (`server.ready`), so the owner no longer relays it by hand.

After an update, `docker exec rimworld-mp mpctl status full` shows the build, the pin state and anything that needs
attention. `docker exec rimworld-mp mpctl status --json` prints the same values as one line for scripts.

The update from 0.1.0 to 0.1.1 has two more steps, one before the start and one after it. Before the start, if
`settings.toml` has `hasPassword = true` with `password = ""` and accounts are off, set `hasPassword = false`: on 0.1.1
that pair refuses every login. With accounts on it keeps meaning no server password. The first start with accounts on
rewrites `players.toml` in the new form and logs `Converted <n> password hashes in players.toml to login verifiers.` A
start with accounts off and a reload leave the old form, so restart once after you turn accounts on. The server still
loads a plain `password` and warns about it. Make the verifier of your current server password and swap the line, as in
"Preparing the data". Type the password when the command asks for it. Every swap changes the salt, whatever the
password: the verifier has a random salt of its own, and the plain key was salted from `server-secret.bin`. On a server
with accounts off every saved login then stops fitting: the game shows `The saved password was rejected and has been
forgotten.` and each friend types the password once. A server with accounts on keeps its players' own saved logins, and
a set-up needs nothing saved. The same happens when `server-secret.bin` is lost while a plain `password` is in use. If
the command refuses the password because it has fewer than 12 characters or is a common one, choose a new password of 12
or more characters and give it to the players. With accounts off every player needs it, and with accounts on only a
first login does.

```bash
docker exec -it rimworld-mp mpctl server-password
```

Put the printed `passwordVerifier = "..."` line in `settings.toml` in place of the `password` line, then reload:

```bash
docker exec rimworld-mp mpctl reload
```

Every player then updates the mod, since a game of protocol 5709 is refused.

To roll back, do the same with the older tag. Take a backup before every update, because an older build may not read
what a newer one wrote. Going back from 5710 to 5709 means restoring the backup from before the update: a `players.toml`
in the new form does not load on 5709. Going back from 0.1.3 (5712) to 0.1.2 (5711) also means restoring the backup from before the update: 0.1.3 keeps each colony's DLC waits where 0.1.2 does not read them, and a 0.1.2 server refuses to start with `sitterMaxHours` in `settings.toml`. `docs/hosting-unraid.md` covers the cases under "Going back to an older build".

The server marks a new data directory with `line.txt` (`1.6`) and refuses a folder that a RimWorld 1.7 server marked,
before it writes anything into it. Going back from a 1.7 server means giving this server its 1.6 data directory again;
`docs/hosting-unraid.md` has the steps under "Going back to RimWorld 1.6".

## Backups

Stop the server first, so the files are not written while you copy them, and start it again afterwards. Copy all of
`/data`: `settings.toml`, `players.toml`, `server-secret.bin`, `save.zip`, `Saved/`, `history/` (the stored generations
of the world), the `modpin.*` files, the `modlist-planned.*` files and `mailbox.toml`. `desyncs/` holds desync reports
and can be left out.

For a named volume, in bash:

```bash
docker stop rimworld-mp
docker run --rm -v rimworld-mp-data:/data:ro --entrypoint tar ghcr.io/cyberpotato54/multiplayer:0.1.3 -czf - -C /data . > rimworld-mp-data-$(date +%Y%m%d).tar.gz
docker start rimworld-mp
```

In PowerShell, into the current folder:

```powershell
docker stop rimworld-mp
docker run --rm -v rimworld-mp-data:/data:ro -v "${PWD}:/backup" --entrypoint tar ghcr.io/cyberpotato54/multiplayer:0.1.3 -czf /backup/rimworld-mp-data.tar.gz -C /data .
docker start rimworld-mp
```

A `players.toml` from before 0.1.1, in a backup or in the tar of an update, holds each password in a form that works as
a login key for its account. The rewritten file does not. Only a start with accounts on rewrites it, so restart once
after you turn accounts on. Keep such copies as private as the live file, or delete them once the upgrade is settled. A
player who changes their password after the upgrade makes old copies useless unless the holder also recorded the change
and a later login.

To restore, stop the server, then unpack a backup into an empty volume as uid 99:

```bash
docker volume create rimworld-mp-data-restored
docker run --rm -i --user 99:100 -v rimworld-mp-data-restored:/data --entrypoint tar ghcr.io/cyberpotato54/multiplayer:0.1.3 -xzf - -C /data < rimworld-mp-data-20261124.tar.gz
```

and start the container with that volume. With a bind mount, stop the server and copy the folder. The server keeps
its own rollback points in `history/` too; `docs/hosting-unraid.md` explains them under "Rolling back the world".

## More

- `docs/hosting-unraid.md`: Unraid, and the full reference for settings, accounts, the mod pin, rollbacks and the log.
- `docs/joining.md`: the guide for players.
