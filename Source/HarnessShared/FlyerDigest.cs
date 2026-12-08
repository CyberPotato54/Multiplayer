namespace Multiplayer.Harness.Shared;

/// <summary>
/// The cell a digest hashes for a thing. A PawnFlyer's Position is rewritten only by drawing (PawnFlyer.RecomputePosition, called from
/// the DrawPos getter and DynamicDrawPhaseAt; decompile RimWorld/PawnFlyer.cs), so the client that views the map moves an in-flight
/// flyer by a cell and the client that does not leaves it: a difference the digest would call a desync (rig round 9, dlc-mono3, a
/// PawnFlyer_Stun of a pit gate emergence). A flyer hashes a fixed value instead of a position; its id, def, hit points and faction still count.
/// </summary>
public static class FlyerDigest
{
    public const int Unowned = -2;

    public static int[] Cell(bool flyer, int x, int y, int z) => flyer ? [Unowned, Unowned, Unowned] : [x, y, z];
}
