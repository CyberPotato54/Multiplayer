namespace Multiplayer.Harness.Shared;

/// <summary>
/// The optional words of `bind-settle-tile name caravanId [rock [teleport]]`. Without them the verb takes the valid empty tile the
/// caravan reaches soonest among the ten nearest within <see cref="PlainDistance"/> tiles. With `rock` only a tile whose map has plain
/// rock counts: hilliness SmallHills or more, and no mutator that changes the ore (the hilliness for ore generation, Odyssey's
/// MineralRich), because the ore of a settled map is what the row counts. Such tiles are rarer, so the search reaches
/// <see cref="RockDistance"/> tiles. With `teleport` after it the plan will not walk the caravan but send it there with the debug
/// teleport (`caravan-teleport`), so the walk estimate (42,000 ticks and more on a far tile) writes no `settle-walk` precondition.
/// The choice is the same on every client of the same world: it reads only the world grid and the caravan's tile, and draws no
/// random number.
/// </summary>
public static class SettleTileFilter
{
    public const string Rock = "rock", Teleport = "teleport";

    public const int PlainDistance = 6, RockDistance = 14;

    public static int MaxDistance(bool rock) => rock ? RockDistance : PlainDistance;

    /// <summary>The reason the arguments of bind-settle-tile (name, caravan, optional filter, optional travel) are refused, or null.</summary>
    public static string? Check(IReadOnlyList<string> args)
    {
        const string verb = "bind-settle-tile";
        if (args.Count is < 2 or > 4)
            return $"{verb} takes 2 to 4 arguments, got {args.Count}";
        if (!PlanText.IsBindName(args[0]))
            return $"{verb}: the name must be a bind name, got '{args[0]}'";
        if (!DlcChecks.IdOrName(args[1]))
            return $"{verb}: the caravan must be a caravan id or a $name, got '{args[1]}'";
        if (args.Count >= 3 && args[2] != Rock)
            return $"{verb}: the filter must be {Rock}, got '{args[2]}'";
        if (args.Count == 4 && args[3] != Teleport)
            return $"{verb}: the fourth word must be {Teleport}, got '{args[3]}'";
        return null;
    }

    /// <summary>The reason the arguments of caravan-teleport (caravanId) are refused, or null.</summary>
    public static string? CheckTeleport(IReadOnlyList<string> args)
    {
        const string verb = "caravan-teleport";
        if (args.Count != 1)
            return $"{verb} takes 1 argument, got {args.Count}";
        return DlcChecks.IdOrName(args[0]) ? null : $"{verb}: the caravan must be a caravan id or a $name, got '{args[0]}'";
    }
}
