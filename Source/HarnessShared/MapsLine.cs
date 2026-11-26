using System.Globalization;
using System.Text;

namespace Multiplayer.Harness.Shared;

/// <summary>One map's reading: its tick count, its desired speed as the TimeSpeed number and the tick rate multiplier
/// of that speed.</summary>
public sealed record MapReading(int MapId, int Ticks, int Speed, double Rate);

/// <summary>The driver's "maps timer=&lt;t&gt; m&lt;id&gt;=&lt;ticks&gt;:&lt;speed&gt;:&lt;rate&gt; ..." event.</summary>
public static class MapsLine
{
    public const string EventName = "maps";

    public static (string Key, string Value)[] Fields(int timer, IReadOnlyList<MapReading> maps)
    {
        var fields = new (string Key, string Value)[maps.Count + 1];
        fields[0] = ("timer", timer.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < maps.Count; i++)
        {
            var m = maps[i];
            var value = new StringBuilder()
                .Append(m.Ticks.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(m.Speed.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(m.Rate.ToString("0.##", CultureInfo.InvariantCulture)).ToString();
            fields[i + 1] = ("m" + m.MapId.ToString(CultureInfo.InvariantCulture), value);
        }
        return fields;
    }

    public static bool TryParse(HarnessEvent e, out int timer, out IReadOnlyList<MapReading> maps)
    {
        timer = 0;
        maps = Array.Empty<MapReading>();
        if (e.Name != EventName)
            return false;
        var t = e.GetInt("timer");
        if (t == null)
            return false;

        var list = new List<MapReading>();
        foreach (var f in e.Fields)
        {
            if (f.Key == "timer")
                continue;
            if (f.Key.Length < 2 || f.Key[0] != 'm'
                || !int.TryParse(f.Key.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                return false;
            var parts = f.Value.Split(':');
            if (parts.Length != 3
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var speed)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var rate))
                return false;
            list.Add(new MapReading(id, ticks, speed, rate));
        }
        timer = t.Value;
        maps = list;
        return true;
    }
}
