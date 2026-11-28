using System;
using System.Globalization;
using System.IO;

namespace Multiplayer.Common;

/// <summary>The join a player wants to resume after Steam updated the mod. Written before the game closes.</summary>
/// <param name="LocalBuild">The build this game ran when Update now was pressed.</param>
public sealed record PendingJoin(string Connect, string ServerBuild, string LocalBuild, DateTime WrittenUtc);

/// <summary>What the next start does with a pending join.</summary>
public enum StartStep : byte { Join, StillOld, Differs }

/// <summary>Which build is newer, when the simple versions show it.</summary>
public enum BuildOrder { Unknown, ServerNewer, ClientNewer }

/// <summary>Rules for the "Update now" button of a Workshop install and its one-shot pending join file.</summary>
public static class WorkshopUpdate
{
    public const string PendingFileName = "MpUpdateJoin.txt";

    public static readonly TimeSpan PendingLifetime = TimeSpan.FromHours(24);

    // The refusal text is "<build>; <hint>". Only the build part is used, cleaned like any server text.
    public static string ServerBuildOf(string? refusalVersion)
    {
        if (string.IsNullOrEmpty(refusalVersion)) return "";
        var text = refusalVersion!;
        // A refusal of another game line carries a second line of text.
        var lineBreak = text.IndexOf('\n');
        if (lineBreak >= 0) text = text.Substring(0, lineBreak);
        var cut = text.IndexOf("; ", StringComparison.Ordinal);
        if (cut >= 0) text = text.Substring(0, cut);
        return BuildCheck.Clean(text);
    }

    // A protocol refusal helps only when the server is newer; updating cannot fix an older server. A server of another
    // game line is never fixed by updating the mod. Protocol numbers of no line (upstream's) follow the first rule.
    public static bool OffersUpdate(bool workshop, int serverProtocol, int clientProtocol) =>
        workshop && serverProtocol > clientProtocol && GameLines.LineOf(serverProtocol) == GameLines.LineOf(clientProtocol);

    // A build is "<simple version>+<hash>" or the simple version alone. The hash has no order, so only the simple
    // versions can show which side is newer. Equal or unparseable simple versions give Unknown. A missing part counts
    // as 0, so 0.11.5.0 and 0.11.5 are equal (T8b-a).
    public static BuildOrder OrderOf(string? serverBuild, string? localBuild)
    {
        if (!Version.TryParse(SimplePart(ServerBuildOf(serverBuild)), out var server)) return BuildOrder.Unknown;
        if (!Version.TryParse(SimplePart(localBuild), out var local)) return BuildOrder.Unknown;
        var cmp = Full(server).CompareTo(Full(local));
        return cmp > 0 ? BuildOrder.ServerNewer : cmp < 0 ? BuildOrder.ClientNewer : BuildOrder.Unknown;
    }

    private static Version Full(Version v) =>
        new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static string SimplePart(string? build)
    {
        if (string.IsNullOrEmpty(build)) return "";
        var plus = build!.IndexOf('+');
        return plus >= 0 ? build.Substring(0, plus) : build;
    }

    // The join window's Update now. Updating cannot help when the client is the newer one or when Steam lacks the
    // server's build (found at this session's start). A local install never gets it.
    public static bool OffersUpdate(bool workshop, BuildVerdict verdict, BuildOrder order, bool steamLacks) =>
        workshop && verdict != BuildVerdict.Same && order != BuildOrder.ClientNewer && !steamLacks;

    // The text of a blocked join. A local install keeps BuildCheck.BlockedText, which names both builds. A Workshop
    // install names the newer side only when the order is known, and says the server is newer only while Update now
    // can still help. Its text ends with both builds (L8).
    public static string DifferenceText(bool workshop, BuildOrder order, bool steamLacks, string? serverVersion,
        string localVersion)
    {
        if (!workshop) return BuildCheck.BlockedText(serverVersion, localVersion);
        var text = order == BuildOrder.ClientNewer ? WorkshopTexts.ServerBehind
            : order == BuildOrder.ServerNewer && !steamLacks ? WorkshopTexts.Behind
            : WorkshopTexts.Differs;
        return text + "\n" + VersionTexts.ServerAndYou(serverVersion, localVersion);
    }

    // The protocol refusal of a Workshop install behind a newer server. It names both builds and both protocols. The
    // refusal's text is "<build>; <hint>", and only the build part is shown, cleaned.
    public static string ProtocolBehindText(string? refusalVersion, int serverProtocol, string localBuild,
        int localProtocol) =>
        WorkshopTexts.Behind + "\n" +
        VersionTexts.ServerAndYou(ServerBuildOf(refusalVersion), serverProtocol, localBuild, localProtocol);

    // A changed local build means Steam updated this game, so the start joins and the join window judges the builds.
    // An unchanged build that equals the server's joins too. An unchanged build that differs asks Steam: while Steam
    // may still be working it is StillOld, and once Steam is idle it has no other build to give, so it is Differs.
    // steamIdle is asked only in that last case.
    public static StartStep StartAction(PendingJoin pending, string localBuild, Func<bool> steamIdle)
    {
        if (!string.Equals(localBuild, pending.LocalBuild, StringComparison.Ordinal)) return StartStep.Join;
        if (string.Equals(localBuild, pending.ServerBuild, StringComparison.Ordinal)) return StartStep.Join;
        return steamIdle() ? StartStep.Differs : StartStep.StillOld;
    }

    // Flags of Steam's EItemState.
    private const uint ItemInstalled = 4, ItemNeedsUpdate = 8, ItemDownloading = 16, ItemDownloadPending = 32;

    // Steam is idle on the item when it is installed and no update is needed, pending or running.
    public static bool ItemIdle(uint itemState) =>
        (itemState & ItemInstalled) != 0 &&
        (itemState & (ItemNeedsUpdate | ItemDownloading | ItemDownloadPending)) == 0;

    public static string Format(PendingJoin pending)
    {
        Check(pending.Connect);
        Check(pending.ServerBuild);
        Check(pending.LocalBuild);
        // Parse accepts only a UTC time (T6-b).
        if (pending.WrittenUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("A pending join time must be UTC.");
        return "connect=" + pending.Connect + "\n" +
               "build=" + pending.ServerBuild + "\n" +
               "local=" + pending.LocalBuild + "\n" +
               "written=" + pending.WrittenUtc.ToString("O", CultureInfo.InvariantCulture) + "\n";
    }

    private static void Check(string value)
    {
        if (value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0)
            throw new ArgumentException("A pending join value must not hold a line break.");
    }

    // The four keys may come in any order. Other lines are ignored. Returns null on any damage and never throws. An
    // empty or blank connect names no server, so it is damage too (T6-c). An empty build is the server's own text.
    public static PendingJoin? Parse(string text)
    {
        if (text == null) return null;
        string? connect = null, build = null, local = null;
        DateTime? written = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var eq = line.IndexOf('=');
            if (eq < 0) continue;
            var key = line.Substring(0, eq);
            var value = line.Substring(eq + 1);
            if (key == "connect") connect = value;
            else if (key == "build") build = value;
            else if (key == "local") local = value;
            else if (key == "written")
            {
                if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
                    && t.Kind == DateTimeKind.Utc)
                    written = t;
                else
                    return null;
            }
        }
        if (string.IsNullOrWhiteSpace(connect) || build == null || local == null || written == null) return null;
        return new PendingJoin(connect!, build, local, written.Value);
    }

    public static void WritePending(string path, PendingJoin p) => AtomicFile.WriteText(path, Format(p));

    // Reads the file once and deletes it. Returns the record only when it parses and is at most PendingLifetime old.
    // A file that cannot be read is deleted too (T6-a), so no start tries it again.
    public static PendingJoin? TakePending(string path, DateTime utcNow)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var pending = Parse(File.ReadAllText(path));
            if (pending == null) return null;
            var age = utcNow - pending.WrittenUtc;
            return age >= TimeSpan.Zero && age <= PendingLifetime ? pending : null;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception)
            {
                // Nothing more can be done. The next start reads it again.
            }
        }
    }
}
