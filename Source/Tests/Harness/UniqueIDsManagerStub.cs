namespace RimWorld;

/// <summary>Stands in for the game's UniqueIDsManager, so that DriverRulesTest can emit IL that names its two id
/// counters and check that the scan finds a store to them.</summary>
public sealed class UniqueIDsManager
{
    public int nextThingID;
    public int nextJobID;
}
