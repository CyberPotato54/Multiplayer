using System.Collections.Generic;
using System.Linq;

namespace Multiplayer.Harness.Shared;

/// <summary>
/// The patches of the DLC small fixes that can fail without a visible sign (v0.1.3): four transpilers that look for one
/// instruction in a game method, a postfix that needs a private field, and two pairs of a greyed button and a cancel that are
/// taken off together when the game lost a method. A game update can make any of them do nothing and log one error line, and a
/// row that rests on the fix then fails for a reason that reads like a product defect, or passes where the fix never ran.
/// The read key `patch` answers `ok` or the evidence that did not hold. The driver collects the evidence (the patch is
/// registered on the method, the body the game runs now holds the replacing call and no original read, the product's own
/// applied flag where it has one); this class judges it, so the judgement is tested without a game.
/// </summary>
public static class PatchRows
{
    /// <summary>The subjects of the read key, in the order the docs give them.</summary>
    public const string IdeoRecache = "ideo-recache", IdeoTracker = "ideo-tracker", LayerKey = "layer-key",
        RitualClock = "ritual-clock", ScannerClock = "scanner-clock", ArchonPair = "archon-pair", OrbitPair = "orbit-pair";

    public static readonly IReadOnlyList<string> Names =
        [IdeoRecache, IdeoTracker, LayerKey, RitualClock, ScannerClock, ArchonPair, OrbitPair];

    /// <summary>The evidence names of a reading.</summary>
    public const string Registered = "registered", Replaced = "replaced", OriginalGone = "original-gone",
        Flag = "flag", Whole = "whole";

    /// <summary>The answer of a patch whose evidence all holds.</summary>
    public const string Ok = "ok";

    /// <summary>`ok` when every piece of evidence holds and there is some; else `off:` and the names of the evidence that did
    /// not hold, joined by `+`, in the order given. A reading with no evidence is `off:no-evidence`, so a patch the driver
    /// forgot to look at cannot read ok.</summary>
    public static string Text(IReadOnlyList<KeyValuePair<string, bool>> evidence)
    {
        if (evidence.Count == 0)
            return "off:no-evidence";
        var failed = evidence.Where(e => !e.Value).Select(e => e.Key).ToList();
        return failed.Count == 0 ? Ok : "off:" + string.Join("+", failed);
    }

    /// <summary>The evidence of a transpiler that replaces calls: the patch is registered on the method, the body the game
    /// runs now holds as many replacing calls as the original held reads (and at least one), and none of the original reads is
    /// left. The counts come from the original body (what the transpiler looks at) and from the body after the transpilers
    /// ran.</summary>
    public static List<KeyValuePair<string, bool>> TranspilerEvidence(bool registered, int originalReads, int readsLeft,
        int replacingCalls, bool? flag = null)
    {
        var list = new List<KeyValuePair<string, bool>>
        {
            new(Registered, registered),
            new(Replaced, originalReads >= 1 && replacingCalls == originalReads),
            new(OriginalGone, readsLeft == 0),
        };
        if (flag.HasValue)
            list.Add(new(Flag, flag.Value));
        return list;
    }

    /// <summary>True for a subject the read key knows.</summary>
    public static bool IsName(string subject) => Names.Contains(subject);
}
