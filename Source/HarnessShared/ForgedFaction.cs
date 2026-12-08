using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The ids the harness verb `forge-set-faction` moves the local player into, past the interface, to test the server's
/// judgement of a move into a faction (FactionIdRules): what a modified client could send. The pick is a pure rule so a
/// test holds it; the driver reads the world's faction list and counter and sends the packet.
///
/// npc: an NPC faction that exists (the list of the join point holds it as not a player faction): the server refuses it.
/// stale: an id below the world's id counter that no faction holds (it was handed out and is gone, or never was): the
/// server refuses it when its list holds the world's factions. high: far above the counter: the server refuses it
/// (above the counter plus its window), where a server without the list accepts it up to 100,000 above the highest
/// colony it knows.
/// </summary>
public static class ForgedFaction
{
    public const string Npc = "npc", Stale = "stale", High = "high";

    public static readonly IReadOnlyList<string> Kinds = [Npc, Stale, High];

    /// <summary>How far above the counter the `high` id lies: twice the server's window of 10,000
    /// (FactionIdRules.MaxNewIdGapFromCounter), and far below the 100,000 of the 0.1.2 rule above the highest known id.</summary>
    public const int HighGap = 20000;

    public static string? Check(IReadOnlyList<string> args)
    {
        if (args.Count != 1)
            return $"forge-set-faction takes 1 arguments, got {args.Count}";
        return Kinds.Contains(args[0])
            ? null
            : $"forge-set-faction: the kind must be one of {string.Join(", ", Kinds)}, got '{args[0]}'";
    }

    /// <summary>The id to send for the kind, or null with the reason. `listed` holds the loadID of every faction of the
    /// world, `npcs` those that are not player factions.</summary>
    public static int? Pick(string kind, int counter, IReadOnlyCollection<int> listed, IReadOnlyCollection<int> npcs,
        out string? refusal)
    {
        refusal = null;
        if (counter < 0)
        {
            refusal = "the world's faction id counter could not be read";
            return null;
        }

        switch (kind)
        {
            case Npc:
                if (npcs.Count == 0)
                {
                    refusal = "the world holds no NPC faction";
                    return null;
                }

                return npcs.Min();
            case Stale:
                var held = new HashSet<int>(listed);
                for (var id = counter - 1; id >= 0; id--)
                    if (!held.Contains(id))
                        return id;
                refusal = $"no faction id below the counter {counter} is free: the world has no gap, so a stale id cannot be forged";
                return null;
            case High:
                if ((long)counter + HighGap > int.MaxValue)
                {
                    refusal = $"the counter {counter} leaves no room for an id {HighGap} above it";
                    return null;
                }

                return counter + HighGap;
            default:
                refusal = $"unknown kind '{kind}'";
                return null;
        }
    }
}
