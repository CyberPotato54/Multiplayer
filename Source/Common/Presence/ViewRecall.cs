using System;
using System.Collections.Generic;

namespace Multiplayer.Common.Presence;

/// <summary>
/// What the game holds that decides whether a remembered view can come back. MapIds are the map indexes that exist now.
/// OwnHasMap is false for a player whose faction has no map (a spectator). ThingMapId is the map index the remembered
/// thing is on now, or -1 when it is gone. MinSize and MaxSize bound the camera size.
/// </summary>
public sealed record ViewFacts(IReadOnlyCollection<int> MapIds, bool OwnHasMap, int ThingMapId, float MinSize, float MaxSize);

public enum ViewAction
{
    Skip, World, Map
}

public enum ViewSkip
{
    None, Old, Gone, NotMine, Bad
}

public sealed record ViewDecision(ViewAction Action, ViewSkip Reason, int MapId, float X, float Z, float Size, bool Select,
    int ThingId)
{
    public static ViewDecision SkipFor(ViewSkip reason) => new(ViewAction.Skip, reason, 0, 0, 0, 0, false, 0);
}

/// <summary>
/// The pure rule that decides what view comes back. It reads the memory, the clock and the facts, and returns a decision;
/// it never changes the speed and issues nothing. The rule is a function of its inputs only.
/// </summary>
public static class ViewRecall
{
    public const long MaxAgeSeconds = 24 * 60 * 60;

    public static ViewDecision Decide(ViewMemory view, long nowUnix, ViewFacts facts)
    {
        if (nowUnix - view.SavedUnix > MaxAgeSeconds) return ViewDecision.SkipFor(ViewSkip.Old);
        if (!facts.OwnHasMap) return ViewDecision.SkipFor(ViewSkip.NotMine);

        if (view.Kind == "world")
            return new ViewDecision(ViewAction.World, ViewSkip.None, 0, 0, 0, 0, false, 0);

        if (!IsNumber(view.X) || !IsNumber(view.Z) || !IsNumber(view.Size)) return ViewDecision.SkipFor(ViewSkip.Bad);

        var found = false;
        foreach (var id in facts.MapIds)
            if (id == view.MapId)
            {
                found = true;
                break;
            }

        if (!found) return ViewDecision.SkipFor(ViewSkip.Gone);

        var size = Math.Max(facts.MinSize, Math.Min(facts.MaxSize, view.Size));
        var select = view.SelectedThingId != 0 && facts.ThingMapId == view.MapId;
        return new ViewDecision(ViewAction.Map, ViewSkip.None, view.MapId, view.X, view.Z, size, select, view.SelectedThingId);
    }

    private static bool IsNumber(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
}
