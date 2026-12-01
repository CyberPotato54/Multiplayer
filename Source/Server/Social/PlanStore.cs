using System.Globalization;
using Multiplayer.Common;
using Multiplayer.Common.Social;
using Tomlyn.Model;

namespace Multiplayer.Server.Social;

/// <summary>
/// The open play dates, kept in the [plan] section of social.toml. The reminder flags are saved, so a restart repeats no
/// reminder. A plan is removed six hours after its start. Memory only changes here; the file write is the file's countdown.
/// </summary>
public sealed class PlanStore
{
    public const int MaxStored = 16, MaxNameLength = 40, MaxKeyLength = 64;

    private readonly SocialFile file;
    private readonly List<Plan> plans = [];
    private int nextId = 1;

    public PlanStore(SocialFile file)
    {
        this.file = file;
        file.Register("plan", Build, Apply, () =>
        {
            plans.Clear();
            nextId = 1;
        }, Shrink);
    }

    /// <summary>The open plans, the one that starts first first.</summary>
    public IReadOnlyList<Plan> Open => plans.OrderBy(p => p.StartUtc).ThenBy(p => p.Id).ToList();

    public int Count => plans.Count;

    public Plan? Add(DateTime startUtc, DateTime nowUtc, string note, string creatorKey, string creatorName)
    {
        if (plans.Count >= PlanRules.MaxOpen) return null;
        var plan = PlanRules.Create(nextId++, startUtc, nowUtc, note, creatorKey, PlayerText.Clean(creatorName, MaxNameLength));
        plans.Add(plan);
        file.MarkDirty();
        return plan;
    }

    public bool Remove(Plan plan)
    {
        if (!plans.Remove(plan)) return false;
        file.MarkDirty();
        return true;
    }

    public void Changed() => file.MarkDirty();

    /// <summary>
    /// Makes the section smaller when the shared file is over its cap, before the board and the chronicle lose anything:
    /// first the last answer of the play date that has most (never the maker's), then the play date that starts first.
    /// </summary>
    public bool Shrink()
    {
        var fullest = plans.OrderByDescending(p => p.Responses.Count).FirstOrDefault();
        if (fullest != null && fullest.Responses.Count > 1)
        {
            fullest.Responses.RemoveAt(fullest.Responses.Count - 1);
            return true;
        }

        if (plans.Count == 0) return false;
        plans.RemoveAt(plans.IndexOf(plans.OrderBy(p => p.StartUtc).First()));
        return true;
    }

    /// <summary>Removes the plans that started six hours ago.</summary>
    public int Prune(DateTime nowUtc)
    {
        var removed = plans.RemoveAll(p => PlanRules.Expired(p, nowUtc));
        if (removed > 0) file.MarkDirty();
        return removed;
    }

    private object? Build()
    {
        if (plans.Count == 0) return null;
        var array = new TomlTableArray();
        foreach (var p in plans)
        {
            var table = new TomlTable
            {
                ["id"] = (long)p.Id, ["start"] = EventText.Utc(p.StartUtc), ["created"] = EventText.Utc(p.CreatedUtc),
                ["note"] = p.Note, ["creator"] = p.CreatorKey, ["creatorName"] = p.CreatorName, ["hour"] = p.HourSent,
                ["started"] = p.StartSent
            };
            var answers = new TomlTableArray();
            foreach (var r in p.Responses)
                answers.Add(new TomlTable { ["key"] = r.Key, ["name"] = r.Name, ["answer"] = (long)r.Answer });
            if (answers.Count > 0) table["response"] = answers;
            array.Add(table);
        }

        return array;
    }

    private void Apply(object? value)
    {
        var loaded = new List<Plan>();
        var highest = 0;
        if (value != null)
        {
            if (value is not TomlTableArray array || array.Count > MaxStored) throw new FormatException("plan");
            foreach (var t in array)
            {
                var plan = new Plan
                {
                    Id = (int)Int(t, "id", 1, int.MaxValue), StartUtc = Time(t, "start"), CreatedUtc = Time(t, "created"),
                    Note = Text(t, "note", PlanRules.MaxNoteLength * 2, true), CreatorKey = Text(t, "creator", MaxKeyLength, false),
                    CreatorName = Text(t, "creatorName", MaxNameLength * 2, true), HourSent = Flag(t, "hour"),
                    StartSent = Flag(t, "started")
                };
                plan.Note = PlanRules.CleanNote(plan.Note);
                plan.CreatorName = PlayerText.Clean(plan.CreatorName, MaxNameLength);
                if (t.TryGetValue("response", out var r))
                {
                    if (r is not TomlTableArray answers || answers.Count > PlanRules.MaxResponses) throw new FormatException("response");
                    foreach (var a in answers)
                    {
                        var answer = Int(a, "answer", 0, 2);
                        plan.Responses.Add(new PlanResponse(Text(a, "key", MaxKeyLength, false),
                            PlayerText.Clean(Text(a, "name", MaxNameLength * 2, true), MaxNameLength), (PlanAnswer)answer));
                    }
                }

                loaded.Add(plan);
                highest = Math.Max(highest, plan.Id);
            }
        }

        plans.Clear();
        plans.AddRange(loaded.OrderBy(p => p.Id).Take(PlanRules.MaxOpen));
        nextId = highest + 1;
    }

    private static long Int(TomlTable t, string key, long min, long max) =>
        t.TryGetValue(key, out var v) && v is long n && n >= min && n <= max ? n : throw new FormatException(key);

    private static bool Flag(TomlTable t, string key) =>
        t.TryGetValue(key, out var v) && v is bool b ? b : throw new FormatException(key);

    private static string Text(TomlTable t, string key, int max, bool allowEmpty)
    {
        if (!t.TryGetValue(key, out var v) || v is not string s || s.Length > max) throw new FormatException(key);
        if (s.Length == 0 && !allowEmpty) throw new FormatException(key);
        return s;
    }

    private static DateTime Time(TomlTable t, string key) =>
        DateTime.TryParseExact(Text(t, key, 40, false), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc
            : throw new FormatException(key);
}
