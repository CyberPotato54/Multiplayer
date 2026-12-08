using System;
using System.Collections.Generic;
using System.Globalization;
using Multiplayer.Harness.Shared;

namespace Multiplayer.Harness.Driver
{
    // Rule of Mp.cs: mod types appear only inside Mp method bodies.

    /// <summary>The check event every expect-* verb writes: check verb=&lt;verb&gt; ok=&lt;true|false&gt;
    /// text=&lt;what was expected and found&gt;. An expect-* verb never fails its step, because a failed step ends the
    /// run as an error in the plan.</summary>
    internal static class Checks
    {
        public static void Write(PlanRunner runner, string verb, bool ok, string text)
        {
            runner.Events.Write("check", ("verb", verb), ("ok", ok ? "true" : "false"), (EventLine.TextKey, text));
        }

        /// <summary>A precondition: not a check (the verdict counts no failed check for it), its own event. The text is the last field.</summary>
        public static void WritePrecondition(PlanRunner runner, string name, bool ok, string scope, string text)
        {
            runner.Events.Write("precondition", ("name", name), ("ok", ok ? "true" : "false"), ("scope", scope),
                (EventLine.TextKey, text));
        }
    }

    /// <summary>expect-allowed mapId factionId yes|no thingId,...: one check event per id. The check holds when the thing
    /// is spawned on the map and its presence in that faction's allowed set equals the answer.</summary>
    internal sealed class ExpectAllowedVerb : Verb
    {
        private readonly PlanRunner runner;

        public ExpectAllowedVerb(PlanRunner runner)
        {
            this.runner = runner;
        }

        public override void Begin(IReadOnlyList<string> args)
        {
            if (!Mp.Playing())
                throw new InvalidOperationException("expect-allowed needs a playing client, state is " + Mp.ClientState());
            var mapId = VerbArgs.Int("map id", args[0]);
            var factionId = VerbArgs.Int("faction id", args[1]);
            var expected = args[2] == "yes";
            var ids = new List<int>();
            foreach (var part in args[3].Split(','))
                ids.Add(VerbArgs.Int("thing id", part));
            var map = PodArgs.TryFindMap(mapId);
            if (map == null)
            {
                foreach (var id in ids)
                    Checks.Write(runner, "expect-allowed", false, "thing " + id.ToString(CultureInfo.InvariantCulture) +
                        ": no map " + mapId.ToString(CultureInfo.InvariantCulture));
                return;
            }
            var noSet = Mp.HasAllowedSet(map, factionId) ? "" : " (the faction has no allowed set on the map)";

            foreach (var id in ids)
            {
                var thing = PodArgs.FindThing(map, id);
                var text = "thing " + id.ToString(CultureInfo.InvariantCulture) + " on map " +
                           mapId.ToString(CultureInfo.InvariantCulture) + " for faction " +
                           factionId.ToString(CultureInfo.InvariantCulture) + ": expected " + (expected ? "allowed" : "not allowed");
                if (thing == null)
                {
                    Checks.Write(runner, "expect-allowed", false, text + ", found the thing not spawned");
                    continue;
                }
                var allowed = Mp.InAllowedSet(map, factionId, thing);
                Checks.Write(runner, "expect-allowed", allowed == expected,
                    text + ", found " + (allowed ? "allowed" : "not allowed") + noSet);
            }
        }
    }
}
