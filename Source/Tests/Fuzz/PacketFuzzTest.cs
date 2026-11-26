using System.Diagnostics;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests.Fuzz;

/// Seeded packet fuzzing of the standalone server, one test per attacker state.
///
/// Default mode (CI): DefaultSeeds x DefaultIterations inputs per state.
/// Long mode, for manual runs:
///   MP_FUZZ_ITERATIONS=N   inputs per seed and state
///   MP_FUZZ_SEED=a[,b,...] the seeds to run (replays one seed when given one)
///   MP_FUZZ_STATE=Name     only this state; the others are ignored
///   MP_FUZZ_COLLECT=1      keep going after a failure and list every distinct failure at the end
///   MP_FUZZ_STRICT=1       known server defects (KnownFindings) fail too
/// A failure message holds the seed, state, iteration and input, and the command that replays it.
[TestFixture]
[NonParallelizable]
public class PacketFuzzTest
{
    public static readonly int[] DefaultSeeds = [1, 2];
    public const int DefaultIterations = 300;

    [OneTimeSetUp]
    public void WarmUp()
    {
        // The first exception text with line numbers and the first pass over each handler allocate once per process
        // (symbol reading, type loading). Run them here, unmeasured, so they do not count against the first input.
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
        try
        {
            foreach (var state in Enum.GetValues<FuzzState>())
                FuzzRunner.Run(state, [0], 60, collect: true, strict: false);
        }
        finally
        {
            ServerLog.info = null;
            ServerLog.error = null;
            MultiplayerServer.instance = null;
        }
    }

    [SetUp]
    public void SetUp()
    {
        ServerLog.info = _ => { };
        ServerLog.error = _ => { };
    }

    [TearDown]
    public void TearDown()
    {
        ServerLog.info = null;
        ServerLog.error = null;
        MultiplayerServer.instance = null;
    }

    [Test]
    public void Fuzz([Values] FuzzState state)
    {
        var only = Environment.GetEnvironmentVariable("MP_FUZZ_STATE");
        if (!string.IsNullOrEmpty(only) && !string.Equals(only, state.ToString(), StringComparison.OrdinalIgnoreCase))
            Assert.Ignore($"MP_FUZZ_STATE={only}");

        var iterations = int.TryParse(Environment.GetEnvironmentVariable("MP_FUZZ_ITERATIONS"), out var n)
            ? n
            : DefaultIterations;
        var seeds = Environment.GetEnvironmentVariable("MP_FUZZ_SEED") is { Length: > 0 } s
            ? s.Split(',').Select(int.Parse).ToArray()
            : DefaultSeeds;
        var collect = Environment.GetEnvironmentVariable("MP_FUZZ_COLLECT") == "1";
        var strict = Environment.GetEnvironmentVariable("MP_FUZZ_STRICT") == "1";

        var result = FuzzRunner.Run(state, seeds, iterations, collect, strict);
        TestContext.Progress.WriteLine(result.Summary);

        if (result.Failures.Count > 0)
            Assert.Fail(string.Join("\n\n", result.Failures.Values.Take(20)) +
                        (result.Failures.Count > 20 ? $"\n\n... {result.Failures.Count - 20} more distinct failures" : ""));
    }
}

public sealed class FuzzResult
{
    /// Distinct failures by kind and packet id, each with the message of its first occurrence.
    public readonly Dictionary<string, string> Failures = new();
    /// Inputs that hit each known finding (an input counts once per finding).
    public readonly Dictionary<string, long> Known = new();
    public readonly Dictionary<string, long> HandledExceptions = new();
    public readonly Dictionary<string, string> HandledExceptionSites = new();
    public string Summary = "";
}

public static class FuzzRunner
{
    public static FuzzResult Run(FuzzState state, int[] seeds, int iterations, bool collect, bool strict)
    {
        var result = new FuzzResult();
        var watch = Stopwatch.StartNew();
        long inputs = 0, datagrams = 0, reconnects = 0, completions = 0, joinPoints = 0, logSaves = 0;
        var kinds = new Dictionary<string, long>();
        var ticks = new Dictionary<string, long>();
        var stop = false;

        foreach (var seed in seeds)
        {
            var fuzzer = new PacketFuzzer(Mix(seed, state));
            FuzzHarness? harness = null;

            void Collect()
            {
                if (harness == null) return;
                inputs += harness.Inputs;
                datagrams += harness.Datagrams;
                reconnects += harness.Reconnects;
                completions += harness.BootstrapCompletions;
                joinPoints += harness.HonestJoinPoints;
                logSaves += harness.CommandLogSaves;
                foreach (var (type, n) in harness.HandledExceptions)
                    result.HandledExceptions[type] = result.HandledExceptions.GetValueOrDefault(type) + n;
                foreach (var (type, site) in harness.HandledExceptionSites)
                    result.HandledExceptionSites.TryAdd(type, site);
                harness.Dispose();
                harness = null;
            }

            // Records the violations of one input; returns true when the run stops (an unknown failure, not collecting).
            bool Record(List<Violation> violations, int iteration, FuzzInput? input)
            {
                var unknown = false;
                foreach (var known in violations.Select(v => strict ? null : KnownFindings.Match(v)).Where(k => k != null).Distinct())
                    result.Known[known!] = result.Known.GetValueOrDefault(known!) + 1;

                foreach (var v in violations)
                {
                    if (!strict && KnownFindings.Match(v) != null) continue;
                    unknown = true;
                    var key = $"{v.Kind} / {v.Datagram.Id}";
                    if (!result.Failures.ContainsKey(key))
                        result.Failures[key] = Describe(v, state, seed, iteration, input, collect, harness?.Config ?? FuzzConfig.ForSeed(seed));
                }

                return unknown && !collect;
            }

            try
            {
                try
                {
                    harness = new FuzzHarness(state, seed);
                }
                catch (Exception e)
                {
                    stop = Record([HarnessException(e, null, 0)], -1, null);
                    continue;
                }

                for (var i = 0; i < iterations && !stop; i++)
                {
                    if (i > 0 && i % 10_000 == 0)
                        TestContext.Progress.WriteLine($"Packet fuzz {state}: seed {seed}, {i:N0} inputs, " +
                                                       $"{watch.Elapsed.TotalSeconds:F0} s");
                    FuzzInput? input = null;
                    List<Violation> violations;
                    var rebuild = false;
                    try
                    {
                        input = fuzzer.Next(harness!.Targets());
                        kinds[input.Kind] = kinds.GetValueOrDefault(input.Kind) + 1;
                        var t0 = Stopwatch.GetTimestamp();
                        violations = harness.Run(input);
                        ticks[input.Kind] = ticks.GetValueOrDefault(input.Kind) + Stopwatch.GetTimestamp() - t0;
                        if (harness.NeedsRebuild) harness.Recover();
                    }
                    catch (Exception e)
                    {
                        // The harness itself failed (it could not admit a new attacker, finish a join point or build a
                        // server): report it with the seed and the input, then go on with a new harness.
                        violations = [HarnessException(e, harness?.CurrentDatagram ?? input?.Datagrams[^1], harness?.CurrentIndex ?? 0)];
                        rebuild = true;
                    }

                    stop = Record(violations, i, input);
                    if (rebuild && !stop)
                    {
                        Collect();
                        try { harness = new FuzzHarness(state, seed); }
                        catch (Exception e)
                        {
                            stop = Record([HarnessException(e, null, 0)], i, input) || true;
                        }
                    }
                }

                if (!stop && harness != null)
                    stop = Record(harness.FinalCheck(), iterations - 1, null);
            }
            finally
            {
                Collect();
            }

            if (stop)
                break;
        }

        result.Summary =
            $"Packet fuzz {state}: seeds [{string.Join(",", seeds)}] x {iterations} iterations, {inputs:N0} inputs, " +
            $"{datagrams:N0} datagrams, {reconnects:N0} attacker connections, {completions} bootstrap completions, " +
            $"{joinPoints:N0} honest join points, {logSaves:N0} command log saves, {watch.Elapsed.TotalSeconds:F1} s. " +
            "Inputs by kind: " +
            string.Join(", ", kinds.OrderBy(k => k.Key).Select(k =>
                $"{k.Key} {k.Value} ({ticks.GetValueOrDefault(k.Key) * 1000 / Stopwatch.Frequency} ms)")) +
            ". Handled packet errors: " +
            string.Join(", ", result.HandledExceptions.OrderByDescending(k => k.Value).Select(k => $"{k.Key} x{k.Value}")) +
            (Environment.GetEnvironmentVariable("MP_FUZZ_SITES") == "1"
                ? ". First sites: " + string.Join(" || ", result.HandledExceptionSites.Where(k => !k.Key.EndsWith("(truncated read)"))
                    .Select(k => $"[{k.Key}] {k.Value}"))
                : "") +
            (result.Known.Count > 0
                ? ". Known server defects hit (inputs): " +
                  string.Join(", ", result.Known.OrderBy(k => int.Parse(k.Key[2..])).Select(k => $"{k.Key} x{k.Value}"))
                : "") +
            (result.Failures.Count > 0 ? $". Distinct failures: {string.Join("; ", result.Failures.Keys)}" : "");
        return result;
    }

    private static Violation HarnessException(Exception e, Datagram? datagram, int index) =>
        new("harness-exception", $"The harness threw {e}", datagram ?? new Datagram([], true)) { Index = index, Fatal = true };

    public static int Mix(int seed, FuzzState state) => unchecked(seed * 7919 + (int)state * 104729);

    private static string Describe(Violation v, FuzzState state, int seed, int iteration, FuzzInput? input, bool collect,
        FuzzConfig config)
    {
        var hex = Hex(v.Datagram.Raw);
        var count = input?.Datagrams.Count ?? 0;
        return $"Packet fuzz: {v.Kind}: {v.Detail}\n" +
               $"state={state} seed={seed} iteration={iteration} input={input?.Kind ?? "(none)"} " +
               $"datagram {v.Index + 1} of {count}: {v.Datagram}\n" +
               $"config: {config}\n" +
               $"hex: {hex}\n" +
               $"replay: {(collect ? "MP_FUZZ_COLLECT=1 " : "")}MP_FUZZ_STATE={state} MP_FUZZ_SEED={seed} " +
               $"MP_FUZZ_ITERATIONS={iteration + 1} " +
               "dotnet test Source/Tests -c Release --filter \"FullyQualifiedName~Tests.Fuzz.PacketFuzzTest\"";
    }

    public static string Hex(byte[] raw, int max = 1024) =>
        Convert.ToHexString(raw.AsSpan(0, Math.Min(raw.Length, max))).ToLowerInvariant() +
        (raw.Length > max ? $"... ({raw.Length} bytes in all)" : "");
}

/// Server defects the fuzzer already found, by the signature of the violation they cause. In the default mode they are
/// counted and reported instead of failing, so the suite stays green until the server is fixed; MP_FUZZ_STRICT=1 fails
/// on them. Each one has a working regression test in FuzzFindingsTest: [Explicit] while the defect stands, in the
/// default suite once a bound is pinned (F-8). Remove the entry once the server is fixed.
public static class KnownFindings
{
    /// The bytes one accepted or refused mod list may allocate, the bound ModListLimitTest pins.
    public const long ModListDecodeAllocationLimit = 64L * 1024 * 1024;

    public static readonly (string Id, string Summary, Func<Violation, bool> Matches)[] All =
    [
        // F-1 is fixed (final sweep L-14). F-2, F-3 and F-4 are fixed (fix/fuzz-wave1). Their violations now fail the run.
        ("F-5", "Client_Command relays server-only command types and vote values and undefined types",
            v => v.Kind == "forged-command" || v.Kind == "pause" && v.Detail.EndsWith("a forged client command.")),
        // F-6 is fixed (final sweep M-4): a second rejoin within 15 seconds closes the connection.
        // F-7 (any playing player can replace the stored world) is allowed by the invariants: see FuzzFindingsTest.
        // fix/modlist-limit caps the inflated bytes at 16 MiB (BinderExtensions.DefaultMaxInflatedLength) and decodes the
        // list when the first joiner's init data is accepted. The reader grows a MemoryStream by doubling up to a 20 MiB
        // capacity, so refusing one bomb allocates about 40 to 56 MiB in total, with about 36 MiB live at the peak.
        // That bounded residual is the Client_InitData allocation matched below, up to the 64 MiB that ModListLimitTest
        // pins whatever the bomb's size; anything above it still fails.
        ("F-8", "the first joiner's mod list is decoded with a bounded inflated size (16 MiB) instead of none",
            v => v.Kind == "honest-action-cost" ||
                 v.Kind == "allocation" && v.Datagram.Id == Packets.Client_InitData &&
                 v.Amount <= ModListDecodeAllocationLimit),
        ("F-9", "a sync opinion's list count is allocated before its items are read",
            v => v.Kind == "allocation" && v.Datagram.Id == Packets.Client_SyncInfo && v.Payload != null &&
                 4 * ClaimedListBytes(v.Payload) >= v.Amount - FuzzHarness.AllocBase),
        ("F-10", "a datagram without a handler on the unreliable channel is logged and the connection is kept",
            v => v.Kind == "log-flood" && v.Detail.Contains("log 'No handler for'")),
        ("F-11", "a packet with bytes left after its handler is logged and the connection is kept",
            v => v.Kind == "log-flood" && v.Detail.Contains("log 'Packet was not'")),
        ("F-12", "a PlayerCount command with the wrong previous map is logged and the connection is kept",
            v => v.Kind == "log-flood" && v.Detail.Contains("log 'Inconsistent player")),
        ("F-13", "a refused bootstrap settings upload is logged and the connection is kept",
            v => v.Kind == "log-flood" && v.Detail.Contains("log 'Bootstrap: refused a'")),
        // The server now aborts such a join point after MultiplayerServer.JoinPointTimeoutSeconds, far more loop steps
        // than the 64 datagrams the harness waits, so the harness still sees it open.
        ("F-14", "a join point its issuer never finishes blocks joiners and autosaves until the join point timeout",
            v => v.Kind == "join-point-left-open"),
        ("F-15", "commands for map ids the server does not hold each add a command file that every start reads",
            v => v.Kind == "command-log-map-ids"),
        // F-16 is fixed (final sweep L-14).
        // F-17 is fixed (fix/fuzz-wave1).
        ("F-18", "a trace transfer over 64 KiB cannot be relayed and drops the reference client",
            v => v.Kind == "handler-exception" && v.Detail.Contains("PacketSendException") &&
                 v.Detail.Contains("Client_Traces")),
        ("F-19", "a bootstrap server joins every connection that sends Client_JoinData and keeps the commands of the join for good",
            v => v.Kind == "bootstrap-command"),
        ("F-20", "the server remembers a color for every username that ever joined",
            v => v.Kind == "given-colors"),
        // F-21 is fixed (fix/fuzz-wave1).
    ];

    public static string? Match(Violation v) => All.FirstOrDefault(f => f.Matches(v)).Id;

    /// The largest preallocation a sync opinion's list counts claim beyond the bytes that follow them, as
    /// PacketReader.Bind(List) makes it (count times the item size), walking the opinion as SyncOpinion.Bind reads it.
    public static long ClaimedListBytes(byte[] payload)
    {
        long claimed = 0;
        var pos = 0;
        int? ReadInt()
        {
            if (pos + 4 > payload.Length) return null;
            var v = BitConverter.ToInt32(payload, pos);
            pos += 4;
            return v;
        }

        bool List(int itemSize, int limit, Func<bool>? item = null)
        {
            var n = ReadInt();
            if (n is not { } count || count < 0 || count > limit) return false;
            var left = payload.Length - pos;
            if ((long)count * Math.Max(itemSize, 4) > left)
            {
                claimed = Math.Max(claimed, (long)count * itemSize);
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                if (item != null) { if (!item()) return false; }
                else pos += 4;
            }
            return true;
        }

        if (ReadInt() == null) return 0; // startTick
        if (!List(4, PacketBuffer.DefaultMaxLength)) return claimed;
        if (!List(4, PacketBuffer.DefaultMaxLength)) return claimed;
        if (!List(16, PacketBuffer.DefaultMaxLength, () => ReadInt() != null && List(4, PacketBuffer.DefaultMaxLength)))
            return claimed;
        List(4, 1 << 21);
        return claimed;
    }
}
