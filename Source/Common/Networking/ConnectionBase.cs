using System;
using System.Collections.Generic;
using Multiplayer.Common.Networking.Packet;

namespace Multiplayer.Common
{
    public abstract class ConnectionBase
    {
        /// Available ONLY server-side. Always null client-side.
        public string? username;
        public ServerPlayer? serverPlayer;

        public virtual int Latency { get; set; }

        /// The source address of the connection on a server, for the per-source limits. Null when the transport has none.
        public virtual string? RemoteAddress => null;

        /// Reliable packets that wait in the transport's send queue. A transport without a queue says 0.
        public virtual int QueuedReliablePackets => 0;

        public ConnectionStateEnum State { get; private set; }
        public MpConnectionState? StateObj { get; private set; }
        // If lenient is set, reliable packets without handlers are ignored instead of throwing an exception.
        // This is set during rejoining and is usually caused by connection state mismatch.
        public bool Lenient { get; set; }

        public void ChangeState(MpConnectionState state)
        {
            if (StateObj != null)
                StateObj.alive = false;

            DiscardPartialFragments();
            State = MpConnectionState.GetStateEnumOf(state);
            StateObj = state;
            StateObj?.StartState();
        }

        public void ChangeState(ConnectionStateEnum state)
        {
            if (StateObj != null)
                StateObj.alive = false;

            DiscardPartialFragments();
            State = state;
            StateObj = MpConnectionState.CreateState(state, this);
            StateObj?.StartState();
        }

        public void Send(Packets id) => Send(id, []);

        public void Send(SerializedPacket packet, bool reliable = true) => Send(packet.id, packet.data, reliable);

        public void Send<T>(T packet, bool reliable = true) where T : struct, IPacket
        {
            var writer = new ByteWriter();
            packet.Bind(new PacketWriter(writer));

            Send(packet.GetId(), writer.ToArray(), reliable);
        }

        protected virtual void Send(Packets id, byte[] message, bool reliable = true)
        {
            if (State == ConnectionStateEnum.Disconnected)
                return;

            if (message.Length > MaxSinglePacketSize)
                throw new PacketSendException($"Packet {id} too big for sending ({message.Length}>{MaxSinglePacketSize})");

            byte[] full = new byte[1 + message.Length];
            full[0] = (byte)(Convert.ToByte(id) & 0x3F);
            message.CopyTo(full, 1);

            SendRaw(full, reliable);
        }

        // Steam doesn't like messages bigger than a megabyte
        public const int MaxSinglePacketSize = 65_536;
        // We can send a single packet up to MaxSinglePacketSize but when specifically sending a fragmented packet,
        // use smaller sizes so that we have more control over them.
        public const int MaxFragmentPacketSize = 1024;
        // Max size of a packet that can be sent fragmented. It is not possible to send any packets larger than this.
        public const int MaxFragmentPacketTotalSize = 33_554_432;

        private const int FragNone = 0x0;
        private const int FragMore = 0x40;
        private const int FragEnd  = 0x80;

        private byte sendFragId;

        // All fragmented packets need to be sent from the same thread
        public void SendFragmented(Packets id, byte[] message)
        {
            if (State == ConnectionStateEnum.Disconnected)
                return;

            // +1 for Send metadata's overhead
            if (message.Length + 1 <= MaxFragmentPacketSize)
            {
                Send(id, message);
                return;
            }

            // every packet has an additional 2 bytes of overhead
            const int maxFragmentSize = MaxFragmentPacketSize - 2;
            // the first packet has an additional 6 bytes of overhead
            var totalLength = message.Length + 6;
            if (totalLength > MaxFragmentPacketTotalSize)
            {
                throw new PacketSendException(
                    $"Tried to send too big packet {id}. Max size: {MaxFragmentPacketTotalSize}, requested size (incl. overhead): {totalLength}.");
            }

            // Divide rounding up
            var fragParts = (totalLength + maxFragmentSize - 1) / maxFragmentSize;
            var fragId = sendFragId++;
            int read = 0;
            var writer = new ByteWriter(MaxFragmentPacketSize);
            while (read < message.Length)
            {
                // 1st packet contains 6 bytes of extra metadata.
                int len = read == 0
                    ? Math.Min(maxFragmentSize - 6, message.Length - read)
                    : Math.Min(maxFragmentSize, message.Length - read);
                int fragState = (read + len >= message.Length) ? FragEnd : FragMore;
                byte headerByte = (byte)((Convert.ToByte(id) & 0x3F) | fragState);

                // Write the packet id and fragment state: MORE or END
                writer.WriteByte(headerByte);
                writer.WriteByte(fragId);

                // Send the message length with the first packet
                if (read == 0)
                {
                    writer.WriteUShort(Convert.ToUInt16(fragParts));
                    writer.WriteUInt32(Convert.ToUInt32(message.Length));
                }

                // Copy the message fragment
                writer.WriteFrom(message, read, len);

                // SendRaw copies this data so we can freely clear the writer after it executes.
                SendRaw(writer.ToArray(), reliable: true);
                writer.SetLength(0);

                read += len;
            }
        }

        public void SendFragmented(SerializedPacket packet) => SendFragmented(packet.id, packet.data);

        protected abstract void SendRaw(byte[] raw, bool reliable = true);

        public virtual void HandleReceiveRaw(ByteReader data, bool reliable)
        {
            if (State == ConnectionStateEnum.Disconnected)
                return;

            if (data.Left == 0)
                throw new PacketReadException("No packet id");

            byte info = data.ReadByte();
            byte msgId = (byte)(info & 0x3F);
            byte fragState = (byte)(info & 0xC0);

            int msgLen = data.Left;
            HandleReceiveMsg(msgId, fragState, data, reliable);
            if (data.Left > 0)
                ServerLog.Error($"Packet was not fully consumed: {msgId}, msg len: {msgLen}");
        }

        private const int MaxFragmentedPackets = 1;
        private readonly List<(/* fragId */ byte, FragmentedPacket)> fragments = [];
        // Fragmented packet whose remaining fragments are dropped, or -1. Fragments of one packet are sent back to
        // back on the reliable ordered channel, so a fragment with another id means this one is over.
        private int discardedFragId = -1;

        // Standalone server side: "No handler" lines logged for this connection, and how many are logged at most.
        private int unhandledLogged;
        private const int MaxUnhandledLogged = 5;

        protected virtual void HandleReceiveMsg(int msgId, int fragState, ByteReader reader, bool reliable)
        {
            if (msgId is < 0 or >= (int)Packets.Count)
                throw new PacketBadIdException(msgId);

            Packets packetType = (Packets)msgId;
            if (reader.Left > MaxSinglePacketSize)
                throw new PacketReadException($"Packet {packetType} too big {reader.Left}>{MaxSinglePacketSize}");

            if (fragState != FragNone && discardedFragId != -1)
            {
                if (reader.Left > 0 && reader.PeekByte() == discardedFragId)
                {
                    if (fragState == FragEnd) discardedFragId = -1;
                    reader.Seek(reader.Length);
                    return;
                }

                discardedFragId = -1;
            }

            var handler = StateObj?.GetPacketHandler(packetType);
            if (handler == null)
            {
                // On a standalone server anyone who reaches the port can send these. A connection that has not passed
                // the password is closed by the first one, and a logged-in player's are logged a few times only, so
                // neither can flood the log.
                var standaloneServerSide = serverPlayer != null && MultiplayerServer.instance?.IsStandaloneServer == true;
                if ((reliable && !Lenient) || (standaloneServerSide && username == null))
                    throw new PacketReadException($"No handler for packet {packetType} in state {State}");
                if (!standaloneServerSide || unhandledLogged++ < MaxUnhandledLogged)
                    ServerLog.Error($"No handler for packet {packetType} in state {State}");

                // Also drop the rest of a fragmented packet; a later state could otherwise mistake its next
                // fragment for the start of a new packet.
                if (fragState != FragNone && reader.Left > 0)
                {
                    var fragId = reader.PeekByte();
                    fragments.RemoveAll(f => f.Item1 == fragId);
                    if (fragState != FragEnd) discardedFragId = fragId;
                }

                reader.Seek(reader.Length);
                return;
            }

            if (fragState == FragNone) ExecuteMessageHandler(handler, packetType, reader);
            else HandleReceiveFragment(reader, packetType, handler);
        }

        private void HandleReceiveFragment(ByteReader reader, Packets packetType, PacketHandlerInfo handler)
        {
            if (!handler.Fragment) throw new PacketReadException($"Packet {packetType} can't be fragmented");
            if (reader.Left > MaxFragmentPacketSize)
                throw new PacketReadException($"Packet fragment {packetType} too big {reader.Left}>{MaxFragmentPacketSize}");

            var fragId = reader.ReadByte();
            var fragIndex = fragments.FindIndex(frag => frag.Item1 == fragId);
            FragmentedPacket fragPacket;
            if (fragIndex == -1)
            {
                if (fragments.Count >= MaxFragmentedPackets)
                    throw new PacketReadException(
                        $"High number of fragmented packets at once! {fragments.Count}/{MaxFragmentedPackets}. This will likely cause issues. Dropping the just received fragmented packet (packet type: {packetType}, fragment id: {fragId}).");

                var expectedParts = reader.ReadUShort();
                var expectedSize = reader.ReadUInt32();
                if (expectedParts < 2)
                    ServerLog.Error($"Received fragmented packet with only {expectedParts} expected parts (packet type: {packetType}, fragment id: {fragId}, expected size: {expectedSize}).");
                if (expectedSize > MaxFragmentPacketTotalSize)
                    throw new PacketReadException($"Full packet {packetType} too big {expectedSize}>{MaxFragmentPacketTotalSize}");

                fragPacket = FragmentedPacket.Create(packetType, expectedParts, expectedSize);
                fragIndex = fragments.Count;
                fragments.Add((fragId, fragPacket));
            }
            else
                (_, fragPacket) = fragments[fragIndex];

            if (fragPacket.Id != packetType)
                throw new PacketReadException(
                    $"Received fragment part with different packet id! {fragPacket.Id} != {packetType}");

            // A part past the declared total would grow the buffer beyond what the header claimed (final sweep L-14).
            if ((long)fragPacket.ReceivedSize + reader.Left > fragPacket.ExpectedSize)
                throw new PacketReadException(
                    $"Fragmented packet {packetType} (fragId {fragId}) goes past its declared {fragPacket.ExpectedSize} bytes");

            fragPacket.Append(reader.GetBuffer(), reader.Position, reader.Left);
            reader.Seek(reader.Length);

            if (fragPacket.ReceivedPartsCount < fragPacket.ExpectedPartsCount)
            {
                handler.FragmentHandler?.Invoke(StateObj, fragPacket);
                return;
            }

            if (fragPacket.ReceivedSize != fragPacket.ExpectedSize)
                throw new PacketReadException($"Fragmented packet {packetType} (fragId {fragId}) recombined with different than expected size: {fragPacket.ReceivedSize} != {fragPacket.ExpectedSize}");

            fragments.RemoveAt(fragIndex);
            ExecuteMessageHandler(handler, packetType, new ByteReader(fragPacket.Data.GetBuffer()));
        }

        // A partially received fragmented packet was meant for the old state. Without this, it would stay in
        // fragments forever and the next fragmented packet would fail with "High number of fragmented packets".
        private void DiscardPartialFragments()
        {
            foreach (var (fragId, fragPacket) in fragments)
            {
                ServerLog.Verbose($"{this} dropping partially received {fragPacket.Id} " +
                                  $"({fragPacket.ReceivedPartsCount}/{fragPacket.ExpectedPartsCount} parts) on state change");
                discardedFragId = fragId;
            }

            fragments.Clear();
        }

        // Internal for the test that pins the login packets' failure text.
        internal void ExecuteMessageHandler(PacketHandlerInfo handler, Packets packet, ByteReader data)
        {
            var pos = data.Position;
            try
            {
                handler.Method(StateObj, data);
            }
            catch (Exception e)
            {
                // Don't assume the actual packet's data is at index 0. Packets store extra metadata at the start
                // of the same ByteReader. We do not care about that metadata here.
                var packetLen = data.Length - pos;
                // The login packets carry nonces, proofs, verifiers and seals, and the bootstrap settings the server
                // password's verifier: their failure names the id and length.
                if (ShowsNoBytes(packet))
                    throw new PacketReadException($"Exception handling packet {packet} in state {State} ({packetLen} bytes)", e);
                var bytesToShow = Math.Min(128, packetLen);
                var bytes = data.GetBuffer().SubArray(pos, bytesToShow);
                var bytesStr = bytes.ToHexString();
                throw new PacketReadException($"Exception handling packet {packet} in state {State} (first {bytesToShow}/{packetLen} bytes: {bytesStr})", e);
            }
        }

        /// <summary>The login packets, whose bytes no log line shows (packets 55 to 58).</summary>
        public static bool IsLoginPacket(Packets packet) =>
            packet is Packets.Client_LoginStart or Packets.Server_LoginChallenge or Packets.Client_LoginProof
                or Packets.Server_LoginResult;

        /// <summary>
        /// The packets whose bytes no failure line shows: the login packets and Client_BootstrapSettings, which carries
        /// the server password's verifier.
        /// </summary>
        public static bool ShowsNoBytes(Packets packet) =>
            IsLoginPacket(packet) || packet == Packets.Client_BootstrapSettings;

        public void Close(MpDisconnectReason reason, byte[]? data = null)
        {
            // Ideally, we'd send the final packet here and let OnClose handle only the connection teardown.
            // However, LiteNetLib closes connections immediately, discarding any queued packets.
            // To ensure reliable delivery before closing, data must be sent via the Disconnect method itself.

            // State.IsServer check only used when disconnecting from a self-hosted local server
            if (State != ConnectionStateEnum.Disconnected && State.IsServer())
                OnClose(new ServerDisconnectPacket { reason = reason, data = data ?? [] });
            else
                OnClose(null);
        }

        protected abstract void OnClose(ServerDisconnectPacket? goodbye);

        /// Invoked after a keep alive timer arrives. Only used by the server
        public virtual void OnKeepAliveArrived(bool idMatched)
        {
        }
    }
}
