using System.IO.Compression;
using System.Text;
using Multiplayer.Common;

namespace Tests;

/// <summary>Builds the save a bootstrap client uploads: a replay zip with an info file and one world save.</summary>
public static class BootstrapSaves
{
    /// <summary>The mpGameComp element as the game writes it: timeControl only when it is not the first mode.</summary>
    public static string GameComp(bool asyncTime, bool multifaction, TimeControl timeControl = TimeControl.EveryoneControls) =>
        "<mpGameComp>" +
        $"<asyncTime>{asyncTime}</asyncTime>" +
        $"<multifaction>{multifaction}</multifaction>" +
        (timeControl == TimeControl.EveryoneControls ? "" : $"<timeControl>{timeControl}</timeControl>") +
        "<nextSessionId>1</nextSessionId><visitLink>True</visitLink>" +
        "</mpGameComp>";

    /// <summary>A world save with this text where the game writes mpGameComp.</summary>
    public static string World(string gameComp, string beforeGameComp = "") =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
        "<savegame>\n" +
        "  <meta><gameVersion>1.6.4633 rev1261</gameVersion><modIds><li>ludeon.rimworld</li></modIds></meta>\n" +
        "  <game>\n" +
        "    <currentMapIndex>0</currentMapIndex>\n" +
        $"    {beforeGameComp}{gameComp}\n" +
        "    <info><permadeathMode>False</permadeathMode></info>\n" +
        "    <world><info><name>Test</name></info></world>\n" +
        "    <maps />\n" +
        "  </game>\n" +
        "</savegame>\n";

    public static byte[] Info(bool asyncTime, bool multifaction) => ReplayInfo.Write(new ReplayInfo
    {
        name = "Test",
        protocol = MpVersion.Protocol,
        playerFaction = 16,
        spectatorFaction = 17,
        sections = [new ReplaySection(0, 0)],
        rwVersion = "1.6.4633 rev1261",
        modIds = ["ludeon.rimworld"],
        modNames = ["Core"],
        asyncTime = asyncTime,
        multifaction = multifaction
    });

    /// <summary>A zip of the entries with non-null content.</summary>
    public static byte[] Zip(byte[]? info, string? world)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            if (world != null) Add(zip, BootstrapUploadCheck.WorldEntry, Encoding.UTF8.GetBytes(world));
            if (info != null) Add(zip, BootstrapUploadCheck.InfoEntry, info);
        }

        return stream.ToArray();
    }

    /// <summary>The save a game makes when it hosts with these rules.</summary>
    public static byte[] With(bool asyncTime, bool multifaction, TimeControl timeControl = TimeControl.EveryoneControls) =>
        Zip(Info(asyncTime, multifaction), World(GameComp(asyncTime, multifaction, timeControl)));

    public static byte[] With(BootstrapWorldRules rules) => With(rules.AsyncTime, rules.Multifaction, rules.TimeControl);

    // A zip entry stores its time. A fixed one gives the same bytes at every run, which the fuzzer's replay of a seed
    // needs.
    private static readonly DateTimeOffset EntryTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static void Add(ZipArchive zip, string name, byte[] data)
    {
        var entry = zip.CreateEntry(name);
        entry.LastWriteTime = EntryTime;
        using var stream = entry.Open();
        stream.Write(data, 0, data.Length);
    }
}
