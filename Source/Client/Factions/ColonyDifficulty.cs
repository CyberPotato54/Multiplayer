#nullable enable
using System.Collections.Generic;
using Multiplayer.Client.Persistent;
using Multiplayer.Common.Multifaction;
using RimWorld;
using Verse;

namespace Multiplayer.Client.Factions;

/// <summary>
/// A colony's own storyteller and difficulty dials (colony difficulty). Each colony's <c>Storyteller</c> lives in its
/// <c>FactionWorldData</c> and is ticked in its own faction context, so the readers already follow the colony. What this class
/// adds are the synced commands that change the dials safely: every decision reads synced state only (the colony, the issuer's
/// faction, the saved mode and table, the world tick), never a viewer's map, a clock or a random number. The live
/// <c>Storyteller</c> objects keep their identity (the game's <c>Current.Game.storyteller</c> points at one of them), so a change
/// assigns the def, the difficulty def and the difficulty into the existing object.
/// </summary>
public static partial class ColonyDifficulty
{
    /// <summary>
    /// The colony's own change. Registered with SyncMethods.Init. Refuses, with one log line, when the game has no
    /// colonies (multifaction off), when an argument is missing or is not a listed def of the def database, when the
    /// colony is not a real player faction, when the executing command's faction is not the colony, when the world is
    /// locked, when the colony changed its dials less than one world day ago, when a value is out of range, and when
    /// nothing would change.
    /// </summary>
    public static void Apply(Faction colony, StorytellerDef def, DifficultyDef difficultyDef, Difficulty values)
    {
        if (ColonyDifficultyChecks.Problem(MultifactionOn(), colony, def, difficultyDef, values, CurrentDef(colony)) is { } missing)
        {
            Refuse(missing);
            return;
        }

        var world = Multiplayer.WorldComp;

        // Step 1 to 3: the colony, the issuer, the mode and the cooldown, all from synced state. The issuer's own warning (from
        // SessionIssuer.Allows) is the one log line of that refusal.
        var real = PlayerFactions.IsReal(colony);
        var issuerIsColony = real && SessionIssuer.Allows(colony, ColonyDifficultyTexts.Title);
        var facts = new ChangeFacts(real, issuerIsColony, Mode(), real ? world.colonyDifficulty.Table.Get(colony.loadID) : null,
            Multiplayer.AsyncWorldTime.worldTicks);
        var verdict = ColonyDifficultyRule.Check(facts);
        if (!verdict.Allowed)
        {
            // The issuer's own warning (SessionIssuer.Allows) is the log line of "not yours"; the sender still gets
            // the message.
            Refuse(verdict.Reason, log: verdict.Reason != ColonyDifficultyTexts.NotYours);
            return;
        }

        if (!world.factionData.TryGetValue(colony.loadID, out var data))
        {
            Refuse(ColonyDifficultyTexts.NotAColony);
            return;
        }

        // Step 4 and 5: normalise, then refuse when nothing changed.
        var normalised = Normalize(values, difficultyDef, data.storyteller, out var problem);
        if (problem != null)
        {
            Refuse(problem);
            return;
        }

        PinWorldWideDials(normalised, (WorldDefault() ?? data.storyteller).difficulty);

        if (!Changes(data.storyteller, def, difficultyDef, normalised))
        {
            Refuse(ColonyDifficultyTexts.NothingChanged);
            return;
        }

        // Step 6: in place. Step 7: the record. Step 8: the announcement.
        Assign(data.storyteller, def, difficultyDef, normalised);
        world.colonyDifficulty.Table.Set(colony.loadID, Multiplayer.AsyncWorldTime.worldTicks);
        Announce(colony, data.storyteller);
    }

    /// <summary>
    /// An admin's change of any colony or of the world default (the spectator). Registered host only, so the server drops it
    /// from anyone else; it checks neither the issuer, the mode nor the cooldown, and it leaves the cooldown record alone.
    /// </summary>
    public static void AdminApply(Faction target, StorytellerDef def, DifficultyDef difficultyDef, Difficulty values)
    {
        if (ColonyDifficultyChecks.Problem(MultifactionOn(), target, def, difficultyDef, values, CurrentDef(target)) is { } missing)
        {
            Refuse(missing);
            return;
        }

        var world = Multiplayer.WorldComp;
        if (target == null || !target.IsPlayer || !world.factionData.TryGetValue(target.loadID, out var data))
        {
            Refuse(ColonyDifficultyTexts.NotAColony);
            return;
        }

        var isWorldDefault = target == world.spectatorFaction;
        var normalised = Normalize(values, difficultyDef, data.storyteller, out var problem);
        if (problem != null)
        {
            Refuse(problem);
            return;
        }

        if (!isWorldDefault)
            PinWorldWideDials(normalised, (WorldDefault() ?? data.storyteller).difficulty);

        if (!Changes(data.storyteller, def, difficultyDef, normalised))
        {
            Refuse(ColonyDifficultyTexts.NothingChanged);
            return;
        }

        Assign(data.storyteller, def, difficultyDef, normalised);
        if (isWorldDefault)
            PinWorldDials(data.storyteller);

        Announce(target, data.storyteller);
    }

    /// <summary>
    /// The cancel of Apply and AdminApply: a command whose colony, storyteller def, difficulty def or dials did not arrive is
    /// dropped on every PC. The author's name is no argument: the announcement takes it from the executing command's player.
    /// </summary>
    public static bool RefusesIncompleteCommand(object target, object[] args) =>
        args == null || args.Length < 4 || args[0] == null || args[1] == null || args[2] == null || args[3] == null;

    /// <summary>
    /// The normalised dials of a command (see <see cref="DifficultyNormalizer"/>): a built-in difficulty is rebuilt from its def
    /// plus the Anomaly values and a custom one is taken field by field within its ranges. The world-wide dials are written after it
    /// by <see cref="PinWorldWideDials"/>.
    /// </summary>
    public static Difficulty Normalize(Difficulty sent, DifficultyDef difficultyDef, Storyteller current, out string? problem) =>
        DifficultyNormalizer.Normalize(sent, difficultyDef, current, out problem);

    /// <summary>"Storyteller: Cassandra Classic. Difficulty: Rough." or, for a custom difficulty, "Difficulty: Custom, threat 150%."</summary>
    public static string Summary(Storyteller storyteller) =>
        ColonyDifficultyTexts.Line(storyteller.def.LabelCap.ToString(), DifficultyLabel(storyteller));

    private static string DifficultyLabel(Storyteller storyteller) =>
        ColonyDifficultyTexts.DifficultyLabel(storyteller.difficultyDef.isCustom, storyteller.difficultyDef.LabelCap.ToString(),
            storyteller.difficulty.threatScale);

    /// <summary>The saved mode as the rule reads it. A byte no mode has reads as the working default.</summary>
    private static ColonyDifficultyMode Mode() =>
        ColonyDifficultyModes.FromByte(Multiplayer.GameComp.colonyDifficultyMode) ?? ColonyDifficultyPolicy.DefaultMode;

    // The world default's storyteller: the spectator's. Null when the spectator has no data (then nothing is pinned).
    private static Storyteller? WorldDefault()
    {
        var world = Multiplayer.WorldComp;
        var spectator = world.spectatorFaction;
        return spectator != null && world.factionData.TryGetValue(spectator.loadID, out var data) ? data.storyteller : null;
    }

    // The storyteller def the colony holds now, from synced state; null when the colony has no data. Only the hidden-def rule of
    // ColonyDifficultyChecks reads it.
    private static StorytellerDef? CurrentDef(Faction? colony) =>
        colony != null && Multiplayer.WorldComp.factionData.TryGetValue(colony.loadID, out var data) ? data.storyteller?.def : null;

    private static bool Changes(Storyteller current, StorytellerDef def, DifficultyDef difficultyDef, Difficulty normalised) =>
        current.def != def || current.difficultyDef != difficultyDef || !DifficultyNormalizer.Equal(current.difficulty, normalised);

    // The live object keeps its identity: only its members are assigned. The comps are rebuilt only when the storyteller def
    // changed; a change of the dials alone leaves the running comps (and their state) alone.
    private static void Assign(Storyteller teller, StorytellerDef def, DifficultyDef difficultyDef, Difficulty normalised)
    {
        var defChanged = teller.def != def;
        teller.def = def;
        teller.difficultyDef = difficultyDef;
        teller.difficulty = normalised;
        if (defChanged)
            teller.Notify_DefChanged();
    }

    private static IEnumerable<Storyteller> AllStorytellers(MultiplayerWorldComp world)
    {
        foreach (var data in world.factionData.Values)
            if (data.storyteller?.difficulty != null)
                yield return data.storyteller;
    }

    /// <summary>
    /// The load step. Every colony's storyteller takes the world-wide dials from the spectator's (the world default) once all
    /// faction data and the spectator's are loaded, and the recipes are rebuilt under the spectator. This covers a built-in
    /// difficulty (rebuilt from its def when a save loads, which loses a pinned value the def does not have) and a world saved
    /// on 0.1.2, whose colonies may hold different values. It reads saved state only. Called by MultiplayerWorldComp.ExposeData
    /// at PostLoadInit, before the first tick. (Game.FinalizeInit rebuilds the recipes once more under the colony a client has
    /// installed; after this step every colony holds the same value, so that gives the same result on every client.)
    /// </summary>
    public static void PinAfterLoad(MultiplayerWorldComp world)
    {
        if (!MultifactionOn())
            return;

        var spectator = world.spectatorFaction;
        if (spectator == null || !world.factionData.TryGetValue(spectator.loadID, out var data) || data.storyteller?.difficulty == null)
            return;

        PinEveryColony(AllStorytellers(world), data.storyteller);
    }

    // A change of the world default's classic mortars reaches every colony (see PinEveryColony).
    private static void PinWorldDials(Storyteller worldDefault) =>
        PinEveryColony(AllStorytellers(Multiplayer.WorldComp), worldDefault);

    // A local chat line and a log line. Not while a catch-up simulates or a game loads, and only in a running game: it is no
    // letter, nothing simulated and nothing saved.
    private static void Announce(Faction colony, Storyteller teller)
    {
        Log.Message(ColonyDifficultyTexts.AppliedLog(colony.Name, teller.def.LabelCap.ToString(), DifficultyLabel(teller)));

        if (TickPatch.Simulating || Current.ProgramState != ProgramState.Playing)
            return;

        var summary = ColonyDifficultyTexts.Summary(teller.def.LabelCap.ToString(), DifficultyLabel(teller));
        Multiplayer.session?.AddMsg(ColonyDifficultyTexts.Changed(ExecutingPlayerName(), colony.Name, summary), false);
    }

    // The display name of the player whose command is executing: the id the server stamped on the command, looked up in the
    // session's player list (session data, so display only). Null when the player is not known any more; the text then uses
    // its fixed word.
    private static string? ExecutingPlayerName()
    {
        if (SessionIssuer.executingPlayerId is not { } id) return null;

        var players = Multiplayer.session?.players;
        if (players == null) return null;

        foreach (var p in players)
            if (p.id == id)
                return p.username;

        return null;
    }

    // Every refusal of the two commands. The log line is on every client; the message is for the player whose command
    // it was, on that client only (the window has closed, so nothing else tells them), and never while a catch-up
    // simulates. Display only.
    private static void Refuse(string reason, bool log = true)
    {
        if (log)
            Log.Warning(ColonyDifficultyTexts.RefusedLog(SessionIssuer.executingFactionId ?? -1, reason));

        if (TickPatch.currentExecutingCmdIssuedBySelf && !TickPatch.Simulating)
            Messages.Message(ColonyDifficultyTexts.RefusedMessage(reason), MessageTypeDefOf.RejectInput, false);
    }
}
