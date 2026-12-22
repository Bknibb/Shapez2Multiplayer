using ENet;
using Shapez2Multiplayer.Packets;
using System;
using System.Collections.Generic;

namespace Shapez2Multiplayer
{
    public class ENetConnection : IConnection, IEquatable<ENetConnection>
    {
        public Peer Peer;
        public static readonly Dictionary<uint, string> NameCache = new Dictionary<uint, string>();
        public ENetConnection(Peer peer)
        {
            Peer = peer;
            if (Peer.IsSet) Peer.Timeout(64, 30000, 180000);
            Channel = new ReliableChannel(Transmit);
        }
        public bool Host { get; }
        public ENetConnection(Peer peer, bool host)
        {
            Peer = peer;
            if (Peer.IsSet) Peer.Timeout(64, 30000, 180000);
            Channel = new ReliableChannel(Transmit);
            Host = host;
            if (host) UniversalId = 0;
        }

        public uint Id { get => Peer.ID; }
        public uint UniversalId { get; } = MultiplayerCore.CurrentUniversalId++;
        public string? Name => NameCache.GetValueOrDefault(Id, $"Player {UniversalId}");
        public int Ping => (int)Peer.RoundTripTime;

        public void Close()
        {
            Channel.Pump(64);
            if (Peer.IsSet) Peer.DisconnectLater(0);
        }

        public ReliableChannel Channel { get; }
        public bool Send(byte[] data, Packets.Packet type) => Channel.Send(data, type);
        bool Transmit(byte[] frame)
        {
            var packet = new ENet.Packet();
            packet.Create(frame, PacketFlags.Reliable);
            if (Peer.Send(0, ref packet)) return true;
            packet.Dispose();
            return false;
        }

        public static implicit operator Peer(ENetConnection connection) => connection.Peer;

        public bool Equals(IConnection? other)
        {
            return other is ENetConnection connection && Equals(connection);
        }
        public bool Equals(ENetConnection? other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return Id == other.Id;
        }
        public override bool Equals(object obj)
        {
            return obj is ENetConnection connection && Equals(connection);
        }
        public override int GetHashCode()
        {
            return (int)Id;
        }
        public static bool operator ==(ENetConnection? left, ENetConnection? right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left is null) return false;
            return left.Equals(right);
        }
        public static bool operator !=(ENetConnection? left, ENetConnection? right) => !(left == right);
    }
}
