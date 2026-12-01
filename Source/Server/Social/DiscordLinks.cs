using Multiplayer.Common;
using Multiplayer.Server.Notes;
using Tomlyn.Model;

namespace Multiplayer.Server.Social;

public enum LinkState : byte { None, Pending, Approved }

public enum LinkRequest : byte { Pending, Unchanged, Refused, Full }

/// <summary>
/// The Discord user ids that friends asked to link with /discord, by account key. They sit in discord.toml in the data
/// directory (outside Saved/, mode 600, at most 256 entries). A webhook cannot read Discord, so nothing proves that the
/// player owns the id: a link starts as pending and only the owner of the server approves it (<c>discord approve</c> on the
/// console or the control channel). Only an approved link is ever turned into a mention, and an id that is linked or
/// pending on one account is refused on every other. <see cref="IdOf"/> is the one reader for mentions; the host's list
/// is the only other place an id is shown. No event, log line, status file, journal entry, mail or chat line holds one.
/// </summary>
public sealed class DiscordLinks
{
    public const string FileName = "discord.toml";
    public const int MaxEntries = 256, MaxPending = 64, MaxFileBytes = 40 * 1024, MinDigits = 17, MaxDigits = 20;

    private sealed class Link(string id, bool approved)
    {
        public string Id = id;
        public bool Approved = approved;
    }

    private readonly Dictionary<string, Link> links = new(StringComparer.Ordinal);

    public DiscordLinks(string path)
    {
        Store = new SmallTomlStore(path, MaxFileBytes, 1, Build, Apply, reset: links.Clear, logPrefix: "Social");
    }

    public SmallTomlStore Store { get; }
    public int Count => links.Count;
    public int PendingCount => links.Values.Count(l => !l.Approved);

    public void Load() => Store.Load();

    /// <summary>17 to 20 ASCII digits.</summary>
    public static bool IsValidId(string? text)
    {
        if (text == null || text.Length < MinDigits || text.Length > MaxDigits) return false;
        foreach (var c in text)
            if (c < '0' || c > '9')
                return false;
        return true;
    }

    public LinkState StateOf(string accountKey) =>
        !links.TryGetValue(accountKey, out var link) ? LinkState.None : link.Approved ? LinkState.Approved : LinkState.Pending;

    /// <summary>True for an approved link.</summary>
    public bool IsLinked(string accountKey) => StateOf(accountKey) == LinkState.Approved;

    /// <summary>The id of an approved link, or null. The one reader that builds a mention.</summary>
    public string? IdOf(string accountKey) =>
        links.TryGetValue(accountKey, out var link) && link.Approved ? link.Id : null;

    /// <summary>
    /// A player asks to link an id. It is recorded as pending for this account only. A bad id, or an id that is linked or
    /// pending on another account, is refused (the player is told the same thing for both). Asking for the id one already
    /// has changes nothing; asking for another id takes the approval back. Pending requests are capped.
    /// </summary>
    public LinkRequest Request(string accountKey, string id)
    {
        if (!IsValidId(id)) return LinkRequest.Refused;
        foreach (var pair in links)
            if (pair.Key != accountKey && pair.Value.Id == id)
                return LinkRequest.Refused;

        if (links.TryGetValue(accountKey, out var own))
        {
            if (own.Id == id) return LinkRequest.Unchanged;
            own.Id = id;
            own.Approved = false;
            Store.MarkDirty();
            return LinkRequest.Pending;
        }

        if (links.Count >= MaxEntries || PendingCount >= MaxPending) return LinkRequest.Full;
        links[accountKey] = new Link(id, false);
        Store.MarkDirty();
        return LinkRequest.Pending;
    }

    /// <summary>The owner approves a pending link. False when the account has none, or it is approved already.</summary>
    public bool Approve(string accountKey)
    {
        if (!links.TryGetValue(accountKey, out var link) || link.Approved) return false;
        link.Approved = true;
        Store.MarkDirty();
        return true;
    }

    /// <summary>Removes a link, pending or approved: the owner refuses it, or the player unlinks.</summary>
    public bool Remove(string accountKey)
    {
        if (!links.Remove(accountKey)) return false;
        Store.MarkDirty();
        return true;
    }

    /// <summary>For the owner only: every account, its id and whether it is approved. The only listing of ids.</summary>
    public IReadOnlyList<(string Key, string Id, bool Approved)> ListForHost() =>
        links.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value.Id, p.Value.Approved)).ToList();

    private TomlTable Build()
    {
        var table = new TomlTable();
        foreach (var pair in links.OrderBy(p => p.Key, StringComparer.Ordinal))
            table[pair.Key] = new TomlTable { ["id"] = pair.Value.Id, ["approved"] = pair.Value.Approved };
        return new TomlTable { ["link"] = table };
    }

    private void Apply(TomlTable root)
    {
        var loaded = new Dictionary<string, Link>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetValue("link", out var value))
        {
            if (value is not TomlTable table) throw new FormatException("link");
            foreach (var pair in table)
            {
                if (loaded.Count >= MaxEntries || pair.Key.Length is 0 or > 64) throw new FormatException("entry");
                string id;
                bool approved;
                if (pair.Value is string old)
                {
                    // A file from before the approval step: every link waits for the owner again.
                    id = old;
                    approved = false;
                }
                else if (pair.Value is TomlTable entry && entry.TryGetValue("id", out var idValue) && idValue is string text &&
                         entry.TryGetValue("approved", out var flag) && flag is bool b)
                {
                    id = text;
                    approved = b;
                }
                else
                    throw new FormatException("link");

                if (!IsValidId(id) || !seen.Add(id)) throw new FormatException("id");
                loaded[pair.Key] = new Link(id, approved);
            }
        }

        links.Clear();
        foreach (var pair in loaded) links[pair.Key] = pair.Value;
    }

    /// <summary>No id in the text of the object.</summary>
    public override string ToString() => $"{links.Count} Discord links";
}
