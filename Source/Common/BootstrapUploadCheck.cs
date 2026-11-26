using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Multiplayer.Common;

/// <summary>
/// Reads the world rules out of an uploaded save (a replay zip) and compares them with the server's.
///
/// The rules that count are the ones a game loads from the world save: Game.ExposeSmallComponents runs under the
/// game element and the mod reads mpGameComp there with Scribe_Deep.Look, which then reads asyncTime, multifaction and
/// timeControl with Scribe_Values.Look. Each lookup takes the first child element with that name. An IsNull or Class
/// attribute changes what is loaded, and a value the game cannot parse loads as the type's default. The game's parsers
/// (bool.Parse, Enum.Parse) also take spellings its writer never produces.
///
/// The check therefore takes only the one shape the game's writer produces, in which first child and only child are
/// the same element: one game under the root, one mpGameComp under it, in it one asyncTime and one multifaction that
/// read exactly True or False and at most one timeControl that reads exactly a member name, and no attribute on any of
/// them. Everything else is refused, so a save the check takes reads the same in a game.
/// </summary>
public static class BootstrapUploadCheck
{
    public const string InfoEntry = "info";
    public const string WorldEntry = "world/000_save";

    public const string NotASave = "The upload is not a save the server can read.";
    public const string NoInfo = "The upload has no info file.";
    public const string NoWorld = "The upload has no world save.";
    public const string NoWorldRules = "The upload's world save has no multiplayer settings.";
    public const string InfoDiffers = "The upload's info file and its world save differ in async time or multifaction.";
    public const string NotUtf8 = "The upload's world save is not UTF-8 text.";
    public const string TooLarge = "The upload's world save is too large for the server to check.";
    public const string TooDeep = "The upload's world save is nested deeper than a save the game writes.";
    public const string OutOfMemory = "The server ran out of memory while it checked the upload.";

    // file is "world save" or "info file".
    public static string TooManyNames(string file) =>
        $"The upload's {file} holds more different names than a save the game writes.";

    public static string NameTooLong(string file) =>
        $"The upload's {file} holds a name longer than any name the game writes.";

    public static string TooManyAttributes(string file) =>
        $"The upload's {file} has an element with more attributes than a save the game writes.";

    public static string EntryTwice(string entry) => $"The upload holds the file {entry} more than once.";

    public static string Twice(string element) =>
        $"The upload's world save holds {element} more than once, so the server cannot tell which one a game would load.";

    public static string Missing(string element) =>
        $"The upload's world save has no {element} in its multiplayer settings. The game always writes it.";

    public static string HasAttribute(string element) =>
        $"The upload's world save has an attribute on {element}. The game writes none there, and an attribute can " +
        "change what a game loads.";

    public static string BadValue(string element, string allowed) =>
        $"The upload's world save has a value for {element} that the game does not write. The game writes {allowed}.";

    private const string BoolValues = "True or False";
    private const string TimeControlValues = "EveryoneControls, LowestWins or HostOnly";

    /// <summary>
    /// How many bytes of the unpacked world save the check reads at most. It reads the whole save, because a second
    /// game or mpGameComp element can stand anywhere. A new colony's world save is one or two megabytes.
    /// </summary>
    public const int DefaultMaxWorldBytes = 64 << 20;

    /// <summary>The info file holds the name, the sections and the mod list: a few kilobytes.</summary>
    public const int MaxInfoBytes = 1 << 20;

    /// <summary>
    /// The check refuses every node of the world save that stands this many levels or more below the root. Elements
    /// therefore nest 128 deep at most, the root counted, and the innermost element of 128 holds no text, comment or
    /// other node. A parser keeps state for every open element, so depth is memory. The game's saves nest 15 deep at
    /// most.
    /// </summary>
    public const int MaxDepth = 128;

    // The parser keeps every element and attribute name it has met, and all attributes of the element it stands on, so
    // these are memory too. The game's saves hold 862 different names at most, none longer than 45 characters, and one
    // attribute on an element at most (318 world and map saves of the rig's seeds).

    /// <summary>How many different element and attribute names a file of the upload may hold.</summary>
    public const int MaxNames = 50_000;

    /// <summary>How many characters a name may have.</summary>
    public const int MaxNameLength = 256;

    /// <summary>
    /// How many names the parser may take in for one node. The count holds every name the parser adds to its table
    /// for the node: the element's name, its attributes' names, prefixes, namespace URIs and processing instruction
    /// targets, and a prefixed name whole when the check asks for it. MaxNameLength applies to each of them.
    /// </summary>
    public const int MaxNamesPerNode = 64;

    // A rule's text is at most "EveryoneControls". Text beyond this length is never collected.
    private const int MaxRuleText = 32;

    /// <summary>
    /// Null when the save has the server's rules. Otherwise the reason the server does not take it, as sentences a
    /// player can read.
    /// </summary>
    public static string? Refusal(byte[] saveZip, BootstrapWorldRules server, int maxWorldBytes = DefaultMaxWorldBytes) =>
        Refusal(saveZip, server, out _, maxWorldBytes);

    /// <summary>
    /// As above. failure is the type of the exception that stopped the reading, for the server's log, and null when
    /// the reading did not stop on one.
    /// </summary>
    public static string? Refusal(byte[] saveZip, BootstrapWorldRules server, out Type? failure,
        int maxWorldBytes = DefaultMaxWorldBytes) =>
        Refusal(saveZip, server, maxWorldBytes, ReadWorldRules, out failure);

    // readWorld reads the rules out of the world save. Tests pass one that fails as the parser can.
    internal static string? Refusal(byte[] saveZip, BootstrapWorldRules server, int maxWorldBytes,
        Func<Stream, BootstrapWorldRules> readWorld, out Type? failure)
    {
        failure = null;
        ReplayInfo info;
        BootstrapWorldRules world;

        try
        {
            using var zip = new ZipArchive(new MemoryStream(saveZip, false), ZipArchiveMode.Read);

            // The seeding takes each of the two files by its name. With the name in the zip once, that is this entry.
            var infoEntries = zip.Entries.Where(e => e.FullName == InfoEntry).ToList();
            if (infoEntries.Count == 0) return NoInfo;
            if (infoEntries.Count > 1) return EntryTwice(InfoEntry);
            var worldEntries = zip.Entries.Where(e => e.FullName == WorldEntry).ToList();
            if (worldEntries.Count == 0) return NoWorld;
            if (worldEntries.Count > 1) return EntryTwice(WorldEntry);

            // The serializer returns null for a root marked nil.
            info = ReadInfo(infoEntries[0]) ?? throw new InvalidDataException("The info file has no content");

            using var stream = worldEntries[0].Open();
            world = readWorld(new CappedStream(stream, maxWorldBytes));
        }
        catch (WorldProblemException problem)
        {
            return problem.Message;
        }
        catch (CapException)
        {
            return TooLarge;
        }
        catch (DecoderFallbackException)
        {
            return NotUtf8;
        }
        // The bounds leave one costly shape: a single token of the world save, held whole by the parser. The worst
        // measured is 64 MiB of whitespace in the XML declaration, about 540 MB peak for the process. That fits the
        // server's 1 GiB, so this is not expected. The allocation that failed did not happen, and what the reading
        // held is garbage once this method returns.
        catch (OutOfMemoryException e)
        {
            failure = e.GetType();
            return OutOfMemory;
        }
        // Every other failure to read the upload means it is not a save: a broken zip, text that is not XML, an info
        // file the serializer cannot read. The upload is input from outside, so no failure of reading it may leave
        // this method as an exception. The type goes to the server's log; the message can quote the upload.
        catch (Exception e)
        {
            failure = e.GetType();
            return NotASave;
        }

        bool infoAsyncTime = info.asyncTime;
        if (infoAsyncTime != world.AsyncTime || info.multifaction != world.Multifaction)
            return InfoDiffers;

        var differences = server.DifferencesOf(world);
        return differences.Count == 0 ? null : string.Join(" ", differences);
    }

    // The server reads Saved/info.xml with ReplayInfo.Read, so the check reads the info file with it too. Before that
    // the file must parse with document type declarations refused, so that it cannot declare entities, and within the
    // bounds on names.
    private static ReplayInfo? ReadInfo(ZipArchiveEntry entry)
    {
        byte[] bytes;
        using (var stream = entry.Open())
        using (var copy = new MemoryStream())
        {
            try
            {
                new CappedStream(stream, MaxInfoBytes).CopyTo(copy);
            }
            catch (CapException)
            {
                throw new InvalidDataException("The info file is too large");
            }

            bytes = copy.ToArray();
        }

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, NameTable = new BoundedNames("info file")
        };
        using (var reader = XmlReader.Create(new MemoryStream(bytes, false), settings))
            while (Next(reader)) { }

        return ReplayInfo.Read(bytes);
    }

    /// <summary>
    /// The rules in savegame/game/mpGameComp of a world save, when it holds them in the one shape the game writes.
    /// Throws for any other shape and for text that is not well-formed UTF-8 XML without a document type declaration.
    /// </summary>
    public static BootstrapWorldRules ReadWorldRules(Stream worldSave)
    {
        // The save is decoded as UTF-8 here, with or without the byte order mark the game writes, and any byte
        // sequence that is not UTF-8 is an error. An XML declaration may name no other encoding. A parser that picks
        // the encoding itself then reads the same characters.
        var text = new StreamReader(worldSave, new UTF8Encoding(true, true), false);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = false,
            IgnoreProcessingInstructions = false,
            IgnoreWhitespace = false,
            NameTable = new BoundedNames("world save")
        };

        using var reader = XmlReader.Create(text, settings);

        while (Next(reader) && reader.NodeType != XmlNodeType.Element)
        {
            if (reader.NodeType != XmlNodeType.XmlDeclaration) continue;
            var encoding = reader.GetAttribute("encoding");
            if (encoding != null && !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
                throw new DecoderFallbackException("The declared encoding is not UTF-8");
        }

        if (reader.NodeType != XmlNodeType.Element) throw new XmlException("No root element");

        BootstrapWorldRules? rules = null;
        var games = 0;
        var comps = 0;

        // The root's children: the game enters the first one named game. The check wants it to be the only one.
        ForEachChild(reader, () =>
        {
            if (reader.Name != "game")
            {
                SkipChild(reader);
                return;
            }

            if (++games > 1) throw new WorldProblemException(Twice("game"));

            // The children of game: the mod loads the first one named mpGameComp.
            ForEachChild(reader, () =>
            {
                if (reader.Name != "mpGameComp")
                {
                    SkipChild(reader);
                    return;
                }

                if (++comps > 1) throw new WorldProblemException(Twice("mpGameComp"));
                rules = ReadGameComp(reader);
            });
        });

        // Anything after the root must still be well-formed, to the end of the file.
        while (Next(reader)) { }

        return rules ?? throw new WorldProblemException(NoWorldRules);
    }

    // On the start tag of mpGameComp. Leaves the reader after its end tag.
    private static BootstrapWorldRules ReadGameComp(XmlReader reader)
    {
        if (reader.HasAttributes) throw new WorldProblemException(HasAttribute("mpGameComp"));

        string? asyncTime = null, multifaction = null, timeControl = null;

        ForEachChild(reader, () =>
        {
            switch (reader.Name)
            {
                case "asyncTime":
                    ReadRule(reader, ref asyncTime, BoolValues);
                    break;
                case "multifaction":
                    ReadRule(reader, ref multifaction, BoolValues);
                    break;
                case "timeControl":
                    ReadRule(reader, ref timeControl, TimeControlValues);
                    break;
                default:
                    SkipChild(reader);
                    break;
            }
        });

        // The game writes asyncTime and multifaction into every save. It writes timeControl only when it is not the
        // first mode, and loads a missing one as the first mode.
        if (asyncTime == null) throw new WorldProblemException(Missing("asyncTime"));
        if (multifaction == null) throw new WorldProblemException(Missing("multifaction"));

        return new BootstrapWorldRules(
            ParseBool("asyncTime", asyncTime),
            ParseBool("multifaction", multifaction),
            timeControl == null ? TimeControl.EveryoneControls : ParseTimeControl(timeControl));
    }

    // On the start tag of one of the three rules. Its text goes into value. Leaves the reader after its end tag.
    private static void ReadRule(XmlReader reader, ref string? value, string allowed)
    {
        var name = reader.Name;
        if (value != null) throw new WorldProblemException(Twice(name));
        if (reader.HasAttributes) throw new WorldProblemException(HasAttribute(name));

        var text = new StringBuilder();
        if (reader.IsEmptyElement)
        {
            Next(reader);
        }
        else
        {
            Next(reader);
            while (reader.NodeType != XmlNodeType.EndElement)
            {
                // The game writes plain text. A child element, a comment or a CDATA section is not its writing.
                if (reader.NodeType is not (XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace))
                    throw new WorldProblemException(BadValue(name, allowed));

                // The text is taken in small pieces, so a very long one is refused without being held in memory.
                var piece = new char[MaxRuleText + 1];
                int read;
                while ((read = reader.ReadValueChunk(piece, 0, piece.Length)) > 0)
                {
                    text.Append(piece, 0, read);
                    if (text.Length > MaxRuleText) throw new WorldProblemException(BadValue(name, allowed));
                }

                Next(reader);
            }

            Next(reader);
        }

        value = text.ToString();
    }

    // bool.ToString writes True and False, and bool.Parse reads them back as themselves.
    private static bool ParseBool(string element, string text) => text switch
    {
        "True" => true,
        "False" => false,
        _ => throw new WorldProblemException(BadValue(element, BoolValues))
    };

    // Enum.ToString writes the member's name, and Enum.Parse reads that name back as the member.
    private static TimeControl ParseTimeControl(string text) => text switch
    {
        nameof(TimeControl.EveryoneControls) => TimeControl.EveryoneControls,
        nameof(TimeControl.LowestWins) => TimeControl.LowestWins,
        nameof(TimeControl.HostOnly) => TimeControl.HostOnly,
        _ => throw new WorldProblemException(BadValue("timeControl", TimeControlValues))
    };

    // On the start tag of an element the check does not look into. Leaves the reader after its end tag. It reads node
    // by node, so that the depth bound holds inside the element too.
    private static void SkipChild(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            Next(reader);
            return;
        }

        var depth = reader.Depth;
        while (Next(reader))
        {
            if (reader.Depth >= MaxDepth) throw new WorldProblemException(TooDeep);
            if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)
            {
                Next(reader);
                return;
            }
        }

        throw new XmlException("Unexpected end of the world save");
    }

    // On the start tag of an element. Calls onChild on the start tag of each child element; onChild must leave the
    // reader after that child's end tag. Leaves the reader after the element's own end tag.
    private static void ForEachChild(XmlReader reader, Action onChild)
    {
        if (reader.IsEmptyElement)
        {
            Next(reader);
            return;
        }

        Next(reader);
        while (reader.NodeType != XmlNodeType.EndElement)
        {
            if (reader.NodeType == XmlNodeType.None) throw new XmlException("Unexpected end of the world save");
            if (reader.NodeType == XmlNodeType.Element)
                onChild();
            else
                Next(reader);
        }

        Next(reader);
    }

    // Every read of the check goes through here. One Read parses one node, a start tag with all its attributes, so the
    // name table counts the names of one node from here to the next call.
    private static bool Next(XmlReader reader)
    {
        ((BoundedNames)reader.NameTable).StartNode();
        return reader.Read();
    }

    /// <summary>
    /// The parser's name table, within the bounds on names. The parser asks it for every name it parses, so it also
    /// sees the attributes of a start tag one by one, before the parser holds them all.
    /// </summary>
    private sealed class BoundedNames(string file) : NameTable
    {
        private int names;
        private int namesOfNode;

        public void StartNode() => namesOfNode = 0;

        public override string Add(char[] key, int start, int len)
        {
            Count(len);
            var known = Get(key, start, len);
            if (known != null) return known;
            CountNew();
            return base.Add(key, start, len);
        }

        public override string Add(string key)
        {
            Count(key.Length);
            var known = Get(key);
            if (known != null) return known;
            CountNew();
            return base.Add(key);
        }

        private void Count(int length)
        {
            if (length > MaxNameLength) throw new WorldProblemException(NameTooLong(file));
            if (++namesOfNode > MaxNamesPerNode) throw new WorldProblemException(TooManyAttributes(file));
        }

        private void CountNew()
        {
            if (++names > MaxNames) throw new WorldProblemException(TooManyNames(file));
        }
    }

    /// <summary>A reason to refuse the upload that the check states itself.</summary>
    private sealed class WorldProblemException(string reason) : Exception(reason);

    private sealed class CapException(long limit) : IOException($"More than {limit} bytes");

    /// <summary>Reads through to the inner stream and throws a CapException past the limit.</summary>
    private sealed class CappedStream(Stream inner, long limit) : Stream
    {
        private long total;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => total; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            total += read;
            if (total > limit) throw new CapException(limit);
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
