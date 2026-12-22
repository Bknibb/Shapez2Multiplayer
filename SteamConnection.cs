using Shapez2Multiplayer.Packets;
using Steamworks.Data;
using System.Collections.Generic;

namespace Shapez2Multiplayer
{
    public class SteamConnection : IConnection
    {
        public Connection Connection;
        public static readonly Dictionary<uint, string> NameCache = new Dictionary<uint, string>();

        public SteamConnection(Connection connection)
        {
            Connection = connection;
            Channel = new ReliableChannel(Transmit);
        }

        public uint Id { get => Connection.Id; set => Connection.Id = value; }
        public uint UniversalId { get; } = MultiplayerCore.CurrentUniversalId++;
        public int Ping => Connection.QuickStatus().Ping;

        public string? Name => NameCache.GetValueOrDefault(Id, $"Player {UniversalId}");

        public void Close()
        {
            Channel.Pump(64);
            Connection.Flush();
            Connection.Close(linger: true);
        }

        public ReliableChannel Channel { get; }
        public bool Send(byte[] data, Packet type) => Channel.Send(data, type);
        bool Transmit(byte[] frame) => Connection.SendMessage(frame, SendType.Reliable) == Steamworks.Result.OK;

        public static implicit operator Connection(SteamConnection connection) => connection.Connection;
        public bool Equals(IConnection? other)
        {
            return other is SteamConnection connection && Equals(connection);
        }
        public bool Equals(SteamConnection? other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return Connection == other.Connection;
        }
        public override bool Equals(object obj)
        {
            return obj is SteamConnection connection && Equals(connection);
        }
        public override int GetHashCode()
        {
            return Connection.GetHashCode();
        }
        public static bool operator ==(SteamConnection? left, SteamConnection? right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left is null) return false;
            return left.Equals(right);
        }
        public static bool operator !=(SteamConnection? left, SteamConnection? right) => !(left == right);
    }
}
