namespace Multiplayer.Harness.Shared;

/// <summary>An order-independent hash of a set of object hashes: the count, the wrapping sum and the xor.</summary>
public struct SetHash
{
    public int Count;
    public ulong Sum;
    public ulong Xor;

    public void Add(ulong objectHash)
    {
        Count++;
        Sum = unchecked(Sum + objectHash);
        Xor ^= objectHash;
    }

    public override string ToString() => $"{Count}:{Sum:x16}:{Xor:x16}";
}
