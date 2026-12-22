using Steamworks;
using Steamworks.Data;
using System;
using System.Runtime.InteropServices;
using static Shapez2Multiplayer.MultiplayerCore;

namespace Shapez2Multiplayer
{
    public class SteamConnectionManager : ConnectionManager, IConnectionManager
    {
        public IConnection Connection { get; private set; }

        public bool Connected => base.Connected;

        public event Action<DisconnectReason> DisconnectedEvent;
        public event Action ConnectedEvent;
        public event Action<byte[]> MessageEvent;

        public SteamConnectionManager()
        {

        }

        public override void OnConnected(ConnectionInfo info)
        {
            base.OnConnected(info);
            Connection = new SteamConnection(base.Connection);
            var steamId = info.Identity.SteamId;
            var friend = new Friend(steamId);
            if (!string.IsNullOrWhiteSpace(friend.Name) && friend.Name != "[unknown]")
                SteamConnection.NameCache[base.Connection.Id] = friend.Name;
            else
            {
                var connId = base.Connection.Id;
                _ = friend.RequestInfoAsync().ContinueWith(_ =>
                {
                    var resolved = new Friend(steamId).Name;
                    if (Connected && !string.IsNullOrWhiteSpace(resolved) && resolved != "[unknown]")
                        SteamConnection.NameCache[connId] = resolved;
                });
            }
            ConnectedEvent();
        }

        public override void OnDisconnected(ConnectionInfo info)
        {
            base.OnDisconnected(info);
            DisconnectedEvent(info.EndReason == NetConnectionEnd.Misc_Timeout || info.EndReason == NetConnectionEnd.Remote_Timeout ? DisconnectReason.Timedout : DisconnectReason.Lostconnection);
        }

        public override void OnMessage(IntPtr data, int size, long messageNum, long recvTime, int channel)
        {
            var buffer = new byte[size];
            Marshal.Copy(data, buffer, 0, size);
            MessageEvent(buffer);
        }

        public void Close()
        {
            base.Close();
        }

        public void Update()
        {
            SteamClient.RunCallbacks();
            Receive();
        }
    }
}
