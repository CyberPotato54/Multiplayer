using System;
using HarmonyLib;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common.Accounts.Client;

/// <summary>
/// The game's record of one login on one connection, kept by the joining state. A server that asks for a password
/// must prove that it holds it (a Server_LoginResult whose signature checks) before the join goes on. Every packet the
/// joining state receives passes <see cref="Filter"/>, which turns each packet outside <see cref="ArrivesBeforeProof"/>
/// into a leave until then; the join handlers also ask <see cref="MayGoOn"/> first. It lives in Common so the tests
/// reach it; the joining state itself needs the game. Every member runs on the main thread except <see cref="Answer"/>.
/// </summary>
public sealed class ClientLoginSteps
{
    private enum Step { None, Started, Answering, Answered, Proved, Abandoned }

    private bool armed;
    private bool needsProof;
    private Step step;

    /// <summary>The exchange of this connection. Null before a start and once the accepted login took its key.</summary>
    public ClientLoginExchange? Exchange { get; private set; }

    /// <summary>
    /// True when the join may go on: Server_ProtocolOk ran, and the server asked for no password or proved that it holds
    /// the password. False before Server_ProtocolOk, so the gate fails closed.
    /// </summary>
    public bool MayGoOn => armed && step != Step.Abandoned && (!needsProof || step == Step.Proved);

    /// <summary>True when the server asked for a password at Server_ProtocolOk. False before it.</summary>
    public bool NeedsProof => needsProof;

    /// <summary>True once the game left this login. Nothing opens it again.</summary>
    public bool Abandoned => step == Step.Abandoned;

    /// <summary>
    /// Server_ProtocolOk: a server with a password must prove it. False, with nothing changed, for a second one on the
    /// same connection and after <see cref="Abandon"/>; the caller leaves then.
    /// </summary>
    public bool OnProtocolOk(bool hasPassword)
    {
        if (armed || step != Step.None) return false;
        armed = true;
        needsProof = hasPassword;
        return true;
    }

    /// <summary>
    /// The game leaves this login: drops the exchange with its secrets and stops the join for good. Begin, the challenge,
    /// the result and a later Server_ProtocolOk are refused from now on.
    /// </summary>
    public void Abandon()
    {
        step = Step.Abandoned;
        Exchange = null;
    }

    /// <summary>
    /// The packets a server sends before it proves the password: the refusal, Server_ProtocolOk, the bootstrap state
    /// (sent right after Server_ProtocolOk), the challenge and the result. Every other packet moves the join on.
    /// </summary>
    public static bool ArrivesBeforeProof(Packets id) =>
        id is Packets.Server_Disconnect or Packets.Server_ProtocolOk or Packets.Server_Bootstrap
            or Packets.Server_LoginChallenge or Packets.Server_LoginResult;

    /// <summary>
    /// The handler the joining state runs for a packet: the registered one, or, while the join may not go on, one that
    /// reads nothing and calls leave for every packet outside <see cref="ArrivesBeforeProof"/>. A fragmented packet
    /// leaves at its first part. No handler stays no handler.
    /// </summary>
    public PacketHandlerInfo? Filter(Packets id, PacketHandlerInfo? handler, Action leave)
    {
        if (handler == null || ArrivesBeforeProof(id) || MayGoOn) return handler;
        return new PacketHandlerInfo(
            (_, data) =>
            {
                data.Seek(data.Length);
                leave();
            },
            handler.Fragment,
            handler.Fragment
                ? (FastInvokeHandler)((_, _) =>
                {
                    leave();
                    return null!;
                })
                : null);
    }

    /// <summary>
    /// The start packet of the exchange, or null when a login already began on this connection (the server takes one
    /// start per connection).
    /// </summary>
    public ClientLoginStartPacket? Begin(ClientLoginExchange exchange)
    {
        if (exchange == null) throw new ArgumentNullException(nameof(exchange));
        if (step != Step.None) return null;
        Exchange = exchange;
        step = Step.Started;
        return exchange.Start;
    }

    /// <summary>The exchange that answers this challenge. Null without a start and for every challenge after the first.</summary>
    public ClientLoginExchange? TakeChallenge()
    {
        if (step != Step.Started) return null;
        step = Step.Answering;
        return Exchange;
    }

    /// <summary>
    /// Back on the main thread with the worker's proof. False when the answer belongs to an exchange this record no
    /// longer holds, so the caller drops it.
    /// </summary>
    public bool OnAnswered(ClientLoginExchange exchange)
    {
        if (step != Step.Answering || !ReferenceEquals(exchange, Exchange)) return false;
        step = Step.Answered;
        return true;
    }

    /// <summary>
    /// True when the result's signature checks against the exchange whose proof was sent. A result before the proof
    /// went out, or a second one, is false.
    /// </summary>
    public bool OnResult(ServerLoginResultPacket result)
    {
        if (step != Step.Answered || Exchange == null || !Exchange.CheckResult(result)) return false;
        step = Step.Proved;
        return true;
    }

    /// <summary>
    /// The key a saved login keeps, from a proved exchange only, and drops the exchange with the secrets it holds.
    /// Null without a proved exchange, and on every call after the first.
    /// </summary>
    public SavedKey? TakeKeyToSave()
    {
        var key = step == Step.Proved ? Exchange?.KeyToSave : null;
        Exchange = null;
        return key;
    }

    /// <summary>The exchange, or null when its constructor refuses the secrets. The exception is not kept.</summary>
    public static ClientLoginExchange? NewExchange(string name, LoginIntent intent, LoginMode mode,
        LoginSecrets secrets)
    {
        try
        {
            return new ClientLoginExchange(name, intent, mode, secrets);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The proof for the challenge, or null for a bad challenge and for any exception. Runs PBKDF2, so the game calls
    /// it on a worker thread. The exception is not kept: its message could name the challenge.
    /// </summary>
    public static ClientLoginProofPacket? Answer(ClientLoginExchange exchange, ServerLoginChallengePacket challenge)
    {
        try
        {
            return exchange.Answer(challenge);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public override string ToString() => $"ClientLoginSteps {{ Step = {step}, NeedsProof = {needsProof} }}";
}
