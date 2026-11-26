---
name: Bug report
about: Something in the mod or the server does not work as it should
title: ''
labels: bug
assignees: ''
---

**Build string**
The tooltip of the Multiplayer button in the game's main menu, or the server's log line `Build <version>, protocol <n>.`
Example: `0.1.0+135baeb`.

**Server or client**
Where the bug shows: the dedicated server (Docker image tag), the game client, or both. For the client, the operating
system and the list of other mods.

**What happened, and what you expected**

**Steps to reproduce**
1.
2.
3.

**Desync zip**
For a desync, attach the zip that the game's desync window saves. If you run the server, also attach the incident
folder under `desyncs/` in its data directory.

**Logs**
The server log (`docker logs -t rimworld-mp`) around the time of the bug, and the game's `Player.log`. Remove
passwords and webhook URLs before you post them.

Bugs that also happen with the original Multiplayer mod belong to upstream: https://github.com/rwmt/Multiplayer/issues.
Report security problems privately, as SECURITY.md says.
