# Hosting the dedicated server on Unraid

Status: this runbook describes the release image of v0.1.3, `ghcr.io/cyberpotato54/multiplayer:0.1.3`.

This runbook runs the fork's dedicated server as a Docker container on an Unraid server `<server>` (`<server-ip>`).
It is also the deeper reference for every host: `docs/hosting.md` is the short guide for Linux Docker and Docker
Desktop. The game uses one port, 30502/udp.

Fill in your own values where the commands show these placeholders:

- `<server-ip>`: the Unraid server's LAN address, for example `192.0.2.10`.
- `<server>`: the Unraid server's host name.
- `<repo path>`: the folder of your copy of this repository on a Windows PC, for example `C:\src\Multiplayer`. The
  commands need only the files under `deploy/`, so a download of the repository works as well as a clone.

In this runbook "the tunnel" is whatever makes the game port reachable from the internet: a forward of UDP 30502 on
the router, or a UDP tunnel service that forwards to `<server-ip>:30502`. "Open the tunnel" means switching that on,
and "close the tunnel" switching it off.

## Build and tag the image

The release image is on the GitHub container registry. Pull it on the server:

```bash
docker pull ghcr.io/cyberpotato54/multiplayer:0.1.3
```

The image's tag names the mod's build. Image `0.1.3` is the server of the Workshop build of version 0.1.3 (protocol
5712, build id in `deploy/release-build.txt`), and a client joins only a server of its own build. Version 0.1.2 ran
protocol 5711 and 0.1.1 ran 5710, and their games cannot join a 0.1.3 server. Use the tag that matches the mod your players run, never `latest`. When the Workshop
mod updates, move to the image of the new build (see "Updating to a new main"). The image is about 206 MB.

### Building the image yourself

A local build is the same server only when it builds the same source with the release build id. Check out the release
tag and build from `Source/` with the id in `deploy/release-build.txt`:

```bash
git checkout v0.1.3
docker build --build-arg MP_GIT_HASH=$(tr -d '\r\n' < deploy/release-build.txt) -t ghcr.io/cyberpotato54/multiplayer:0.1.3 -f Source/Server/Dockerfile Source
```

The Dockerfile needs BuildKit. `docker build` uses it when the buildx plugin is installed (`docker buildx version`
prints a version), and the legacy builder stops at the first `FROM`. `docker buildx build` with the same arguments also
works.

The id goes in by hand because the Docker context has no `.git` directory, and `Common.csproj` would otherwise take it
from `git describe`. The server reports it as its build (`0.1.3+` and the id), and a client with `sameBuildOnly` (the
default) joins only a server whose build string equals its own. The id is the short hash of the commit the Workshop mod
was built from, in the fork's development repository. This repository receives each release as one snapshot commit
with another hash, so `git rev-parse` gives a build string that no released client accepts. Use the id in
`deploy/release-build.txt`, never `git rev-parse`. The files under `Source/` at the release tag are the ones that built
the Workshop mod, apart from `Source/Server/Dockerfile` and `Source/Server/docker-compose.yml`, which the build context
leaves out.

The Dockerfile refuses a build without the id (`Pass the commit with --build-arg MP_GIT_HASH=<short sha>.`) and a value
that is not exactly 7 lowercase hex characters (`MP_GIT_HASH must be exactly 7 lowercase hex characters, ...`). A
server without the id would report a bare version, and every client with `sameBuildOnly` would refuse it.

`Source/Server/docker-compose.yml` runs the same image on a host without the Unraid template; `docs/hosting.md`
explains it. Its optional build reads the id from the environment
(`MP_GIT_HASH=$(tr -d '\r\n' < ../../deploy/release-build.txt) docker compose build` in `Source/Server`), and `Source/.dockerignore` keeps its data folder `Source/Server/data` out
of the build context.

The Dockerfile pins both base images, `mcr.microsoft.com/dotnet/runtime:10.0` and `sdk:10.0`, by digest, so a rebuild of
one commit uses the same base images. To move to the current 10.0 images (a .NET security update), run
`docker buildx imagetools inspect mcr.microsoft.com/dotnet/runtime:10.0` and the same for `sdk:10.0` on a machine with
Docker, put each printed `Digest:` into its `FROM` line and commit that.

Each release keeps its own tag, so an older release can be put back by running its tag, once no rollback is under way
(see "Going back to an older build").

## The template and its values

`deploy/unraid/my-rimworld-mp.xml` is an Unraid Docker template. Copy it to
`/boot/config/plugins/dockerMan/templates-user/` on the server, then add the container from the Unraid Docker page
(Add Container, pick `my-rimworld-mp` from the template list).

| Setting | Value |
| --- | --- |
| Name | `rimworld-mp` |
| Repository | `ghcr.io/cyberpotato54/multiplayer:0.1.3` |
| Network | `bridge` |
| Port | `30502` UDP to `30502` |
| Path | `/data` to `/mnt/user/appdata/rimworld-mp` |
| Extra parameters | `--restart unless-stopped --stop-timeout 10 --log-opt max-size=10m --log-opt max-file=3 --read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777 --cap-drop ALL --security-opt no-new-privileges=true --memory 1g --memory-swap 1g --pids-limit 128` |
| Privileged | off |

Unraid's update check looks for a newer image under the same tag only, so it never moves the container to another
release. To update, change the tag in the Repository field (see "Updating to a new main"). The stop timeout of 10 seconds gives the server time to handle `docker stop` (SIGTERM) and disconnect players
before Docker kills it.

The log options keep three log files of 10 MB each. Docker's default log driver does not rotate, so without them the
container log grows without limit.

The other options confine the server, see "The container's restrictions".

## The container's restrictions

The game port is reachable from the internet through the tunnel, so a bug in the server's packet handling is a way
in. The container is the second line of defence, and it gives the server only what it needs.

| Restriction | Where | What it does |
| --- | --- | --- |
| User `99:100` | Dockerfile (`USER 99:100`) | The server runs as uid 99, gid 100. It owns `/data` and nothing else in the image. |
| `--read-only` | template, `docker run` | The image's files, the server's own included, cannot be changed. `/data` is the only writable directory on disk. Two memory file systems stay writable: the `/tmp` tmpfs below and Docker's own `/dev/shm` (64 MiB, `noexec`). Both count toward the memory limit. The server writes only its control socket to `/tmp` (the directory `/tmp/rimworld-mp` with mode 700 and the socket with mode 600) and wrote nothing to `/dev/shm` in the tests on the PC. |
| `--tmpfs /tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777` | template, `docker run` | A small scratch directory in memory, where nothing can be executed. |
| `DOTNET_EnableDiagnostics=0` | Dockerfile | Turns off the runtime's debugger, profiler and diagnostics IPC. |
| `--cap-drop ALL` | template, `docker run` | No Linux capabilities. The server binds UDP 30502, above 1024, and needs none. |
| `--security-opt no-new-privileges=true` | template, `docker run` | No process in the container can gain privileges through setuid or file capabilities. |
| `--memory 1g --memory-swap 1g` | template, `docker run` | At most 1 GiB of memory and no swap. |
| `--pids-limit 128` | template, `docker run` | At most 128 processes and threads. |

Uid 99 and gid 100 are `nobody` and `users` on Unraid, the owner Unraid gives files on its user shares and the owner
its "New Permissions" tool sets. Files the server writes under `/mnt/user/appdata/rimworld-mp` therefore have the
owner Unraid expects there, and that tool does not lock the server out (it does loosen the file modes, see "Moving to
the hardened container"). In the image's Ubuntu base uid 99 is free and gid 100 is already `users`, so the image adds
one user, `mpserver`, with no home directory and no login shell.

What the runtime writes. The server itself writes only its control socket to `/tmp/rimworld-mp` (modes 700 and 600), and removes it at stop. With diagnostics on, .NET creates two pipes (`clr-debug-pipe-*`) and a socket
(`dotnet-diagnostic-*`) in `/tmp` at start and removes them on exit. With `DOTNET_EnableDiagnostics=0` the runtime wrote nothing
outside `/data` in the tests on the PC (runs in a sandbox with every other mount read-only). The tmpfs stays as a
bounded scratch directory: it holds the diagnostics files if someone turns diagnostics back on with
`-e DOTNET_EnableDiagnostics=1`, and any later use of the system temp directory gets a writable place that cannot hold
more than 8 MB or run code. Its contents count toward the memory limit. With diagnostics off, `dotnet-counters`,
`dotnet-trace` and `dotnet-dump` cannot attach; the runtime image does not ship them anyway.

The memory limit. The idle container uses about 17 MiB (docker stats on the server). On the PC the idle process has 50
MiB resident, of which 9 MiB is its own memory and the rest is the runtime's mapped files. The server keeps the world as
it is stored: loading a `Saved/` with 96 MiB of save data raised the resident size to 146 MiB. A world packet is capped
at 32 MiB, so the stored world and maps stay under that. A busy session adds the command log (about 23 MB measured with
8 players and 8 maps), a join point upload in reassembly next to the old join point (up to 32 MiB each), and the world
packet for each player who is joining. The server builds that packet (up to 32 MiB, about 100 MiB while it grows and is
copied) and hands it to LiteNetLib as fragments, and LiteNetLib keeps its own copy of them (about 35 MiB) until the
client has acknowledged them, which through the tunnel takes tens of seconds. The worst case in normal play is every
player rejoining at once after a restart or an update. With a 32 MiB world and 8 players that is about 50 (runtime) + 32
(stored world) + 23 (command log) + 8 x 35 (queued fragments) + 100 (the packet being built), so about 485 MiB. .NET
reads the limit and keeps its heap under 75% of it (768 MiB), so that case fits with about 1.6 times the room, and
smaller worlds or fewer players leave much more. World history adds to that: a stored set of up to 64 MiB is held while
a join point is written, a second copy of it is held while a generation is applied to `Saved/`, and the evidence writer
queues two entries of up to 20 MiB each. These figures are arithmetic from the measurements above; real play has not
been measured. In the server's own protocol only a password holder can send the large packets: before login a connection
can send only the protocol packet and then, on a server with a password or accounts, the login start and the proof (on a
server with neither, the username packet), each at most 64 KiB. A password holder who deliberately sends more than the
limit allows (8 large uploads at once, or many oversized sync opinions, see "Desync checks") makes the server fail.
Usually that is an out-of-memory error inside the heap limit, and Docker restarts the server, which loses the play since
the last save of the command log, up to about a minute. If the kernel kills the process at the limit while a join point
is being written, `Saved/joinpoint.incomplete` stays and the next start refuses `Saved/` until it is restored (see "What
a stop loses"). Either way the rest of the server is protected. `--memory-swap` equal to `--memory` keeps the container
out of swap.

The pids limit. The idle server runs 9 threads (12 with diagnostics on) and 10 with a loaded world, plus its four
operations threads (control channel, status file, webhook and the evidence writer). It starts no other process of its
own. Each `mpctl` command and each health check is a short-lived `dotnet` process that lives for the length of the call.
128 is more than ten times that, and still leaves room for a .NET thread pool that grows to one worker per core on a
host with many cores and for a `docker exec` shell. A runaway that creates threads stops at 128 and cannot use up the
host's process table.

## The data directory

The container keeps everything under `/data`, which is `/mnt/user/appdata/rimworld-mp` on the server.

| Path | What it is |
| --- | --- |
| `settings.toml` | Server settings. You place it. `deploy/settings.example.toml` is the starting point. |
| `save.zip` | The uploaded world. The server writes it during first-time seeding. |
| `Saved/` | The live world state. The server creates it from `save.zip` on its first start with that file, then loads from it on every later start. |
| `players.toml` | The accounts: names, password verifiers, device key hashes and admin flags, mode 600. Present only with accounts on. See "Accounts and admins". |
| `server-secret.bin` | 32 random bytes that the server makes at its first start, mode 600. It keeps the login challenge of a name that does not exist looking like a real one, and it salts a plain `password` of `settings.toml`. Keep it in backups. A start with a file of another length stops with `server-secret.bin in the data directory must hold 32 bytes. Restore it from your backup, or delete it and the server makes a new one.` A file the server cannot read or write stops the start with a line that says the user the server runs as must own the data directory and everything in it. |
| `Saved/factions.toml` | Who belongs to which colony. The server writes it, and it belongs to the world in `Saved/`. |
| `Saved/factions.bin` | The list of the world's factions from the last join point (which are player colonies, and the next faction number). The server writes it with the world and loads it at start, so refused moves stay refused after a restart. It belongs to the `world.dat` next to it: another world's file is ignored. Safe to delete; the server then has no list until the next join point. |
| `Saved/sitters.toml` | The colony sitter grants. The server writes it and it belongs to the world in `Saved/`. See "Colony sitters". |
| `history/` | The stored generations of the world: one directory per join point, each with the world files and a `generation.toml`. The server writes it and keeps it inside the budget of `[history]`. See "Rolling back the world". |
| `restore.request` | A one-line file `id = "<generation id>"` that you write to roll the world back. The next start applies it and deletes it. |
| `restore.request.bad` | A request the server refused, kept for you to read. The log line `Rollback: refused the request` says why. When the rename fails the server deletes the request instead, and the line says which. |
| `modpin.bin` | The mod and def reference that the server pinned from a trusted login, mode 600. Present only with `[mods] pin = "On"`. See "After a mod update". |
| `modpin.build` | Two lines: the build that wrote `modpin.bin` and the SHA-256 of that `modpin.bin`. The server writes it with every pin. A start on another build, or with a `modpin.build` that is missing, unreadable or does not match `modpin.bin`, holds no mod reference until a verified admin, or the account a `mods pin` armed, finishes a join on the new build and pins again. See "Updating to a new main". |
| `modpin.bin.prev` | The `modpin.bin` that the last re-pin after a build change replaced, one copy. The server never reads it. |
| `modpin.bin.bad` | A `modpin.bin` the server could not read, kept for you to inspect. The server then has no mod reference until a verified login supplies one. A damaged `modpin.bin` beside a `modpin.build` that holds a hash is not set aside here: its hash differs, so it counts as another build (see "Updating to a new main"). A `modpin.bin` without `modpin.build` is not read at all and stays in place. |
| `mailbox.toml` | The notes and mail of the friends, mode 600, outside `Saved/`. The server writes it. A rollback and a world reset leave it alone. See "Notes and mail". |
| `mailbox.toml.bad` | A `mailbox.toml` the server could not parse or read, kept for you to inspect. The server then starts with no notes and no mail. |
| `discord.toml` | The Discord user ids that friends asked to link with `/discord`, and whether you approved each, mode 600, outside `Saved/`. The server writes it. A rollback and a world reset leave it alone. See "Social and Discord". |
| `social.toml` | The play dates, the board and the weekly chronicle (its counters and the last four chronicles), mode 600, outside `Saved/`, at most 64 KiB. The server writes it. A rollback and a world reset leave it alone. |
| `status-message.toml` | The id of the Discord status message and of its webhook, mode 600, outside `Saved/`. It holds no token. |
| `discord.toml.bad`, `social.toml.bad`, `status-message.toml.bad` | A file of the three above that the server could not parse or read, kept for you to inspect. The server then starts with no links, no play dates, no board and no chronicle, or posts a new status message. |
| `modlist-planned.xml` | The planned mod list. You place it: a list exported from RimPy, the game's `ModsConfig.xml` or an `.rml` file from the Mods page. The server only reads it, at start, on `reload` and on `mods plan reload`, and `mods plan clear` deletes it. A file it refuses or cannot read leaves the planned list empty, and the log says why in a line that starts with `Mods:`. See "The planned list" in `docs/hosting.md`. |
| `modlist-planned.ids` | The Workshop ids of the planned mods, one line per mod, each marked as supplied by an admin's game or not. The server writes it when a game that it asks reports its mods' ids, and drops the ids of mods that the list no longer names. A comment line in it marks the planned list that a pin matched, so the server stops offering that list after a later pin of another list, also across a restart. To offer the same list again, delete the line that starts with `# pinned` and run `mods plan reload`; the Workshop ids stay. `mods plan clear` deletes it. A file it cannot read stays as it is, and the server does not write it until a later read succeeds. |
| `desyncs/` | One directory per desync incident with the opinions, the mismatch and the command log around it. The server writes it and keeps it inside the budget of `[evidence]`. See "Desync evidence". |
| `status.json` | The server's state, written by the server every 5 or 60 seconds. See "Status file and health". |
| `run/` | The control socket's directory when `MP_CTL_SOCKET` is unset. The image sets it to `/tmp/rimworld-mp/ctl.sock`, so the directory stays empty or absent there. |

In this image a missing `settings.toml` stops the server: the Dockerfile sets `MP_REQUIRE_SETTINGS=1`, and the server
logs an error and exits with code 1 (see "If settings.toml is missing"). In a plain `dotnet Server.dll` run without that
variable, a missing `settings.toml` starts bootstrap mode, and the first client to connect uploads both settings and
save. That case is open: the defaults have no password, so anyone who reaches the port first configures the server. With
`settings.toml` present, the server loads it first. If it has `hasPassword = true`, a connecting client must enter the
password, and that includes the client that uploads the world. The configurator of an open bootstrap sends the server
password as a verifier, and the server writes `passwordVerifier` to the new `settings.toml`. With `settings.toml` but no
`save.zip` and no `Saved/`, the server waits for that upload. The uploaded world takes its async time, multifaction and
time control from `settings.toml` (see "The world rules come from settings.toml").

Through a UDP tunnel service every player arrives from one source address, so the limits below that count per address
are set far above what a group of friends needs. The limits are constants in the server; `settings.toml` has no keys for them.

- **New connections:** one source address may open 16 at once, then 8 a second (`PlayerManager.OnPreConnect`;
  loopback is exempt). The limit applies to all tunnelled players together and only stops a flood. A refused
  connection spends none of the address's connections, and no limit counts all addresses together, so strangers on
  other addresses never use up the tunnel's. A client refused with "Throttled" can join again a few seconds later.
- **Player slots:** only a logged-in player counts toward `maxPlayers`. A connection that has not logged in holds no
  slot. A login past `maxPlayers` is refused with "ServerFull".
- **Waiting to log in:** at most 512 connections wait to log in at once (about 10 MB). A new one then closes a silent
  connection (its client sent no protocol packet) that waited at least 1 second; a game client sends that packet at
  once. Only when there is none does it close a connection at the login window that waited at least 30 seconds.
  Either way it takes the connection from an address without a logged-in player before one with, then from the
  address that holds the most waiting connections, the one that waited longest there. Otherwise the new one is refused with "Throttled". One address opens at most 256 connections in 30
  seconds, half the room, so a flood from one address, the tunnel's included, cannot fill the room with young
  connections, and its own connections are closed before a friend's.
- **Time limits:** a connection whose client sends no protocol packet within 20 seconds is closed with
  `Disconnected {conn}: no login within 20 seconds (no protocol packet).` A game client sends it at once. A connection
  at the login window is closed after 180 seconds with `... no login within 180 seconds.` A login still joining after
  300 seconds (for example at the mod window) is closed with `... still joining 300 seconds after the login.` On a
  server without a password anyone can log in, so there the slots are only as safe as the address.
- **Shared password:** with `hasPassword = true` and accounts off, the server checks a burst of 24 passwords, then one
  every 5 seconds (about 17,000 a day), for all addresses together. One address gets 12 of them, then one every 10
  seconds, plus 2 for each device that logged in through it since the start, so the tunnel's share grows with the
  friends who use it and a stranger on an address of their own leaves the rest to them. Nothing locks a name, so a
  stranger who guesses under a friend's name cannot keep that friend out; a correct password passes as soon as the
  budget allows a check. The game sends the device key it keeps for the server sealed inside the proof, and a device
  that logged in since the start draws on a reserved pool that a stranger, who lacks the key, cannot touch. A device key
  opens only after a correct proof, so a mistyped password never names a device and counts toward the `5 wrong server
  passwords in a row` line of the name. A first login on a device waits while a flood lasts and gets in seconds after it
  stops. The log says `Shared password checks are over budget ...`, `5 wrong server passwords in a row for {name} from
  {address}.` and, once a minute, the count of wrong passwords. Use a long shared password, or turn accounts on.
- **Accounts:** the password checks keep their budget of 10, then one a second. One address takes at most 6 of them at
  once, then one every 2 seconds, so a stranger on another address cannot use them all up. Logins from a known device
  use their own reserved pool. A known device bypasses the lock of a name only with a correct password. A mistyped
  password counts on the name's lock record even from a known device, because the device key opens only after a correct
  proof. The friend whose device is known still gets in with the right password.
- **Logged-in players:** a rejoin sends the whole world, so a connection may rejoin once every 15 seconds and not while
  its last world is still queued; a refused rejoin closes the connection. Commands are cut at 600 at once, then 100 a
  second, and at 4 MiB at once, then 64 KiB a second. The log line `Command policy: dropped ... over the command
  budget ...` comes at most once every 10 seconds per player, and the player gets a chat note with it. Chat,
  selections and map pings have their own small budgets. Normal play stays far below every one of these.

The lines of these limits are logged at most 10 a minute, then one line counts the rest. A connection that sends,
before logging in, a packet the server does not expect at that point is closed at once with the line
`Closed {conn} before login: ...`. Many of these lines in the log mean someone is probing the port.

Create the directory and the settings file:

```bash
ssh root@<server-ip> "mkdir -p /mnt/user/appdata/rimworld-mp"
```

Copy the example from the repo. In PowerShell:

```powershell
scp <repo path>\deploy\settings.example.toml root@<server-ip>:/mnt/user/appdata/rimworld-mp/settings.toml
```

Then make the server password on the server, so it never leaves it. The server keeps only a verifier of it, never the
password, so you write the password into your own notes now. Open an interactive session with `ssh root@<server-ip>` and
run these commands there. The first prints a password of 24 characters. Copy it into your password manager:

```bash
tr -dc 'A-Za-z0-9' </dev/urandom | head -c 24; echo
```

The second asks for that password without showing it, and prints the line that `settings.toml` holds in place of
`password`. Type the password (or paste it) at its prompt:

```bash
docker run --rm -it ghcr.io/cyberpotato54/multiplayer:0.1.3 --server-password
```

The output is a line `passwordVerifier = "scram-sha256$..."`. A password of fewer than 12 characters, or a common one,
is refused with a line that says so. Open the file, replace the line `password = "SET_ON_THE_SERVER"` with the printed
line, and lock the file down:

```bash
cd /mnt/user/appdata/rimworld-mp
nano settings.toml
chown 99:100 /mnt/user/appdata/rimworld-mp /mnt/user/appdata/rimworld-mp/settings.toml
chmod 700 /mnt/user/appdata/rimworld-mp
chmod 600 /mnt/user/appdata/rimworld-mp/settings.toml
stat -c '%a %u:%g %n' /mnt/user/appdata/rimworld-mp /mnt/user/appdata/rimworld-mp/settings.toml
grep -c SET_ON_THE_SERVER settings.toml
```

The `stat` line must print `700 99:100` for the directory and `600 99:100` for `settings.toml`: the server runs as
uid 99, gid 100 and needs to own both (see "The container's restrictions"). The last command must print `0`. A `1`
means the placeholder is still in the file, so fix the file before the first start. A server whose `settings.toml` has
`hasPassword = true` with that placeholder does not start; it logs `settings.toml still has the example's placeholder
password SET_ON_THE_SERVER. Set password in settings.toml to a password of your own, then start the server again.` and
exits with code 1. A reload to that password fails with `Reload by <source> failed: settings.toml, password: still the
example's placeholder. Nothing was changed.`

A plain `password` line still loads, so an older file keeps working. The server then logs `settings.toml holds the
server password in plain text. Replace it with passwordVerifier (dotnet Server.dll --server-password).` and, for a
password of fewer than 12 characters or a common one, `The server password is shorter than 12 characters or a common
password. Choose a new one.` A file with both `password` and `passwordVerifier` stops the start. The server never shows
the password again, so there is nothing to read back from the file: the verifier is all it holds.

Install the template, then create the container. Either use the Unraid Docker page (Add Container, pick
`my-rimworld-mp`), or create it from the command line with the template's values.

Copy the template to the server. In PowerShell:

```powershell
scp <repo path>\deploy\unraid\my-rimworld-mp.xml root@<server-ip>:/boot/config/plugins/dockerMan/templates-user/my-rimworld-mp.xml
```

Then, on the server, create the container with `docker run`:

```bash
docker run -d --name rimworld-mp --restart unless-stopped --stop-timeout 10 \
  --log-opt max-size=10m --log-opt max-file=3 \
  --read-only --tmpfs /tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777 \
  --cap-drop ALL --security-opt no-new-privileges=true \
  --memory 1g --memory-swap 1g --pids-limit 128 \
  -l net.unraid.docker.managed=dockerman -e TZ=<server-timezone> -e HOST_OS=Unraid \
  -e HOST_CONTAINERNAME=rimworld-mp -p 30502:30502/udp -v /mnt/user/appdata/rimworld-mp:/data \
  ghcr.io/cyberpotato54/multiplayer:0.1.3
```

Replace `<server-timezone>` with the timezone the server uses. This command shows the value Unraid sets on its own
containers:

```bash
docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' <any-unraid-created-container> | grep ^TZ=
```

The `net.unraid.docker.managed` label makes the container show up on the Unraid Docker page. Then check:

```bash
sleep 5; docker logs rimworld-mp
docker stats --no-stream rimworld-mp
docker port rimworld-mp
```

Expected: the log contains `Waiting for a client to upload world data.`, CPU is under 1%, and the port line shows
`30502/udp`. The log has no line starting `Data directory check failed` (see "If the data directory check fails").

### Checking the restrictions

Run these after every container creation:

```bash
docker inspect -f 'user={{.Config.User}} ro={{.HostConfig.ReadonlyRootfs}} capdrop={{.HostConfig.CapDrop}} secopt={{.HostConfig.SecurityOpt}} mem={{.HostConfig.Memory}} swap={{.HostConfig.MemorySwap}} pids={{.HostConfig.PidsLimit}} tmpfs={{.HostConfig.Tmpfs}}' rimworld-mp
docker exec rimworld-mp id
docker exec rimworld-mp grep -E '^(CapEff|NoNewPrivs)' /proc/1/status
docker exec rimworld-mp sh -c 'touch /app/probe; ls -A /tmp; echo done'
```

Expected, in order:

- `user=99:100 ro=true capdrop=[ALL] secopt=[no-new-privileges=true] mem=1073741824 swap=1073741824 pids=128` followed
  by `tmpfs=map[/tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777]`. Docker versions differ in how they print lists and
  maps; the values must be these, with one exception. On a kernel without swap accounting, `docker run` (and the
  Unraid page's output when it creates the container) warns that the kernel does not support swap limit capabilities,
  Docker drops the swap limit and inspect shows another value for `swap`, typically `-1`. The memory limit still holds
  then, and the container could use the host's swap, if the server has any (`free -m` on the server shows it).
- `uid=99(mpserver) gid=100(users) groups=100(users)`.
- `CapEff:` followed by sixteen zeros, and `NoNewPrivs:` followed by `1`.
- `touch: cannot touch '/app/probe': Read-only file system`, then `rimworld-mp`, then `done`: `/tmp` holds only the server's control socket directory.

## First-time seeding, and why the tunnel comes last

The tunnel stays closed until the world is seeded, and the first connection is made over the LAN. This is a
precaution. A first join through the tunnel is the wrong place to find a mistake. In this image a missing
`settings.toml` stops the server instead of opening it, but a copy of the image run with `-e MP_REQUIRE_SETTINGS=0`, or
a plain `dotnet Server.dll` run, would leave it open to the first connection.

`deploy/settings.example.toml` holds the safe setup for play: `accounts = true`, `factions = "Owned"` and
`pin = "On"`. While no world exists, only an admin may connect when accounts are on, and a new server has no admin
yet. For the upload and the LAN checks of "Before opening the tunnel", set `accounts = false` in `[identity]` and
`pin = "Off"` in `[mods]`: with pin `On` and accounts off, a server that holds a world refuses every joiner. Then turn
accounts on with the steps of "Accounts and admins", set `pin = "On"` once you are an admin, and only then open the
tunnel.

With the example's values the colony holds are already active during the first LAN test, because they need an async
world and faction memory, not accounts: a colony whose player leaves is paused until they return.

1. In RimWorld, open Multiplayer, Connect, and enter `<server-ip>:30502`.
2. Enter the server password from your notes when asked. The bootstrap window appears. It lists the world rules the
   server's settings give the new world (async time, multifaction and time control). Check them, then press `Create game
   and upload save` and create the colony.
3. The server logs `Bootstrap: wrote save.zip. Configuration complete; stopping server.` and exits. Docker restarts
   it because of `--restart unless-stopped`.

**Starting from a single-player save.** The first-run window of the game has a second button, "Use an existing save",
beside the create button. It lists your single-player saves (a red mark shows a save made with other mods than the active
ones); "Use this save" loads one and takes it through the same steps as a new colony, ending in the same upload. The server
checks the rules in the upload as before. A save made without multiplayer has one colony: it becomes the host colony, so the
user who uploads it must be the host or an admin when the final server starts. Other players make their own colonies when they
join (with multifaction on); you cannot give them colonies of the save. The server pins the mods that are active in the game
that uploads, so start the game with the save's mods first if you want that list.

### The world rules come from settings.toml

Three rules are fixed when a world is created and stay with it: async time, multifaction and time control. The server
takes them from the flat keys `asyncTime`, `multifaction` and `timeControl` of its `settings.toml` and sends them to the
game that creates the world. That game creates the world with them. The Host window settings that the game remembers
play no part, so nothing has to be opened or ticked in the game before connecting.

| Key | Default when the key is absent | In the bootstrap window |
| --- | --- | --- |
| `asyncTime` | `false` | `Async time: on` or `off` |
| `multifaction` | `false` | `Multifaction: on` or `off` |
| `timeControl` | `"EveryoneControls"` | `Time control: Everyone controls`, `Lowest wins` or `Host only` |

Set the three keys before the upload. `deploy/settings.example.toml` has `asyncTime = true` and `multifaction = true`
and leaves `timeControl` absent. To change a rule before the world exists, edit `settings.toml` and restart the
container, then connect again: the window shows the new values.

The server checks every uploaded world against the three keys. It reads the world's rules from the save itself and
stores the world only when all three match. Otherwise it logs `Bootstrap: refused a save.zip upload: <reason> Nothing
was stored.`, stores nothing and keeps waiting, and the bootstrap window shows the reason and its create button again.

The check takes only a save in the form the game writes: one `mpGameComp` element under `savegame/game` with one
`asyncTime` and one `multifaction` that read `True` or `False`, at most one `timeControl` that reads a mode's name, no
attribute on any of them, UTF-8 text, and one `info` file and one `world/000_save` in the zip. A game loads the first
element of a name and gives an attribute or an unusual spelling its own meaning, so a save in another form could load
with other rules than the check saw. Such a save is refused with a reason that names the element, for example `The
upload's world save holds asyncTime more than once, so the server cannot tell which one a game would load.` A save
made by `Create game and upload save` always has the right form.

This applies to the first upload only. A server that already holds a world loads it as before, whatever the three keys
say; for such a server the keys change the server's checks at the next restart and never the world (see "Reloading
settings").

After the restart, wait a few seconds and read only the current run of the container:

```bash
sleep 5; docker logs --since "$(docker inspect -f '{{.State.StartedAt}}' rimworld-mp)" rimworld-mp
```

`docker logs` alone prints every run of the container since it was created, so a line from an earlier run would pass
or fail a check wrongly (the run that seeded the world prints `Seeding`, and every later run would still show it).
`--since` with the container's start time limits the output to the current run. The same command is used for every log
check below. Right after `docker start` the server may not have printed anything yet, which is why there is a pause.

The current run shows `Seeding Saved/ directory from save.zip...` followed by `Seeded Saved/ directory from save.zip`,
and `/mnt/user/appdata/rimworld-mp/Saved/world.dat` exists. Connect again on the LAN: a wrong password is refused, and
the right one joins the seeded world.

An interrupted seed needs nothing from you. The seed first deletes any files left in `Saved/` and writes `world.dat`
last, so a seed that stops early leaves no `world.dat`, and the next start seeds again from `save.zip`.

Only then open the tunnel: forward UDP 30502 on the router to `<server-ip>`, or point a UDP tunnel at
`<server-ip>:30502`. Then join through the public address from outside the LAN. If a join stalls at the download, test the same join on the LAN before suspecting
anything but the tunnel.

### Colony difficulty mode

The top-level key `colonyDifficulty` in `settings.toml` sets who may change a colony's storyteller and difficulty.
`"free"` (the default) lets each colony's own players change their dials, once a day of world time. `"locked"` lets only
an admin change them. The key applies when a world is created: the game that creates the world takes it from the
bootstrap rules, and the world keeps that mode. The key has no effect on a world that already exists, or on a game
without colonies (multifaction off), which has no colony difficulty at all and works as 0.1.2 did. An admin switches the
mode later in the Factions window, with the checkbox "Lock colony difficulty", and the switch takes effect at once.

An admin (the host, or an account the server marks as admin) sees more controls in the Factions window. "Admin: change"
on a colony's row opens that colony's dials, also while the mode is locked. "Edit the world default" opens the
storyteller that new colonies copy and that caravans, temporary maps and world events follow. An admin change is not
limited by the one-day rule, and the admin can change any colony's dials and the world default.

Going back to 0.1.2: a 0.1.2 server ignores the `colonyDifficulty` key (it does not refuse it), so nothing needs to be
deleted before going back. The two new saved values are ignored as well, each colony keeps the dials it saved, and the
host changes them as it did before.

### Play-style presets

`preset = "..."` in `settings.toml` fills in the keys you leave out, so one line sets up a whole play style. There are two
presets.

| Key | `coop` (Co-op night) | `dropin` (Drop-in world) |
| --- | --- | --- |
| `asyncTime` | `false` | `true` |
| `multifaction` | `false` | `true` |
| `timeControl` | `"EveryoneControls"` | `"EveryoneControls"` |
| `pauseOnJoin` | `true` | `false` |
| `[lag] waitSeconds` | `0` | `20` |
| `[offline] holdMaps` | `false` | `true` |
| `[offline] mapSpeed` | `"Everyone"` | `"Owners"` |

Co-op night is one shared clock with everyone online at the same time. Drop-in world gives every player a colony on its own
clock, and a player drops in when they like. The rows for `[lag]` and `[offline]` are the values that "Order to switch the
rules on" gives.

A key that the file sets is never changed by a preset. A file with `preset = "dropin"` and `[lag] waitSeconds = 0` keeps
`waitSeconds = 0` and takes the rest from the preset. The server reads `preset` at the start and at every `reload`. An
unknown name, a name in capitals and a value that is not text are refused like any other bad value
(`settings.toml, preset: value not allowed`), so the server does not start on that file and a reload keeps the old
settings. `asyncTime`, `multifaction` and `timeControl` matter only for a world that does not exist yet (see "The world
rules come from settings.toml"); on a world that exists they change the server's checks only.

The first-run window has a Play style row with three buttons: Custom, Co-op night and Drop-in world. It opens on Drop-in
world, so an owner who changes nothing gets the Drop-in values. A preset button copies
the preset's flat values onto the two tabs, where you can still change them, and sends the preset's name. Custom changes no
value. The server then writes `settings.toml` with `preset` and every flat key, so the values you saw in the window are
the ones in the file, and the `[lag]` and `[offline]` keys come from the preset when the server reads it.

A preset leaves out three things on purpose. It does not switch on accounts or touch `[identity]`: with accounts on, only an
admin may connect while no world exists, and a new server has no admin, so follow "Accounts and admins" after the first
upload. Hostility between players and visit links are rules of the game and not keys of `settings.toml`, so no preset sets
them. `standaloneDesyncCheck` stays at `Log`; choose `Report` by hand after "Switching to Report".

A preset does not set `colonyDifficulty` either, so both presets leave it at `"free"`. To create a world that is locked,
set the key by hand before the upload (see "Colony difficulty mode").

On a reload, a change of `preset` (or removing it) applies the table keys at once: `[lag]` and `[offline]` take their new
values, and so does `pauseOnJoin`. `asyncTime`, `multifaction` and `timeControl` wait for a restart, and even then they change
only the server's checks, never a world that exists. Removing `preset` therefore sends the table keys back to their
defaults while the three world keys keep the values of the start until the restart.

`status.json` holds the name as `server.preset` (an empty string when the file has none).

```toml
gameName = "Example Rim"
preset = "dropin"
[lag]
waitSeconds = 0     # the file's own value beats the preset's 20
```

#### Going back to 0.1.1

The 0.1.1 server ignores `preset`, so it runs with the plain defaults for every key the preset supplied and the file did
not write. Before going back, write every key that the preset table above lists into `settings.toml` (the flat keys
`asyncTime`, `multifaction`, `timeControl` and `pauseOnJoin`, and `[lag] waitSeconds`, `[offline] holdMaps` and
`[offline] mapSpeed`). The file that the first-run window writes already holds the flat ones. A key you leave out reverts to
its default without a message, and `pauseOnJoin` is not kept in the world, so it would change silently. A world's own
rules (async time, multifaction, time control) are kept in the save and do not change.

## Changing the password

Make the verifier of the new password, put its line in `settings.toml` in place of the old `passwordVerifier` line and
reload, so that no restart is needed. The command asks for the password without showing it:

```bash
docker exec -it rimworld-mp mpctl server-password
nano /mnt/user/appdata/rimworld-mp/settings.toml
docker kill --signal=HUP rimworld-mp
```

A restart works too (`docker stop rimworld-mp`, edit, `docker start rimworld-mp`). With accounts on, the server password
only serves first logins, and each player's own password is unaffected by the change. See "The server password's life".

Share the new password with players from your own notes. nano rewrites the file in place, so it keeps its owner `99:100`
and mode 600; `stat -c '%a %u:%g' /mnt/user/appdata/rimworld-mp/settings.toml` must still print `600 99:100`.

## Accounts and admins

With `[identity] accounts = true` every player logs in with a name and a personal password. The player chooses the
password in the join window at the first login, and the game can remember it. `players.toml` holds a verifier of each
password, up to 8 hashes of device keys and the admin flag. It never holds a password, so the owner never sees one.
Without accounts the server keeps today's shared password and has no admins.

**The server password's new role.** The server password in `settings.toml` stays where it is, as a `passwordVerifier`
line. With accounts on it admits nobody by itself. It proves that a person was invited, and a player needs it once, to
set a first password for a listed name. It may hold at most 127 characters; `mpctl server-password` refuses a longer
one, and a plain `password` of more than 127 characters stops the start and fails a reload when accounts are on. "The
server password's life" below says when to change it.

**Turning accounts on.** Do the steps in this order.

1. Close the tunnel. Write `players.toml` in the data directory with one entry per person, yours included, each
   with a `name` and nothing else (see "Editing players.toml"), and give it the server's owner and mode:

   ```bash
   cd /mnt/user/appdata/rimworld-mp
   chown 99:100 players.toml
   chmod 600 players.toml
   ```

2. In `settings.toml`, set `accounts = true` in the `[identity]` table. A `settings.toml` made from
   `deploy/settings.example.toml` already holds that table, with `accounts = false` for the first upload or from an
   example of a release before v0.1.0. One made before that example has no table: add `[identity]` with `accounts =
   true` after the flat keys. Keep the `passwordVerifier` line. Restart the container, or reload with `docker kill
   --signal=HUP rimworld-mp`.
3. Join on the LAN. A game that saved the shared password proves it, and the server answers that the name has no
   password yet. A game that holds no saved password (a game that came from the release build, for one) opens the Log in
   window: type the server password there, the server answers the same way and the disconnect window offers the button.
   Choose `Set up my login`, type the server password and choose your own password. Use a phrase of several words that
   you use nowhere else. Ask every admin to do the same, because an admin's password carries more than a player's. With
   `[mods] pin = "On"` and no pinned reference yet (the example's values), the server stores your password and then
   answers `The server has no mod reference yet. An admin must join first.` That is expected: the next step makes you
   the admin, and your next join pins the reference.
4. Make yourself the first admin (below). With `pin = "Off"` so far, set `pin = "On"` and restart the container, then
   join first, so that the reference and its admin-only command list come from your join (see "Before opening the
   tunnel"). Then open the tunnel. Each friend updates the mod and joins as before. A game with a saved shared password
   shows the set-up window, and the friend types the server password once and chooses a password, because a saved login
   holds a key and no text to fill in. A friend without a saved password picks `Set up my login` and types the server
   password too.
5. `player list` shows who has set a password and who has not (`no password yet`). A new friend later needs `player invite <name>` (see "Inviting a friend"), or a line in
   the file or `player add` and the server password.
6. When every friend has a password, set a new server password or set `hasPassword = false` (see "The server
   password's life").

**The first admin.** While no account has the flag, no player is an admin and only the console, the control channel and
the file can act. There are two ways.

- By file: after your first login, add `admin = true` to your entry in `players.toml` and send SIGHUP:
  `docker kill --signal=HUP rimworld-mp`. The flag needs a password, so the entry must already hold a `hash`.
- By command, once the control channel exists: `player add Dylan`, the first join that sets the password, then
  `admin add Dylan` while Dylan is in the game. A server with `pin = "On"` and no pinned reference lets nobody into the
  game before an admin, so use the file there.

Grant admin only while the person is in the game and logged in to the account, and read the date in the reply (`Dylan is
now an admin. Dylan's password was set on 2026-11-20.`). A player who is in the game without logging in to the account
gets the reply `Dylan is in the game without logging in to the account. Grant admin after Dylan joins again.` A listed name that has no password yet can be claimed by anyone who holds the server
password, and the date tells you whether the person who is online set the password.

**The commands.** The owner runs all of them at the server console or the control channel. An admin runs the ones
that are not marked console only from the chat.

| Command | What it does |
| --- | --- |
| `player list` | Lists the accounts: `no password yet`, `invite until <time>`, `admin`, `online`, or `online without a login` for a player who joined before accounts were turned on. |
| `player add <name>` | Lists a name. The friend then joins with the server password and chooses a password. |
| `player invite <name> [hours]` | Lists the name if it is new and makes a one-time code for it, valid for `hours` (1 to 168, default 24). The reply shows the code once. Control channel only: `docker exec rimworld-mp mpctl player invite <name> [hours]`. `player invite <name> cancel` ends it and any admin may run it. |
| `player remove <name>` | Deletes the entry and disconnects the player. Console only. |
| `player reset <name>` | Removes the password, the device keys and the admin flag and disconnects the player. Console only. |
| `player unlock <name>` | Ends a login lock for one name. `player unlock #server` ends the lock of first logins. `player unlock #server` and the unlock of an admin's name are console only. |
| `ban <name> [reason]`, `unban <name>` | Bans or unbans a name, even one that never joined. Banning an admin account is console only. |
| `admin list`, `admin add <name>`, `admin remove <name>` | `admin add` and `admin remove` are console only. `admin add` needs the player in the game and logged in to the account. After you turn accounts on, a player who joined before must join again first. |
| `faction list`, `faction add`, `faction remove`, `faction invite`, `faction leave` | The colony memory (see "Turning ownership on"). Any player can run `faction invite` and `faction leave`; the other sub-commands need an admin. |
| `reload` | Reads `settings.toml` and `players.toml` again (see "Reloading settings"). |

`unban` of a name that is not banned, `ban` of a name banned with the same reason, `player reset` of a name with no
password, and `admin add` or `admin remove` that would change nothing, answer so and write nothing.

`player reset` and `player remove` are for the console only, so an admin cannot reset a friend and claim the name in
the same second. `admin add` is for a player who is in the game, and `admin remove` works on an account that is offline. When `debugMode` is on and `devModeScope` is
`HostOnly`, the reply adds that dev mode in the player's game follows at the next join.

**What a friend sees.** The join window has three modes: `Log in`, `Set up my login` and `Change my password`. A game
that meets a name without a password gets the message that the name has no password yet and a `Set up my login` button
in the disconnect window, which leads to the set-up window. The game remembers the login on that computer when the box
`Remember on this computer` is ticked. What it keeps is a key that works for this server only and reveals nothing that
works elsewhere; the typed password is not kept, and the file holds the key encrypted on Windows. To type or change a
remembered password the friend holds Shift while connecting, which opens the window in the Log in mode, or uses the mod
settings page, which lists the saved logins with `Change password` and `Forget`. A friend must run the Release build:
the Debug build changes the name at every start, so no account matches. `tools/package-mod.sh` refuses a Debug build
too. The game learns from the server whether accounts are on. With accounts off the window is headed `Enter the server
password` and has one field, Server password, and no links. With accounts on it is headed `Log in` and has the links
First time here? Set up my login and Change my password.

**The device key.** Each game keeps a random key per server and name and sends it, sealed, with every login. A login
with a key that the account holds still goes through after a lock, because it uses its own record. A friend on a new
computer who is locked out waits a few minutes or asks for `player unlock <name>`. The first login on the new computer
stores its key.

**What crosses the tunnel.** No password, server password, new password or device key crosses the tunnel. The game
proves the password with a challenge and a proof that a recorded login cannot replay, and a new password (a first set-up
or a change) travels sealed: a change with the account's current password, a first set-up with the server password. Once
`settings.toml` holds `passwordVerifier`, the server keeps only verifiers, so a stolen `players.toml` or `settings.toml`
does not let anyone log in without guessing a password offline, unless the thief also holds a recorded login of that
account. Limits that stay:

- Anyone who can read the UDP path (the friend's network, the tunnel provider's relay) can record a login and guess its
  password offline. A password of 12 or more characters that is not a common one makes that hopeless. A password that a
  friend set before v0.1.1 and that has fewer than 12 characters keeps working and stays open to guessing. The friend
  should change it.
- A person who knows the server password and records a first set-up can read that new verifier. A verifier of the server
  password that leaks together with a recorded set-up does the same. A verifier plus any recorded login of the account
  lets its holder log in as that player, which is why a new verifier is sealed. The game refuses to set up a password on
  a server that has no server password.
- The game traffic itself is not encrypted. After a correct login, a person in the middle who controls the connection
  can take over the session.
- A stranger at a tunnel address that changed hands receives only proofs, never a password. The game checks the server's
  proof too, and when it is wrong the game leaves with the line `The server did not prove that it holds this password.
  The game left without logging in.`

A friend should still choose a phrase that is used nowhere else, so that a leak costs one server. `player reset` is the
answer to a suspected leak: it clears the password and the device keys, and the friend sets a new password.

**If the only admin forgets their password.** Set a fresh server password or close the tunnel, because an unclaimed name
can be claimed in the second after the reset. Delete the `hash`, `passwordSet` and `admin` lines of your entry and send
SIGHUP, or run `player reset <name>` at the console. Join with the server password and set a new password. Add
`admin = true` again and send SIGHUP.

**Turning accounts off.** Every player who is online becomes unverified until that player joins again. The server goes
back to the shared password: a friend's personal password gets a wrong-password answer, the game forgets it and asks for
the shared one in a window labelled Server password, and anyone who holds the shared password joins under any name
that is not online. A `players.toml` that holds passwords needs an `[identity]` table in `settings.toml`. Without the table the start stops and a reload changes
nothing (`settings.toml, identity: missing table`), so that a lost table cannot turn accounts off without a word. With
`accounts = false` written out the server logs an error at start and at every reload that names the number of passwords
and says that every name is open to anyone with the server password.

**The tunnel target.** A tunnel's target is `<server-ip>:30502`. A target of `127.0.0.1` would exempt every
connection from the connection throttle and from `maxPlayers`, and only the login budget would then limit password
checks.

## Editing players.toml

`players.toml` is in the data directory. The server rewrites it, so edit it with the steps below. A file written by hand
needs `chown 99:100` and `chmod 600` as in "Accounts and admins".

```toml
# players.toml: one entry per player. The server rewrites this file.
# Hand edits: see "Editing players.toml" in docs/hosting-unraid.md.
version = 1

# Claimed, and an admin. The owner added admin = true by hand after Dylan's first login.
[players.dylan]
name = "Dylan"
hash = "scram-sha256$300000$3q2+7wIBAAAAAAAAAAAAAA==$mM0S1uJ2Zb9V4yq0o3x0u0mJ3sE7Qb0o1f3m0kq2x1A=$Zk3m9d0aQ7v1Lr8s2Yw5nXc4bT6hJ0pE1uI3oA9fG2s="
passwordSet = "2026-11-20"
devices = ["q1mXn2k0Zl9c3Vb7Hh8d4sW5eT6yU1iO0pA2sD3fG4h="]
admin = true
created = "2026-11-20"

# Unclaimed: listed by the owner, no password yet. Bob sets one at their first login.
[players.bob]
name = "Bob"
created = "2026-11-22"

# Banned. This entry has no password, and a banned name cannot set one.
[players.mallory]
name = "Mallory"
banned = true
banReason = "griefing"
created = "2026-11-22"
```

The hash values here are made up. A `hash` has the form `scram-sha256$iterations$salt$StoredKey$ServerKey`, a verifier
of the password. A file from before v0.1.1 holds `pbkdf2-sha256$iterations$salt$key` instead. The first start of v0.1.1
with accounts on reads those entries, rewrites them in the new form and logs `Converted <n> password hashes in
players.toml to login verifiers.` A start with accounts off and a reload leave the old entries as they are. After you
turn accounts on, restart the server once so it converts them. A start where the file cannot be written still works, and
the old entries log in as before; the next start converts them. The server writes `version = 1`; a file written by hand
may leave it out. The table name is the player's name in lower case, 3 to 15 letters, digits or underscores.

- A `password` line is an error. The owner never writes a password and the server never reads one from the file.
- A `devices` line holds hashes of device keys. Do not edit it. An entry without a `hash` has no devices.
- To reset a player, delete the `hash`, `passwordSet` and `admin` lines of the entry and reload. A `devices` line may
  stay. Set a fresh server password first, as step 2 of "The server password's life" says.
- Open the file, edit, save, close the editor, then send SIGHUP at once: `docker kill --signal=HUP rimworld-mp`. The
  server also applies a saved edit before its next write of the file, and logs that it did.
- `created` and `passwordSet` are quoted strings of at most 32 characters, as `"2026-11-20"`; an unquoted date stops the
  start.
- An invalid file stops the next start with exit code 1, and a reload of an invalid file changes nothing. The log line
  names the entry and the kind of problem and never a value from the file.
- More entries than `maxAccounts` is no error. The server logs it at start and at every reload, and no command adds an
  entry until the count is below the limit.

Two losses remain. A save that lands in the instant between the server's read and its rename of the file is replaced by
the server's text. An editor that was opened before a server write and saves after it puts its older text back, and a
password that a player set in between is gone at the next reload: that player is disconnected, sees the set-up button
and sets the password again. Every write by the server has a log line, so a log line that appeared while the editor was
open tells you that the editor's text is older.

## Inviting a friend

`player invite <name> [hours]` replaces "set a fresh server password, send it, empty it". Run it on the host, so that the
code reaches only your terminal:

    docker exec rimworld-mp mpctl player invite Alice 24

The reply shows a code of 26 capital letters and digits, once. It is made through the control channel only. The container
console and the game chat refuse the command, because their replies would reach `docker logs` or a chat history. The code
is not in the log, `status.json`, a webhook or any file; `invites.toml` in the data directory (mode 600) holds a verifier
of it and the expiry. Send the code to the friend alone, by a channel you trust. The friend updates the mod, joins,
chooses `Set up my login`, types the code as the server password, in capitals exactly as shown, and chooses a personal
password. The code works once, ends after the hours you gave (24 by default, 168 at most), works for that name only and
counts on the same login limits as a password (five wrong tries lock the name for a while). While an invite is live,
the server password does not enrol that name; every other name still uses it. A friend who sees "wrong password" may have
a code that ended or was replaced: run `player invite <name>` again, which makes a new code and voids the old one.

What an invite does not protect against:

- An invite is a bearer code until it is used. Whoever holds it first can enrol that name. Keep the hours short. If a
  code leaks, run `player invite <name> cancel` (any admin may). `player list` shows `invite until <time>` for a name
  with a live invite.
- A stranger who guesses a name can tell that an invite is pending for it, because the login challenge for that name
  differs. The stranger learns nothing about the code. Wrong guesses can keep that name locked for a while; run `player
  unlock <name>` to end the lock.
- A backup of `invites.toml` made while an invite was live holds its verifier. A person who reads that backup and also
  recorded the friend's set-up can attack the friend's new password offline, the same exposure the server password has.
  Keep backups private and tell friends to choose a strong password.
- If the server cannot write `invites.toml` when you cancel an invite, the reply says that the cancel is in memory only.
  A restart would bring the code back until the file can be written. The server tries again at once at the next invite
  command and every 30 seconds. Fix the data folder and check `player list`.

If the friend already set a password and it was not the friend, run `player reset <name>`, then invite again. An invite
does not make an admin, and does not work for a name that has a password (reset it first) or a banned name. A ban, a
reset and a removal also end the invite of that name. The server console cannot make an invite, because its output goes to
the container's log; use the control channel. If `invites.toml` is invalid the server keeps running, invites are off and
`player invite` says so; fix or remove the file.

Going back to 0.1.1: a 0.1.1 server never opens `invites.toml`, so it ignores the file and a live invite stops working.
The file stays in the data directory with its verifiers: keep it private, or delete it.

A server without a server password can still enrol a friend by invite. After the invite is used, the name has a password
and nobody can set it up again without a new invite (after `player reset`) or a server password. When an unused invite
ends, the name stays listed without a password. On a server that has a server password, anyone who knows it can then set
that name up, so remove the account (`player remove <name>`) or make a new invite.

## The server password's life

Until a friend has set a password, anyone who holds the server password can set one for that friend's listed name. The
server password therefore has a cycle. The server shows no password again, so every new one comes from your own notes.

1. [ ] After enrolment, when `player list` shows no `no password yet`, set `hasPassword = false` or a new random
   password (with its `passwordVerifier` line) and send SIGHUP. With no server password nobody can set a password, which
   closes the server to new players. A new server password also clears the lock of first logins.
2. [ ] Before each `player add` of a new friend, and before each reset (`player reset`, or the file route), set a fresh
   server password in `settings.toml` (with `hasPassword = true` and its `passwordVerifier` line), send SIGHUP and give
   the new password to that friend alone. Then add or reset. For a new friend, `player invite` (see "Inviting a friend") does this without changing the server password.
3. [ ] Your own first login, and your own set-up after a lost password, use a fresh server password or a closed tunnel.
4. [ ] Grant admin only while the person is in the game and logged in to the account (`player list` shows `online`, not
   `online without a login`), and read the date of the password in the reply.

The reply of `player reset` says to change the server password now. A reset while the old server password is in use
gives the name to whoever acts first, and the friend then sees that the name already has a password. Generate a new
password with the line under "The data directory", keep it at 127 characters or fewer and make its verifier with `docker
exec -it rimworld-mp mpctl server-password` as in "Changing the password":

```bash
tr -dc 'A-Za-z0-9' </dev/urandom | head -c 24; echo
```

## Reloading settings

`reload` runs from the chat (an admin) or the console. SIGHUP does the same: `docker kill --signal=HUP rimworld-mp`. The
server reads `settings.toml` and `players.toml` completely. If either has a problem, nothing changes and the reply and
the log name the problem. Otherwise it applies the new values and logs the result.

- Live keys apply at once: `maxPlayers`, `hasPassword`, `password`, `passwordVerifier`, `pauseOnJoin`, `pauseOnDesync`,
  `autoJoinPoint`, `standaloneDesyncCheck`, `allowUnsafeActions`, and every key of `[identity]`, `[join]`, `[history]`,
  `[mods]`, `[evidence]`, `[desync]`, `[lag]`, `[offline]`, `[webhook]`, `[shutdown]` and `[onboarding]`. A reload replaces the
  `[lag]` and `[offline]` settings as a whole, so `waitSeconds`, `holdMaps` and `mapSpeed` change without a restart.
- `[join] message` is a list of at most 5 lines of at most 200 characters. A reload applies it to the next player who
  joins.
- Keys that need a restart keep their value, and the log says `Reload: <key> changed in settings.toml and needs a
  restart.`: `directAddress`, `lanAddress`, `direct`, `lan`, `steam`, `arbiter`, `autosaveInterval`, `autosaveUnit`,
  `syncConfigs`, `devModeScope`.
- Keys held by the world keep their value, and the log says `Reload: <key> changed in settings.toml. A restart applies it
  to the server's checks only; the value saved in the world does not change.`: `gameName`, `asyncTime`, `multifaction`,
  `debugMode`, `desyncTraces`, `pauseOnLetter`, `timeControl`. While the server holds no world, `asyncTime`,
  `multifaction` and `timeControl` decide the rules of the world that is uploaded next, after a restart (see "The
  world rules come from settings.toml").

A reload that turns `[mods] pin` from `Off` to `On` loads `modpin.bin` before anyone joins, when no mod reference is in
memory and the file is on disk (the log line `Mods: loaded the pinned mod reference ...`, the line for an unreadable
file, or a line that starts with `Mods: modpin.bin was pinned on build`, `Mods: modpin.bin has no modpin.build`,
`Mods: modpin.build` or `Mods: could not read modpin.build` for a pin that `modpin.build` does not vouch for, which it
does not load; see
"Updating to a new main"). A
mod list that a joiner was already sending at that moment depends on what the reload loaded:

- The file loaded: the list is not used, and the log says `Mods: modpin.bin was loaded while <name> was sending a mod
  list, so that list is not used. The pinned reference stays.`
- No file loaded (there was none, it was unreadable and is now `modpin.bin.bad`, or it counts as another build's,
  which covers a damaged `modpin.bin` beside a `modpin.build` with a hash): the list
  becomes the mod reference in memory. It is pinned only when the joiner is a verified admin or logs in verified as the
  account a `mods pin` armed. For a pin from another build it is pinned when that player's join reaches the world
  request, as after a start. Anyone else's list stays unpinned until the restart, as a first joiner's list does after a
  reload from `Off` to `On`, and the log says `Mods: <name> supplied the mod reference (...). It is not pinned, because <name> is neither
  a verified admin nor the armed account's verified login.` `mods status` shows it as not pinned. To pin a list now,
  arm a replacement with `mods pin <name>`.

The two lines repeat at each reload until the restart. A player whose account is banned, removed or reset is
disconnected at the reload. When accounts are turned on, the players who are online stay unverified until they join
again.

### Allowing unsafe actions for tests

Some actions are not safe in multiplayer yet. The client greys them out: the button is disabled, or the menu option
has no action, and the tooltip says `Not safe in multiplayer yet (...). The server owner can allow it for testing.` In this
build they are the gravship launch ritual on the pilot console, the "Pilot gravship" menu option, and the void
monolith's activation toward void awakening.

`allowUnsafeActions = true` in `settings.toml` lets players use them. It is for tests. Keep it `false` on a world people
play: each of these actions has known multiplayer faults (the tooltip names the feature).

Every game in the world enforces the setting. The server sends its value to each player who joins, and the world save
keeps it. While it is `false`, every game skips these actions in the same way at the same tick, so a player with a
modified client cannot get around it. Each game then logs `Unsafe action <ID> was cancelled: the server does not allow
it.` and shows the tooltip's text. When the skip comes from a player's order, only that player sees the text. When it
comes in the game's own tick, every player sees it. That happens when a pawn carries out an order that was given while
the setting was `true`: the pawn reaches the pilot console, or reaches the last step of the monolith's activation. It
also happens when a launch ritual that began then finishes and goes straight to the landing site picker, as it does on
a map with a grav anchor.

The key is live. A `reload` that changes it applies it to every player in the game at once, and the server log says
`Reload: allowUnsafeActions is now on for every player.` (or `off`). Turning it off ends a gravship launch that has not
taken off yet. A map that waits for the launch confirmation or for a landing site stops waiting. The landing site
picker does not open, an open one closes, and a landing site can no longer be confirmed. A launch ritual that has not
begun closes when
someone presses its start button. A launch ritual that is already under way finishes, and the launch after it is
cancelled. On a map without a grav anchor, a launch ritual that finishes after the switch still shows the launch
confirmation, and that map waits until a player answers it. Either answer ends the launch. A gravship that has already
taken off still lands normally, and the players place it at its destination as before.

## Turning ownership on

`factions` in `[identity]` is `Off`, `Remember` or `Owned`. `Saved/factions.toml` keeps who belongs to which colony, and
the memory needs `multifaction = true`. Use `Owned` together with accounts, because without accounts a name is only a
typed name. In a world that has colonies, turn it on in three steps, so that the first player to join a colony does not
own every colony.

`Owned` with accounts is the setting for separate colonies, and `deploy/settings.example.toml` holds it. The server
cannot see what a command does inside the game, so under `Off` and `Remember` colony ownership rests on honest
clients: a player with a modified client can move into any colony and give orders there. Under `Owned` the server
refuses a move into a colony that has other members. In every mode it refuses a faction id below 0. A player can still
send orders for another colony's things, and on another colony's map. The server refuses them only on an assigned map
of a held colony, which needs async time and `holdMaps = true`; see "Colonies that stay paused while the players are
away".

1. Set `factions = "Remember"` and reload. Each player joins, lands with the spectators and clicks Join on their own
   colony once. The server records each as member and home. The host colony (your own) is the exception: while it has
   no member, the click needs a verified admin. With accounts off nobody is one, so run `faction add <you> <id>` at the
   console for it instead.
2. Run `faction list`. Correct a wrong entry with `faction remove`. For a friend who was absent, click Join on that
   friend's colony, read its id from the `faction=` field of `/players`, run `faction add <friend> <id>` and
   `faction remove <you> <id>`, and click Join on your own colony again (with accounts off, run `faction add <you>
   <id>` instead). Run `faction add` for a friend only after that friend has set a password.
3. Set `factions = "Owned"` and reload.

`faction invite <name>` by a member who is in the colony lets an online player in. Nothing changes until that player
clicks Join on the colony within 10 minutes. Invites live in memory only, so a restart drops them. An invite does not
work while its inviter is no member of the colony, is banned or has no account any more, and not after a reload that
turns accounts on or off. The server does not delete such an invite, so it works again if the cause ends within the
10 minutes (an unban, the inviter added back to the colony). With accounts on, both players must be logged in.
`faction leave` ends your own membership of the colony you are in and moves you to the spectators; a player can leave
once a minute; the last member of a colony cannot leave, and an admin uses `faction remove` instead. A claimant who
leaves can claim another colony; `faction list` shows every colony with its members.

If the log shows `Could not read Saved/factions.toml: ...` or `Saved/factions.toml is unreadable at line <n> and could
not be set aside: ...`, the server keeps the file and writes nothing to it until a restart. Fix it at once: give the file
back to the server's user (`chown 99:100`, `chmod 600`), or move the bad file and a directory named `factions.toml.bad`
out of `Saved/`, then restart. Until the restart the memory is empty: under `Owned` the first player who clicks Join on a
colony other than the host colony is its member for the rest of that run. Every membership change of that run is lost at
the restart: the memberships made in it, and the removals too (`faction remove`, `faction leave`, `player remove`), which
come back with the file, so repeat a removal after the restart. A start stops on a file in `Saved/` that it cannot read,
so the first of these lines usually follows a reload that turns the memory on.

If the log shows `Could not save Saved/factions.toml before the faction memory was closed: ...`, the last write failed
at stop or when a reload turned the memory off, and the changes since the last successful write are lost. The line
`Could not save Saved/factions.toml: ...` comes first when earlier writes failed too, once per run of failures, and
`Saved/factions.toml was saved again.` ends the run.

The memory records at most 64 colonies. A colony that has no member left stays in the file with its `since` tick, so the
64 is a limit on every colony id the memory has ever recorded. Stop the server and remove unused tables from
`Saved/factions.toml` to make room.

When `Owned` is on and no colony has a member, the server logs `Faction memory: Owned, and no colony has a member. The
first player to join a colony owns it, except the host colony, which needs a verified admin or the console's faction
add.` at start and at each reload. A new world needs the same care on a small scale: before the tunnel opens, join and
click Join on the first colony, or with accounts off run `faction add <you> <id>` at the console for the host colony.

## Updating to a new main

Pull the image of the new release (see "Build and tag the image"), then recreate the container with the new tag: on
the Unraid Docker page edit the container, put the new tag in Repository and apply, or use the `docker run` line in
"The data directory" with the new tag. Unraid's Force Update pulls the same tag again and never moves to a new release.

Every player must run the same build as the server. At a join point every client saves and reloads, and a client on a
build from before the join point fix skips the reload and falls one tick behind at every join point. Builds before the
economy deliveries build all carry protocol 57, so the protocol does not detect it there; from 5701 on, the join
refuses such a client. With `standaloneDesyncCheck = "Log"` the only sign is a "differs"
line in the server log. After a server update, have every player update the mod too.

From the economy deliveries build on, the protocol number is a fork number, 5701 and up. It rises with every build
that changes what a game tick computes, and a client with another number is refused at the join with the server's
version. The join also compares the list of sync handlers (the `SyncHandlers` entry of the def check), so two builds
whose handlers differ are refused even when the numbers match. Before such an update, end the session with a save,
so the stored commands start at a join point: commands stored after it carry the handler numbers of the old build.
With `[mods] pin = "On"` the server writes `modpin.build` beside `modpin.bin` with every pin. It holds the build that
pinned the reference and the SHA-256 of that `modpin.bin`. A start loads `modpin.bin` only when `modpin.build` names
this build and holds the hash of this `modpin.bin`. A start on another build keeps `modpin.bin`, holds no mod reference
and logs `Mods: modpin.bin was pinned on build <old>. This server runs <new>, so the first verified admin login pins the
mod reference again.` A missing `modpin.build`, or one that cannot be read, is empty, has no hash or holds the hash of
another `modpin.bin`, counts as another build, and the log line names the reason. A damaged `modpin.bin` (cut short or
with a changed byte) beside a `modpin.build` that holds a hash counts as another build too, because its hash differs:
the log says `Mods: modpin.build describes another modpin.bin`, joiners get the new build text below although the build
is the same, the file is not kept as `modpin.bin.bad`, and the next pin keeps it as `modpin.bin.prev`. `mods status`
then adds `The server waits for an admin's first join after a build change.` With `[mods] pin = "Off"` the server waits
for nobody and `mods status` does not add that line.

While the server waits, it refuses every joiner except a verified admin, or the account a `mods pin` armed, with `The
server runs a new build of the mod and waits for an admin to join once. Try again in a few minutes.` The server cannot
see a joiner's build before the join ends. It keeps the first such player's mod list in memory only, and every joiner
who arrives after that list, an admin too, keeps getting that text. The list is written to `modpin.bin` and
`modpin.build` when that player's join reaches the world request, which shows that their client passed its build check
against this server's build. The previous `modpin.bin` is kept as `modpin.bin.prev`. The server checks the player's
right to pin again at that moment: if their arming ran out or their admin role was removed while they sat at a dialog, the
list stays in memory unpinned and the log says `Mods: <name> joined on this build. It is not pinned, because ...`. If
the player leaves before the world request, nothing is stored and the server waits for an admin again. An admin who
was already joining on that list is disconnected with the same text and joins again. That is what happens when Steam
has not updated the first player's mod yet: their game stops at the build check. Once their mod is updated, they join again
and pin with no command.

A player whose list waits and who stays connected without reaching the world request (they leave the freeze dialog
open, for example) blocks every other joiner. The wait for them lasts `armMinutes` at most (the `[mods]` setting, 10
minutes by default). Then the server drops their list, disconnects them with `Your join did not finish in time, so the
server did not pin your mod list. Join again to pin it.`, disconnects the others on that list as above, logs
`Mods: <name> did not finish joining within <n> minutes. Nothing was pinned, and the server waits for an admin again.`
and waits for an admin again. `kick <name>` from the console ends the wait at once: the server then drops the list as
for a player who leaves. A client
with `sameBuildOnly` off that joins anyway with another build passes the world request and pins its list. If that
happened, run `mods pin <player>` and let a player on the new build join. If `modpin.bin` cannot be written at the
world request, the list stays in memory unpinned and every joiner is checked against it, as after any failed pin; the
next start waits for an admin again.

A pin without `modpin.build` (every pin made before this build) counts as another build as well, and the log says
`Mods: modpin.bin has no modpin.build beside it, so the first verified admin login pins the mod reference again.` Such a
pin differs from the new build: its mod list names `rwmt.Multiplayer`, and its `SyncHandlers` entry differs when the
handlers changed. The update that brings this build therefore needs no `mods pin` step. Join first as the owner after
the update, so the server pins your list on the new build. Until then every friend is refused with the new build text
above. A server with no `modpin.bin` at all waits for its first admin as before, with `The server has no mod reference
yet. An admin must join first.`

Save the log after the stop. `docker rm` deletes the container's log, and this log is the evidence of the run that is
ending. Saved after `docker stop`, it holds the stop's own lines (the countdown, the last join point, `Saved the
command log (stop)` and any error of the stop):

```bash
docker stop rimworld-mp
docker logs --tail 5 rimworld-mp
mkdir -p /mnt/user/appdata/rimworld-mp-logs
docker logs -t rimworld-mp > /mnt/user/appdata/rimworld-mp-logs/rimworld-mp-$(date +%Y%m%d-%H%M%S).log 2>&1
docker rm rimworld-mp
```

Then create the container again, from the template on the Unraid Docker page or with the `docker run` line in the data
directory section. With `docker run`, pass the same `TZ` value as before. The data directory is a bind mount, so the
world carries over.

A container built before 0.1.0 predates `MP_REQUIRE_SETTINGS`, so it needs this pull and recreate to pick the variable
up. The commands stay the same.

It also predates the container's restrictions and runs as root. The first update to an image that runs as uid 99
follows "Moving to the hardened container" instead, which adds an ownership change between the stop and the
recreate. After every recreate, run the commands in "Checking the restrictions".

After the start, read the current run only (`sleep 5; docker logs --since "$(docker inspect -f '{{.State.StartedAt}}'
rimworld-mp)" rimworld-mp`, see "First-time seeding"). Success is the exact line `Loaded state from Saved/
directory.` (with the period) and no line starting `Seeding`. The persistence layer also prints a longer line, `Loaded state from Saved/ directory (N maps) at
tick T`, but it prints that after a seed as well, so it does not prove the world was loaded rather than re-seeded.

Check that the recreated container has the variable:

```bash
docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' rimworld-mp | grep MP_REQUIRE_SETTINGS
```

It must print `MP_REQUIRE_SETTINGS=1`. If it prints nothing, the container still runs an image from before the change
or was created with an override; pull and recreate.

**The update to v0.1.1 (protocol 5710).** The login changed, so the server and every player update together, and a game
of protocol 5709 is refused before it sends a name. Take a backup of the data directory before the stop. It holds the
`players.toml` of the old form, which works as a login key for its accounts (see "Restoring Saved/ from the appdata
backup"). Before the start, open `settings.toml`. If it has `hasPassword = true` with `password = ""` and accounts are
off, set `hasPassword = false`: on v0.1.1 that pair refuses every login, and the log says `settings.toml has
hasPassword = true and no password or passwordVerifier. Every login is refused. Set hasPassword = false or add
passwordVerifier.` With accounts on the pair keeps meaning no server password: own passwords log in and set-ups are
closed. Do these steps after the start:

1. The first start makes `server-secret.bin` in the data directory (log line `Created server-secret.bin in the data
   directory.`). With accounts on it also rewrites `players.toml` in the new form, and the log says `Converted <n>
   password hashes in players.toml to login verifiers.` Nobody has to reset a password. A start with accounts off and a
   reload leave the old form as it is, so after you turn accounts on, restart the server once.
2. The server still loads the plain `password` of `settings.toml`, with the line `settings.toml holds the server
   password in plain text. Replace it with passwordVerifier (dotnet Server.dll --server-password).` Make the verifier of
   your current server password. Type it when the command asks. Every swap changes the salt, whatever the password: the
   verifier has a random salt of its own, and the plain key was salted from `server-secret.bin`. On a server with
   accounts off every saved login then stops fitting: the game shows `The saved password was rejected and has been
   forgotten.` and each friend types the password once. A server with accounts on keeps its players' own saved logins,
   and a set-up needs nothing saved. The same happens when `server-secret.bin` is lost while a plain `password` is in
   use. If the command refuses the password because it has fewer than 12 characters or is a common one, choose a new
   password of 12 or more characters and give it to the players. With accounts off every player needs it, and with
   accounts on only a first login does.

   ```bash
   docker exec -it rimworld-mp mpctl server-password
   ```

   Open `settings.toml`, replace the `password` line with the printed `passwordVerifier = "..."` line (a file with both
   keys stops the start), save, and reload:

   ```bash
   nano /mnt/user/appdata/rimworld-mp/settings.toml
   docker kill --signal=HUP rimworld-mp
   ```

3. Keep the server password in your own notes. The server no longer holds it in readable form.
4. Delete or protect every copy of `players.toml` and `settings.toml` from before the update (the backup, the tar of the
   update). The old `settings.toml` holds the server password in plain text. A player who changes their password after
   the update makes the old copies of `players.toml` useless unless the holder also recorded the change and a later
   login.

To confirm a restart keeps the world, note the in-game date, then:

```bash
time docker stop rimworld-mp; docker inspect -f '{{.State.ExitCode}}' rimworld-mp; docker start rimworld-mp
```

Expected: the stop takes under 3 seconds and the exit code is `0`. Then read the current run
(`sleep 5; docker logs --since "$(docker inspect -f '{{.State.StartedAt}}' rimworld-mp)" rimworld-mp`): it shows the
exact line `Loaded state from Saved/ directory.`, the line `Loaded the command log from Saved/: ...` and no `Seeding`
line. Before the `docker start`, `docker logs --tail 5 rimworld-mp` shows the stopped run ending with
`Saved the command log (stop) at tick ...`. After rejoining, the in-game date is the noted one or later.

### Going back to an older build

An older build cannot finish a rollback that this build began. This build writes the marker of a rollback as
`restoring <id> <restore point>` (and `applied <id> <restore point>` just before it deletes it). A build with world
history from before that form reads the file as unreadable. With no `restore.request` and no `MP_RESTORE` value it
takes for new, it stops every start with `History: Saved/ is unfinished and cannot be completed: the marker is
unreadable.` With one, it restores the generation the request or the value names over the marker instead and keeps no
copy of `Saved/` (`Rollback: Saved/ was unfinished, so it is not kept as a restore point.`). The rollback this build
began is then dropped, and its restore point stays in `history/`. A build without world history, such as one from
before 0.1.0, stops at any `Saved/joinpoint.incomplete` with `Saved/joinpoint.incomplete exists: a join
point was not completely written, so Saved/ holds files of mixed age. The server does not load it. ...` and exit
code 1. It also ignores `restore.request` and `MP_RESTORE`, so a request left on disk is applied when this build comes
back, after the play in between. Finish every rollback with this build first:

1. Stop the container and look for the two files (both lines must say `No such file or directory`):

   ```bash
   docker stop rimworld-mp
   ls -l /mnt/user/appdata/rimworld-mp/Saved/joinpoint.incomplete /mnt/user/appdata/rimworld-mp/restore.request
   ```

2. If either exists, start this build again with `docker start rimworld-mp` and read the current run as above. A run
   that shows `Loaded state from Saved/ directory.` has finished every rollback and applied or refused the request. A
   start that stops names its way on (see "A start that stops at History"); take it with this build. Then go back to
   step 1.
3. Remove `MP_RESTORE` from the container template if it is there. A build with world history from before this change
   remembers only the last value it handled, so an older value still set would roll the world back there.
4. Recreate the container with the older release's tag as in "Updating to a new main".

If an older build already stops at the marker, recreate the container with this release's tag again, let it start
once, and then follow the steps above.

Going back from v0.1.1 (protocol 5710) to v0.1.0 (protocol 5709) means restoring the backup that you took before the
update. A start of v0.1.1 with accounts on rewrote `players.toml` in the new form, and the file does not load on 5709.
Restore `settings.toml` from the same backup. Treat the restored `players.toml` as a login key for its accounts, as
above.

### Going back to RimWorld 1.6

This build runs RimWorld 1.6. The server keeps a marker in its data directory, `line.txt`, that names the RimWorld line
whose server uses the folder. The server writes it at the first start on a new folder: `line.txt` then holds `1.6`. A
folder without `line.txt` that holds a server's state (`Saved/`, `history/`, `players.toml` or a mod pin) is a 1.6
folder, as every folder of this line made before the marker is. The server uses such a folder as it is and adds no
`line.txt` to it.

A server of this line refuses a folder whose `line.txt` says `1.7` before it writes anything into it, with a line like
this, and exits with code 1:

```text
Data directory check failed: /data holds the data of a RimWorld 1.7 server (its line.txt says 1.7). This server runs RimWorld 1.6 and does not start on it. A RimWorld 1.7 world does not load on RimWorld 1.6. To go back to RimWorld 1.6, give this server the 1.6 data directory again. See "Going back to RimWorld 1.6" in docs/hosting-unraid.md.
```

A RimWorld 1.7 world does not load on RimWorld 1.6, and the 1.6 server never changes the folder to make it load. With
`--restart unless-stopped` Docker starts the refused container again and again, so run `docker stop rimworld-mp` after
you see the line.

To go back to RimWorld 1.6 after a 1.7 server carried the world into a new folder:

1. Stop the 1.7 container: `docker stop rimworld-mp`.
2. Point the `/data` path of the container at the 1.6 folder the world was carried from. That folder holds the world as
   it was on the day of the carry. The line of the refused folder names that source when it holds `carry.txt` (`this
   folder was carried from <source> on <day>`). Anything played on 1.7 after the carry stays in the 1.7 folder and is
   lost for the 1.6 server.
3. Remove `--carry-from` and `--carry-source` from the start command, and the `/carry` path from the container. The 1.6
   server ignores both options and logs `Data directory: this server runs RimWorld 1.6 and carries nothing;
   --carry-from and --carry-source are ignored.`, but nothing needs them after the move back.
4. Recreate the container with the tag of this 1.6 release, as in "Updating to a new main".

A folder that holds `carry.partial` is an unfinished copy for RimWorld 1.7. The 1.6 server refuses it too: restore the
backup from before the switch.

This 1.6 image has to be the live image before the switch to 1.7. A 1.6 server older than this build does not read
`line.txt` and uses the 1.7 folder as if it were its own, which damages the world there.

## After a mod update

The mod pin needs accounts (see "Accounts and admins"). With `[mods] pin = "On"` the server keeps the mod and def
reference in `modpin.bin` and replaces it only through a verified login that you arm, or through the first join of a
verified admin that finishes on the new build after the server's build changed (see "Updating to a new main"). After
the owner changes the mod list:

```text
mods status
mods pin <player>
mods export
```

`mods export` (admin or console) writes `modlist.json` in the data folder: the format number, the RimWorld version,
the list hash, the pin date (`null` when the list is not pinned) and one entry per mod with its name, package id,
Workshop id (`null` for a mod outside the Workshop), source and the number of compared files. Tools that compare mod
lists read it. It holds no player name.

`mods status` shows the pinned reference and any arming. `mods pin <player>` runs from the console, from the control
channel (see "Giving the server a command") or as an admin. It arms the named account for `armMinutes` (default 10).
When that player joins with the new mods inside the window, the reference is replaced and every other player is
disconnected with the text that tells them to update their mods. Without an arming, a verified login with other mods is
refused.

The server checks the arming again when the player's mod list arrives. If the window ran out, another `mods pin` armed
another name, or a reload left the login unverified while the list was on its way, the list still replaces the
reference in memory and the other players are disconnected, but `modpin.bin` keeps the old pin, which the next start
loads again. The log line then reads `Mods: <name> replaced the mod reference (...). It is not pinned, because <name> is
neither a verified admin nor the armed account's verified login. Disconnected <n> other players.`, and an arming of
another name stays. A verified admin's list is pinned in that case too. To pin the new list, arm the player again.

### How friends follow the list

On a standalone server of this build the join window turns "Connect anyway" off for a mod list, order, file or config
difference and compares the list by package id without the content source. A friend who lacks mods opens the join
window's "Mod list" tab and presses the button under "Refresh": "Get the server's mods" on a pinned server, which
downloads them and then runs "Sync with server" by itself, or "Subscribe to missing" on a server without the pin (see
`docs/hosting.md`, "Mods"). A friend who lacks none presses "Sync with server". Sync copies their Steam copy of each
listed mod whose files match the server's into their `Mods` folder (the folder name is the Workshop id, so mod
settings keep their file names), applies the order and the server's settings and restarts. A Steam update then
changes only the Workshop folder, and the group moves only when you re-pin. The batch is: check the update on a test
setup, delete your own frozen copies (the folders in the game's `Mods` folder that are named with a Workshop id),
start the game, `mods pin <you>`, rejoin and accept the offer to freeze, then tell the friends to press "Sync with
server" at their next join. A mod whose version Steam no longer has stays on "Ask the owner: Steam no longer has the
version the server uses.": update your copy, re-pin, and the friend syncs again. Never hand another author's frozen
mod to a friend. `mods.mismatch` events and the log line name the first differing def type.

**Before you change the list: `mods diff`.** With a planned list in `modlist-planned.xml` (see above) and a pinned
reference, `mods diff` (an admin, the console or the control channel) compares the two and prints the mods added and removed,
whether the order changed and, for each removed mod that has an assembly, whether the newest stored world still names
classes in that assembly's namespace (at least N places, in which maps). The verdict is `DO NOT SHIP`, `CHECK FIRST` or
`NOTHING FOUND`. It cannot see def names: the server keeps the def types of the reference with a count and a hash only, so
defs of the planned list and def names in the world are not compared. It never calls a list safe; test the new list on a copy
of the world first. It writes nothing to `modpin.bin`; the lines are also in the log and in `audit/modsdiff.txt`.

## Moving to the hardened container

A container built before 0.1.0 runs as root, so everything in `/mnt/user/appdata/rimworld-mp` belongs to root: the
directory (created with `mkdir` over ssh), `settings.toml` (copied with scp, mode 600, readable by root only),
`save.zip` and `Saved/` (written by the server). An image with the restrictions runs as uid 99, gid 100 and can use
none of them. The same holds for a data directory that was created or copied as root for any other reason. The move
takes one stop, one ownership change and one recreate, in that order.

1. Note the image the old container runs: `docker inspect -f '{{.Image}}' rimworld-mp` prints its image id. Then pull
   the new image as in "Build and tag the image". The old container keeps running meanwhile.
2. Close the tunnel, then stop the old container, check that it saved and save its log (`docker rm` deletes it):

   ```bash
   docker stop rimworld-mp
   docker logs --tail 5 rimworld-mp
   mkdir -p /mnt/user/appdata/rimworld-mp-logs
   docker logs -t rimworld-mp > /mnt/user/appdata/rimworld-mp-logs/rimworld-mp-$(date +%Y%m%d-%H%M%S).log 2>&1
   docker rm rimworld-mp
   ```

   With a world loaded, the last lines include `Saved the command log (stop) at tick ...`.
3. Give the server's user the data directory, and make it and everything in it private to that user:

   ```bash
   chown -R 99:100 /mnt/user/appdata/rimworld-mp
   chmod -R u+rwX,go-rwx /mnt/user/appdata/rimworld-mp
   chmod 600 /mnt/user/appdata/rimworld-mp/settings.toml
   find /mnt/user/appdata/rimworld-mp \( ! -uid 99 -o ! -gid 100 \) -print
   stat -c '%a %u:%g %n' /mnt/user/appdata/rimworld-mp /mnt/user/appdata/rimworld-mp/settings.toml
   ```

   `find` prints nothing. `stat` prints `700 99:100` for the directory and `600 99:100` for `settings.toml`. Right
   after the `chmod -R` every directory is at 700 and every file at 600. That changes at the first save: the server
   writes new files at mode 644 and a recreated `Saved/maps/` at 755 (Docker's umask 022), and bootstrap mode writes
   `settings.toml` at 644. A later `stat` that shows these modes is expected. The data directory itself stays at 700,
   so no other user on the server can enter it, and `settings.toml` and the world stay readable only by uid 99 and
   root. The appdata backup runs as root and still reads them.
4. Create the container again from the updated template (copy `deploy/unraid/my-rimworld-mp.xml` to the server as in
   "The data directory", then Add Container on the Unraid Docker page), or with the `docker run` line in "The data
   directory".
5. Run the commands in "Checking the restrictions", then read the current run as in "Updating to a new main": the
   exact line `Loaded state from Saved/ directory.`, no line starting `Seeding` and none starting
   `Data directory check failed`. Join on the LAN, then open the tunnel again.

The order matters. The stop comes first so that nothing writes while the ownership changes and the `find` in step 3
proves the change is complete. If the ownership changes while the old container still runs, the old server writes the
command log as root when it stops. Those files stay readable (mode 644) and the new server replaces them at its next
save, but `find` lists them, and a directory the old server creates then (`Saved/maps/` on a first seed) stops the new
container at start. If the new container starts before the ownership change, it stops at start on the data
directory. Either way nothing is lost: the start-up check runs before the server reads or writes anything, and it stops
the server with one line, see "If the data directory check fails". Repeat step 3, then `docker restart rimworld-mp`.

A step that is missed shows as follows:

| Missed step | What the operator sees |
| --- | --- |
| Step 2 (ownership changed while the old container ran) | `find` in step 3 lists the files written at the stop. Run step 3 again. A directory created then gives `Data directory check failed: cannot write in /data/Saved/maps (Permission denied). ...` |
| Step 3 entirely | `Data directory check failed: cannot write in /data (Permission denied). ...` |
| `-R` left out of `chown` | `Data directory check failed: cannot read /data/settings.toml (Permission denied). ...` |
| The `chmod` lines | Nothing in the log: the server starts. `stat` in step 3 shows `755` for the directory, which lets other users of the server list it and read the world. |
| Step 4 (the old container started again instead of a new one) | The server starts as root and writes root-owned files again. `docker exec rimworld-mp id` prints `uid=0(root)`. Remove it, repeat step 3, then create the new one. |
| `/data` mounted read-only by mistake | `Data directory check failed: cannot write in /data (Read-only file system). ...` |

Unraid's "New Permissions" tool (Tools menu) keeps the owner `99:100` but makes files readable and writable by
everyone. If it has run over the appdata share, run step 3 again.

## If the data directory check fails

Before it reads anything, the server checks that its user can use the data directory: that it can list and write in
`/data`, read `settings.toml`, `save.zip`, `players.toml`, `modpin.bin`, `mailbox.toml` and `restore.request` when they
exist, and list and write in `Saved/`, `history/` and `desyncs/` and their subdirectories and read every file there.
Other entries of `/data`, such as old copies of `Saved/` set aside by hand, are not checked. The check also passes over
`modlist-planned.xml` and `modlist-planned.ids`. When the server cannot read one of them, it starts anyway: the log
says `Mods: could not read modlist-planned.xml: <error>. The planned list is empty.` or `Mods: could not read
modlist-planned.ids: <error>. The server keeps the Workshop ids it read before.`, and the same fix applies. On the
first problem it
logs one line and exits with code 1, for example:

```
Data directory check failed: cannot write in /data (Permission denied). The server runs as uid 99, gid 100. That user must own the data directory and everything in it, and the directory must not be mounted read-only. See "Moving to the hardened container" in docs/hosting-unraid.md.
```

The line names the path in the container; `/data` is `/mnt/user/appdata/rimworld-mp` on the server. Docker restarts
the container with growing delays, and the same line repeats until the cause is fixed. Fix it with step 3 of "Moving to
the hardened container", then `docker restart rimworld-mp`.

When the reason in parentheses is a denied access (`Permission denied`, `Operation not permitted`) or `Read-only file
system`, the line names the owner and the mount as above. Any other reason, such as `No space left on device`,
`Disk quota exceeded` or `Input/output error`, has another cause, and the line says so instead:

```
Data directory check failed: cannot write in /data (No space left on device). This error does not come from ownership or file modes. Fix it on the host, then start the server again. See "If the data directory check fails" in docs/hosting-unraid.md.
```

Check the free space of the share (`df -h /mnt/user/appdata`) and the disk's health on the Unraid page, then
`docker restart rimworld-mp`. Before this check the same problems showed as an
unhandled exception at start, or, for a `Saved/` the server could read but not write, as a server that ran and then
failed to save the command log at the next stop.

## Restoring Saved/ from the appdata backup

With history on, a rollback to a generation (see "Rolling back the world") is newer than the nightly backup. Restore
from the backup only when `history/` is damaged too, and then restore `history/` together with `Saved/`: run
`mv history history.bad` beside `mv Saved Saved.bad`. A restored `Saved/` that matches no generation is kept as an
adopted generation at the next start. The nightly backup copies `history/` and `desyncs/` too, so it grows by their
size, and the container stays stopped while it runs.

Restore from the backup that covers `/mnt/user/appdata/rimworld-mp`, with the container stopped and the tunnel closed
while you work. Restore `settings.toml` first and check it before any start, because a start without it must not
happen while the tunnel is open:

```bash
docker stop rimworld-mp
cd /mnt/user/appdata/rimworld-mp
# copy settings.toml back from the backup first if it is missing, then server-secret.bin and players.toml, then:
ls -l settings.toml
grep -c SET_ON_THE_SERVER settings.toml
mv Saved Saved.bad
# copy Saved/ (and save.zip if it is lost) back from the backup into /mnt/user/appdata/rimworld-mp/
ls Saved/world.dat
chown -R 99:100 /mnt/user/appdata/rimworld-mp
chmod -R u+rwX,go-rwx /mnt/user/appdata/rimworld-mp
```

Files copied back as root belong to root, which is why the restore ends with the ownership commands of "Moving to the
hardened container". `settings.toml` must exist, the `grep -c` must print `0` and `ls Saved/world.dat` must find the
file. If any of them fails, do not start the container. Only when all three pass, start it in a separate step:

```bash
docker start rimworld-mp
sleep 5; docker logs --since "$(docker inspect -f '{{.State.StartedAt}}' rimworld-mp)" rimworld-mp
```

Expected: the current run's log shows the exact line `Loaded state from Saved/ directory.` and no `Seeding` line. If a `Seeding` line
appears, `save.zip` was used to seed and the restored `Saved/` has already been overwritten by the seed. Stop the
container and restore `Saved/` from the backup again. Do not inspect the current files, they are the seed's. Delete
`Saved.bad` once the world is confirmed good. Open the tunnel again only after that. Restore the whole `Saved/` and no
file of an old `Saved/` stays beside it, because `Saved/factions.toml` belongs to its world and a file from another
world gives colonies to the wrong players.

A backup made from `exports/` (see "Exporting a generation") needs no stop. Restoring one is the same steps with the
files of the archive: `tar -xzf <id>.tar.gz` in an empty folder, copy `<id>/*` into `history/<id>/` and the `data/`
files into the data folder, then stop the container before you copy.

Keep `server-secret.bin` with the backup. A server that starts without it makes a new one, and the challenge of a name
then differs from what a person who watched the server earlier saw. A `players.toml` in a backup from before v0.1.1
works as a login key for its accounts, which the live file does not once a start with accounts on has rewritten it. Keep
such copies as private as the live file, or delete them once the upgrade is settled. A player who changes their password
after the upgrade makes old copies useless unless the holder also recorded the change and a later login.

## Before opening the tunnel

Run these on the server and in the game. A `settings.toml` with `hasPassword = false` or without that key also leaves
the server open, which is why the checklist checks it. With `hasPassword = true` and neither `password` nor
`passwordVerifier`, the server refuses every login.

```bash
cd /mnt/user/appdata/rimworld-mp
docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' rimworld-mp | grep MP_REQUIRE_SETTINGS
grep -c '^hasPassword = true' settings.toml
grep -c '^passwordVerifier = "scram-sha256\$' settings.toml
grep -c '^password = ' settings.toml
grep -c SET_ON_THE_SERVER settings.toml
docker inspect -f '{{.Config.User}} {{.HostConfig.ReadonlyRootfs}} {{.HostConfig.CapDrop}}' rimworld-mp
stat -c '%a %u:%g' settings.toml
```

Expected: `MP_REQUIRE_SETTINGS=1`, then `1`, then `1` (the verifier line), then `0` (no plain password line), then `0`
(no placeholder), then `99:100 true [ALL]`, then `600 99:100`. The LAN checks must also have passed: the seed, a wrong
password refused, the right one joining, a restart that keeps the world, and "Checking the restrictions".

Before the tunnel opens, `settings.toml` should hold the safe setup of `deploy/settings.example.toml`: in `[identity]`
`accounts = true` and `factions = "Owned"`, and in `[mods]` `pin = "On"`, with yourself as an admin and your own colony
joined (see "Accounts and admins" and "Turning ownership on"):

```bash
grep -E '^(accounts|factions|pin) ' settings.toml
```

Expected: `accounts = true`, `factions = "Owned"`, `pin = "On"`. With `On` and accounts off the start logs
`Mods: pin = "On" needs accounts.` and every joiner is refused.

The mod reference that a join supplies holds the list of commands that are for admins only (storyteller and
difficulty changes) or for dev mode only (god mode, dev gizmos), and the server refuses those commands from everyone
else by that list. With `pin = "On"` the list comes from a verified admin's join and is kept in `modpin.bin`. With
`pin = "Off"` the server keeps nothing across a restart. With accounts on and an admin account, the first join after
each start must then be a verified admin's; everyone else gets `The server has no mod reference yet. An admin must join
first.` and the start logs a line that says so. Without accounts nobody is an admin, the first joiner after a start
supplies the list, and a modified client can send an empty one. A list that a player supplied before the first admin
existed stays until the next start; the start and each reload log `Mods: the mod reference in memory, with its dev-only
and admin-only command lists, came from <name>, who was not a verified admin. Restart the server, so that an admin's
join supplies it.` while that is so.

**A `settings.toml` from before v0.1.0.** The server reads the file as it is: the defaults in code did not change, so a
file without `[identity]` still means accounts off and `factions = "Off"`, and one without `pin` means pin `Off`. Only
the example changed. Three rules of v0.1.0 apply to every file:

- With `pin = "Off"`, accounts on and an admin account, a friend waits for an admin's first join after each start
  (above). Set `pin = "On"` to keep the reference across restarts instead.
- A move into a faction id below 0 is refused.
- With `factions = "Owned"`, an assigned map of a held colony refuses other colonies' orders. A colony is held only in
  a world uploaded with async time, with `holdMaps = true` under `[offline]`, and a map is assigned only by
  `offline assign` (see "Colonies that stay paused while the players are away"). Without those, no map refuses
  another colony's orders.

A server that already runs accounts, `Owned` and `pin = "On"` keeps its accounts, admins, colonies and players: after
the update the admin joins first, as after every build change. A server with accounts off moves to the safe setup with
the steps of "Accounts and admins", then "Turning ownership on", then `pin = "On"`.

Know what the password gives before sharing it. The password is write access to the world: a player who has it sends
commands that every client runs and the server stores, uploads the save that later joins load when the server picks
that player to make a join point, and, with pin Off and no admin account, as the first player to join after a restart,
sends the game data (mod list,
defs, which commands are debug only) that the server checks every later join against. The server relays and
stores, it does not simulate, so it cannot check an upload. A player who is alone on the server, or is the reference of
the desync check, can therefore still replace the stored world with a modified client. Backups are the defence: keep
several generations of `/mnt/user/appdata/rimworld-mp`, stored off the server's own volume, so a bad world can be
rolled back past the last good one.

Keep `debugMode = false` and `devModeScope = "HostOnly"`, as in `deploy/settings.example.toml`; check with
`grep -E '^(debugMode|devModeScope)' settings.toml`. With `debugMode = true` and `devModeScope = "Everyone"` every
player may use dev mode, and its reset command sets the server's clock back below the tick of the stored save: a kill
during the save that follows can then leave a command log that was never played. On a standalone server with accounts on, an
admin counts as the host for dev mode, so `HostOnly` gives dev mode to admins only. With accounts off nobody is an admin
and `HostOnly` gives it to nobody.

The server limits what a password holder can make it write. It takes commands for at most 16 map ids that are not in
the last join point's save until the next join point, and refuses a command for any other map id with one
`Refused a command from {name} for map {id}: ...` line per player. A player whose game sends such commands runs a
modified or broken client.

Two more refusals disconnect the player and log one error line each. A command whose data is too big to relay to the
other players (about 64 KiB) is neither stored nor relayed:
`Error handling packet by {connection}: ... Command {type} with {n} bytes of data is too big to relay (at most 65519)`.
An honest game sends such a command very rarely, if ever; the player can reconnect, and the action it tried does not
happen. As the first player to join after a restart, a game whose defs list a def type twice is refused with
`Exception in state ServerJoiningState: ... Client_InitData names a def type more than once`, and the next player to
join is asked for the game data instead. That one comes only from a modified or broken client.

## If settings.toml is missing

The image sets `MP_REQUIRE_SETTINGS=1`. With the file missing from `/data`, the server logs an error that names
`settings.toml`, says it is required because `MP_REQUIRE_SETTINGS` is set, prints the data directory it looked in, and
exits with code 1. Docker restarts it because of `--restart unless-stopped`, and the same error repeats. The server never
reaches bootstrap mode, so nobody can configure it by connecting.

Fix it by restoring `settings.toml` from the backup, or by creating it again from `deploy/settings.example.toml` with a
new password as in "The data directory". Either way the file must end at `600 99:100` (`chown 99:100 settings.toml`,
`chmod 600 settings.toml`), because a copy made as root belongs to root and the server cannot read it. Check that
`grep -c SET_ON_THE_SERVER settings.toml` prints `0`, then `docker start rimworld-mp` (or wait for the next restart).
A new password has to be shared with the players.

A `settings.toml` with a value the server does not accept loops the same way. A misspelled `standaloneDesyncCheck`,
for example, logs
`Could not read 'settings.toml': settings.toml, standaloneDesyncCheck: value not allowed.`
The allowed values of that key are `Off`, `Log` and `Report`. A table in the file that the server does not read stops
the start with `settings.toml, line <n>: unknown table`. In both cases the server exits with code 1; Docker restarts
it until the file is fixed. Find it with
`docker logs --tail 20 rimworld-mp 2>&1 | grep "Could not read 'settings.toml'"`, correct the value and wait for the
next restart.

Every event the server raises is also logged as `Event <kind>: <text>`, for example `Event player.joined: alice joined.`
and, once the server runs, `Event server.started: The server started on build <build>.` When friends can join, it
adds `Event server.ready: Build <build> is ready. Friends can join.`

`Bootstrap: refused a settings.toml upload because settings.toml already exists.` means a client tried to replace the
settings of a server in bootstrap mode. It changes nothing, and it is a sign that someone tried to reconfigure the
server. A `settings.toml` that a client uploads in bootstrap mode is written with mode 600, as the server's other files
that hold secrets.

`Bootstrap: refused a save.zip upload: <reason> Nothing was stored.` means the uploaded world does not have the world
rules of `settings.toml`, or is not a save the server can read. The reason names each rule that differs, for example
`The world has async time off and this server's settings say on.` The server stores nothing, stays in bootstrap mode
and waits for the next upload. The uploading game shows the same reason in its bootstrap window. See "The world rules
come from settings.toml". When the reason is `The upload is not a save the server can read.` or `The server ran out
of memory while it checked the upload.`, the line ends with the type of the error that stopped the reading, for example
`The reading stopped on System.IO.InvalidDataException.` Those reasons, and a reason about names, attributes or
nesting, point at a damaged or a crafted upload: the saves the game writes pass those checks.

`-e MP_REQUIRE_SETTINGS=0` on `docker run` turns the refusal off, which allows first-time setup from a client with no
`settings.toml`. In that mode the first connection configures the server. Never use it while the tunnel points at the
port. Only `0`, `false` (in any letter case) or an empty value turn the refusal off; any other value, `yes` included,
keeps it on.

## What a stop loses

A clean stop saves the commands since the last join point: `docker stop`, the nightly backup stop at 05:00, an update
and a restart all do. The last player leaving saves them too. The server writes the commands and the current tick next
to the last join point's save, and a restart replays them, the same way a player joining mid-session catches up. A
kill or a crash loses the play since the last save of the command log. While the log changes, the server saves it every
minute, so that is up to about a minute of play while the periodic save succeeds. Each of those saves rewrites every
command file on the server thread, so its cost grows with the log: about 336 ms was measured for a 23 MB log with 8
players and 8 maps. The line `Saved the command log (stop) at tick ...` near the end of a stopped run's log shows that
the save happened.

`Failed to save the command log (periodic): ...` repeating every minute means nothing is being saved: a crash then loses
everything since the last `Saved the command log` line, however long ago that was. Fix the cause in the error (free
space, permissions) and confirm that a `Saved the command log (periodic) at tick ...` line follows within a minute. To
see the save lines and the repair lines below:

```bash
docker logs rimworld-mp 2>&1 | grep -E "Failed to save the command log|Did not save the command log|Saved the command log|Saved/"
```

If writing a join point to `Saved/` fails partway (the log shows `Failed to persist standalone join point`, with the
error), `Saved/` can hold the new save next to older files. The server keeps the world in memory, and at each later save
(stop, last player leaving, and every minute even when nobody plays) it first writes the join point again. If that fails
too, it logs `Failed to write the last join point to Saved/ again (stop): ...` and then
`Did not save the command log (stop): the last join point could not be written, so the base save in Saved/ is of unknown age.`
(with `periodic` or `last player left` in place of `stop` for the other saves), and it does not save the command log
next to a save of unknown age. The minute-by-minute retry logs these two lines only the first time it fails. Fix the cause
shown in the error, for example free space or permissions on the appdata share. The next save then logs
`Wrote the last join point to Saved/ again (...)` and `Saved the command log (...)`, and `Saved/` is whole again.
With `[history] enabled = true` (the default) a failed write is logged as
`History: the join point at tick <t> could not be stored: <reason>. <what Saved/ holds> Trying again every 60 seconds.`
at most once per ten minutes, and a join point that reached `Saved/` but not `history/` is logged as
`History: the join point at tick <t> is stored in Saved/ and is not kept as a generation: <reason>.` The line
`Failed to persist standalone join point` stays for `[history] enabled = false`.

The sentence after the reason says what `Saved/` holds, in one of six forms:

- `Saved/ still holds the state before it.` No marker exists.
- `Saved/ is unfinished: Saved/joinpoint.incomplete names generation <id>, and the next start finishes Saved/ from it.`
- The same, ending `and finishing Saved/ from it failed: <error>.` when this attempt tried to finish it and could not.
- `Saved/ holds the world of generation <id>, and only Saved/joinpoint.incomplete is left, which the next start
  deletes.` Only the deletion of the marker failed.
- `Saved/ is unfinished, and Saved/joinpoint.incomplete names no generation.` The marker is the 4 byte form, or its
  bytes do not decode as a marker.
- `Saved/joinpoint.incomplete cannot be read, so Saved/ may be unfinished.`

While a join point is being written, `Saved/joinpoint.incomplete` exists; it is deleted once every file is written. With
`[history] enabled = true` (the default) the marker names a generation, and the next start finishes the write from that
generation and logs `History: Saved/ was being rewritten when the server stopped. Finished it from generation <id>.` No
restore is needed then. While the server runs on, the next write (the retry or a new join point) first finishes the
unfinished write, from the generation the marker names or from a newer stored one whose own marker write failed. It logs
`History: Saved/ was left unfinished by the join point at tick <t>. Finished it from generation <id>.` as an error line,
like the start's line above, and raises `history.repaired`. Before it writes, the server also finishes or deletes an
unfinished directory in `history/` by the start's rules (`History: finished the unfinished directory <name>.` or
`History: deleted the unfinished directory <name>.`). No write deletes the generation the marker names, or the one
`restore.request` names, to make room. The 4 byte form of the marker (history off, or an image from before "Rolling back
the world") still stops the start as described next. A stop while the error lasts leaves the marker in place, and so
does a kill, an out-of-memory kill or a power cut in the middle of a join point's write. A start that finds it does not
load `Saved/`, because the files are of mixed age and would make a world nobody played. It logs
`Saved/joinpoint.incomplete exists: a join point was not completely written, so Saved/ holds files of mixed age. The
server does not load it. Restore Saved/ from the appdata backup (see "Restoring Saved/ from the appdata backup" in
docs/hosting-unraid.md).` and exits with code 1, and Docker restarts it in a loop until `Saved/` is restored (see
"Restoring Saved/ from the appdata backup"). A restore replaces all of `Saved/`, which removes the marker. A backup
taken while the marker existed holds it too and is refused the same way; restore the one before it.

Rejoining after a restart takes longer the longer it has been since the last autosave, because the player loads the last
join point and simulates the commands since. With `autosaveInterval = 1.0` and `autosaveUnit = "Days"` (one in-game day)
that can be a minute or two on a mid-size colony. With the server's autosave (see "The server's autosave") it is at most
`autosaveMinutes` of shared clock. Saving from the in-game menu before a planned stop shortens it: on a
standalone server any playing client's save asks the server for a join point (`ServerPlayingState.HandleAutosaving`).
The server picks the client that makes it, the desync check's reference or else the first player that is playing
normally, never the one asking, and it takes at most one such request every `saveRequestMinSeconds` under `[history]` (default 120); a request inside
that window is ignored, so a save right after an autosave changes nothing. The player who asked gets the reply
`Save request ignored: the server makes at most one join point every 120 seconds on request. Wait 80 seconds.` (with
the numbers of the moment), once per window. Keep `saveRequestMinSeconds` under the autosave interval, or the requests
that a save makes are all ignored. This holds for the clients' own autosave; the server's autosave sends no request.
The `/joinpoint` chat command does not help here: it requires a host (`RequiresHost = true` in `JoinPointCommand.cs`), and a
standalone server has no host.

A player who leaves the game makes a quit save, which is a request with its own reason (`Quit`, protocol 5703). The
server answers it once, and `saveRequestMinSeconds` does not apply to it:

| Answer | When | What the leaver's game does |
|---|---|---|
| Started | They are the only player and the server starts a join point for them (the timing line's cause is `quit save`). It comes at once; with the leave hold the join point itself follows the colony's pauses | Waits for Stored |
| Joined | A join point is being made already. It comes at once | Waits for Stored |
| NotNeeded | Another player is in the game (the server keeps every order), or a join point was written in the last 30 seconds. With the leave hold the second case comes once the colony's pauses are out | Quits at once |
| Refused | They are desynced or not playing, a quit of theirs already waits, or the server cannot start a join point now | Quits at once |
| Stored | The join point was written after their request (the answer carries its tick). With the leave hold it also waits until the colony's pauses are out | Shows "Stored. Leaving." for a second and quits |
| Failed | The join point failed to write or was aborted | Quits at once |

The leave hold. With `holdMaps = true` and the colony rules active (see "Colonies that stay paused while the players
are away"), the last player's quit holds their colonies at once, while they are still connected: R30 and the offline line
(`Offline: faction <id> has no player in the game (<name> left): holding maps ...`) go out at the request, and the
server sends each of their maps a pause with the reason `leave`. It starts the quit's join point only after those
pauses, or after 5 seconds (then it logs `Quit save: the leave pauses of faction <id> were still pending after 5
seconds, so the server goes on.`), so the stored world holds the colony paused and the next player loads it paused.
Started and Joined still come at once; NotNeeded after a recent join point comes once the pauses are out. Stored for
such a quit comes once the join point is written and the pauses are out, again at most 5 seconds after the write. The
leave hold ends at the leaver's disconnect (the ordinary hold goes on), when another member of the colony plays
(`Offline: <name> plays faction <id>, so its leave hold ended.`), or 300 seconds after the request without a disconnect
(`Offline: the leave of <name> ended after 300 seconds without a disconnect: faction <id> is attended again.`). A quit
while another player plays holds nothing at the request, and neither does a quit refused because the player is not
playing or a quit of theirs already waits: those colonies are held at the disconnect as before. A quit refused because the
server cannot start a join point keeps the hold it made, and the leaver's game quits at once. If another player starts
to play while the server waits for the pauses, the server starts no join point and answers NotNeeded.

The leaver's game quits only after Stored, so their upload has reached the server and is in `Saved/`. If no Stored comes
within the 120 second limit of the upload step, their game quits anyway and the command log still holds every order. The
window's close button and Alt+F4 take the same path as "Quit to OS" in the menu: the first request starts the quit save,
and a second one while it runs quits at once ("Quit now"). The server log has `Event joinpoint.written` before the
leaver's disconnect in each case that ends in Stored. A client without this change cannot join a server with it, because
the protocol number differs, so the server image and every client update together.

### A new colony's join point

A new colony reaches the server's world only through a join point. When a player creates a colony, their game asks the
server for one with its own reason (`Created`, since protocol 5708). The server accepts it within 120 seconds of that
player's own move into the new colony, and once per account every 5 minutes. Neither `saveRequestMinSeconds` nor the 30
seconds after a written join point apply to it. The join points of all accounts' new colonies start at least 30
seconds apart, and one that has to wait is tried again each second until its 120 seconds are over. Its timing line
names the cause `colony created`.

A request the server does not take leaves one log line,
`New colony join point request from <name> ignored: <reason>.`, with one of these reasons:

- `this colony already asked`: a repeated request for a colony that has its join point. The player is not told.
- `no new colony of this player in the last 120 seconds`: the player did not just move into a new colony.
- `this account already asked <n> seconds ago (at most one colony join point every 300 seconds)`.
- `no join point could start within 120 seconds`: for example, other join points kept running.

In the last three cases the player reads `The server has not saved your new colony yet. Use Save in the Escape menu.`
A creator whose game is still catching up when the colony is made cannot send the request and reads the same text.
A Save from the Escape menu then asks for an ordinary join point, under the `saveRequestMinSeconds` rule above.

The server also checks the faction a player moves into. It learns the faction numbers from the join point: the upload
of every join point ends with the numbers of the world's factions, which of them are player colonies, and the next
number the world will give out. A move into a faction that the last join point lists as an NPC faction, or into a number
below the next number that the list does not hold, is refused with `The server does not know that colony. If you just
created it, use Save in the Escape menu and tell an admin.` A new colony has a number from the next number up to 10000
above it, and is accepted. The join point log line `Join point faction list: <n> factions, <p> player colonies, next id
<c>.` shows what the server learned. A server that has no list yet (it has just started, or it has loaded another world) uses
the older bound: it accepts an unknown number up to 100000 above the highest colony it knows, and refuses a higher one
with the same text. A join point upload without a usable list (a game version where the server cannot read the counter,
or a tail that cannot be read) keeps the earlier list: if the world then gives out more than 10000 numbers after the
list's next number, a new colony is refused until a join point with a usable list replaces it. A list whose next number
cannot be right for the list it came with (negative, not above the largest number it lists, or more than 100000 above
it) is ignored with one log line, `Ignored the faction list of the join point upload: ...`, the world is still stored,
and the earlier list stays. This check catches a counter that cannot be right for its own list; it does not stop a lying
issuer. The server trusts the player whose game issues a join point for the list as it does for the world, so a false
list lasts until the next join point or a restart. If new colonies are refused for no reason, the remedy is a new join
point from a trusted player (Save in the Escape menu) or a restart of the server. A refusal leaves one log line, `Refused: <name> tried to move <name> into faction
<n>, ...`, at most ten a minute, and the end of the line says which rule refused (`which is not a colony of the world (join
point list)` or `which the server does not know and which is far above the ones it knows`). Search the log for `tried to
move`, because `Refused:` also starts the lines of colony refusals of another kind. No setting changes the bound. If an
honest creation is ever refused by it, tell the maintainer. A negative number is refused silently, in a hosted game too.

The list belongs to the world it came with. The server saves it with the world in `Saved/factions.bin`. Every join
point writes it while the server has a list. It is deleted only when the server has no list after the join point: a
join point whose upload has no usable list keeps the previous list, and so keeps the file. The server loads the file at
start, so the refusals hold after a restart, from the first minute. The file names the world save it was written for (a
hash of `world.dat`): a start that finds a `world.dat` of another world next to it (a rollback, a restored checkpoint,
a seeded `save.zip`, a hand copy) ignores the file with one log line, `Ignored Saved/factions.bin, so the server has
no faction list until the next join point: ...`, and the older bound applies until the next join point. A file that is
empty, cut short or unreadable is ignored the same way and never stops the start. A restored generation brings back the
file it was saved with, or none. A start that loads the file logs `Loaded the faction list from Saved/: ...`. A world
that no join point of this version has saved has no file, and the older bound applies until its first join point.
A list comes from one client, so it can refuse moves and hold the players of a faction the server does not know as a
colony, and it never moves the members of a colony the server knows and never changes the faction memory. The server
knows a colony from sources that no player's own move can create: the host and spectator factions, a map that an admin
or the console assigned or that a vouched member claimed, and a colony in `Saved/factions.toml` with a member that an
admin or the console recorded (`faction add`, an admin's move; `factions.toml` keeps them in a `vouched` list, and a
file from an older server has none, so its members count as claims). `offline claim` refuses a faction that the list
marks as no colony and that the server does not know as a colony. A player in a faction that the list marks as no
colony and that the server does not know this way (for example a move accepted before the list existed) is held as a
spectator for the session: the server moves them to the spectators as soon as it takes a list, with one log line for
each player, `Moved <name> out of faction <n> to the spectator faction: ...`, and an account that the memory has in
such a faction joins as a spectator. The memory entry stays as it is, so a false list holds the members of an unknown
colony only until the next honest join point and loses nothing; an admin removes a forged membership with `faction
remove`, and any map it claimed with `offline unclaim`. A colony the server knows is left alone, with one log line for
each faction and run, `The join point list marks faction <n> as no colony, but the server knows it as a colony. ...`.
Before the first list nothing is held and commands pass. After it, a player who is still in a faction that stopped
being known during the session has their commands dropped until the next list moves them (one log line for each player
and faction, `Dropped a command from <name>: faction <n> is not a colony of the world (join point list).`). A member
can claim a map number before the map exists (the game's own claim of a new colony's first map arrives before the join
point that stores it, so the server cannot tell the two apart); an admin clears such a claim with `offline unclaim`,
and the server drops claims on maps that never appear at its next join point. A forged number inside the window still
costs the account one claim with `Remember` or `Owned`.

With `factions = "Off"` the server accepts any unknown number inside the bound, because in that mode anyone may enter any
colony. With `Remember` or `Owned`, a forged number inside the bound costs the account one of its claims.

A player who creates a second colony within 5 minutes of the first is moved into it, but the server does not make the join
point for it. The player is told to press Save. Until a join point is stored, by that Save or by the next autosave, a server
stop would lose the new colony's map.

### World audit

`world audit [top N]` (console, control channel or an admin in chat) shows what makes the world big. A world past the 32 MiB
that one packet can carry cannot be sent to a joining player, and `world.size` only says how close it is. The command
answers at once (`World audit started. It is written to audit/last.txt in the data folder.`) and works on one thread of
low priority, within 60 seconds. The owner's host tool can ask the live server for it, wait for a newer `audit/last.json`
and print `audit/last.txt`.

The report gives the exact compressed sizes by part (world save, session, maps), by map and by colony, and an estimate of
the largest kinds (filth, plants, corpses, items, pawns, map layers, sections of the world save) from the uncompressed text,
each with one line of advice. A colony's size is its maps plus an even share of the world and session saves. A map that
cannot be read as XML keeps its exact size and loses its shares; a world past the caps (512 MiB inflated per array, 60
seconds) fails with `the world is too large to audit` and still prints the exact sizes. `audit/` holds `last.txt` and
`last.json` (`time`, `tick`, `bytes`, `capBytes`, `percent`, `result`, `reason`), mode 600 in a folder of mode 700.

When the world size crosses the 75 or the 90 percent step, the server starts one audit by itself (not at 50 percent, and
not while one runs) and raises `world.audit` when it ends. It is not in the default webhook events: add it with
`eventsAdd = ["world.audit"]` under `[webhook]`.

Going back to 0.1.1: a 0.1.1 server never opens `audit/`; the folder is harmless. `eventsAdd` is itself a 0.1.2 key, so
remove it before going back.

## Rolling back the world

With `[history] enabled = true` (the default) the server keeps a bounded set of generations under `history/`: the recent
join points, one per hour, one per day and the restore points, inside `maxTotalMiB` and with `minFreeMiB` left free on
the volume. These commands show and use them:

- `saves` lists the generations: number, time, tick, size, kind, tiers (`R` recent, `H` hourly, `D` daily, `P`
  restore point, `K` checkpoint, `A` kept by the server) and, for a checkpoint or a keep, its label in brackets.
- `rollback <n>` says what rolling back to generation `<n>` does. `rollback <n> confirm` does it. `<n>` is a number, an
  id or a label (see "Checkpoints").

Run them from the console, from the control channel (`docker exec rimworld-mp mpctl saves`, see "Giving the server a
command") or, with accounts on (see "Accounts and admins"), as an admin in chat (`rollbackFromChat`, default `true`). A
confirmed rollback writes `restore.request` and stops the server. Docker starts it again (`--restart unless-stopped`),
and the start keeps the state it replaces as a restore point (`P` in `saves`), copies the chosen generation into
`Saved/` and loads it. Rolling back to that restore point undoes the rollback. The start logs `Rollback: kept the
replaced state as generation <id> (prerestore, tick <t>).` and `Rollback: applied generation <id>. The world is at tick
<t>, <d> game days <h> hours before the state it replaced.` (the plain `The world is at tick <t>.` when the restore point is
unknown, and `after the state it replaced` when the rollback moves the world forward). The first line is left out when the rollback kept no restore point: `Saved/` already equalled a stored
generation, so no copy was needed; `Saved/` was unfinished, which the line `Rollback: Saved/ was unfinished, so it is
not kept as a restore point.` says earlier in the same start; or `Saved/` had no `world.dat`. A start that finishes a
rollback that a stopped start began logs the same lines once: the marker `Saved/joinpoint.incomplete` names the
rollback's restore point. When the generation it names is no longer in `history/` (deleted by hand, or its
`generation.toml` damaged), the first line is `Rollback: the restore point of this rollback, generation <id>, is no
longer a generation in history/. saves lists the prerestore generations.` A rollback that a server from before this
change began and left without its `restore.request` gets the line `Rollback: the restore point of this rollback is
unknown, because its restore.request was gone when this start finished it. saves lists the prerestore generations.` in
place of the first. The generation the
request names is kept until the start applies it, also through the stop's own save. A request the server cannot read
names nothing: the server logs `History: restore.request cannot be read (<error>), so no store keeps a generation for
it.` The next start stops at the data directory check with `Data directory check failed: cannot read .../restore.request
(...)` and exit code 1, and Docker restarts it in a loop until you make the file readable to uid 99 or delete it. A
start after that applies the request if its generation still exists; the stop's save may have pruned it, and the start
then refuses the request.

The same by hand, with the container running or stopped:

```bash
cd /mnt/user/appdata/rimworld-mp
ls history/
printf 'id = "<id>"\n' > restore.request
docker restart rimworld-mp
```

The file must be readable by the container's user, uid 99. A file written as root with umask 022 has mode 644, which
that user can read.

`MP_RESTORE` in the container template does the same at the next start (a generation id, or its number, which names one
generation). The server remembers every value it handled, as you wrote it, also one it refused whatever its length or
one it ignored, in `history/state.toml`. The forms of one generation count as one value: `140`, `0140` and the full id
of generation 140 are the same value while that generation exists. A later start with any of those values logs
`Rollback: MP_RESTORE=<id> was already handled. Remove the variable.` and changes nothing, also after other values were
handled in between. So a value rolls the world back at most once: to go back to the same generation later, run
`rollback <n> confirm` or write `restore.request` by hand (above). Remove the variable after the restore. A new value
loses to a `restore.request` that is on disk, and to a rollback that a stopped start began and the next start
finishes: the server records it and logs `Rollback: MP_RESTORE=<id> is ignored because restore.request exists. Remove
the variable.` or `Rollback: MP_RESTORE=<id> is ignored because a rollback to generation <id> is under way. Remove the
variable.`, and that value never rolls the world back. To roll back to that generation after all, run
`rollback <n> confirm` once the server runs.
A start with the variable set stops when `history/state.toml` is damaged or is a directory (see "A start that stops at
History"): remove the variable to start without applying it, or delete the file so that the next start handles the
value as new (the file then forgets every value handled before). A `restore.request` on disk is applied or refused at
that start either way. A `history/state.toml` that uid 99 cannot open stops every start earlier, at the data
directory check, with or without the variable: make it readable to uid 99, or delete it. So does a directory at that
path that uid 99 cannot write in, such as the root-owned directory Docker creates for a volume mapping whose host path
is missing: remove the mapping, then the directory.

The `[history]` keys, with their defaults:

- `enabled` (`true`): keep generations. With `false` the server writes `Saved/` as before. The start still runs its
  steps: it finishes a marker, applies a `restore.request` or an `MP_RESTORE` value, and stops with `History: Saved/ has
  no world and history/ holds {n} generations` when `Saved/` has no world and `history/` holds generations.
- `keepRecent` (10), `keepHourly` (6), `keepDaily` (14): how many generations each tier keeps.
- `maxTotalMiB` (2048) and `minFreeMiB` (512): the byte budget of `history/` and the free space the volume keeps.
- `saveRequestMinSeconds` (120) and `travelSaveMinSeconds` (300): the windows for players' join point requests.
  While map streaming is off, which it is on every server today, the server ignores the join point request a player's
  switch to the planet view sends, whatever `travelSaveMinSeconds` says, because it saves the command log every minute.
- `rollbackFromChat` (`true`): whether an admin may roll back from chat.
- `joinPointTimeoutSeconds` (900, range 60 to 3600): how long a join point may wait for its issuer's upload. See "Desync
  checks".
- `autosaveMinutes` (0, range 0 to 120): the server's autosave, a join point every this many minutes of the shared
  clock; 0 turns it off. See "The server's autosave".

**The preview.** `rollback <n>` without `confirm`, or `rollback <n> --preview` (never with `confirm`), changes nothing and
prints, after the generation and the ticks it discards or adds: how far back the save is (`Back to the save of {utc}, {d}
game days and {h} hours of play before now ({r} hours of real time).`), one line for each colony that owns a map (`loses`,
`moves forward`, `no change` or `cannot be read`; with async time off, one line says the colonies share the clock), the
players who joined since that save (at most four names; a line says when the journal does not reach back that far), and
the fixed line `Accounts, notes and mail are not rolled back.` The clocks come from the map files of the stored generation
and the maps in memory, within 5 seconds. A map that cannot be read prints `cannot be read` and the other lines still come.

**The announcements.** On `confirm` the players get `[Server] rolling back to the save of {utc}, asked by {name}. The
world goes back {d} game days {h} hours. The server restarts now.` (`moves forward` for a newer generation), and the event
`rollback.requested` carries `lostTicks`. After the restart `rollback.applied` carries it too. A player who was away sees,
in the `[Back]` line when they return, `the world was rolled back once (3 game days 4 hours of play went back)`.

### Checkpoints

`checkpoint <label>` makes a join point with a name. Run it from the console, from the control channel or, as an admin,
in chat. A label is 1 to 24 characters: a letter first, then letters, digits, `_` and `-`. Capital letters become small
ones. The words `latest`, `list`, `remove`, `confirm` and `none` are not allowed, and a label that a stored generation
already uses is refused.

A checkpoint is an ordinary join point with a name, so every player's game takes part exactly as for `joinpoint`. The
server answers `Checkpoint "<label>" started.` and, when the issuer's upload has been written, tells the chat
`Server: checkpoint "<label>" saved as generation <n>.`

The five newest labelled generations get the tier letter `K` in `saves`. Pruning keeps them beyond the other tiers. They
still count inside `maxTotalMiB` and `minFreeMiB`: when the budget is full the join point is stored in `Saved/` and not
kept as a generation, and the chat line says `was not kept as a generation` with the reason. A sixth label ends the
oldest checkpoint's protection, and it then ages out like any other generation.

`saves` shows the label after the tiers, and `rollback <label>` takes the newest generation with that label. A label is
only a name for these two commands. `restore.request` and `MP_RESTORE` take an id or a number.

```
checkpoint before-raid
saves
rollback before-raid
rollback before-raid confirm
```

Going back to 0.1.1: the older server reads and ignores the `label` line in `generation.toml`, shows no name and has no
`K` tier. A checkpoint is only protected by the 0.1.2 server. After going back to 0.1.1, a checkpoint ages out like any
other generation, and `rollback` takes a number or an id.

**Keeps.** `checkpoint latest <label>` names the newest stored generation as a checkpoint without a join point, so
nobody waits (`Generation 142 is now the checkpoint "<label>".`). The server names generations by itself, with the labels
`auto-heal` (before a heal, the newest generation older than the first difference), `auto-pin` (before a mod re-pin
replaces the reference) and `auto-upgrade` (before an image upgrade stops the server). These labels are taken by server code:
a player cannot take one, and `checkpoint <label>` never makes a join point with one. Each label sits on one generation, so
at most three generations are kept this way, with tier `A` in `saves` (`A auto-kept`) and the name in brackets. They count in
`maxTotalMiB` and `minFreeMiB` like any generation; on a small volume a keep can make the next join point "not kept as a
generation". `auto-heal` stays where it is while it is younger than `stormMinutes`, so the world from before a storm does
not move onto a newer, possibly bad generation. Each keep raises `rollback.kept`. `rollback auto-heal` and `saves export
auto-heal` find a keep by its name.

The names are stored in `history/keeps.toml` next to the generations (their manifests are not rewritten). A file that
cannot be read is moved to `keeps.toml.bad` (then `.bad2` to `.bad5`) and logged; until a new keep is made the generations it
named have no tier.

Going back to 0.1.1: a 0.1.1 server ignores `keeps.toml` and has no tier `A`; the kept generations age out like any other.

### Exporting a generation

`saves export [n|latest|label]` writes an archive of one stored generation, with the settings and the accounts that
belong to it, into `exports/` in the data folder. It takes a number, an id, a label or `latest` (the default). Run it
from the console or from the control channel. It does not run from chat, because the archive holds the server secret and
the accounts.

```
docker exec rimworld-mp mpctl saves export latest
```

The server answers `Export of generation <n> started.` and, when the archive is written, `Export of generation <n>
written: exports/<id>.tar.gz (<size> MiB).` The work runs on its own thread, so the game does not wait for it, and a
second export while one runs is refused. The server holds the generation until the archive is written, so pruning cannot
delete it during the export.

The archive `<id>.tar.gz` holds:

- `<id>/generation.toml` and `<id>/` with each file of the generation (the world, the session and the maps).
- `data/settings.toml`, `data/players.toml`, `data/mailbox.toml`, `data/journal.toml`, `data/modpin.bin`,
  `data/modpin.build`, `data/modlist-planned.*` and `data/server-secret.bin`, each only when the file exists.

**The archive holds secrets** (the login verifiers and the server secret). It is created with mode 600 in a folder of
mode 700, and the server never sends it anywhere or prints its content. Do not put it anywhere shared.

The export needs room: it is refused unless the free space of the data volume, minus the size of the generation and the
small files, stays at or above `minFreeMiB` (see "Rolling back the world"). `maxTotalMiB` does not count `exports/`. The
server keeps the three newest archives and deletes the older ones. `exports/last.json` holds `time`, `id`, `tick`,
`bytes` and `result` (`ok` or `fail`) of the last export, for a backup job to read. A backup job can copy `exports/`
while the container runs.

Going back to 0.1.1: the older server never opens `exports/`, and `saves export` is not a command there.

## Reading the log after a crash

After a kill, a power cut or damaged files, a start repairs the command files in `Saved/` before it loads them. It cuts
every command file back to one tick, so the log stays a prefix of what was played, and it logs what it did. These
lines come before `Loaded state from Saved/ directory.`, so a start that shows them still loaded and the checks above
still pass. The world resumes at an earlier tick that is consistent, and the play the lines call dropped is gone.

- `History: Saved/ was being rewritten when the server stopped. Finished it from generation {id}.`
  A crash interrupted a join point write, and the start finished it from the generation. No play is lost.
- `History: Saved/ was left unfinished by the join point at tick {t}. Finished it from generation {id}.`
  The running server found its own unfinished write and finished it before its next write. It is an error line, as the
  start's line is. No play is lost.
- `Saved/ holds commands after the saved tick {saved}, up to tick {max}: an interrupted save. Dropped {n} commands at or after tick {saved}.`
  A kill or power cut during a save. This is the expected case after a crash and costs about the last minute.
- `Saved/{file}: {reason}.` followed by
  `Saved/{file} is truncated: kept {kept} of {count} commands. The original is kept as {name}.bad.`
  A command file is damaged. The commands before the damage are kept.
- `Saved/: cut every command file to before tick {tick} because {file} is damaged. Dropped {n} more commands.` (or
  `to empty` in place of `to before tick {tick}`) The other files are cut to match the damaged one. Damage can cost
  more than the last minute.
- `Saved/cut.bin: an earlier start did not finish its repair. Cut every command file to before tick {tick} and resuming at tick {resume}. Dropped {n} more commands.`
  A start that repaired the files was itself interrupted; this start finishes the same repair.
- `Saved/state.bin is missing or unreadable. Skipped the interrupted-save check and resuming at tick {tick}.`
- `Saved/{file} is damaged ({reason}) but could not be kept as {name}.bad: {message}. The file is not rewritten until a copy is kept.`
- `Failed to rewrite Saved/ after the cut ({message}). The rest of the repair is left for the next start; loading continues with the cut log.`
- `Saved/{file}.bad already holds a copy from an earlier repair and is not replaced.` An earlier copy is kept, so the
  original of this repair is not.

Do not restore from the backup by default: the nightly backup is older than the repaired world, so a restore usually
loses more. Restore (see "Restoring Saved/ from the appdata backup") only if the start fails, the world is visibly wrong
after a rejoin, or the `state.bin`, `could not be kept` or `Failed to rewrite Saved/ after the cut` lines repeat on every
start.

The `*.bad` files in `Saved/` and `Saved/maps/` are evidence. The loader ignores them, and while one exists a later
repair of the same file does not keep its own copy. With the container stopped, move them out of `Saved/` (for example
into a dated folder next to it) and keep them for a bug report.

## A start that stops at History

These lines stop the start with exit code 1, and Docker restarts the server in a loop until you act.

- `History: Saved/ is unfinished and cannot be completed: {reason}. The server does not start.` The marker
  `Saved/joinpoint.incomplete` names a generation that is missing or damaged. Two ways on: write `restore.request` for a
  generation that `ls history/` shows, or delete `Saved/joinpoint.incomplete` to load `Saved/` as it is, which may hold
  files of mixed age.
- `History: Saved/ holds the world of generation {id}, and Saved/joinpoint.incomplete could not be deleted ({error}).
  The server does not start, because it does not load Saved/ while that file exists. Fix the error or delete the file,
  then start again.` Every file of the generation was written and only the marker's deletion failed, so `Saved/`
  is whole. When the start was applying a rollback, the lines before this one announce it and name its restore point;
  the next start deletes the marker and does not announce the rollback again.
- `History: the rollback to generation {id} that Saved/joinpoint.incomplete names is not finished, because
  restore.request could not be deleted ({error}). The server does not start. Fix the error, or delete restore.request,
  then start again to finish the rollback.` The rollback has begun: the marker names it, and the server deletes
  the request before it writes `Saved/`, so `Saved/` has not changed yet. Either way on finishes the rollback once at
  the next start and names its restore point. To undo the rollback afterwards, roll back to that restore point once the
  server runs.
- `History: Saved/ has no world and history/ holds {n} generations. The server does not start.` `Saved/` lost its
  world while generations exist, and the server does not seed from `save.zip` over them. Two ways on: a request or
  `MP_RESTORE` for a generation, or move `history/` away to start a new world.
- `Rollback: refused the request for "{id}": {reason}. Saved/ is unchanged. The request could not be renamed to
  restore.request.bad ({error}) or deleted ({error}), so the server does not start. Delete restore.request to start
  without the rollback, or fix the error and start again to apply or refuse it.` A refused request that can be neither
  renamed nor deleted would fire at a later start, so the start stops. Do as the line says. When the same start first
  finished a join point or a rollback (it logged `History: Saved/ was being rewritten when the server stopped. Finished
  it from generation {id}.` or `Rollback: applied generation {id}. ...` earlier), the second sentence reads `Saved/ is
  unchanged since this start finished it from generation {id}.`
- `Rollback: could not write history/state.toml: {error}. Fix the error or remove MP_RESTORE, then start again.` The
  server could not record an `MP_RESTORE` value that loses to a `restore.request` or to a rollback under way, or a value
  whose own rollback is under way. It records the value before it does anything else, so this start changed nothing.
  Free the disk or fix the permissions, then start again; the next start decides the value the same way and finishes
  a rollback that is under way.
- `Rollback: could not write restore.request for MP_RESTORE={v}: {error}. Fix the error and start again, or remove
  MP_RESTORE to start without the rollback.` The server could not write the request for a new value. Nothing was
  written or recorded.
- `Rollback: could not write {file}: {error}. Saved/ is unchanged, and generation {copy} (prerestore, tick {t}) holds a
  copy of it. Fix the error, then start again to apply the rollback to generation {id}, or delete restore.request and
  remove MP_RESTORE to start without it.` The start was about to apply a rollback and could not write
  `history/state.toml` (the record of an `MP_RESTORE` value) or `Saved/joinpoint.incomplete` (the marker that begins
  the rollback). Nothing has been rolled back, and the request waits on disk. `{id}` is the generation as the request
  names it, the number or the full id; for a request that names no generation the sentence reads `start again to
  apply or refuse restore.request`. The part about generation `{copy}` is there when the start kept a restore point,
  and `and remove MP_RESTORE` when the variable is set. After the fix, the next start applies the rollback once and
  names that restore point in `Rollback: kept the replaced state as generation {copy}`. When a join point that a
  stopped start left unfinished is still on disk, the second sentence reads `Saved/ is unchanged, and
  Saved/joinpoint.incomplete still marks it unfinished.` Both ways on work then too: the next start first finishes the
  join point (`History: Saved/ was being rewritten when the server stopped. Finished it from generation {id}.`). When
  this start finished that join point, or a rollback, before it stopped (that line, or `Rollback: applied generation
  {id}. ...`, comes earlier in its log), the second sentence reads `Saved/ is unchanged since this start finished it
  from generation {id}.` `Saved/` then holds the world of that generation, and the ways on are the same.
- `Rollback: MP_RESTORE={v} is set and history/state.toml {is a directory | cannot be read ({error}) | does not parse |
  holds no envRestoreHandled value | holds an envRestoreDecided entry that is not a list of values}. The start cannot
  tell whether the value was already handled, so the server does not start. Remove MP_RESTORE to start without
  applying it, or delete history/state.toml to have the next start handle the value as new.` Deleting the file
  also forgets every value handled before, so a value that is set again after that counts as new. When a
  `restore.request` is on disk the line adds `A restore.request exists, and the next start applies or refuses it either
  way.` That request has not been applied yet; to drop that rollback too, delete `restore.request` as well. When
  `Rollback: applied generation {id}` comes just before this line, the start finished a rollback that a stopped start
  had begun: `Saved/` already holds that generation and its request is gone. The `Rollback: kept the replaced state as
  generation {copy}` line before it names the restore point that undoes it (`rollback <n> confirm` with that
  generation's number, once the server runs); without that line the rollback kept no copy, because `Saved/` already
  equalled a stored generation, was unfinished or had no `world.dat`. When the line says that the restore point is
  unknown (a rollback that a server from before this change began) or that the generation it names is no longer in
  `history/`, `saves` lists the restore points (`P`). A `history/state.toml`
  that uid 99 cannot open, or a directory there that uid 99 cannot write in, does not reach this line: the data
  directory check stops the start first, with or without the variable, and its line names the path.

A `restore.request` or a `history/state.toml` that uid 99 cannot open stops every start at the data directory check
(`Data directory check failed: cannot read {path} ({error}). ...`), before history runs. Make the file readable to uid
99 (`chown 99:100`) or delete it. A directory at `history/state.toml` that uid 99 cannot write in stops it there too
(`Data directory check failed: cannot write in {path} ({error}). ...`). Docker makes such a directory, owned by root,
when a volume mapping names a host path that does not exist. Remove the mapping, then the directory.

## A refused mod list

After a start, the first player to join supplies the server's mod list (see "Before opening the tunnel"). The server
reads it with a limit of 1 MiB for the compressed list and 16 MiB once inflated. A list of several hundred mods is far
below both. A list over a limit, or one that cannot be read, is refused with this line in the log:

- `Refused the init data of {connection}: the mod list was not accepted ({reason}). Limits: the compressed list 1 MiB, inflated 16 MiB. The server keeps running and asks the next joiner for its init data.`

The player sees a disconnect that says the server could not accept the mod list. The server stays up, holds no mod list
and asks the next player who joins for it, so a corrected list or another player can supply it. `/mods` answers
`Mod data is not available yet.` until a list is accepted.

## Running the server day to day

### Giving the server a command

```bash
docker exec rimworld-mp mpctl <command>
```

`mpctl` hands the words to the server's control channel and prints the reply. Reply lines go to stdout without the
server's `| ` prefix. An error goes to stderr as `<code> <text>`. The exit code gives the outcome: 0 when the command ran
and did not refuse, 1 when the server answered with an error, 2 when the server cannot be reached and 64 for a usage
mistake. Upstream's commands report their own refusals as text lines, so read the lines even when the exit code is 0.

The socket is `/tmp/rimworld-mp/ctl.sock` inside the container. Never run the server as root: the socket directory is
protected by its owner and mode 700, and root ignores both. The container
runs as uid 99. A shell in the container is the admin credential: whoever can open the socket gives orders at the level
of the console. Admin commands from the game's chat are covered by "Accounts and admins" and "Reloading settings", which
also say how `reload` and SIGHUP work.

The control channel does not run on Windows. A server started on Windows logs that the channel does not run there and
goes on without it. The server also refuses a socket directory or a socket path that is a symbolic link, and logs
`Control channel not started:` with the cause.

`status` prints four lines to everyone: the server, the world, the ticks and the players. `status full` adds the host
block for an admin and the console:

```
Build 0.1.3+abc1234, protocol 5712. Up 2 h 14 min.
Last join point: 12 min ago.
Pin: pinned by Dylan on 2026-11-18 12:00 UTC.
Planned list: none.
Accounts without a password: 2.
History: 14 generations, 812 of 2048 MiB, newest 2026-11-20 11:00 UTC.
Desync incidents: 3.
Webhook: discord.com, last ok 40 s ago.
Free space: 51234 MiB.
```

When a setup needs a look, an `Attention:` block follows with one line for each of three checks: pin `Off` with accounts
on (see "After a mod update"), two autosaves at once (see "The server's autosave") and a server password that is still
set while every listed player has a password (see "The server password's life"). `status --json` prints the same values
as one JSON line, with `null` for a value the server does not know. `null` also stands for a webhook that is off
(`webhook`), no planned list (`planned`), accounts that are off (`accountsWithoutPassword`) and a history with no
generation yet (`history`). A player who is not an admin gets the four lines
from `status` and a refusal from `status full` and `status --json`. No line or JSON field holds a password, a verifier,
the server secret or the webhook url; the webhook shows its host only.

### Status file and health

The server writes `/mnt/user/appdata/rimworld-mp/status.json` with mode 644. The data directory is mode 700, so a reader
on the host needs root or uid 99. The file says whether the server is running, the tick, the players and the last
events. A file older than three times its `nextUpdateSeconds` plus 5 seconds means that the server thread or the writer
stopped. Until the first join point of the run, the time of the last join point (`world.joinPoint.lastUtc`) is the time
of the world the server loaded. That is the creation time of the base generation in `history/` when a join point or a
restore point made it, so a start that rewrote `Saved/` for a rollback does not show a fresh join point. When the start
adopted `Saved/` (the first start with history, or `Saved/` restored from the backup), it is the modification time of
`Saved/world.dat`, and `null` (unknown) when that file is newer than the adopted generation, which a rollback to that
generation makes. Without history it is the modification time of `Saved/world.dat`.

The image has a Docker health check that sends `@ping` to the control channel:

```bash
docker inspect -f '{{.State.Health.Status}}' rimworld-mp
```

`unhealthy` with a running server means that the control channel is not listening. Look in `docker logs rimworld-mp` for
the line `Control channel not started:`, which names the cause.

#### The pre-login status answer

A stranger who reaches the port can ask a standalone server for a short answer before logging in: LiteNetLib unconnected messages,
no connection and no login. The request is 48 bytes and the answer at most 40 (37 on the wire), always smaller than the request, so
the server cannot be used to flood a forged address. The answer holds the state (`up`, or `starting`; a server in bootstrap mode
or with no world yet reads as starting), the build and protocol, and at the level `counts` the number of players. It never holds a
name of a player, a colony, a server or a game, the mod list, the date or size of the world, an admin flag or the login mode.
`[social] statusReveal` sets what it tells: `"counts"` (the default), `"state"` (no count) or `"off"` (no answer at all). The server
answers a request of the exact form only, at most three at once and then one per 2 seconds for each address, and at most 80 at
once and then 40 a second over all addresses; anything else is dropped without an answer or a log line of its own. Once a minute the
log says how many requests were dropped, as a number and never with an address. A hosted game, the arbiter and a stopping server
never answer. A 0.1.1 server drops the request, so a client reads silence as "No answer". Behind a UDP tunnel the friends may all
arrive from the tunnel's address and share its limit of three at once and one per 2 seconds; the game asks at most every 30
seconds, which is enough for a handful of players.

### Notifications

Put a Discord webhook URL in `settings.toml`:

```toml
[webhook]
url = "https://discord.com/api/webhooks/ID/TOKEN"
format = "discord"
```

`format` is `json` (the default) or `discord`. Without `events` the server sends `server.*`, `player.joined`,
`player.left`, `joinpoint.failed`, `desync.*`, `shutdown.*`, `rollback.requested`, `rollback.applied`, `rollback.refused`, `note.posted` (a note a player left, see
"Notes and mail"), `commandlog.failed`, `commandlog.recovered`, `joinpoint.stuck`, `world.size`, `mods.planned`
(a new verified planned mod list is ready, see `docs/hosting.md`, "Mods"), `knock.sent` and `plan.*` (a friend knocked, a play
date was made, cancelled or is about to start; see "Social and Discord"). To add a kind, put it in `eventsAdd`, for
example `eventsAdd = ["map.*"]`. To drop a default entry, put it in `eventsRemove`, for example
`eventsRemove = ["player.left"]`; the entry must match a whole entry of the list (`server.*` is one entry, and
`eventsRemove = ["server.started"]` changes nothing). The list is built from `events` when the file has it, else from
the defaults, then `eventsAdd`, then `eventsRemove`, so an entry in both is removed. `events` still replaces the
defaults, and an empty `events` list with no `eventsAdd` sends nothing. A `settings.toml` that has its own `events` list
gets the newest default kinds only when you write them in; one without it gets them by itself. `mpctl webhook status`
prints the resulting list on its second line. Apply a change with `docker exec rimworld-mp mpctl reload` (see
"Reloading settings") or a restart.

`server.*` covers `server.started` and `server.ready`. `server.started` names the build and, while friends would be
refused, adds `Friends can join after an admin's first join.` `server.ready` is raised once per run, the first
second friends can join: at the start when a pin is loaded (or the pin is off and no admin account exists), else at
the first admin join that supplies the mod list. After a build change that is the admin's join reaching the world
request. A `settings.toml` whose `events` lacks `server.*` gets it only by adding `server.ready`.

Four kinds report what only the server process knows:

- `commandlog.failed` says that the periodic or stop save of the command log failed. It is raised once. While the
  failure lasts, the server logs the error again and raises nothing more. Read `docker logs` for the cause (a full disk
  or a file that uid 99 cannot write). `commandlog.recovered` follows at the first save that works. Until it comes,
  everything played since the last good save is at risk.
- `joinpoint.stuck` says that a join point has run longer than its issuer needs to upload the world, and the world has
  not come. The wait is 120 seconds, or the time that the last world needs at 0.5 Mbit/s (62,500 bytes a second) when
  that is longer: 269 seconds for 16 MiB, and at most half of `joinPointTimeoutSeconds` (450 seconds with the default).
  The event's `seconds` data holds the wait that applied. A player on an uplink slower than 0.5 Mbit/s with a large
  world can still raise it for an upload that is only slow, so look at who started the join point before acting. It is
  raised once for that join point and comes before the abort at `joinPointTimeoutSeconds`, which is 15 minutes unless
  you changed it.
- `world.size` says that the world of a join point (the save, the session data and every map) passed 50, 75 or 90 % of
  the 32 MiB that one packet can carry. It is raised once for each step, and only the highest step when a world
  grows over two at once. A server that starts on a world that already stands at a step counts that step as raised, so
  the nightly stop and start does not post the same size every morning: only a step crossed while the server runs
  raises the event. A world past 100 % cannot be sent to a joining player, so act at 75 %: see the sizes in the
  timing line ("Timing lines") and open an issue in the repository before the next session.

The lag and colony rules add seven event kinds: `faction.offline` (a colony's maps became held), `faction.online` (a
member of a held colony is playing again), `map.claimed` (a map was claimed or assigned), `map.disputed` (two colonies
claim one map), `lag.waiting` (the clock waits for a slow player), `lag.skipped` (the server stopped waiting for a
player) and `lag.caught_up` (the server waits for that player again). None of them is in the default list. A dispute is
posted only if the list holds `map.*`, `map.disputed` or `*`. Add `map.*`, `faction.*` and `lag.*` with
`eventsAdd = ["map.*", "faction.*", "lag.*"]`.

`mpctl webhook test` queues one test message (once per 30 seconds), and `mpctl webhook status` shows the host, the queue
and the last result. The URL is a secret. The log, `status.json` and the replies show its host only. The URL must use
`https`, except for a server on the home network (an address in 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16 or loopback).
While the server runs, a message the full queue pushes out counts as dropped in the sender's counters, which
`status.json` and `mpctl webhook status` show. At a stop the sender gets a short budget. Messages still queued when the
budget runs out, and a message put back after the stop began, are dropped too, and nothing shows them: the last
`status.json` is written before the sender stops, and `mpctl` cannot reach a stopped server. Only the channel shows
them, as messages that never arrived; `server.stopping` is sent first.

#### Going back to 0.1.1

The 0.1.1 image does not know `eventsAdd` and `eventsRemove` and refuses a `settings.toml` that has them. Delete both
lines before going back.

#### What the clients read from a notification

The chat window of every client has two tabs. The Chat tab lists the lines that start with a player's name and `: `. The Server
tab lists every other line, in order: the lines with the `[Server] ` prefix, `[Back] `, `[Note, ` and `[Mail, `, the lag
and heal lines, the social prefixes and anything without a known prefix. The Server tab keeps its own 200 lines, so a
flood of server lines never pushes player chat out. The Server tab label counts the unread lines and the chat button
shows a `!` for them. A new prefix is one more constant in `ChatPrefixes`, and the contract tests fail when a server text
no longer matches its prefix list.

#### New social events

`knock.sent` and the family `plan.*` (`plan.created`, `plan.reminder`, `plan.cancelled`) are in the default list: they fire only
when a friend uses `/knock` or `/plan`. These are not in the default list and you add them with `eventsAdd`:
`distress.called` (a colony is under attack; data `colony` and `kind`), `chronicle.weekly` (the weekly chronicle, without the
`[Chronicle]` prefix) and `board.posted` (a line was posted on the board). The text of `knock.sent`, `plan.*` and `board.posted`
holds the cleaned text a player wrote, as `note.posted` does. A Discord ping is made from an account key that the event
carries, never from an id in its text or data: only the Discord format of the webhook turns it into `<@id>`, with
`allowed_mentions` set so that nobody else is pinged, and the JSON format never holds an id.

#### New owner-safety events

These kinds are inside the default patterns (`desync.*`, and the rollback kinds `rollback.requested`, `rollback.applied` and
`rollback.refused`) except `rollback.kept` and `world.audit`, which you add with `eventsAdd`:

- `rollback.kept`: a generation was named (`generation`, `label`, `tick`, `why` = `heal`, `pin` or `upgrade`). It is not in the
  default list, because an automatic heal keeps a generation before every reload and would ping Discord each time. Add it with
  `eventsAdd = ["rollback.kept"]` if you want the line.
- `desync.storm`: the heal-storm breaker tripped (`reason`, `reloads`, `windowMinutes`, `pauseMinutes`, `reference`).
- `rollback.requested` and `rollback.applied` carry `lostTicks` now.
- `world.audit`: an audit that the 75 or 90 percent step started has finished (`percent`, `top1`, `top2`, `top3`, `bytes`).
  Add it with `eventsAdd = ["world.audit"]`.

### Planned stops

`mpctl shutdown` counts down to a stop with notices to the players. `shutdown <time> [reason]` stops the server by
itself and Docker starts it again through `--restart unless-stopped`. `shutdown warn <time> [reason]` only announces the
stop and leaves it to something else. `shutdown cancel` and `shutdown status` do what they say. The five planned stops:

| Wanted | Command | What ends the process |
| --- | --- | --- |
| Nightly backup at 05:00 | A scheduled script at 04:50: `docker exec rimworld-mp mpctl shutdown warn 10m nightly backup` | The backup's own stop |
| Restart for a settings change | `docker exec rimworld-mp mpctl shutdown 5m settings change` | The server exits; Docker starts it again |
| Image update | `mpctl shutdown warn 5m update`, then at zero `docker stop`, save the log, `docker rm`, `docker run` (see "Updating to a new main") | `docker stop` |
| Stop now, with a fresh join point | `mpctl shutdown 0` | The server exits after the join point |
| Notice before a rollback | `mpctl shutdown warn 5m rollback`, then at zero `rollback <id> confirm` (see "Rolling back the world") | The rollback's own stop |

For the nightly backup, make an Unraid User Scripts entry that runs at 04:50 with the command from the table. The
backup's stop at 05:00 then cuts nobody without notice.

The countdown forces a join point 30 seconds before zero when a player is playing. Every player sees that as a short
reload stall (every client saves and reloads at a join point). Set `joinPointLeadSeconds = 0` in
`[shutdown]` to turn the forced join point off. A `shutdown` without `warn` brings the container back through the
restart policy, so use `warn` whenever the stop must last.

A stop that ends in `docker rm` saves the log after `docker stop` and before `docker rm`, because `docker rm` deletes
the log and the saved copy then holds the stop's own lines (see "Updating to a new main").

After the log line `Shutdown: not stopping, the last join point could not be written.` the countdown cancels itself and
the server keeps running. Use `mpctl stop` or `docker stop` then: both retry the join point write and save the command
log when the retry succeeds. When it fails, the stop logs `Did not save the command log (stop)` and leaves the log
unsaved (see "What a stop loses").

#### What the clients read from a planned stop

Every client reads the shutdown lines of `mpctl shutdown` from the chat and shows a bar under the top row with a
countdown: `Server restarts in 4 minutes. Save and stay, or leave safely.` The texts it reads are the server's
own: `The server goes down in 5 minutes.` (with ` Reason: ...` when you gave one), `The shutdown was cancelled`
(both forms), `The server is going down now.`, `The server is about to be stopped from outside.` and `The
announced stop did not happen.` Each new line corrects the countdown. The bar clears on a cancel, on a disconnect,
and 120 seconds after a countdown whose end passed with no later line. The warn mode shows its last line for the
900 seconds the server waits. Do not reword these texts: a test runs the real countdown and feeds each line it
announces to the client's reader, so a reworded text fails the build. A click on the bar opens the Server tab.

This stream adds no settings key and no wire change, so a 0.1.1 server and a 0.1.2 server need no change when you
go back.

### Autostart after a reboot

Unraid starts only the containers marked Autostart when Docker starts. Docker's restart policy does not bring the
server back after an array stop or a reboot, because Unraid stops every container with `docker stop` first and Docker
does not restart a container that was stopped that way. In the Unraid Docker tab turn Autostart on for `rimworld-mp`.

### The server's autosave

Two autosaves exist, and one of them runs at a time:

- **The clients' own autosave** (`autosaveInterval` above 0, today's setting). Each client counts its own interval
  (with `autosaveUnit = "Days"` one in-game day of the fastest colony), writes a local file `Autosave-<n>.zip` in its
  game's `MpReplays` folder and asks the server for a join point. Every PC stops twice: once for its local save, then
  for the join point.
- **The server's autosave** (`[history] autosaveMinutes` above 0, with `autosaveInterval = 0`). Every
  `autosaveMinutes` of the shared clock the server starts a join point itself. Every PC stops once, at the same
  moment. No PC writes a local autosave file; the backups are the server's generations under `history/` (see "Rolling
  back the world").

The server counts the shared clock from the last completed join point of any cause (an autosave, a save from the menu,
a quit save, a world-map view, a command, a desync or a planned stop), and after a start from the tick it loaded until
the first one. The clock stands while nobody plays, so no autosave comes then. No autosave starts while a colony is
leaving (the leave hold, see the quit save above), so it cannot store that colony unpaused. The server picks the player
who makes the join point the same way as for a save from the menu. While every player is still catching up, it tries
again each second. The autosave starts no request window. A save from the menu right after it waits only for the 30
seconds that follow any written join point, and `saveRequestMinSeconds` still counts from the last accepted request. The
timing line of the join point names the cause `autosave` (see "Timing lines"). A player who joins mid-session replays up
to `autosaveMinutes` of shared clock.

`autosaveMinutes` takes 0 to 120 (default 0, off) and is live: a reload applies it. `autosaveInterval` needs a restart,
because each client receives it at its join. Switch to the server's autosave in a restart, with both keys in one edit:

1. In `settings.toml` set `autosaveInterval = 0` and, under `[history]`, `autosaveMinutes = 10`.
2. Restart: `docker exec rimworld-mp mpctl shutdown 5m settings change` (see "Planned stops"). Every client
   reconnects and receives the new interval.

Never set `autosaveInterval = 0` alone: then only quit saves, saves from the menu and world-map views make join
points. To go back, set `autosaveMinutes = 0` and `autosaveInterval = 1.0` and restart the same way.

While both are above 0, two cadences run at once. A start then logs `Warning: Two autosaves are on: [history]
autosaveMinutes = 10 makes the server's autosave, and autosaveInterval = 1.0 keeps every client's own autosave. Set
autosaveInterval = 0 in settings.toml and restart the server.` (with the values of the file). A reload that applies an
`autosaveMinutes` above 0 while the running `autosaveInterval` (the value of the last start) is above 0 logs the same
text after `Reload: ` and sends it to whoever ran the reload.

### The mod for your friends

Players get the mod from the fork's Steam Workshop item,
https://steamcommunity.com/sharedfiles/filedetails/?id=3845506957, and `docs/joining.md` is their guide. The server
logs `Build <version>, protocol <n>. Clients with sameBuildOnly join with this build only.` at each start, so the line
names the build your players need. A client with `sameBuildOnly` on (the default) refuses a server that runs another build,
and a friend turns it off to join an upstream server. The build hint in `[onboarding]` holds no secret and no private
address, because every player who is refused sees it.

For a friend without Steam, `tools/package-mod.sh` packages a Release build of the client as a zip with a checksum
file. Build the client for it with `MP_GIT_HASH` set and `-p:ContinuousIntegrationBuild=true`, as "Releasing on the
Workshop" says. A build without that flag can keep the checkout's path in the pdbs, and `tools/workshop-release.sh`
then refuses the package. The zip must hold `Assemblies/MultiplayerLoader.dll`. The script refuses a Debug build,
refuses assemblies that were not built with the commit's hash and works from any directory inside the repository. To a friend you send the
invite line, or the address, the name and the server password. The friend
sets a personal password at the first login with `Set up my login`, as `docs/joining.md` says.

**The invite line.** Set `publicAddress` under `[onboarding]` in `settings.toml` to the address your friends use (a
host name or an IP, with a port when it is not the one in `directAddress`) and send SIGHUP. Any player then presses
`Copy invite` in the chat window, or types `/invite`, and gets one line such as `rwmp1:...`. A friend opens `Direct`,
presses `Paste invite`, reads the address the game shows and presses `Join`. The line holds the address, the port, the
server's build and the fork's Workshop item, so a game on an older build is offered `Update now` before it joins. An
invite with an IPv6 address is offered `Update now` like any other, and the pending join file that carries the join
across the restart holds the address in square brackets. Going back to 0.1.2 afterwards does not find the saved login
of an IPv6 server, because 0.1.3 saves it under the bracketed text. The line holds no password and no code and grants
nothing: it only saves typing. The server never works out its own public address; with `publicAddress` empty,
`/invite` says so. The key holds no secret. The value is a host name, an IPv4 address or an IPv6 address in square
brackets, with an optional port; a name whose last part is a number is refused.

Going back to 0.1.1: a 0.1.1 server reads the `[onboarding]` table and does not know `publicAddress`, so it refuses a
`settings.toml` that has the key. Delete the line before going back.

### Releasing on the Workshop

The fork's Workshop item is https://steamcommunity.com/sharedfiles/filedetails/?id=3845506957, with the package id
`LordRevan.Multiplayer`. Players subscribe once and Steam keeps the mod current. Only the item's maintainer uploads to
it. `tools/workshop-release.sh --dry-run` shows what a release checks: build the client in Release with `MP_GIT_HASH`
set and `-p:ContinuousIntegrationBuild=true`, package it with `tools/package-mod.sh`, then run the dry run on the
package. It checks the package (layout, build string, no harness file, no local path or private address, a gitleaks
scan) and prints the steamcmd command without uploading anything.

The server image of the same build moves first and the Workshop upload follows within minutes, so the server and the
players' Steam copies do not stay apart.
After a server update with `[mods] pin = "On"`, an admin joins first, so the server pins the mod list on the new build
(see "Updating to a new main"). Until then every other player is refused with `The server runs a new build of the mod
and waits for an admin to join once. Try again in a few minutes.`

A game on another protocol number is refused at the join. `buildHint` under `[onboarding]` in `settings.toml` adds
text to that refusal, after the server's build, at most 120 characters of printable ASCII. A Workshop game that is
behind the server gets the `Update now` text instead, which leaves the hint out, so the hint reaches zip installs,
upstream clients and games newer than the server. A game on the same protocol with another build is not refused by the
server and never sees the hint. For example:

```toml
[onboarding]
buildHint = "Get the mod: https://steamcommunity.com/sharedfiles/filedetails/?id=3845506957"
```

### Notes and mail

Three chat commands let the friends leave each other text while they play at different times. They exist on a standalone
server only; a game that a player hosts has none. The server stores the text and sends it as chat lines, so nothing
about them enters the game's saved state, and a friend needs no setting.

| Command | What it does |
| --- | --- |
| `/note <text>` | Leaves a note for every other account. A player who is online reads it at once. Every other account reads it once, at its next join. |
| `/notes` | Shows the newest 10 notes, oldest first, each with its number. |
| `/notes remove <n>` | Removes note n. The note's author, an admin and the console may. |
| `/notes clear` | Removes every note. Admins and the console. |
| `/notes off`, `/notes on` | Admins and the console. While the notes are off, every command except `/notes on` says so, nothing is delivered or recorded, and the file stays as it is. The switch is kept in `mailbox.toml` and survives a restart. It is no `settings.toml` key, so an older build still starts with the same settings file. |
| `/seen` | Lists each account with its last visit, online accounts first, at most 20 rows. Everyone may use it. See "Welcome back and /seen". |
| `/mail <name> <text>` | Leaves mail for one account. A player who is online reads it at once; any other account at its next join. |
| `/mail` | Shows up to 10 of your mails, the unread ones first and oldest first, then the read ones newest first, and marks them read. |

A friend's chat line holds 128 characters, so a note holds about 120. The console may use `/note` and `/mail <name>
<text>` too and posts as `Server`. Within a second after the world has loaded at a join (after the `[join]` lines),
the server sends in this order: the notes since the last visit (the newest
5, then a count of the others), the unread mail (the oldest 5, then a count of the others) and, at an account's first
join ever, a line that names the commands. A new account reads the newest 3 notes. The lines that carry a friend's text
are drawn without rich text, so a note cannot show a colour or a size, and each starts with a prefix the server wrote.
A friend's own notes are never delivered back to them.

Mail goes to an account the server knows. With accounts on, that is a listed account that is not banned, even before it
has joined. With accounts off, it is a name this server has served before or one that is playing now. Mail to yourself
is allowed.

Limits, all kept by the server:

| Thing | Limit |
| --- | --- |
| Text | cleaned of control and direction characters, cut at 200 characters |
| Posts | 6 notes and mails together in a sliding 10 minutes per account; the console is exempt |
| Notes | 50 in all, 10 per author (an author's 11th note removes that author's oldest and the reply says so), kept 30 days |
| Mail | 30 unread per recipient (more is refused), 200 in all (the oldest read mail goes first), unread kept 30 days, read kept 7 days |
| Accounts with a read mark | 256 (the one seen longest ago goes first) |
| File | `mailbox.toml` stays under 256 KiB; a write that would pass it removes the oldest first |

`mailbox.toml` sits in the data directory next to `settings.toml`, outside `Saved/`, with mode 600. A rollback does not
restore it and a world reset does not remove it. The server writes it within 5 seconds of a post, within 10 seconds of a
read mark and once more at a stop. If a write fails, the change stays in memory and the log says so once. A file the
server cannot parse, or cannot read at the start, is kept as `mailbox.toml.bad` and the server starts with no notes. A
file that the server's user may not read stops the start, see "If the data directory check fails". After
a world reset, type `/notes clear` or stop the server and delete `mailbox.toml` to start the friends' notes afresh.

Privacy: the server owner can read stored mail, in the file and in the appdata backup. No command shows another
account's mail. With accounts off, anyone with the server password can join under any name and read that name's mail.

Discord: a note raises the event `note.posted`, which is in the default list, so the group's channel gets "Alice left a
note: <text>". A `settings.toml` with its own `events` list needs `"note.posted"` (or `"note.*"`) added, and the reply
to `/note` says whether the note is also posted. Mail raises `mail.sent` with the two names and no text; it is not in
the default list. Mail text never enters an event, the log or `status.json`.

A new build with the notes module needs the matching client zip like any server change, because `sameBuildOnly`
compares build strings.

#### Social commands and limits

| Command | Who | What it does and its limits |
| --- | --- | --- |
| `/knock <name> [text]` | everyone | Asks a friend to play (text at most 100 characters). Online friend: a chat line. Offline friend with an approved link and `knock.sent` going to a Discord webhook: a ping. Otherwise mail (the mail limits apply). Limits, all per account and not per address, so friends behind one tunnel do not share them: one per friend in 30 minutes, six an hour per player, four an hour to one friend from everyone. |
| `/discord <id>` | everyone | Asks to link a Discord user id (17 to 20 digits). Waits for you. An id linked or pending on another account is refused like a wrong id. At most 64 requests wait. |
| `discord approve <account>`, `discord refuse <account>`, `discord list` | the console and `mpctl` only | Approve, remove or list the links. A player or an admin who types these words gets the reply for a wrong id. |
| `/plan`, `/plan <when> [note]`, `/plan cancel [n]`, `/in [n]`, `/out [n]` | everyone | Play dates, always UTC. Limits are per account, not per address. Five open in all, two per account, three made and three cancelled an hour per account, up to 14 days ahead, note at most 60 characters, 64 answers each. A play date goes six hours after its start. |
| `/need <text>`, `/spare <text>`, `/board`, `/board remove <n>`, `/board done <n>` | everyone | The board. Text at most 60 characters, three open lines per account, 40 on the board, 14 days (a filled line one day), six posts in 10 minutes shared with `/note` and `/mail`. |
| `/distress` | everyone | Asks the friends for help. One announced call per colony in 5 minutes, three per colony and eight in the world an hour. |
| `/chronicle` | everyone | The last weekly chronicle and the week so far. |

None of these raises `command.run`, also not for an admin. Every player text goes through one cleaner (control and zero-width
characters out, spaces collapsed, angle brackets and the colour tags of RimWorld defanged) before it is stored or relayed, and
again where it is shown.

### Welcome back and /seen

A player who comes back after at least 10 minutes away reads up to three chat lines after the notes and the mail:

```
[Back] Last visit 2 days ago.
[Back] Played since: Ben, Cid and 2 more.
[Back] Since then: the server moved to build 0.1.3+abc1234; the world was rolled back once; the mod list changed.
```

The first line comes only when one of the others does. The names line lists up to four other accounts in the order
of their first join, without the reader's own name; the third line has only the parts that happened. A new account
reads none of them, and `/notes off` stops them.

The server keeps these facts in `journal.toml` in the data directory, outside `Saved/`, so a rollback does not rewind
it. It records a join (the name), a start (the build), a rollback that the server applied at a start and a mod pin. It does not record how long
a session lasted. A rollback is recorded when the server applies it at the next start, whether it was asked for with the
`rollback` command or with `MP_RESTORE`; a refused or failed rollback is not recorded. The journal holds at most 200 entries and 30 days, the file stays under 64 KiB, and it is written with mode 600
like `mailbox.toml`. It keeps recording while the notes are off. A file that does not parse is kept as
`journal.toml.bad` and the journal starts empty. A data folder of 0.1.1 has no journal and starts as before. The 0.1.1
image never opens the file.

`/seen` lists every account as `- Ben: 3 days ago (2026-11-15 12:00 UTC)`, or `- Ben: online now`, online accounts
first and then the newest visit first. It shows 20 rows and says how many more are not shown. A "last visit" is the
time of the last leave. With the notes off, `/seen` says so. The list holds every account that has joined at least once, also an account that was banned later, and
it shows only names and last-visit times.

### Social and Discord

`[social]` in `settings.toml` has four keys, all in `deploy/settings.example.toml` with their defaults:

| Key | Default | Meaning |
| --- | --- | --- |
| `statusReveal` | `"counts"` | What a stranger at the port learns before logging in: `"counts"` (state, build and how many players are in), `"state"` (state and build) or `"off"` (no answer). See "The pre-login status answer". |
| `statusMessage` | `false` | With `true`, a `[webhook]` with `format = "discord"` and a url, the server posts one Discord message and edits it in place. |
| `chronicleDay` | `"sun"` | `mon` to `sun`: the day of the weekly chronicle. |
| `chronicleHourUtc` | `18` | 0 to 23, always UTC. |

A 0.1.1 server refuses a file that has a `[social]` table. Delete the table before going back. The new files are ignored by a
0.1.1 server and nothing breaks.

**The status message.** It reads `**name**: up since ..., Build ...`, who is online with the colony of each, and when it was
updated. The server edits it at most once a minute and only when the text changed, so a quiet server edits nothing. If someone
deletes the message, the server posts a new one, at most five new messages an hour (the result then reads `capped` in
`mpctl webhook status`). When you turn the message off, or the url goes to another webhook, the old message gets one last edit that
says it is no longer updated. At a stop it is edited once to `stopped at ...`. The url, the token and the message id are never in a
log line or in `status.json`; `mpctl webhook status` and `status.json` show the last result as `ok` or the kind of failure.

**Discord ids and the approval step.** A webhook cannot read Discord, so the server cannot check that a player owns the id they
typed. A player's `/discord <id>` therefore waits, and nothing pings the id until you approve it. Run
`docker exec rimworld-mp mpctl discord list` to see who asked (account, id and whether it is approved), then
`docker exec rimworld-mp mpctl discord approve <account>` for a friend you know, or `... discord refuse <account>` to remove a request or
a link. Approve an id only when you trust that the friend owns it. Notes for the owner:

- The output of `discord list` shows ids, and the output of `mpctl` commands can land in the Docker logs of the host that ran
  them. Run it where that is acceptable, and clear it from your terminal history if it matters.
- A request holds its id as pending until you refuse it, so one account can sit on an id (and keep another account from linking it)
  until you act. `discord list` shows the pending requests so you can clear them.
- A play date reminder pings at most the first ten friends who answered in and have an approved link.
- A `discord.toml` from before the approval step loads every link as pending.

The ids are kept in `discord.toml`, mode 600, outside `Saved/`, at most 256. They are never in an event, a log line, `status.json`,
the journal, chat, mail or the JSON webhook body. The one place an id leaves the server is the content of the Discord message of a
knock or a reminder (`<@id>`), which goes to Discord itself with `allowed_mentions` limited to those ids.

**The weekly chronicle.** At `chronicleDay` and `chronicleHourUtc` the server writes the week to the players online as `[Chronicle]`
lines and raises `chronicle.weekly`. A server that was down at that hour writes it once at its next start in the same week; a
server started on a new data directory writes none for the week that is running. The counters of a week sit in `social.toml` and
survive a restart. Its counts of threats and fallen colonists are what the players' games report, and joins and board lines can be
pushed by a player at the rate limit, so the chronicle is a friendly summary and not a record.

## Lag and colonies on their own clocks

This section covers three rules of a standalone server that keep one slow player or one absent colony from holding
everyone else. Each rule has its own setting. A new server started from `settings.example.toml` has the colony holds on:
`waitSeconds = 20`, `holdMaps = true` and `mapSpeed = "Owners"`. A `settings.toml` that does not name a key keeps the old
meaning of the key (the hold off, `mapSpeed = "Everyone"`, `waitSeconds = 0`), so a server that you upgrade plays as it
did. The rules live in the tables `[lag]` and `[offline]` of `settings.toml`. A wrong value or an unknown key stops the
start with exit code 1, and `reload` refuses it.

What the server refuses on every standalone server, with the rules off: a command that no honest client sends (a type
that only the server issues, a payload of the wrong length, a speed value out of range, a time vote reset from a player
who is not an admin), and more than 4 new map ids per account between two join points. A player who opens a fifth new
map before the next join point reads that the server takes no more new maps. An admin's `/joinpoint` frees the share at
once. When the world has async time, `/pause` is for admins, the console and the control channel.

### Async time in the world

The colony rules (`holdMaps` and `mapSpeed`) need a world that was created with async time, because without it all
colonies share one speed. The server cannot turn async time on for a stored world. Put `asyncTime = true` and
`multifaction = true` in `settings.toml` before the first upload: the server sends them to the game that creates the
world and refuses a world without them (see "The world rules come from settings.toml"). After the upload, check on the
server:

```bash
grep -c '<asyncTime>true</asyncTime>' Saved/info.xml
grep -c '<multifaction>true</multifaction>' Saved/info.xml
```

Both commands print 1. A world uploaded without async time keeps the colony rules inactive for good. The server logs
`Offline: holdMaps and mapSpeed are inactive:` with the reason at each start while `holdMaps` is on or `mapSpeed` is
`Owners`, and the claims that clients report do nothing. Only the wait rule below works on such a world. Put
`pauseOnJoin = false` in `settings.toml` for an async world, so that the world does not pause for each joiner.

### The wait rule

By default the clock waits for every player who is up to 90 ticks behind (`pauseBehindTicks`). `waitSeconds` limits how
long. With `waitSeconds = 20` the server stops waiting for a player who has held the clock for 20 seconds. That player
is skipped: the game goes on, everyone reads who is far behind, and the player's game catches up by itself and then
counts again. `maxSlowdownPercent` and `maxFrameTimePercent` bound how much a slow player can slow the clock. A new server
starts with `waitSeconds = 20` from the example file; a file that leaves the key out waits without limit, as before. The
rule works on any world.

A player who lags but stays inside the slowdown band never holds the clock, so the wait rule says nothing about them.
The server then writes a notice instead. When lag has kept the clock at 80 % of its normal rate or lower for 10 seconds
in a row, the server sends one chat line to every player and writes it to the log. It names the waited-for player with
the most ticks behind (or, when the frame time slows the clock more, the player with the longest frames) and gives the
clock's speed: "alice is 60 ticks behind. The game runs at 50% speed until they catch up." A player is named at most
once per 60 seconds. A player the clock does not wait for is never named. A second in which the clock stood still in
more steps than it advanced counts as held, and no notice appears for it: the hold has its own log line, which
appears only when `waitSeconds` is above 0, so a hold with `waitSeconds` 0 gets no chat line. A second with some held
steps among more advanced ones counts as slow, with the held steps at 0 % speed. No notice appears while the clock is
frozen. The log copy of the notice starts with `Lag:`. When the slowdown ends the server writes one log line and sends no
chat. The notice changes nothing about the clock: its rate, the holds, the skips and the command rules stay as they
are. `lag` shows the current clock speed, or that the clock stands still.

A limit of the catch-up: a command that a player gave, and that their game runs during a catch-up, is not treated as
theirs on that player's own client. Everyone's world state stays equal, because the issuer runs the same branch as every
other client. What the issuer loses are the effects that only the issuer sees. The windows for forming a caravan, a
ritual, loading a transporter and a growth moment do not open for them. A faction created that way does not move its
issuer into the new faction and sends no `ClientSetFactionPacket`. This shows when a slow player issues one of these
commands shortly before passing 300 ticks behind. For the four windows the player gives the command again after the
catch-up ends, and the window opens on the session that already exists. A player whose new faction did not take them in
joins it from the faction list and does not create another.

The console and the chat know three forms:

- `lag` prints the numbers in force, the clock's speed, then each playing player's ticks behind and frame time and
  whether the server waits for that player.
- `lag skip <player>` stops waiting for that player now. It needs an admin or the console.
- `lag wait <player>` waits for that player again. It needs an admin or the console.

### Colonies that stay paused while the players are away

The hold needs the faction memory, so it needs `multifaction = true` and `factions` set to `Owned` or `Remember` in
`[identity]`; accounts are not required (they only make the names safe, as "Turning ownership on" says). A new server has
`holdMaps = true` and `mapSpeed = "Owners"` from the example file. An older server sets both in `[offline]`, one `reload`
each: a file that leaves `holdMaps` out, or still has the 0.1.2 example's `holdMaps = false` and `mapSpeed = "Everyone"`,
keeps the hold off, and nothing changes until you set them. The server
logs one line at its start to say so only when the world was created with async time and the faction memory is on
(`factions` is `Owned` or `Remember`, `multifaction` is on). The host check has one line for it (`holds.hint`) that
it can only base on `settings.toml`: it suggests `holdMaps = true` when `factions` is `Owned` or `Remember`,
`multifaction` is on (a key or the `dropin` preset) and neither `holdMaps` nor a `preset` is written, and it words the
suggestion as "if your world uses async time and remembered colonies", because only the world knows that. A written
`holdMaps = false` is reported as SKIP too (colonies whose players are away keep running; set it to `true` to pause them),
although the server's own log line stays silent for any written value. It is never a failure. A colony's maps are paused when no member of the colony is in the game,
and they stay paused until a member plays again. With `mapSpeed = "Owners"` only a colony's own players change the speed of
its maps.

Admins follow the same rule for a speed key, with one exception. A key never runs a colony that is not the admin's:
the speed buttons, Space and a vote are refused on a held colony's map and, under `mapSpeed = "Owners"`, on the map of
any other colony, and the server tells the admin whose colony it is. An admin may still pause another colony with a
pause key (a speed command of 0; under `LowestWins` they use `/pause`). To run an absent colony on purpose, type
`/offline release <player or factionId>`, then press play. After the release an admin's keys run that colony until one
of its members plays and leaves again, or until a restart. While a member plays, the colony is theirs: only they run it.
`/pause` pauses every colony, held or not.

Two settings do not combine with the admin rule. With `timeControl = "HostOnly"` and `mapSpeed = "Owners"` nobody
runs another colony while an admin plays: the friend is refused because only admins change the speed, and the admin
is refused because the colony is not theirs. Use `mapSpeed = "Everyone"` with `HostOnly`, or `EveryoneControls` with
`Owners`. Under `timeControl = "LowestWins"` the speed keys send votes. The server refuses every vote of an admin on a
held colony's map and, under `mapSpeed = "Owners"`, on the map of another colony that they have not released, a Paused
vote and the withdrawal of a vote (Shift+Space) included. An admin there pauses another colony with `/pause`, which
pauses every colony. Under `LowestWins` an admin's vote on a released colony outlives the release: once one of its
members plays again, the server refuses the admin's withdrawal, and the vote stays in force until the admin leaves the
server or reloads the world.

The server's texts name a colony by its players ("ben's colony", "ben and cid's colony"), and a colony with no
members reads "colony 17 (no members)". A member who comes back to a colony that an admin released is told who released
it and how long ago.

The table of who owns which map is `Saved/mapowners.toml`. The server writes it. Assign each colony's home map once, from
the console or as an admin:

```text
offline assign <mapId> <player or factionId>
```

An assigned map cannot be disputed. A map that a member only claims can be: any member of any colony can claim a map by
its id, and a disputed map is never held, so a false claim makes that map follow the usual rules (everyone may change
its speed) until you run `offline assign`. The server announces each dispute with the claimer's name and logs it, and
it raises `map.disputed`. That event is not in the default webhook list. Add `map.*` to `eventsAdd` under `[webhook]` if
you want disputes posted (see "Notifications").

An assigned map is also closed to other colonies while its colony is held. The server refuses the orders and
designations of a player of another colony on it, logs `Command policy: dropped Sync from <name>: map <id> is assigned
to faction <id>, which is held.` at most once per player every 10 seconds, and tells the player `This map belongs to
<colony>, which is held while <players> <is or are> away. The server refuses orders on it until <players> <play or plays> again
or an admin releases it.` Admins and `offline release` lift it. A colony that plays keeps its maps open to everyone,
because visitors give orders on the map they visit, and a map that is only claimed stays open, because a claim is a
player's report. So assign each home map: it is what protects a colony while its players are away.

A player can also look at a colony map in the game and type `/offline claim`. If two colonies claim one map, the map is
disputed: it is not held, everyone can change its speed, and an admin settles it with `offline assign`. The other forms
are `offline` (the state of each colony), `offline unclaim <mapId>` and `offline release <player or factionId>`, which
lifts the hold on a colony that is away and lets admins run it with the keys. Caravans wait only while the colony is
held: with holds off, with a colony that has no map (it is never held), or while a player of the colony is in the game,
they keep moving, so bring them home before you leave a server that does not hold. With holds on, a held colony's
caravans and transport pods in flight wait with its maps: they do not move or eat, the people in them
do not get hungry or bleed, and what they carry does not rot, until a player of the colony plays again and starts a map, or an admin releases the colony
and runs it. Quests with a world timer (offers that expire, colonists lent to a faction), shuttles standing on a map and
the gravship are not held, and the age on a character card follows the calendar. Things that count days since
something happened (an ideoligion's "no human meat in 8 days" thought, a scheduled drug) keep counting and fire on
release. No new event is aimed at a held caravan, but an area effect on another colony's map, such as a toxic spewer,
still reaches a held caravan in its range.

If an admin removes the last member of a colony that owns maps (`faction remove`, or `player remove`, which takes the
player out of every colony), the colony has nobody to come back and stays held. `offline` shows it as
`faction <id>: no members | held | maps ...`. `offline release <factionId>` and `offline assign <mapId> <factionId>`
accept that id because the colony owns maps, although it has no member. Release it
with `offline release <factionId>`, or free its maps with `offline unclaim <mapId>` for each map, or give them to a
colony that plays with `offline assign <mapId> <player or factionId>`. A player name does not work for it, since the
colony has no member to name. The server does not keep a release across a restart, so a restart holds the colony
again. Unclaim or reassign its maps to end the hold for good.

At most `maxMapsPerFaction` maps (8 by default) belong to one colony. The server sends its pauses one per tick, and it
repeats each pause every `reassertSeconds` (300 by default; 0 turns that off).

Each pause is a log line `Offline: sent a pause for map <id> of faction <id> at tick <t> (<reason>).` The reason is
`start` (the colony was held when the server started), `hold` (its last member left), `leave` (its last player asked to
quit, and the server held the colony before it stored the world, see the quit save under "What a stop loses") or
`reassert` (the repeat every `reassertSeconds`, logged as detail only).

### Colony sitters

A colony sitter lets a friend run an absent player's colony for a limited time (`/sitter`). The hold lifts for the colony while
the sitter plays, and the owner gets a summary by mail. The key is `sitterMaxHours` in `[offline]`: 0 to 336, default 48, the longest
a sit may last. 0 turns sitters off. A 0.1.2 server refuses to start with the key in its settings, because it reads it as an
unknown key: see "Going back to 0.1.2" below. The key is read at the start and at every `reload`.

Sitters need three things: `sitterMaxHours` above 0, `[offline] holdMaps = true` and `factions = "Owned"` in `[identity]`, and a
world created with async time. A server that lacks one answers a `/sitter` command with the first missing rule (`Sitters need
holdMaps = true and factions = "Owned" on this server.`). A grant already given ends when one of them stops being true, and
lowering `sitterMaxHours` does not shorten a grant already given: only 0 ends them all.

| Command | Who | Effect |
|---|---|---|
| `/sitter <name> [hours]` | a member of the colony, or an admin with the colony's faction id as a last word | Gives the grant. Hours default to 24 and are cut to `sitterMaxHours` (the answer says so). One active grant per colony and per sitter |
| `/sitter end` | a member of the colony, or an admin with the faction id | Ends the grant. A sitter inside is moved out |
| `/sitter take` | the sitter | Moves the sitter into the colony. Refused while any member of the colony is in the game |
| `/sitter back` | the sitter | Leaves and ends the grant |
| `/sitter` or `/sitter list` | everyone | The caller's grants: given, received, time left |

With accounts off, a grant belongs to a name: anyone who joins under it is the sitter. The server says so when it gives the
grant. A sitter is not a member of the colony: `/sitter`, `/faction invite` and `/faction leave` refuse them there.

The grants are kept in `Saved/sitters.toml`, which the server writes and which belongs to the world in `Saved/`. They survive a
restart, but nobody sits after a start: the sitter types `/sitter take` again. A rollback of the world (see "Rolling back the
world") restores the file of that generation, so check `/sitter list` afterwards: the grants of that time come back, an ended
one included if its time has not run out. A file the server cannot read is kept as `sitters.toml.bad` (the log line says why)
and the table starts empty.

The events `colony.sitter_started` and `colony.sitter_ended` go to the webhook when you add them with `eventsAdd`; they are not
in the default list. Each carries names and a colony label and no text a player typed. The end reasons are the time ran out, a
member was back, a member, an admin or the sitter ended it, no members were left, and sitters were turned off.

When the sit ends, every member of the colony gets one mail from the server: `<sitter> ran <colony> for <time> (<reason>).
Reported by the colony's machines: <n threats and m deaths>.` The mail needs the notes and mail features on.

The sitter cannot give the colony away or act against another colony: the refusals are listed in section 8 of
`docs/joining.md` and in the take message. A refusal is decided by the game on every client, from the command's own player and
colony, so every client refuses the same commands. If the game cannot find a place a guard hooks into (a game or mod update), the
game log of each player (Player.log; the server's own log does not have it) shows one error line naming it,
`SitterGuard.MissingGuards` lists it, and that guard fails closed for a sitter: the sitter's
matching action is refused until the guard is fixed. Owners are never affected.

**Going back to 0.1.2.** End the sits first (`/sitter end` for each colony, or set `sitterMaxHours = 0` and `reload`), so nobody
is inside a colony that is not their own. Then delete `sitterMaxHours` from `[offline]` in `settings.toml`: a 0.1.2 server
refuses to start with it. `Saved/sitters.toml` and the sitter table saved in the world are ignored by 0.1.2. After a later
return to 0.1.3, run `/sitter list` and end what you do not want.

### The visit link

The visit link joins the clocks of two colonies while one colony's colonists visit the other's map. The host colony is
the one that owns the visited map. While colonists of another colony stand on that map, the two colonies share one speed
and one pause, so neither runs ahead of the other. The link starts by itself when visitors arrive, and it ends when the
visitors have left for a short while.

It needs async time and multifaction on in the world, and the admin switch on. A world uploaded without async time
keeps the link inactive for good, as "Async time in the world" says for the colony rules.

The admin switch is on in every new world, so the link starts by itself with the first visit. `holdMaps = true` is the
condition for using the link on a standalone server, and a new server has it. With `holdMaps = false` an absent colony
stays linked and runs at the friend's speed, because nothing pauses its maps while its players are away. On a server
without `holdMaps = true`, an admin switches visit links off.

With `mapSpeed = "Owners"` a visitor can set the host's map speed while the link stands, because the two maps share one
speed. The host's End, its decline and its Keep are the remedy. End takes effect within a second and the two clocks
part. The host's End declines the pair until the host presses Link again. The visitor's End and the time limit block a
new link until the visitors have been gone for five seconds. Both colonies see End in the strip above the time buttons.
Keep and Link show only to the host.

The link lasts for up to 20 minutes of running play. At the limit it ends, both maps keep the shared speed from then on
and the visitors can stay without a new link. Keep, which only the host can press, starts the running time over and the
link goes on.

An admin turns visit links on or off for the world. During a link the lower line of the strip is the switch: the first
click arms it, a second click switches the links off, and the strip's tooltip names the state. While no strip shows, the
switch is the last line of the faction sidebar, which only the spectator faction sees. An admin who plays a colony and
has switched the links off sees a card above the time buttons, and one click on it switches them on. The rule constants
(the 20 minutes, the warning before the limit, the linger after the last visitor leaves and the census interval) live in
code and have no settings key.

This build raises the fork protocol number (the server logs it at start) and changes the list of sync handlers, so the
deploy replaces the server's pinned reference (`ModPin`) and every friend's mod in one step. A client on the old build is
refused at the join. With `[mods] pin = "On"`, join first as the owner after the update, as "Updating to a new main"
says, so the server pins your list on the new build.

What changes in an async world without multifaction or `visitLink`: two map speed commands for one map in one Timer value
end at the lower speed instead of the later one, and the census runs once after each speed command and adds its
desync-check entry. Every speed command made while the server waits for a lagging player or holds a freeze shares one
Timer value, linked or not, so the lowest command of the wait wins and the player clicks again after the wait. Under
`LowestWins` a click is a vote, and a player's last vote counts.

### Order to switch the rules on

A new server started from `settings.example.toml` already has the three rules: `waitSeconds = 20` (any world),
`holdMaps = true` and `mapSpeed = "Owners"` (a world uploaded with async time and `factions = "Owned"`). Check
`lag` and `offline` in the console once. The rig rows `offline-hold` and `lag-stall` cover both rules, so no further check
in the game gates them.

An older server whose `settings.toml` leaves the keys out, or still has the 0.1.2 example's values (`waitSeconds = 0`,
`holdMaps = false`, `mapSpeed = "Everyone"`), sets them, one `reload` each; nothing changes until it does:

1. `waitSeconds = 20`, on any world.
2. `holdMaps = true`, `mapSpeed = "Owners"` and `pauseOnJoin = false`, on a world uploaded with async time.
3. After step 2, leave visit links on. Before it, an admin switches them off.

### Handed quests and gift pods

A quest that a colony gives to another keeps its remaining time. The game moves the offer to the clock of the recipient's
map, so it counts down while that map runs and waits while that map is held (an offline colony whose map is held under
`holdMaps`). A recipient that stays away does not lose the offer sooner than it would have. The give runs on every PC as one
synced command and needs no server setting. The saved world gains small lists for it and for the claims of "my pawns"
(`questHandOffs`, `pawnClaimIds`, `pawnClaims` and `pawnClaimFactions`); a server that goes back to 0.1.1 ignores them.

A gift by pod lands in the world tick of the recipient's map and makes its letter there. Pods in flight when the server saves
keep their note. Going back to 0.1.1 with pods in flight: land them first, or they take the game's default landing.

## Desync checks

`standaloneDesyncCheck` in `settings.toml` has three values, written in any letter case (`log` works) and refused at
start with a message naming the key if misspelled. `Off` ignores the clients' sync opinions. `Log` (the default)
compares them on the server and writes lines to the log. `Report` tells players about a desync, see "Switching to
Report" below. `Log` changes nothing for players: nothing is sent to them and nothing is paused. With `[desync] heal` on (the default) a player whose game differs is told and reloaded, see "Healing a drifted player".

A standalone server has no host, so it picks one eligible client as the reference and compares every other client's
opinion for the same window of ticks against it. A player that the clock no longer waits for (skipped by the wait rule
or by `lag skip`) is never chosen as the reference or as the issuer of a join point, until the server waits for that
player again. The server picks a new reference when the next opinion arrives. A player that was waited for when it was
chosen as the issuer can still be skipped during the upload, which is the case the abort line "far behind" describes.
To read the result:

```
docker logs rimworld-mp 2>&1 | grep "Standalone desync check"
```

The lines are:

- `Standalone desync check: reference is now {name}.` The reference changed. `none` appears when the reference left or
  rejoined, when an opinion from the reference could not be read (that player is not the reference again until it
  rejoins), and when no eligible player remains. A new reference is a player that did not differ from the old one,
  while there is such a player.
- `Standalone desync check: {name} matches reference {ref} at tick {tick} ({bytes} bytes).` Logged once per player after
  every reference change, at the first agreeing comparison. The reference never gets one, and the line repeats after a
  player rejoins. The byte count is the size of that player's opinion upload.
- `Standalone desync check: {name} differs from reference {ref} in the window starting at tick {tick}: {reason}.`
  Logged once per player after every reference change, at the first difference.
- `Standalone desync check: could not read an opinion from {name}: {message}` Logged once per player.
- `Standalone desync check: {name} sent {n} window(s) starting at tick {tick} and reference {ref} sent {m}, so they are
  not compared.` Every client reloads at a join point's tick, and a client that was catching up there sends fewer
  windows for that tick than the others. The windows of that tick are skipped, and the next ones are compared.
- `Standalone desync check: {name}'s window starting at tick {tick} is not compared with reference {ref}: {who} was
  catching up while building it.` The window in which a client left its catch-up may not line up with the
  reference's, so it is skipped. A difference in it shows in the next window. Logged once per player until that
  player leaves or rejoins; later skips are only counted.
- `Standalone desync check: windows against reference {ref} (compared/never compared): {name} {c}/{n}, ...` Logged when
  the reference changes and when the server stops, then counted again from zero. `{c}` is how many of that player's
  windows were compared with the reference, `{n}` how many were dropped without a comparison: the reference has no
  window for them (too old for the windows the server still holds, or the reference went on without sending one),
  still waiting when the reference changed, skipped at a join point's tick, or built while catching up.
- `Standalone desync check: {name}, windows compared with the reference: {c}, never compared: {n}.` The same counts for
  one player, logged when that player leaves or rejoins.

The server console command `syncstats` prints the running totals since the server started: one line for the monitor,
one per player and one per segment (a run of comparisons against one reference), then an end line. `expected` counts
the windows the server could compare, `compared` the windows it did compare, and `dropped` the opinions it dropped
unpaired. The counts survive rejoins and reference changes and reset when the server restarts. Players get `No
permission`, and a console or control-channel source may run it (each run raises a `command.run` event). The lines are:

```
syncstats monitor mode=<Off|Log|Report> reference=<name|none> lastReferenceTick=<t> changes=<n>
syncstats player=<name> reference=<bool> expected=<n> compared=<n> dropped=<n> last=<t> diverged=<bool> at=<t>
syncstats segment player=<name> reference=<name> first=<t> last=<t> expected=<n> compared=<n> dropped=<n> closed=<open|forget|reference>
syncstats end players=<n> segments=<n>
```

A missing tick prints as `-1`. Players are sorted by name, then come the segments of each player, oldest first.

The `diverged` flag clears at a player's first clean window after the segment that held the difference closed: after a
rejoin (a heal reloads the player) or a reference change. `at` keeps the tick of the first difference of the latest divergence (a later
difference in the same stretch does not move it), so `diverged=false at=2999` reads as a player that differed and matches
now. After a reference change the first clean window is judged against the new reference, so the flag can clear while
the player still differs from the old one; the monitor's own heal decisions do not read this flag. A player who left while diverged and never returned stays
marked, as the last known state.

One "matches" line per player means the check works. A player whose counts show windows that were never compared and
none that were compared was not checked at all, even though no "differs" line names it: its opinions arrived too late
to pair with the reference's, or every one of them was built while catching up (the "was catching up" line names that
player once). When every other player differs from the same reference at the same tick, the reference is the one that
drifted.

Join points are logged too: `Join point started at tick {tick} by {name}.` when the server issues one to `{name}`, and
`Join point completed at tick {tick}.` when that player's upload arrives. A started line with no completed line after
it means the join point hangs, and players who join meanwhile wait until the issuer leaves or rejoins (which logs
`Join point aborted: the issuer {name} left.` or `... is rejoining.`). They wait 15 minutes at most (the default of
`joinPointTimeoutSeconds` under `[history]`, 60 to 3600 seconds): then the server drops the join point and disconnects
the issuer, and logs
`Join point aborted: the issuer {name} did not upload the world within {n} minutes and is disconnected.`
(`1 minute` for 60, and `{s} seconds` for a value that is not a whole number of minutes, such as `90 seconds`.)
When the issuer is a player the clock had stopped waiting for, the line instead reads
`Join point aborted: the issuer {name} is far behind and did not upload within {s} s. It is disconnected.` It always
gives the time in seconds, whatever the value of `joinPointTimeoutSeconds`, and the event's reason is `issuer_behind`
where the other line has `issuer_timeout`. The issuer is disconnected in both cases.
The waiting players load the last stored world, the issuer sees a message telling it to reconnect, and the next
autosave makes a new join point, with another player as the issuer: the server does not choose the player who timed out
for 30 minutes. The server counts the time in loop iterations, which run a little fast, so the line can come a minute
or two early. One such line means the issuer's game hung or could not upload a large world through the tunnel in that
time. The same player in that line again every 30 minutes or so means its upload is too slow to make join points; raise
`joinPointTimeoutSeconds` if its uplink needs longer. A "differs" line right after a
`Join point started` line points at join point drift. Report it before switching to `Report`. Every player's game pauses for a save and reload at each join point, about 0.6 s on a
small test world and longer on a large world, and on a standalone server a join point happens at every autosave.

Two things to watch in the first session. At every join point every player's game saves and reloads, and only
the issuer uploads. The reload resets each game's current opinion window at the same tick. In the test harness's runs with every
client on the fixed build the log showed "matches" lines after a join point and no "differs" line. A "differs" line
right after a `Join point started` line is therefore real drift. The usual cause is a player on a build from before
the fix (see "Updating to a new main"). In `Report` mode that line would open the desync window, with a pause and a
join point each time. Treat it as a blocker for `Report`. Frequent "reference is now" lines mean eligibility is
flapping and comparisons may be starved.

### Switching to Report

Keep `Log` until the Log lines have been checked across several autosaves: one "matches" line per player and no
"differs" line right after a `Join point started` line. Only then set `standaloneDesyncCheck = "Report"` in
`settings.toml` and restart the container. In `Report` mode the server sends the reference client's opinions to the other
players, whose game compares them with its own. A player whose game finds a difference sees the desync window, and the
server asks the reference client for the traces the window shows. The game pauses for everyone only when
`pauseOnDesync = true` (the default). The reference client creates a fresh join point only when `autoJoinPoint` holds
`Desync` (the default is `"Join, Desync"`); without it no join point is made and a rejoin loads the last stored one. The
player can use the rejoin button in the window to reload. With the fresh join point, a player who rejoins loads the
reference's world, so after the rejoin they are in step with the reference, whichever of the two had drifted. Each
report is one `Desync reported by {name} at tick {tick}.` line in the log. A player is reported once until they rejoin
or reconnect, so a broken client cannot repeat pauses, trace requests and join points without a full rejoin in between.
Until then that player is not picked to make a join point. If the reporting player was making the running join point,
that join point is dropped first, with `Join point aborted: the issuer {name} reported a desync.`, so its world does not
become the stored one.

`Report` trusts every player as a host is trusted in a hosted game, because any of them can become the reference. A
player with a modified client who is the reference has its opinions (up to 8 MiB each) sent to every other player, can
make every other player's game report a desync (a pause, and a join point that the server may issue to it), and can
send traces of up to 32 MiB per packet that the desynced player's game unpacks without a size limit, which can crash
that game. `Log`, the default, sends nothing to players and has none of these effects. Switch to `Report` only when
every player who has the password is trusted that far.

In `Log` and `Off` mode a desync report from a client is only logged (the same line, once per player until they rejoin)
and traces a client sends are dropped. Players cannot normally report in those modes, since they receive no opinions to
compare with.

The server does not decide who is right. The reference is only the client everyone else is compared with. With two
players, the one who is not the reference sees the desync window, even if the reference is the one that drifted, and
the join point comes from the reference. With three players and a drifted reference, both others see the window and the
join point is again the reference's. When every other player reports the same tick, the reference is the likely one to
have drifted, and every rejoin loads its world. Then set `standaloneDesyncCheck = "Log"`, restart the container, and
report it with the log lines (the "differs" lines name the reference).

Memory: the server holds at most 10 + 8 x (players - 1) parsed opinions. Each is up to about the raw opinion size
(capped at 8 MiB by `ClientSyncInfoPacket.MaxLength`) plus list overhead, so a hostile password holder could make the
server hold several hundred MB at 8 players. Normal play holds about ten.

`Report` mode also keeps the reference's last 10 raw opinions, up to 8 MiB each. It sends each one to every other
player as it arrives (one every 30 ticks) and puts all 10 in the world packet of every player who joins or rejoins.
That packet is capped at 32 MiB in total, so oversized opinions from the reference can make joins fail. Normal opinions
are far smaller. If joins fail with `Tried to send too big packet` in the log while `Report` is on, switch back to `Log`
and report it.

### Healing a drifted player

In `Log` mode the server can reload a player whose game differs from the reference, so the session heals itself. It is on
by default and acts only while `standaloneDesyncCheck = "Log"`: `Report` has its own desync window and `Off` compares
nothing. The `[desync]` table is optional. A `settings.toml` without it reads as these values:

```toml
[desync]
heal = true
healsPerHour = 3
stormHeals = 4
stormMinutes = 30
stormPauseMinutes = 60
```

`heal = false` is the off switch. `healsPerHour` (1 to 20) is the most reloads one account gets in any hour. Both apply at
once after `reload`. Watch one session's log for false "differs" lines before you rely on the heal: a "differs" line
that names a player whose game was fine reloads that player for nothing.

Going back to 0.1.1: a 0.1.1 server does not know the `[desync]` table and refuses a `settings.toml` that has it, and it
has no heal. Delete the table, with all five keys, before going back.

What happens, in order:

1. The server logs the `Standalone desync check: {name} differs from reference {ref} ...` line as before, and then:

   ```
   Desync heal: {name} drifted from {ref} at tick {tick}. Checking in 10 seconds.
   ```

   From this moment the server drops that player's orders (building, designating and dev tools; speed changes still
   pass). The player gets `Your order was not sent: the server is checking your game against the others. Try again in a
   few seconds.` at most once in 10 seconds.
2. After 10 seconds the server checks who else differs. When more than half of the other players differ, the reference
   is the likely one that drifted. Nobody is reloaded, the log says:

   ```
   Desync heal: {n} of {m} other players differ from reference {ref}, so the reference is the likely one that drifted. Nobody is reloaded.
   ```

   and the event `desync.heal.skipped` (reason `reference_suspect`) is raised. The player's orders are taken again.
3. Otherwise the reference makes a fresh join point (`Join point started at tick {tick} by {ref}.`, cause `desync`).
   Every player's game saves and reloads for it, as at an autosave. Nobody's world goes back in time.
4. When the join point is stored, the player gets `Your game drifted from the server's at tick {tick}. The server
   reloads it now from the world it has stored. Keep the game open.`, the log says:

   ```
   Desync heal: asked {name} to reload from the join point at tick {tick}.
   ```

   and the event `desync.heal` is raised. The player's game rejoins and loads the reference's world. A later `matches`
   line for the player shows that the heal worked.

The reference is kept and the player who differs from it is reloaded. The server cannot tell which game drifted. With two
players, the reference itself can be the drifted one: the other player is then reloaded onto the drifted world, both
agree again, and the drift comes back when its cause is on the reference's machine. The cap stops that. After
`healsPerHour` reloads in an hour the player gets `Your game drifted from the server's at tick {tick}. The server has
reloaded it {n} times in the last hour, so it leaves it as it is now. Leave to the main menu and join again to reload it
yourself.` once, the log says `Desync heal: {name} is left as it is: it was reloaded {n} times in the last hour.` and the
event `desync.heal.skipped` (reason `limit`) is raised. With three or more players the check in step 2 covers a drifted
reference.

At most one heal join point starts a minute. A heal that has not reloaded the player within 5 minutes ends with `Your game
differs from the server's and the server could not reload it. Leave to the main menu and join again to reload it
yourself.` and a `Desync heal: {name} is left as it is: ...` line. A player who does not rejoin within 60 seconds of the
request is released, and so is a player who leaves, rejoins or whose difference ends.

A reload comes from a join point of the reference, so a `differs` line right after `Join point started` (join point
drift, see "Desync checks") reloads nobody onto a good world. Read those lines first.

A few more facts about the heal:

- Turning `heal` on in a running session does not heal players that were already marked as differing: the server marks a
  player once, and the heal starts only for a new mark (after the player rejoins, or the reference changes).
- A player that is marked as differing but not healed (the cap, a given-up heal) still counts as differing for the check in
  step 2. Such players can make that check skip a later heal that would have been right.
- Before the join point starts, the heal aborts a join point that a differing player is making, so its world is not
  stored. The log says `Join point aborted: the issuer {name} differs from the reference and its world is not stored.` and
  the event `joinpoint.aborted` is raised with reason `issuer_drifted`.
- Each heal makes a join point, and each join point writes a generation to the history. The 60 second spacing and the cap
  bound how many a differing player can cause.
- A player who ignores the reload request is released after 60 seconds and gets the `could not reload it` line once.

`status.json` shows `desync.heal` (true while the heal can act; false when `heal = false` or the desync mode is not `Log`) and `desync.healed` (reload requests since the server
started).

**The heal-storm breaker.** A heal that does not hold can repeat: with two players the server cannot tell which game
drifted, so a drifted reference can reload the other player again and again. The breaker stops healing for the whole server,
with a visible reason, and ends by itself. It trips when `stormHeals` reload requests of all accounts together fall inside
`stormMinutes` (4 in 30 minutes), when a reloaded game differs again within 10 minutes of its reload and this happens
twice inside `stormMinutes`, or when the check of step 2 finds the reference suspect. `stormHeals = 0` turns the breaker
off. A trip lasts `stormPauseMinutes` (60). It does not pause the world clock.

At the trip the log says `Desync heal: stopped for {n} minutes. {reason}`, the event `desync.storm` is raised (data
`reason` `reloads`, `returned` or `suspect`, `reloads`, `windowMinutes`, `pauseMinutes`, `reference`), and each player
whose orders were held gets one `[Server] ` line that says the server is not reloading games for a while and that the
owner has been told. While it lasts, a player who drifts is left as it is (`desync.heal.skipped` with reason `storm`),
its orders are taken again at once, and no reload is sent. `status.json` shows the end of the trip as `desync.stormUntil`.
The server also keeps the generation from before the first difference as `auto-heal` (see "Checkpoints"), so the world
from before a storm can be found.

`heal` (console, control channel or an admin in chat) shows the state: `Desync heal: on.` or `Desync heal: stopped for
{n} more minutes. {reason}` and the reload count of the window. `heal resume` ends a trip at once. It does not clear the
count, so a new reload trips the breaker again while the count stands; the reply says so. Two players stay the limit
of the heal: the breaker cannot tell which of them drifted. What it adds is that the loop ends after a few reloads, with
a reason in the log and an event, instead of running until the account cap.

Going back to 0.1.1: the three storm keys are inside the `[desync]` table, which a 0.1.1 server refuses; delete the whole
table first, as above.

### Desync evidence

With `[evidence] enabled = true` (the default) each desync the monitor finds leaves an incident folder under
`desyncs/`. It holds the two opinions, the mismatch text, the stored generation and world hash, the mods hash, and the
command log around the tick up to 4 MiB, and the reference's traces when they arrive. The log line is
`Evidence: wrote incident {id} ({bytes} bytes): {player} differs from {reference} at tick {tick}.` The server
writes incidents on their own thread, so a slow disk does not stall the game. The budgets are `maxIncidents` (20),
`maxTotalMiB` (128) and `maxPerHour` (6); the oldest incident goes first. Copy a folder out for a bug report.

## Resetting the world

Close the tunnel first, as a precaution while the world is empty. A reset keeps `settings.toml`, so the password
still applies to the new upload. Leave `settings.toml` in place: without it the image refuses to start (see "If
settings.toml is missing"). Then:

```bash
docker stop rimworld-mp
cd /mnt/user/appdata/rimworld-mp
d=old-$(date +%Y%m%d)
mkdir "$d"
mv Saved "$d"/
mv history "$d"/ 2>/dev/null || true
mv save.zip "$d"/ 2>/dev/null || true
docker start rimworld-mp
```

Expected: the current run's log (`sleep 5; docker logs --since "$(docker inspect -f '{{.State.StartedAt}}' rimworld-mp)"
rimworld-mp`) contains `Waiting for a client to upload world data.` Seed again as in the first-time section, over
the LAN, and open the tunnel again after a wrong password is refused and the right one joins.

A start with generations in `history/` and no world stops with `History: Saved/ has no world and history/ holds {n}
generations.` (see "A start that stops at History"), so `history/` moves too. The whole `Saved/` moves, `factions.toml` included, and no file of the old `Saved/` stays: the faction memory belongs to
its world. With accounts on, the server is in setup mode until a world exists and only an admin may connect, so upload the
new world as an admin, or turn accounts off for the seeding and on again once the world exists.

## Timing lines

A standalone server writes lines that start with `Timing:` or `Clock`, which say where a pause or a stall came from.
Read them with `docker logs -t rimworld-mp`. Examples:

- `Clock stopped at tick 52100: waiting for bob.` The server's clock has stood still for 1 s. Then
  `Clock ran again at tick 52101 after 4210 ms (waited for bob; join point yes).` A stop shorter than 1 s is not logged.
  The second line gives the tick after the clock's first step. When no player is playing any more while a logged stop
  lasts (the last one left, for example), the stop ends with `Clock stop ended at tick 52100 after 4210 ms: no player
  is playing (waited for bob; join point yes).` instead, at the tick where the clock stands.
- `Timing: join point at tick 52100 (save request, issuer bob): upload after 3900 ms, world bytes 7340032, write 412 ms (written).`
  The cause is `save request`, `world view`, `command`, `desync`, `shutdown`, `autosave` (the server's autosave),
  `quit save`, `colony created` (see "A new colony's join point") or `other`. The tick is the one of the
  `Join point completed at tick` line, when the upload arrived.
- `Timing: join point started at tick 52100 (save request, issuer bob) aborted after 905000 ms without an upload.`
  The tick is the one of the `Join point started at tick` line. The reason is in the line that follows:
  `Join point aborted: ...`, or `Aborted join point creation because no players remain.` when the last player left.
- `Timing: command log (periodic) written in 12 ms, command count 340.`
- `Timing: sync opinions in the last 52 s: 120, 38 ms in all, longest 3 ms, bytes 61000.` Once a minute of server
  ticks, only when opinions arrived. Clients upload opinions in every desync check mode, including `Off`.
- `Timing: a server loop pass took 180 ms (passes over 50 ms since the last such line: 3).` At most one a second.
- `Timing: world for alice built in 640 ms, bytes 26400000.` The world a joiner receives.

To read one autosave, take the clock stops from just before its `Join point started` line to 30 s after its
`Timing: join point at tick` line. Add the stops' lengths. With the server's autosave the cause is `autosave` and one
stop per autosave is normal: the join point. With the clients' own autosave (`autosaveInterval` above 0) the cause is
`save request` and two stops are normal: each PC's local save, then the join point.

Client lines are in each game's `Player.log` (on Windows
`%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios\Player.log`, replaced at each game start).
They start with `MpTiming` and appear only in a session on a standalone server. The autosave line (only while
`autosaveInterval` is above 0) lists `save` (world to
XML), `encode` (XML to byte arrays), `file` (the local replay file), `request` (the join point request) and `snapshots`
(compress and hash for the server, which throws the result away). The join point line lists `save`, `load`, `restore`,
`snapshot`, `drawers` and, on the issuer, `snapshots`; `(issuer)` marks the one client that uploads. The upload line gives
the issuer's compression time on a pool thread. The tick line says where the ticks since the last join point went: the
world, each map, and `other` (the constant ticker and the loop's own work, which is not idle time).
