using System.Text.Json;
using Multiplayer.Common;
using Multiplayer.Common.Networking.Packet;

namespace Tests;

// Item 3: modlist.json, the file the mods export command writes.
[TestFixture]
public class ModListJsonTest
{
    private static ClientInitDataPacket.ModData Mod(string name, string id, ulong workshop,
        ClientInitDataPacket.ModSource source, int files = 0) =>
        new()
        {
            name = name, packageIdNonUnique = id, publishedFileId = workshop, source = source,
            files = Enumerable.Range(0, files).Select(i => new ClientInitDataPacket.ModFile { path = $"Defs/{i}.xml" }).ToList()
        };

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Test]
    public void Build_WritesTheListWithItsHashAndPinDate()
    {
        var json = ModListJson.Build("1.6.4633", "abcdef0123456789", new DateTime(2026, 11, 14, 19, 2, 11, DateTimeKind.Utc),
        [
            Mod("Core", "ludeon.rimworld", 0, ClientInitDataPacket.ModSource.OfficialModsFolder),
            Mod("Harmony", "brrainz.harmony", 2009463077, ClientInitDataPacket.ModSource.SteamWorkshop, 3),
            Mod("My mod", "me.mymod", 0, ClientInitDataPacket.ModSource.ModsFolder),
        ]);
        var root = Parse(json);
        Assert.That(root.GetProperty("format").GetInt32(), Is.EqualTo(1));
        Assert.That(root.GetProperty("rwVersion").GetString(), Is.EqualTo("1.6.4633"));
        Assert.That(root.GetProperty("listHash").GetString(), Is.EqualTo("abcdef0123456789"));
        Assert.That(root.GetProperty("pinnedUtc").GetString(), Is.EqualTo("2026-11-14T19:02:11Z"));
        var mods = root.GetProperty("mods");
        Assert.That(mods.GetArrayLength(), Is.EqualTo(3));
        Assert.That(mods[1].GetProperty("name").GetString(), Is.EqualTo("Harmony"));
        Assert.That(mods[1].GetProperty("packageId").GetString(), Is.EqualTo("brrainz.harmony"));
        Assert.That(mods[1].GetProperty("workshopId").GetString(), Is.EqualTo("2009463077"));
        Assert.That(mods[1].GetProperty("source").GetString(), Is.EqualTo("Workshop"));
        Assert.That(mods[1].GetProperty("files").GetInt32(), Is.EqualTo(3));
        Assert.That(mods[0].GetProperty("source").GetString(), Is.EqualTo("Official"));
        Assert.That(mods[2].GetProperty("source").GetString(), Is.EqualTo("Mods folder"));
        Assert.That(mods[2].GetProperty("workshopId").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void Build_WithoutAPin_HasANullPinDate_AndEmptyListIsAnEmptyArray()
    {
        var root = Parse(ModListJson.Build("1.6.4633", "", null, []));
        Assert.That(root.GetProperty("pinnedUtc").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(root.GetProperty("mods").GetArrayLength(), Is.EqualTo(0));
    }

    [Test]
    public void Build_EscapesNamesThatCarryQuotesBackslashesAndControlCharacters()
    {
        var name = "Evil \"quote\" \\ back\nline\u0007 <b>";
        var root = Parse(ModListJson.Build("1.6", "h", null, [Mod(name, "x.y", 1, ClientInitDataPacket.ModSource.SteamWorkshop)]));
        Assert.That(root.GetProperty("mods")[0].GetProperty("name").GetString(), Is.EqualTo(name));
    }
}
