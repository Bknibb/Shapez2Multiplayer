using System.IO;
using System;

namespace Shapez2Multiplayer.Packets
{
    public class SendToAllPacket : IPacket
    {
        public IPacket Packet { get; set; }
        public byte[]? PacketData;
        public SendToAllPacket() { }
        public SendToAllPacket(IPacket packet)
        {
            Packet = packet;
        }
        public SendToAllPacket(byte[] packet)
        {
            PacketData = packet;
        }
        public void Decode(Stream stream)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                PacketData = ms.ToArray();
                if (PacketData.Length < 2 || PacketData[0] != 0)
                    throw new InvalidDataException("Invalid relay payload.");
                switch (PacketExtensions.PacketFromData(PacketData))
                {
                    case Packets.Packet.PlayerAction:
                    case Packets.Packet.PinChange:
                    case Packets.Packet.PlacementIndicatorData:
                    case Packets.Packet.UpdateBuildingMassSelection:
                    case Packets.Packet.UpdateIslandMassSelection:
                    case Packets.Packet.Cursor:
                    case Packets.Packet.ViewportPropertyChanged:
                    case Packets.Packet.PlayerInteractionStateChanged:
                    case Packets.Packet.UpdateBuildingConfiguration:
                    case Packets.Packet.UpdateWaypoint:
                    case Packets.Packet.DeleteWaypoint:
                        Packet = PacketExtensions.Decode(PacketData);
                        break;
                    default: throw new InvalidDataException("Invalid relay type.");
                }
            }
        }

        public bool Encode(Stream stream)
        {
            if (PacketData != null)
            {
                stream.Write(PacketData);
                return true;
            }
            var data = PacketExtensions.Encode(Packet);
            if (data == null) return false;
            stream.Write(data);
            return true;
        }

        public void Handle(IConnection? connection, InfoConnection? routedFrom = null)
        {
            if (connection == null || PacketData == null) throw new InvalidDataException("Invalid relay.");
            Packet.Handle(connection);
            if (Packet is PlayerActionPacket action && !action.Accepted) return;
            // Reuse the sender's bytes. Some configuration packets have no
            // live game object after decoding and cannot be re-encoded.
            var routed = new byte[PacketData.Length + 4];
            routed[0] = 1;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(routed.AsSpan(1), connection.UniversalId);
            System.Buffer.BlockCopy(PacketData, 1, routed, 5, PacketData.Length - 1);
            var kind = PacketExtensions.PacketFromData(PacketData);
            foreach (var peer in MultiplayerCore.socketManager.Connected)
                if (peer.UniversalId != connection.UniversalId) peer.Send(routed, kind);
        }
    }
}
