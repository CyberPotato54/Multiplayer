# Packet fuzzing of the standalone server

`Source/Tests/Fuzz` holds a seeded packet fuzzer for the standalone server. It drives a real `MultiplayerServer` with a
stored world of about 2.4 MiB in a temp directory through `ServerPlayer.HandleReceive`, the method the network layer
calls for every datagram (fragments included), with one attacker connection in a chosen state and two honest players in
Playing state. After every datagram it checks that no exception escapes, that the server still handles an honest
player's packet, that allocation, log lines and the bytes sent to the honest players and back to the attacker stay under
fixed bounds, and that the command log, the world in memory, join points and pauses change only the way an honest client
could change them. After every input it checks the files under `Saved/`. Every check runs for every datagram, also after
another one failed, so a known defect does not hide a second one in the same input.

## Default mode

`PacketFuzzTest` runs two seeds per attacker state with a fixed iteration count as part of the normal suite:

```bash
dotnet test Source/Tests -c Release --filter "FullyQualifiedName~Tests.Fuzz"
```

Server defects the fuzzer already found are listed in `KnownFindings` (in `PacketFuzzTest.cs`). The default mode counts
them and prints the counts instead of failing, so the suite stays green until the server is fixed. Each one has an
`[Explicit]` regression test in `FuzzFindingsTest.cs`. When a defect is fixed, run its regression test, then remove its
`KnownFindings` entry and its `[Explicit]` attribute.

The seed picks the server's configuration from a fixed table of eight (`FuzzConfig`): the honest players' status
(Playing or Simulating), the desync check mode (Log or Report), the time control mode, debug mode, the attacker as the
desync check's reference with a desynced honest player, and a second bootstrap connection behind an honest configurator.
The two default seeds differ in every one of them; any four consecutive seeds cover all three time control modes.

## Long mode

Environment variables turn the same tests into a long run:

| Variable | Meaning |
| --- | --- |
| `MP_FUZZ_ITERATIONS=N` | inputs per seed and state |
| `MP_FUZZ_SEED=a,b,c` | the seeds to run; one seed replays that seed |
| `MP_FUZZ_STATE=Playing` | run only this state, the others are ignored |
| `MP_FUZZ_COLLECT=1` | keep going after a failure and list every distinct failure at the end |
| `MP_FUZZ_STRICT=1` | fail on the known defects as well |
| `MP_FUZZ_SITES=1` | print the first throw site of each kind of packet error the server handled |

Each harness keeps its server's files (Saved/, and a bootstrap server's `settings.toml` and `save.zip`) in its own temp
directory and points `ServerBootstrapState`'s paths there. Nothing is written, deleted or checked in the server data
directory, which is the build output that every test process started from one build directory shares. (The server
itself still looks there once: `ServerJoiningState` sets the two "missing" flags of a bootstrap server's protocol answer
from it, which no check reads.) Test runs from one build directory can therefore run at the same time, as in this run
of several hundred thousand inputs per state, one process per state in parallel:

```bash
for st in Fresh AwaitLoginStart AwaitLoginProof AwaitInitData AwaitJoinData Loading Playing BootstrapFresh Bootstrap; do
  MP_FUZZ_STATE=$st MP_FUZZ_COLLECT=1 MP_FUZZ_SEED=11,12,13,14,15 \
    MP_FUZZ_ITERATIONS=72000 dotnet test Source/Tests -c Release --no-build \
    --filter "FullyQualifiedName~Tests.Fuzz.PacketFuzzTest" --logger "console;verbosity=normal" > fuzz-$st.log 2>&1 &
done
wait
```

Playing, AwaitJoinData and AwaitInitData take about an hour each for 360,000 inputs (every login there sends the
2.4 MiB world); the other states take minutes.

Each state prints a summary line with the number of inputs, datagrams and attacker connections, the honest join points
and command log saves that ran, the inputs by generator, the packet errors the server handled by exception type, and the
known defects it hit (inputs per defect). A failure message holds the state, seed, iteration, the config, the failing
datagram as hex and its position in the input, and ends with the command that replays it, for example:

```bash
MP_FUZZ_COLLECT=1 MP_FUZZ_STATE=Playing MP_FUZZ_SEED=11 MP_FUZZ_ITERATIONS=4021 dotnet test Source/Tests -c Release \
  --filter "FullyQualifiedName~Tests.Fuzz.PacketFuzzTest"
```

The inputs depend only on the seed and the state, so the replay reaches the same server state and fails at the same
iteration. `MP_FUZZ_COLLECT=1` is part of the replay when the run collected, since later failures of a seed are reached
only by going past the earlier ones.

## Bounds

The bounds are constants at the top of `FuzzHarness.cs`:

| Check | Bound |
| --- | --- |
| Allocation on the server thread per datagram | 1 MiB + 8 x the bytes sent for the packet + 6 x the world bytes of a legitimate world send to the attacker |
| Log lines per datagram | 4 error, 8 info, 16 Detail or Verbose, 64 KiB of text |
| One kind of info or error line per connection the server keeps | 64 (the kind is the line's first three words) |
| Bytes to each honest player per datagram | 16 KiB + 2 x the bytes sent for the packet; 16 KiB in the loop step after it |
| Bytes back to the attacker per datagram, world sends apart | 64 KiB + 2 x the bytes sent for the packet |
| World sends to one attacker connection | 2 (its join and one rejoin) |
| Commands added to the log per datagram | 4 |
| Map ids new to the command log per attacker connection | 8 |
| Datagrams on one connection while a join point issued to it stays open | 64 |
| A fragmented packet's received bytes | its declared total |
| Usernames `PlayerManager.givenColors` gains per server built | 256 |
| Commands added to a bootstrap server's log | 0 |
| Log lines from a thread other than the server thread | 0 |
