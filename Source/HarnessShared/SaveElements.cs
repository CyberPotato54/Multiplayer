using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Multiplayer.Harness.Shared;

/// <summary>The elements of a canonical save and their hashes (G60). Pure: System.Xml and System.Security.Cryptography
/// only, so the paths and the file format are tested without the game.</summary>
public static class SaveElements
{
    /// <summary>Paths in document order with the UTF-8 of each node's OuterXml, the session bytes last. A document
    /// without a game node, or a map without a uniqueID, is an InvalidDataException: it would otherwise hash to
    /// paths that two broken saves share. Of first removes the local fields from doc in place (DropLocalFields).
    /// </summary>
    public static IReadOnlyList<KeyValuePair<string, byte[]>> Of(XmlDocument doc, byte[] session)
    {
        DropLocalFields(doc);
        var result = new List<KeyValuePair<string, byte[]>>();
        var game = doc.DocumentElement?["game"];
        if (game == null)
            throw new InvalidDataException("the save document has no game node");
        var counts = new Dictionary<string, int>();
        foreach (var child in Elements(game))
        {
            if (child.Name == "world")
            {
                var worldCounts = new Dictionary<string, int>();
                foreach (var grandChild in Elements(child))
                    Add(result, worldCounts, "world", grandChild);
            }
            else if (child.Name == "maps")
            {
                var mapNumber = 0;
                foreach (var map in Elements(child))
                {
                    mapNumber++;
                    var id = map["uniqueID"]?.InnerText ??
                             throw new InvalidDataException(
                                 "map " + mapNumber + " of the save document has no uniqueID");
                    var mapCounts = new Dictionary<string, int>();
                    foreach (var mapChild in Elements(map))
                        Add(result, mapCounts, "maps/" + id, mapChild);
                }
            }
            else
            {
                Add(result, counts, "game", child);
            }
        }
        result.Add(new KeyValuePair<string, byte[]>("session", session));
        return result;
    }

    // The archives of a save: the current faction's History under game and, with several factions, each other
    // faction's History in MultiplayerWorldComp.factionData. Explicit paths, so the maps are not searched.
    private const string ArchivedMessages =
        "/savegame/game/history/archive/archivables/li[@Class='Message'] | " +
        "/savegame/game/world/mpWorldComp/factionData/values/li/history/archive/archivables/li[@Class='Message']";

    private static readonly string[] LocalMessageFields = { "startingTime", "startingFrame" };

    /// <summary>Removes, in place, the fields of the save that hold one instance's real-time reading or its own view,
    /// so the hashes and a dump written after Of describe one document. Four fields today.
    /// game/info/realPlayTimeInteracting is the real frame time Verse.GameInfo.GameInfoUpdate adds while input
    /// arrived in the last 90 s; no tick reads it.
    /// game/letterStack/letters (Verse.LetterStack.ExposeData, LookMode.Reference) is the list each client shows: with
    /// several factions LetterStackReceiveOnlyMyFaction removes the letters of the other factions on each client and
    /// Client/Patches/Letters.cs closes some while simulating, so the list differs between in-sync clients. The
    /// sibling letterQueue (delayed letters, LookMode.Deep) is touched by no fork code, holds simulation state and
    /// stays hashed, and so does every letter in the archive under game/history, with one limit: the archive culls by
    /// Letter.CanCullArchivedNow, which reads each client's own letter list, so once a faction's archive holds more
    /// than 200 cullable entries, different clients can cull different letters and its history can differ by design.
    /// startingTime and startingFrame of an archived message (Verse.Message.ExposeData; set by Message.ResetTimer from
    /// RealTime.LastRealTime and RealTime.frameCount) are real-time readings. startingTime times the fade and feeds
    /// Message.Expired; startingFrame serves only the same-frame repeat check in Messages.AcceptsMessage. A tick sees
    /// either one only through live messages: in Messages.AcceptsMessage and in the archive's cull
    /// (Message.CanCullArchivedNow through Messages.IsLive). They are removed from the messages of game/history and of
    /// each faction's history under world/mpWorldComp, and the message's def, ID, text, startingTick, lookTargets and
    /// quest stay hashed. Every effect of those reads stays hashed: the archive's entries, the message ID counter and
    /// startingTick. Without the node each element equals the game's form for the field's default. The other fields
    /// of these elements stay hashed. A field joins this list only when it is local to an instance by the code's own
    /// reading, is never simulation state, and every effect a tick derives from it stays hashed. Each field needs
    /// the lead's approval and a test showing that a sibling field in the same element still changes the hash.
    /// </summary>
    public static void DropLocalFields(XmlDocument doc)
    {
        var info = doc.DocumentElement?["game"]?["info"];
        var playTime = info?["realPlayTimeInteracting"];
        if (playTime != null)
            info!.RemoveChild(playTime);
        var letters = doc.DocumentElement?["game"]?["letterStack"]?["letters"];
        letters?.ParentNode?.RemoveChild(letters);
        var messages = doc.SelectNodes(ArchivedMessages);
        if (messages == null)
            return;
        foreach (XmlElement message in messages)
            foreach (var name in LocalMessageFields)
                if (message[name] is { } field)
                    message.RemoveChild(field);
    }

    private static IEnumerable<XmlElement> Elements(XmlNode node)
    {
        foreach (XmlNode child in node.ChildNodes)
            if (child is XmlElement element)
                yield return element;
    }

    // A repeated name under one parent gets [<i>] from its second occurrence on.
    private static void Add(List<KeyValuePair<string, byte[]>> result, Dictionary<string, int> counts, string parent,
        XmlElement element)
    {
        counts.TryGetValue(element.Name, out var seen);
        counts[element.Name] = seen + 1;
        var name = seen == 0 ? element.Name : element.Name + "[" + seen + "]";
        result.Add(new KeyValuePair<string, byte[]>(parent + "/" + name, Encoding.UTF8.GetBytes(element.OuterXml)));
    }

    /// <summary>One "path sha256-hex" line per element, each ended by a line feed.</summary>
    public static string ShaFile(IReadOnlyList<KeyValuePair<string, byte[]>> elements)
    {
        var text = new StringBuilder();
        using var sha = SHA256.Create();
        foreach (var element in elements)
        {
            text.Append(element.Key).Append(' ');
            foreach (var b in sha.ComputeHash(element.Value))
                text.Append(b.ToString("x2"));
            text.Append('\n');
        }
        return text.ToString();
    }

    /// <summary>Path and hex of each line, in file order. Blank lines are skipped.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ReadSha(string text)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0)
                continue;
            var space = line.LastIndexOf(' ');
            if (space < 0)
                continue;
            result.Add(new KeyValuePair<string, string>(line.Substring(0, space), line.Substring(space + 1)));
        }
        return result;
    }
}
