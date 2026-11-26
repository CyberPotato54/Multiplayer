# Security policy

## Supported versions

| Version | Supported |
| --- | --- |
| 0.1.x | yes |
| older | no |

The server image and the Workshop mod are supported at the same version. Run the image whose tag matches the mod's
build.

## Reporting a vulnerability

Report a vulnerability privately through GitHub's security advisories: open the repository's Security tab and choose
"Report a vulnerability". Do not open a public issue for it.

Include the build string (`Build <version>, protocol <n>.` in the server log, or the tooltip of the Multiplayer button
in the game's main menu), what an attacker needs (a network path to the port, the server password, an account, an
admin account), and the steps that show the problem. You get an answer in the advisory. A fix ships in a release, and
the advisory is published with it.

A problem that also exists in the original mod belongs to upstream as well; the report here can say so.

## Known limits

- Passwords cross the network in plain text under the current login protocol. Anyone who can read the traffic between
  a player and the server can read that player's password and log in as that player. Use a password that you use
  nowhere else. The server stores players' own passwords only as salted hashes; the server password stays in
  `settings.toml`, which is why that file has mode 600.
- The server relays and stores the game's commands without simulating them. A player who holds the server password,
  or an account, can send commands that every client runs, and can upload a modified world when the server asks that
  player for a save. Give the password only to people you trust with the world, and keep backups.
- `-e MP_REQUIRE_SETTINGS=0` lets the first client to connect configure the server. Use it on a LAN only.

`docs/hosting-unraid.md` describes the server's limits on connections, password guesses and commands, and the
container's restrictions.
