using Multiplayer.API;
using RimWorld;

namespace Multiplayer.Client.Persistent;

public class MpTransferableReference
{
    public ISessionWithTransferables session;
    public Transferable transferable;

    public MpTransferableReference(ISessionWithTransferables session, Transferable transferable)
    {
        this.session = session;
        this.transferable = transferable;
    }

    public int CountToTransfer
    {
        get => transferable.CountToTransfer;
        set => transferable.CountToTransfer = value;
    }

    /// <summary>
    /// The cancel of the synced transferable count (SyncFields.SyncTradeableCount): a session with an owner takes count
    /// changes only from its owner's players (SessionIssuer). Sessions without an owner take them from everyone.
    /// </summary>
    public static bool RefusesCountChange(object target, object value) =>
        target is MpTransferableReference { session: IIssuerOwnedSession owned } && !SessionIssuer.Allows(owned);

    public override int GetHashCode() => transferable.GetHashCode();
    public override bool Equals(object obj) => obj is MpTransferableReference tr && tr.transferable == transferable;
}
