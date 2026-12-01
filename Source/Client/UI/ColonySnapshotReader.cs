#nullable enable
using Multiplayer.Common.Social;
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Presence;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// Reads one ColonySnapshot for each player colony from its home map, for the While you were away window and for the
/// memory file. It runs only in the interface and reads cached lists: the free humans of the colony's own faction (the
/// free colonists list is the viewer's faction's, so another colony's map would count the wrong pawns), the graves that hold a
/// corpse, the saved map tick, the hold record and the size of the message archive. It reads no wealth and recounts nothing.
/// </summary>
public static class ColonySnapshotReader
{
    private const int FailedKey = 0x43530001;
    private const long TicksPerDay = 60000;

    /// <summary>The snapshots, or an empty list outside the interface or when nothing can be read.</summary>
    public static List<ColonySnapshot> Read()
    {
        var result = new List<ColonySnapshot>();
        if (Multiplayer.Client == null || !Multiplayer.InInterface || Current.ProgramState != ProgramState.Playing)
            return result;

        try
        {
            var spectator = Multiplayer.WorldComp.spectatorFaction;
            var own = Multiplayer.RealPlayerFaction;
            foreach (var faction in Find.FactionManager.AllFactions)
            {
                if (!faction.IsPlayer || faction == spectator) continue;

                // The home map: the settlement map with the lowest id, as the Who is on window picks it.
                var home = Find.WorldObjects.Settlements
                    .Where(s => s.Faction == faction && s.HasMap)
                    .Select(s => s.Map)
                    .OrderBy(m => m.uniqueID)
                    .FirstOrDefault();
                if (home == null) continue;

                var graves = 0;
                var list = home.listerThings.ThingsInGroup(ThingRequestGroup.Grave);
                for (var i = 0; i < list.Count; i++)
                    if (list[i] is Building_Grave grave && grave.HasCorpse)
                        graves++;

                var age = (int)Math.Min(int.MaxValue, home.AsyncTime().mapTicks / TicksPerDay);
                var history = faction == own ? Find.Archive.ArchivablesListForReading.Count : 0;
                result.Add(new ColonySnapshot(faction.loadID, PlayerText.Show(faction.Name), home.mapPawns.FreeHumanlikesOfFaction(faction).Count, graves, age,
                    HeldMaps.IsHeld(home), history));
            }
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"Reading the colony snapshots failed: {e}", FailedKey);
            result.Clear();
        }

        return result;
    }
}
