using System.Collections.Generic;

namespace Multiplayer.Common.Multifaction;

/// <summary>
/// The exact texts of the client log lines VL1 to VL6 (addendum 3.10). The client writes one line per event and none
/// per tick. An empty id list is written as '-'.
/// </summary>
public static class VisitLinkLog
{
    public const string SenderNotInPair = "VL6 sender not in pair for EndLink, KeepLink or LinkAgain";

    public static string Started(int hostMapId, int visitorFactionId, IEnumerable<int> homes, int speed) =>
        $"VL1 link started host={hostMapId} visitors={visitorFactionId} homes={Ids(homes)} speed={speed}";

    public static string Ended(int hostMapId, int visitorFactionId, string reason, int ranTicks) =>
        $"VL2 link ended host={hostMapId} visitors={visitorFactionId} reason={reason} ran={ranTicks}";

    public static string Suspended(int mapId) => $"VL3 link suspended map={mapId}";

    public static string Resumed(int mapId) => $"VL4 link resumed map={mapId}";

    public static string SpeedsDiffered(int speed, IEnumerable<int> mapIds) =>
        $"VL5 desired speeds differed in a group, set to {speed} maps={Ids(mapIds)}";

    private static string Ids(IEnumerable<int> ids)
    {
        var text = string.Join(",", ids);
        return text.Length == 0 ? "-" : text;
    }
}
