#nullable enable
using Multiplayer.Client.Comp;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// The clock a timed choice letter is judged on for its label and badge (v0.1.3, A596): one clock per letter, the same in the
/// map view and the world view. Reads synced state only and writes none.
/// <para>
/// First that applies: the clock in force without async time; the map of a ransom demand; the map of the letter's primary
/// look target (a pawn's letter is made in that pawn's map tick; a pawn that moved to another map after the letter was made
/// makes the hours follow the new map's clock); the map the letter's quest is cached to; the world clock.
/// </para>
/// </summary>
internal static class LetterClock
{
    public static int Ticks(LetterWithTimeout letter)
    {
        if (Multiplayer.Client == null || !Multiplayer.GameComp.asyncTime) return Find.TickManager.TicksGame;

        var comp = CompOf(letter);
        return comp != null ? comp.mapTicks : Multiplayer.AsyncWorldTime.worldTicks;
    }

    private static AsyncTimeComp? CompOf(LetterWithTimeout letter)
    {
        if (letter is ChoiceLetter_RansomDemand { map: not null } ransom && ransom.map.AsyncTime() is { } ransomComp)
            return ransomComp;

        var targetMap = letter.lookTargets?.PrimaryTarget.Map;
        if (targetMap != null) return targetMap.AsyncTime();

        return letter is ChoiceLetter { quest: not null } choice
            ? MultiplayerAsyncQuest.TryGetCachedQuestMap(choice.quest)
            : null;
    }
}
