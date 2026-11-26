using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Common.Multifaction;
using UnityEngine;
using Verse;
using Stats = Multiplayer.Client.AsyncTime.VisitLinkCensus.Stats;

namespace Multiplayer.Client.DebugUi
{
    /// <summary>
    /// The visit link in the debug panel: the record through VisitLinkRules.Describe, the groups, the digest and the
    /// census Stats. Reads only; nothing here writes state.
    /// </summary>
    internal static class VisitLinkSection
    {
        public static DebugLine[] Lines()
        {
            try
            {
                var links = Multiplayer.game?.worldComp?.visitLinks;
                var gameComp = Multiplayer.game?.gameComp;
                if (links == null || gameComp == null)
                    return [new("Visit link:", "No active session", Color.gray)];

                var state = links.State;
                var parts = VisitLinkRules.Describe(state).Split(';');
                string Part(string key) =>
                    parts.FirstOrDefault(p => p.StartsWith(key + "="))?.Substring(key.Length + 1) ?? "-";
                string OnOff(bool on) => on ? "on" : "off";

                var speeds = new SortedDictionary<int, byte>();
                foreach (var map in Find.Maps)
                    if (map.AsyncTime() is { } time)
                        speeds[map.uniqueID] = (byte)time.DesiredTimeSpeed;

                var groups = links.Index.Groups.Where(g => g.Length > 1).Select(g => string.Join(".", g)).ToList();

                return
                [
                    new("Switch:", $"visitLink {OnOff(gameComp.visitLink)}, async {OnOff(gameComp.asyncTime)}, " +
                                    $"multifaction {OnOff(gameComp.multifaction)}", Color.white),
                    new("Edges:", Part("e"), Color.white),
                    new("Held maps:", Part("h"), Color.white),
                    new("Dismissed:", Part("d"), Color.white),
                    new("Declined:", Part("c"), Color.white),
                    new("Requests:", Part("q"), Color.white),
                    new("Groups:", groups.Count == 0 ? "-" : string.Join(" | ", groups), Color.white),
                    new("Digest:", $"{VisitLinkRules.Digest(state, speeds)}", Color.white),
                    new("Census:", $"runs {Stats.Runs}, started {Stats.Started}, ended {Stats.Ended}, " +
                                   $"suspended {Stats.Suspended}, resumed {Stats.Resumed}, " +
                                   $"fixups {Stats.FixUps}, faults {Stats.Faults}, " +
                                   $"refused {Stats.SenderRefused}", Color.white),
                    new("Last end:", Stats.LastEndReason ?? "-", Color.white)
                ];
            }
            catch (Exception ex)
            {
                return [new("Visit link:", $"Error: {ex.Message}", Color.red)];
            }
        }

        public static float Draw(Func<DebugSection, float> drawSection) =>
            drawSection(new DebugSection("VISIT LINK", Lines()));
    }
}
