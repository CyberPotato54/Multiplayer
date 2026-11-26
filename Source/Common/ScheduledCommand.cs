using System.Collections.Generic;

namespace Multiplayer.Common
{
    public class ScheduledCommand(CommandType type, int ticks, int factionId, int mapId, int playerId, byte[] data)
    {
        public const int NoFaction = -1;
        public const int Global = -1;
        public const int NoPlayer = -1;

        public readonly CommandType type = type;
        public readonly int ticks = ticks;
        public readonly int factionId = factionId;
        public readonly int mapId = mapId;
        public readonly int playerId = playerId;
        public readonly byte[] data = data;

        /// <summary>
        /// The command's place in the send order of its log, across every tickable id; NoOrder when unknown. The server
        /// stamps it in CommandHandler.Send, and it travels in the stored form (Serialize): in Server_WorldData, in the
        /// stored command files and in replays. A client numbers the commands it holds again in its own arrival order
        /// (CommandQueues.NumberInSendOrder, MultiplayerSession.ScheduleCommand). Only the relative order counts.
        /// </summary>
        public long order = NoOrder;

        public const long NoOrder = -1;

        public override string ToString() =>
            $"Cmd: {type}, faction: {factionId}, map: {mapId}, ticks: {ticks}, player: {playerId}";

        // The stored form. The send position follows the data when it is known; a frame of the released build
        // (protocol 5702) ends after the data and reads as NoOrder.
        public static byte[] Serialize(ScheduledCommand cmd)
        {
            ByteWriter writer = new ByteWriter();
            writer.WriteEnum(cmd.type);
            writer.WriteInt32(cmd.ticks);
            writer.WriteInt32(cmd.factionId);
            writer.WriteInt32(cmd.mapId);
            writer.WriteInt32(cmd.playerId);
            writer.WritePrefixedBytes(cmd.data);
            if (cmd.order >= 0)
                writer.WriteLong(cmd.order);

            return writer.ToArray();
        }

        public static ScheduledCommand Deserialize(ByteReader data)
        {
            CommandType cmd = data.ReadEnum<CommandType>();
            int ticks = data.ReadInt32();
            int factionId = data.ReadInt32();
            int mapId = data.ReadInt32();
            int playerId = data.ReadInt32();
            byte[] extraBytes = data.ReadPrefixedBytes()!;
            long order = data.Left >= sizeof(long) ? data.ReadLong() : NoOrder;

            return new ScheduledCommand(cmd, ticks, factionId, mapId, playerId, extraBytes)
            {
                order = order < 0 ? NoOrder : order
            };
        }

        public static List<ScheduledCommand> DeserializeCmds(byte[] data)
        {
            var reader = new ByteReader(data);

            int count = reader.ReadInt32();
            var result = new List<ScheduledCommand>(count);
            for (int i = 0; i < count; i++)
                result.Add(Deserialize(new ByteReader(reader.ReadPrefixedBytes()!)));

            return result;
        }

        public static byte[] SerializeCmds(List<ScheduledCommand> cmds)
        {
            ByteWriter writer = new ByteWriter();

            writer.WriteInt32(cmds.Count);
            foreach (var cmd in cmds)
                writer.WritePrefixedBytes(Serialize(cmd));

            return writer.ToArray();
        }
    }
}
