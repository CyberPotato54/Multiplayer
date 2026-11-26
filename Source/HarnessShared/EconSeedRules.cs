namespace Multiplayer.Harness.Shared;

/// <summary>What the economy seeds (econ-a and econ-a-sync, and so every seed made from them) fix about the game and
/// about colony A (ledger ruling A96). The plain, mf and solo seeds keep Cassandra on Rough.</summary>
public static class EconSeedRules
{
    /// <summary>The storyteller of the economy seeds: Cassandra, as every seed.</summary>
    public const string StorytellerDefName = "Cassandra";

    /// <summary>The difficulty of the economy seeds. The gate tests deliveries between colonies that nobody tends, and
    /// one raider that destroys the power cell tests nothing the rows name. Peaceful (Difficulties.xml) sets
    /// threatScale 0.1, allowBigThreats false, allowIntroThreats false, allowViolentQuests false and
    /// predatorsHuntHumanlikes false; small-threat letters still come, so a letter pause stays covered.</summary>
    public const string DifficultyDefName = "Peaceful";

    /// <summary>The colonists the seed's caravan takes.</summary>
    public const int CaravanColonists = 2;

    /// <summary>The colonists that stay at home in colony A, so a downed one is rescued and tended.</summary>
    public const int HomeColonists = 2;

    /// <summary>The adult colonists the seed builder adds to colony A, given the colonists it starts with: the
    /// caravan and the home together need CaravanColonists + HomeColonists.</summary>
    public static int ColonistsToAdd(int startingColonists) =>
        Math.Max(0, CaravanColonists + HomeColonists - startingColonists);
}
