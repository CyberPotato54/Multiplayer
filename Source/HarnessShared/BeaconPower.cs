using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>The power of the economy seed's trade beacon (ledger ruling A93 b). A dark beacon reads stock as empty
/// (every line has groups=0), so a trade seed whose beacon is unpowered is refused before a run starts on it. The seed
/// powers the beacon with a vanometric power cell: it burns no fuel, so the beacon stays lit however many ticks pass
/// (the wood-fired generator of the first seeds ran dry near map tick 204,650). A Cassandra solar flare still cuts the
/// power for its duration.</summary>
public static class BeaconPower
{
    /// <summary>The Core def the seed builder places next to the beacon: CompPowerPlant at -1000 W, no fuel, size
    /// 1 by 2, transmitsPower.</summary>
    public const string PowerDefName = "VanometricPowerCell";

    /// <summary>The seed fact that tells whether the beacon was powered in the run's last saved map. The facts verb
    /// writes it; the economy scenarios that use the beacon require it to be true.</summary>
    public const string FactKey = "beaconPowered";

    public const string BeaconDefName = "OrbitalTradeBeacon";

    /// <summary>PowerConnectionMaker.ConnectMaxDist: a transmitter connects a connector that lies within this many
    /// cells of it.</summary>
    public const int ConnectMaxDist = 6;

    /// <summary>The seed builder accepts a spot whose footprint has a cell within this distance of the beacon. The
    /// reach of the game is 6 cells, so the margin is two cells.</summary>
    public const float PowerCellReach = 4f;

    /// <summary>The Thing id of the beacon: its def name and the number the seed bound as aBeacon.</summary>
    public static string BeaconName(string beaconId) => BeaconDefName + beaconId;

    /// <summary>The saved powerOn of the beacon in a map's save text: the field is left out while the trader is on (its
    /// default is true) and written False while it is off. Null when the map holds no beacon of that id. An unreadable
    /// text throws InvalidDataException.</summary>
    public static bool? PowerOn(string mapXml, string beaconId)
    {
        XDocument doc;
        try
        {
            doc = XDocument.Parse(mapXml);
        }
        catch (XmlException e)
        {
            throw new InvalidDataException("the saved map is not readable: " + e.Message);
        }

        var name = BeaconName(beaconId);
        var beacon = doc.Descendants("thing").FirstOrDefault(t =>
            (string?)t.Element("def") == BeaconDefName && (string?)t.Element("id") == name);
        if (beacon == null) return null;
        return (string?)beacon.Element("powerOn") != "False";
    }

    /// <summary>A text when the seed's beacon is not known to be powered (the fact is false, missing or anything but
    /// true), else null. The text names the beacon and the map.</summary>
    public static string? Refusal(string seed, string? powered, string? beaconId, string? mapId)
    {
        if (powered == "true") return null;
        var beacon = beaconId == null ? BeaconDefName : BeaconName(beaconId);
        var map = mapId == null ? "the colony map" : "map " + mapId;
        var state = powered == null ? "has no " + FactKey + " fact" : $"has {FactKey}={powered}";
        return $"the beacon {beacon} on {map} of seed {seed} is not powered ({state}): a dark beacon reads every " +
               "stock as empty; build the seed again (the seed builder powers the beacon with a " + PowerDefName +
               ") and run facts on the run that saved it";
    }
}
