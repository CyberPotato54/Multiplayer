using Multiplayer.Server.Notes;
using Tomlyn.Model;

namespace Multiplayer.Server.Social;

/// <summary>
/// social.toml: the data of the play dates, the board and the chronicle in one private file (data directory, outside Saved/,
/// mode 600, version 1, at most 64 KiB). Each feature registers a section before <see cref="Load"/>. A section that does
/// not parse sets the whole file aside and every section starts empty, so nothing is half applied. When the text is over
/// the cap the sections drop their oldest items first, in the order they were registered.
/// </summary>
public sealed class SocialFile
{
    public const string FileName = "social.toml";
    public const int MaxFileBytes = 64 * 1024;

    private sealed record Section(string Name, Func<object?> Build, Action<object?> Apply, Action Reset, Func<bool>? Shrink);

    private readonly List<Section> sections = [];

    public SocialFile(string path)
    {
        Store = new SmallTomlStore(path, MaxFileBytes, 1, Build, Apply, ShrinkOne, ResetAll, "Social");
    }

    public SmallTomlStore Store { get; }

    /// <summary>
    /// Adds a section. build returns the TOML value to write (a table or a table array) or null for nothing; apply gets the
    /// parsed value or null and throws FormatException for a bad one; shrink drops the oldest item, false when none is left.
    /// </summary>
    public void Register(string name, Func<object?> build, Action<object?> apply, Action reset, Func<bool>? shrink = null) =>
        sections.Add(new Section(name, build, apply, reset, shrink));

    public void Load() => Store.Load();

    public void MarkDirty() => Store.MarkDirty();

    private TomlTable Build()
    {
        var root = new TomlTable();
        foreach (var section in sections)
            if (section.Build() is { } value)
                root[section.Name] = value;
        return root;
    }

    private void Apply(TomlTable root)
    {
        foreach (var section in sections)
            section.Apply(root.TryGetValue(section.Name, out var value) ? value : null);
    }

    private void ResetAll()
    {
        foreach (var section in sections) section.Reset();
    }

    private bool ShrinkOne()
    {
        foreach (var section in sections)
            if (section.Shrink != null && section.Shrink())
                return true;
        return false;
    }
}
