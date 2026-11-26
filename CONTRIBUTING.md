# Contributing

## How this repository is updated

Development happens in a separate repository. This one receives a snapshot of each release: upstream's history, then
one commit per release with the released tree. A change that reaches this repository arrives with the
next release's snapshot.

## Issues

Issues are welcome. For a bug, use the bug report template and include:

- the build string: the tooltip of the Multiplayer button in the game's main menu, or the server's log line
  `Build <version>, protocol <n>.`
- whether the bug is in the server or in the game client
- the steps that lead to it
- for a desync, the desync zip from the game's desync window, and the folder under `desyncs/` in the server's data
  directory if you run the server

A bug that also happens with the original mod, without this fork, belongs to upstream. Report it at
[rwmt/Multiplayer](https://github.com/rwmt/Multiplayer/issues).

Report a security problem privately, as `SECURITY.md` says, never in a public issue.

## Pull requests

Pull requests are read, and a change from one may be applied by hand in the development repository. It then arrives
here with the next release's snapshot, credited to its author, and the pull request is closed. This repository runs no
review or merge process of its own.

## Building

The solution is `Source/Multiplayer.sln` and builds with the .NET SDK that `global.json` names:

```bash
dotnet build Source/ -c Release
dotnet test Source/ -c Release --no-build
```

The game's assemblies come from the `Krafs.Rimworld.Ref` package, so no RimWorld install is needed to build. Set
`MP_GIT_HASH` to a 7 character hex value for a build outside a git checkout. `docs/hosting.md` covers the server
image.
