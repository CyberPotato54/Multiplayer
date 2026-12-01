#nullable enable
using System.Collections.Generic;
using Multiplayer.Client.Factions;
using Multiplayer.Common.Exchange;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace Multiplayer.Client.Persistent;

/// <summary>
/// S9: the arrival action of a gift by pod. It lands the pods as the vanilla action does and carries the sender's faction
/// and a short note, so the colony that receives the pods gets a letter. The two fields are saved, so a join point or a
/// reload with pods in flight keeps them. Its sender is stamped by the launch command from the command's own faction
/// (PodGiftPatches), never taken from the payload.
/// </summary>
public class TransportersArrivalAction_LandWithNote : TransportersArrivalAction_LandInSpecificCell
{
    public int senderFactionId = -1;
    public string note = "";

    // Scribe_Deep builds the action with no arguments.
    public TransportersArrivalAction_LandWithNote()
    {
    }

    public TransportersArrivalAction_LandWithNote(MapParent mapParent, IntVec3 cell, Rot4 rotation, bool landInShuttle,
        int senderFactionId, string note) : base(mapParent, cell, rotation, landInShuttle)
    {
        this.senderFactionId = senderFactionId;
        this.note = note;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref senderFactionId, "senderFactionId", -1);
        Scribe_Values.Look(ref note, "note", "");
    }

    // Runs in the world tick on every client. The landing empties the pods, so the contents are read first.
    public override void Arrived(List<ActiveTransporterInfo> transporters, PlanetTile tile)
    {
        var contents = GiftLetter.Snapshot(transporters);
        base.Arrived(transporters, tile);
        GiftLetter.Send(mapParent, cell, senderFactionId, note, contents);
    }
}

/// <summary>What the pods carried, in a form that does not depend on the order of the pods.</summary>
public sealed class GiftContents
{
    public readonly Dictionary<string, (string label, int count)> Kinds = new();
    public int Colonists;
}

/// <summary>
/// The letter of a gift by pod. It reads the action's two saved fields, the pods' contents and the routing owner of the
/// map, never the viewer: no random number, no current map, no local faction. The letter takes a letter id from the
/// world's counter, so every client makes it in the same tick order; the recipient's faction context puts it in the
/// recipient's archive and stack only (ArchiveRouting rule 1).
/// </summary>
public static class GiftLetter
{
    public static GiftContents Snapshot(List<ActiveTransporterInfo> transporters)
    {
        var contents = new GiftContents();
        foreach (var transporter in transporters)
            foreach (var thing in transporter.innerContainer)
            {
                if (thing is Pawn { RaceProps.Humanlike: true })
                {
                    contents.Colonists++;
                    continue;
                }

                var key = thing.def.defName;
                contents.Kinds.TryGetValue(key, out var known);
                contents.Kinds[key] = (thing.def.label ?? key, known.count + thing.stackCount);
            }

        return contents;
    }

    public static void Send(MapParent? mapParent, IntVec3 cell, int senderFactionId, string note, GiftContents contents)
    {
        var map = mapParent?.Map;
        if (map == null) return;

        var recipient = MapRouting.OwnerOf(map);
        if (recipient == null) return;

        var sender = Find.FactionManager.GetById(senderFactionId);
        if (sender == null || sender == recipient) return;

        var items = new List<(string defName, string label, int count)>();
        foreach (var kind in contents.Kinds)
            items.Add((kind.Key, kind.Value.label, kind.Value.count));

        var label = GiftTexts.Label(sender.Name);
        var text = GiftTexts.Text(sender.Name, GiftTexts.Contents(items, contents.Colonists), GiftNoteRule.Clean(note));

        FactionContext.Push(recipient, force: true);
        try
        {
            var letter = LetterMaker.MakeLetter(label, text, LetterDefOf.PositiveEvent, new LookTargets(cell, map), sender);
            Find.LetterStack.ReceiveLetter(letter);
        }
        finally
        {
            FactionContext.Pop();
        }
    }
}
