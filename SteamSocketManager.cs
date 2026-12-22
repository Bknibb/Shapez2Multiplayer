using Steamworks;
using Steamworks.Data;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Shapez2Multiplayer
{
    public class SteamSocketManager : SocketManager, ISocketManager
    {
        public IReadOnlyCollection<IConnection> Connected => _SteamConnections.Values;
        public bool Valid { get; private set; } = true;
        private Dictionary<uint, SteamConnection> _SteamConnections = new Dictionary<uint, SteamConnection>();

        public event Action<IConnection> DisconnectedEvent;
        public event Action<IConnection> ConnectedEvent;
        public event Action<IConnection, byte[]> MessageEvent;

        public override void OnConnected(Connection connection, ConnectionInfo info)
        {
            base.OnConnected(connection, info);
            var steamId = info.Identity.SteamId;
            var friend = new Friend(steamId);
            if (!string.IsNullOrWhiteSpace(friend.Name) && friend.Name != "[unknown]")
                SteamConnection.NameCache[connection.Id] = friend.Name;
            var steamConnection = new SteamConnection(connection);
            _SteamConnections.Add(connection.Id, steamConnection);
            if (string.IsNullOrWhiteSpace(friend.Name) || friend.Name == "[unknown]")
            {
                _ = friend.RequestInfoAsync().ContinueWith(_ =>
                {
                    var resolved = new Friend(steamId).Name;
                    if (Valid && _SteamConnections.ContainsKey(connection.Id) &&
                        !string.IsNullOrWhiteSpace(resolved) && resolved != "[unknown]")
                        SteamConnection.NameCache[connection.Id] = resolved;
                });
            }
            ConnectedEvent(steamConnection);
        }

        public override void OnDisconnected(Connection connection, ConnectionInfo info)
        {
            base.OnDisconnected(connection, info);
            if (!_SteamConnections.TryGetValue(connection.Id, out var source)) return;
            _SteamConnections.Remove(connection.Id);
            if (Valid) DisconnectedEvent(source);
            SteamConnection.NameCache.Remove(connection.Id);
        }

        public override void OnMessage(Connection connection, NetIdentity identity, IntPtr data, int size, long messageNum, long recvTime, int channel)
        {
            var buffer = new byte[size];
            Marshal.Copy(data, buffer, 0, size);
            if (Valid && _SteamConnections.TryGetValue(connection.Id, out var peer)) MessageEvent(peer, buffer);
        }

        public void Update()
        {
            SteamClient.RunCallbacks();
            Receive();
        }

        void ISocketManager.Close()
        {
            Valid = false;
            base.Close();
        }
    }
}
