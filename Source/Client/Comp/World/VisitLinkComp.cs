using System.Collections.Generic;
using Multiplayer.API;
using Multiplayer.Client.AsyncTime;
using Multiplayer.Client.Util;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client;

/// <summary>
/// The visit link record of the world and its derived group index. MultiplayerWorldComp.ExposeData saves it after the
/// faction data. The index is never saved: it rebuilds from the record's Revision, which the load raises.
/// </summary>
public sealed class VisitLinkComp
{
    public readonly VisitLinkState State = new();
    public readonly VisitLinkIndex Index;

    // The five saved lists. They hold values only while Expose runs.
    private List<int> edges, dismissed, declined, held, requests;

    public VisitLinkComp()
    {
        Index = new VisitLinkIndex(State);
    }

    public int[] GroupOf(int mapId) => Index.GroupOf(mapId);

    // The three intent methods (addendum 3.5, Task 24). None has a Map argument, so each travels as a world command and
    // runs in AsyncWorldTimeComp.ExecuteCmd with the command's faction pushed: Faction.OfPlayer is the sender's
    // faction there. Each writes intent through the rules' writers and the census carries it out, so none changes a
    // group or rebuilds the index. SyncDictMultiplayer resolves the target to the world's one comp.

    /// <summary>The host's End declines the pair, the visitor's dismisses it. The higher value wins.</summary>
    [SyncMethod]
    public void EndLink(int hostMapId, int visitorFactionId)
    {
        if (!HostFactionOf(hostMapId, out var hostFactionId)) return;
        var by = VisitLinkRules.CanEnd(hostFactionId, visitorFactionId, Faction.OfPlayer.loadID);
        if (by == 0)
        {
            VisitLinkCensus.Stats.SenderRefused++;
            MpLog.Log(VisitLinkLog.SenderNotInPair);
            return;
        }

        VisitLinkRules.RequestEnd(State, new VisitKey(hostMapId, visitorFactionId), by);
    }

    /// <summary>The host's Keep: the running time starts over.</summary>
    [SyncMethod]
    public void KeepLink(int hostMapId, int visitorFactionId)
    {
        if (!HostFactionOf(hostMapId, out var hostFactionId)) return;
        if (!VisitLinkRules.CanKeep(hostFactionId, Faction.OfPlayer.loadID))
        {
            VisitLinkCensus.Stats.SenderRefused++;
            MpLog.Log(VisitLinkLog.SenderNotInPair);
            return;
        }

        VisitLinkRules.Keep(State, new VisitKey(hostMapId, visitorFactionId));
    }

    /// <summary>The host takes back its End: the decline goes and the next census may link the pair.</summary>
    [SyncMethod]
    public void LinkAgain(int hostMapId, int visitorFactionId)
    {
        if (!HostFactionOf(hostMapId, out var hostFactionId)) return;
        if (!VisitLinkRules.CanKeep(hostFactionId, Faction.OfPlayer.loadID))
        {
            VisitLinkCensus.Stats.SenderRefused++;
            MpLog.Log(VisitLinkLog.SenderNotInPair);
            return;
        }

        VisitLinkRules.LinkAgain(State, new VisitKey(hostMapId, visitorFactionId));
    }

    // The loadID of the host map's parent faction, or -1 for a map without one, which no sender matches. False when the
    // map is gone: the call then ends without a log line.
    private static bool HostFactionOf(int hostMapId, out int hostFactionId)
    {
        foreach (var map in Find.Maps)
        {
            if (map.uniqueID != hostMapId) continue;
            hostFactionId = map.ParentFaction?.loadID ?? -1;
            return true;
        }

        hostFactionId = -1;
        return false;
    }

    // The world comp is read with Scribe_Deep in LoadingVars, so this also runs in ResolvingCrossRefs and
    // PostLoadInit. A list reads empty there, so only Saving writes the record and only LoadingVars reads it. Read
    // replaces the state.
    public void Expose()
    {
        if (Scribe.mode != LoadSaveMode.Saving && Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (Scribe.mode == LoadSaveMode.Saving)
        {
            var saved = VisitLinkStateCodec.Write(State);
            edges = new List<int>(saved.Edges);
            dismissed = new List<int>(saved.Dismissed);
            declined = new List<int>(saved.Declined);
            held = new List<int>(saved.Held);
            requests = new List<int>(saved.Requests);
        }

        Scribe_Collections.Look(ref edges, "visitEdges", LookMode.Value);
        Scribe_Collections.Look(ref dismissed, "visitDismissed", LookMode.Value);
        Scribe_Collections.Look(ref declined, "visitDeclined", LookMode.Value);
        Scribe_Collections.Look(ref held, "visitHeld", LookMode.Value);
        Scribe_Collections.Look(ref requests, "visitRequests", LookMode.Value);

        // A save without the nodes reads null lists, which the codec reads as an empty record.
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            VisitLinkStateCodec.Read(State, new VisitLinkSaved(edges?.ToArray(), dismissed?.ToArray(),
                declined?.ToArray(), held?.ToArray(), requests?.ToArray()));

        edges = dismissed = declined = held = requests = null;
    }
}
