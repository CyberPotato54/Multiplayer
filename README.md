# Multiplayer (LordRevan fork)

A fork of [rwmt/Multiplayer](https://github.com/rwmt/Multiplayer), the RimWorld co-op mod, with a dedicated server
for a group of friends who share one world and play it at different times, each with their own colony. The server
runs in a locked-down Docker container and keeps the world between sessions.

The mod is on the Steam Workshop:
[Multiplayer (LordRevan)](https://steamcommunity.com/sharedfiles/filedetails/?id=3845506957), package id
`LordRevan.Multiplayer`. It replaces the original Multiplayer mod, so keep only one of them active.

This fork is not affiliated with or endorsed by the upstream project. Report bugs in this fork here. Bugs that also
happen with the original mod belong to [rwmt/Multiplayer](https://github.com/rwmt/Multiplayer/issues).

## Documentation

- [Hosting with Docker](docs/hosting.md): the server image on Linux and Docker Desktop.
- [Hosting on Unraid](docs/hosting-unraid.md): Unraid, and the full reference for settings, accounts and recovery.
- [Joining a server](docs/joining.md): the guide for players.
- [CHANGELOG.md](CHANGELOG.md): what each release changed.
- [SECURITY.md](SECURITY.md): how to report a vulnerability.
- [CONTRIBUTING.md](CONTRIBUTING.md): issues, pull requests and how this repository is updated.

## Builds and versions

The server image is `ghcr.io/cyberpotato54/multiplayer:<version>`. A client joins only a server of its own build, so
the image tag must match the Workshop build.

The Workshop build of version 0.1.1 is this repository's v0.1.1 tag. The part of its build string after the `+` is the
build id, not a commit here. Development happens in another repository, and this one receives a snapshot of each
release. The build id names the release's commit there. `deploy/release-build.txt` holds it, and a local build of the
server image uses it (see `docs/hosting.md`).

## Security note

No password, server password, new password or device key crosses the network. The game proves the password with a
challenge and a proof, and the server stores verifiers of the passwords. A person who records a login can still guess a
weak password offline, so new passwords need 12 or more characters and must not be a common password. Use a unique
password for each server, one that you use nowhere else. The game traffic itself is not encrypted, and a person in the
middle who controls the connection can take over a session after a correct login. `SECURITY.md` lists the limits.

## Credits

This fork stands on the work of Zetrith, the creator of Multiplayer, and the RimWorld Multiplayer Team: NotFood,
Sokyran, Nebual and the other contributors of [rwmt/Multiplayer](https://github.com/rwmt/Multiplayer). It also folds
in unreleased upstream work by WoodyWizard, Alexey Nikitin, mibac138, Kuinox and still222. Thanks to Pardeike for
[Harmony](https://github.com/pardeike/Harmony) and RevenantX for [LiteNetLib](https://github.com/RevenantX/LiteNetLib).

If you enjoy multiplayer RimWorld, support the people who built it:
[Zetrith](https://patreon.com/zetrith), [NotFood](https://ko-fi.com/notfood), [Sokyran](https://ko-fi.com/sokyran)
and [Nebual](https://ko-fi.com/Nebual).

## License

MIT, the same as the original mod. See `LICENSE` and `THIRD-PARTY-NOTICES.txt`.
