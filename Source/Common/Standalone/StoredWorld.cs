using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml;

namespace Multiplayer.Common;

/// <summary>A stored world array inflates past the byte cap, or the scan runs past its time cap.</summary>
public sealed class StoredWorldTooLarge(string reason) : Exception(reason);

/// <summary>A stored world array is not gzip of well formed XML that the reader accepts (a DTD, a nest that is too deep).</summary>
public sealed class StoredWorldUnreadable(string reason) : Exception(reason);

/// <summary>The bounds of one scan of a stored world array. Clock gives milliseconds; tests replace it.</summary>
public sealed record StoredWorldLimits(long MaxBytes = StoredWorldLimits.DefaultMaxBytes, int MaxDepth = 128,
    long MaxMillis = 60_000, Func<long>? Clock = null)
{
    public const long DefaultMaxBytes = 512L * 1024 * 1024;
}

/// <summary>
/// The one reader of a stored world array (the gzip XML of the world save, the session or one map). The preview, the
/// audit and mods diff share its bounds: a byte cap on the inflated text, a time cap, a nest cap, no DTD and no resolver.
/// It reads node by node, counts and discards, and never holds a whole element as a string.
/// </summary>
public static class StoredWorld
{
    public const string Pawns = "Pawns", Corpses = "Corpses", Filth = "Filth", Plants = "Plants", Buildings = "Buildings",
        Items = "Items", OtherThings = "Other things", MapLayers = "Map layers", MapData = "Map data";

    private static readonly HashSet<string> LayerElements = new(StringComparer.Ordinal)
    {
        // Direct children of the map element in 1.6 (Map.ExposeData / ExposeComponents): fogGrid, roofGrid, terrainGrid,
        // snowGrid, gasGrid, pollutionGrid, deepResourceGrid, sandGrid. compressedThingMap (MapFileCompressor.ExposeData)
        // is the compressed array of the things and is counted with them as a layer, since it is one byte array, not
        // one thing per element.
        "fogGrid", "roofGrid", "terrainGrid", "snowGrid", "gasGrid", "pollutionGrid", "deepResourceGrid", "sandGrid",
        "compressedThingMap",
    };

    // ---- the public questions ----

    /// <summary>The mapTicks under mpAsyncTime of a map array, or null when the array has none.</summary>
    public static int? MapTicks(byte[] gzip, StoredWorldLimits? limits = null)
    {
        int? found = null;
        var awaitingText = false;
        Walk(gzip, limits, n =>
        {
            switch (n.Type)
            {
                case NodeKind.Start when n.Depth == 2 && n.Name == "mapTicks" && n.Parent == "mpAsyncTime":
                    awaitingText = !n.Empty;
                    break;
                case NodeKind.Text when awaitingText:
                    if (int.TryParse(n.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)) found = v;
                    return false;
                case NodeKind.End when n.Depth == 2:
                    awaitingText = false;
                    break;
            }
            return true;
        });
        return found;
    }

    /// <summary>
    /// An estimate of the characters of a map array by kind: the things by their Class attribute (Pawns, Corpses, Filth,
    /// Plants, Buildings, Items, Other things), the compressed layers (Map layers) and the rest (Map data).
    /// </summary>
    public static IReadOnlyDictionary<string, long> KindShares(byte[] gzip, StoredWorldLimits? limits = null)
    {
        var shares = new Dictionary<string, long>(StringComparer.Ordinal);
        string? current = null;
        Walk(gzip, limits, n =>
        {
            if (n.Type == NodeKind.Start)
            {
                if (n.Depth == 1) current = LayerElements.Contains(n.Name) ? MapLayers : n.Name == "things" ? null : MapData;
                else if (n.Depth == 2 && n.Top == "things") current = KindOfClass(n.Class);
            }

            if (n.Chars > 0) Add(shares, current ?? MapData, n.Chars);

            if (n.Type == NodeKind.End && (n.Depth == 1 || (n.Depth == 2 && n.Top == "things"))) current = null;
            return true;
        });
        return shares;
    }

    /// <summary>
    /// The characters of each section: the children of the root element, or, with under, the children of the depth 1
    /// element of that name (the world save holds its sections under game).
    /// </summary>
    public static IReadOnlyDictionary<string, long> SectionShares(byte[] gzip, StoredWorldLimits? limits = null, string? under = null)
    {
        var shares = new Dictionary<string, long>(StringComparer.Ordinal);
        var sectionDepth = under == null ? 1 : 2;
        string? current = null;
        Walk(gzip, limits, n =>
        {
            if (n.Type == NodeKind.Start && n.Depth == sectionDepth && (under == null || n.Top == under)) current = n.Name;
            if (current != null && n.Chars > 0) Add(shares, current, n.Chars);
            if (n.Type == NodeKind.End && n.Depth == sectionDepth) current = null;
            return true;
        });
        return shares;
    }

    /// <summary>
    /// How many Class attributes name a class in one of the namespaces, at least: a class is a hit when its full name
    /// equals the hint or starts with the hint and a dot. Hints are keys of the result, also with a count of 0.
    /// </summary>
    public static IReadOnlyDictionary<string, int> ClassNamespaces(byte[] gzip, IReadOnlyList<string> hints,
        StoredWorldLimits? limits = null)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var h in hints) counts[h] = 0;
        Walk(gzip, limits, n =>
        {
            if (n.Type != NodeKind.Start || n.Class.Length == 0) return true;
            foreach (var h in hints)
                if (n.Class == h || (n.Class.Length > h.Length && n.Class[h.Length] == '.' &&
                                     n.Class.StartsWith(h, StringComparison.Ordinal)))
                    counts[h]++;
            return true;
        });
        return counts;
    }

    // ---- kinds ----

    private static void Add(Dictionary<string, long> d, string key, long n) => d[key] = (d.TryGetValue(key, out var v) ? v : 0) + n;

    internal static string KindOfClass(string cls)
    {
        var name = cls;
        foreach (var prefix in new[] { "Verse.", "RimWorld." })
            if (name.StartsWith(prefix, StringComparison.Ordinal)) name = name.Substring(prefix.Length);
        if (name == "Pawn") return Pawns;
        if (name == "Corpse") return Corpses;
        if (name.StartsWith("Filth", StringComparison.Ordinal)) return Filth;
        if (name.StartsWith("Plant", StringComparison.Ordinal)) return Plants;
        if (name.StartsWith("Building", StringComparison.Ordinal)) return Buildings;
        if (name == "Thing" || name == "ThingWithComps") return Items;
        return OtherThings;
    }

    // ---- the bounded walk ----

    private enum NodeKind { Start, End, Text }

    // Depth: of the element for Start and End (the root is 0), of the enclosing element for Text. Parent is the name of
    // the enclosing element, Top the name of the depth 1 element above (or at) the node.
    private readonly struct Node
    {
        public Node(NodeKind type, string name, int depth, string parent, string top, string cls, bool empty, string text, long chars)
        {
            Type = type; Name = name; Depth = depth; Parent = parent; Top = top; Class = cls; Empty = empty; Text = text; Chars = chars;
        }

        public NodeKind Type { get; }
        public string Name { get; }
        public int Depth { get; }
        public string Parent { get; }
        public string Top { get; }
        public string Class { get; }
        public bool Empty { get; }
        public string Text { get; }
        public long Chars { get; }
    }

    private const int MaxClassChars = 512;
    private const int ShortText = 64;

    private sealed class CappedStream(Stream inner, long max) : Stream
    {
        private long total;
        public bool Exceeded { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var left = max - total;
            var n = inner.Read(buffer, offset, (int)Math.Min(count, left + 1));
            total += n;
            if (total > max)
            {
                Exceeded = true;
                throw new StoredWorldTooLarge($"the array holds more than {max / (1024 * 1024)} MiB of XML");
            }
            return n;
        }
    }

    private static long Now() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    private static void Walk(byte[] gzip, StoredWorldLimits? limits, Func<Node, bool> visit)
    {
        limits ??= new StoredWorldLimits();
        var clock = limits.Clock ?? Now;
        var started = clock();
        CappedStream? capped = null;
        try
        {
            using var raw = new MemoryStream(gzip, false);
            using var gz = new GZipStream(raw, CompressionMode.Decompress);
            capped = new CappedStream(gz, limits.MaxBytes);
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = true,
                CloseInput = false,
                MaxCharactersInDocument = limits.MaxBytes,
            };
            using var reader = XmlReader.Create(capped, settings);
            var names = new string[limits.MaxDepth + 2];
            var buffer = new char[1024];
            string Parent(int depth) => depth >= 1 ? names[depth - 1] ?? "" : "";
            string Top(int depth) => depth >= 1 ? names[1] ?? "" : "";
            while (reader.Read())
            {
                if (clock() - started > limits.MaxMillis)
                    throw new StoredWorldTooLarge($"the scan took more than {limits.MaxMillis / 1000} seconds");

                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                    {
                        var depth = reader.Depth;
                        if (depth > limits.MaxDepth) throw new StoredWorldUnreadable($"the XML nests deeper than {limits.MaxDepth}");
                        var name = reader.LocalName;
                        names[depth] = name;
                        var empty = reader.IsEmptyElement;
                        var cls = "";
                        long chars = name.Length * 2L + 5;
                        if (reader.HasAttributes)
                        {
                            while (reader.MoveToNextAttribute())
                            {
                                var v = reader.Value;
                                chars += reader.Name.Length + v.Length + 4;
                                if (reader.Name == "Class" && v.Length <= MaxClassChars) cls = v;
                            }
                            reader.MoveToElement();
                        }
                        if (!visit(new Node(NodeKind.Start, name, depth, Parent(depth), Top(depth), cls, empty, "", chars))) return;
                        if (empty && !visit(new Node(NodeKind.End, name, depth, Parent(depth), Top(depth), "", true, "", 0))) return;
                        break;
                    }
                    case XmlNodeType.EndElement:
                    {
                        var depth = reader.Depth;
                        if (!visit(new Node(NodeKind.End, reader.LocalName, depth, Parent(depth), Top(depth), "", false, "", 0))) return;
                        break;
                    }
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.SignificantWhitespace:
                    case XmlNodeType.Whitespace:
                    {
                        // Counted in chunks and discarded; only a short text is kept, for the one number the callers read.
                        var depth = reader.Depth - 1;
                        long count = 0;
                        var text = "";
                        int read;
                        while ((read = reader.ReadValueChunk(buffer, 0, buffer.Length)) > 0)
                        {
                            text = count == 0 && read <= ShortText ? new string(buffer, 0, read) : "";
                            count += read;
                        }
                        if (!visit(new Node(NodeKind.Text, names[Math.Max(0, depth)] ?? "", depth, Parent(depth), Top(depth), "", false,
                                count <= ShortText ? text : "", count))) return;
                        break;
                    }
                }
            }
        }
        catch (StoredWorldTooLarge) { throw; }
        catch (StoredWorldUnreadable) { throw; }
        catch (Exception e) when (e is InvalidDataException or XmlException or IOException or InvalidOperationException)
        {
            if (e is XmlException && e.Message.Contains("MaxCharactersInDocument"))
                throw new StoredWorldTooLarge($"the array holds more than {limits.MaxBytes / (1024 * 1024)} MiB of XML");
            throw new StoredWorldUnreadable("the array is not gzip of readable XML");
        }
    }
}
