using System;
using Multiplayer.Client.Factions;
using RimWorld;

namespace Multiplayer.Client.Util;

public class MpScope : IDisposable
{
    private Action end;

    public void Dispose()
    {
        end();
    }

    public static MpScope Create(Action begin, Action end)
    {
        begin();
        return new MpScope { end = end  };
    }

    /// <summary>Makes f the player faction for the scope: Faction.OfPlayer and Current.Game's faction components
    /// (research, story watcher, history, storyteller, policies). The end puts back the faction that was pushed over and
    /// its components. A push of Faction.OfPlayer alone left the components of whichever faction the PC had set, so code
    /// outside a tick or a command, such as the colony creation's long event, wrote into each PC's own faction (A157).
    /// Forced, so a PC whose Faction.OfPlayer already is f still gets f's components. The maps' faction data stay as
    /// they are.</summary>
    public static MpScope PushFaction(Faction f)
    {
        return Create(() => FactionExtensions.PushFaction(null, f, force: true), () => FactionExtensions.PopFaction());
    }
}
