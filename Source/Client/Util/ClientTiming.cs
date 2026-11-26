using System.Linq;
using Multiplayer.Common;

namespace Multiplayer.Client.Util;

/// <summary>Glue for the client timing lines L511 to L514 (plan mt-exp1). The lines go to the game log only in a
/// session on a standalone server.</summary>
internal static class ClientTiming
{
    /// <summary>The tick accumulator behind L514. It always runs, because the -replay benchmark has no server.</summary>
    public static readonly TickTimes Ticks = new TickTimes();

    public static bool LinesOn => Multiplayer.session?.ConnectedToStandaloneServer == true;

    /// <summary>The size of the snapshot before compression: the game, the session and every map.</summary>
    public static long RawBytes(GameDataSnapshot snapshot) =>
        (long)snapshot.GameData.Length + snapshot.SessionData.Length + snapshot.MapData.Values.Sum(m => (long)m.Length);

    public static void Log(string line)
    {
        if (LinesOn)
            MpLog.Log(line);
    }
}
