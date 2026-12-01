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

- No password, server password, new password or device key crosses the network. The game proves a password with a
  challenge and a proof that a recorded login cannot replay. Once `settings.toml` holds `passwordVerifier`, the server
  stores only verifiers of players' passwords and of the server password.
- A person who records a login can still guess the password offline. The rule of 12 or more characters and no common
  password makes that hopeless for an allowed password. A password set before v0.1.1 that is shorter than 12 characters
  keeps working and stays open to guessing, so change it. Use a password that you use nowhere else.
- A new password (a first set-up or a change) crosses the network sealed. A change is sealed with the account's current
  password, a first set-up with the server password. A person who knows the server password and records a first set-up
  can read that new verifier, and a verifier of the server password that leaks together with a recorded set-up does the
  same. A verifier plus any recorded login of that account lets its holder log in as that player. The game refuses to
  set up a password on a server that has no server password.
- A `players.toml` from before v0.1.1 holds the salted password, which works as a login key for its accounts. The first
  start of v0.1.1 with accounts on rewrites the live file, and the rewritten file does not work as a login key. A start
  with accounts off and a reload leave the old form, so restart once after turning accounts on. Backups and the
  pre-upgrade tar still hold the old form. Keep them as private as the live file, or delete them once the upgrade is
  settled. A player who changes their password after the upgrade makes old copies useless unless the holder also
  recorded the change and a later login.
- An invite code (`player invite`) is a one-time server password for one name. It is proved like the server password and
  never sent. Whoever holds an unused code can enrol that name first, so send it to the friend alone, keep the hours
  short and cancel a code that leaks (`player invite <name> cancel`). The challenge for a name with a live invite differs
  from the server password's, so a stranger who asks to log in as that name can tell that an invite exists for it, and
  can keep the name locked for a while with wrong guesses (`player unlock`). A recorded set-up plus the same code, or
  plus a backup of `invites.toml` made while the invite was live, lets its holder read that friend's new verifier, as
  with the server password. Keep backups private.
- The open bootstrap's upload of `settings.toml` carries the server password's verifier readable on the network. A
  person who records that upload and any later login with the server password can log in with the server password.
- The game traffic itself is not encrypted. After a correct login, a person in the middle who controls the connection
  can take over the session.
- The server relays and stores the game's commands without simulating them. A player who holds the server password,
  or an account, can send commands that every client runs, and can upload a modified world when the server asks that
  player for a save. Give the password only to people you trust with the world, and keep backups.
- `-e MP_REQUIRE_SETTINGS=0` lets the first client to connect configure the server. Use it on a LAN only.

`docs/hosting-unraid.md` describes the server's limits on connections, password guesses and commands, and the
container's restrictions.
