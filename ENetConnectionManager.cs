using ENet;
using Shapez2Multiplayer.Packets;
using Steamworks;
using System;
using static Shapez2Multiplayer.MultiplayerCore;

namespace Shapez2Multiplayer
{
    public class ENetConnectionManager : IConnectionManager
    {
        public Host host;
        public Peer peer;
        public bool Connected = false;
        public IConnection Connection { get; }
        bool IConnectionManager.Connected => Connected;

        public event Action<DisconnectReason> DisconnectedEvent;
        public event Action ConnectedEvent;
        public event Action<byte[]> MessageEvent;

        public ENetConnectionManager(Host host, Peer peer)
        {
            this.host = host;
            this.peer = peer;
            Connection = new ENetConnection(peer);
        }

        bool closed;
        public void Close()
        {
            if (closed) return;
            closed = true;
            Connection.Channel.Pump(64);
            if (peer.IsSet) peer.Disconnect(0);
            host.Flush();
            host.Dispose();
        }

        public void OnConnected()
        {
            Connected = true;
            ConnectedEvent();
        }

        public void OnDisconnected(DisconnectReason reason)
        {
            Connected = false;
            DisconnectedEvent(reason);
        }

        public void OnMessage(ENet.Packet packet)
        {
            var buffer = new byte[packet.Length];
            packet.CopyTo(buffer);
            MessageEvent(buffer);
        }

        public void Update()
        {
            bool polled = false;

            while (!closed && !polled)
            {
                if (host.CheckEvents(out Event netEvent) <= 0)
                {
                    if (host.Service(0, out netEvent) <= 0)
                        break;

                    polled = true;
                }

                switch (netEvent.Type)
                {
                    case EventType.None:
                        break;

                    case EventType.Connect:
                        OnConnected();
                        break;

                    case EventType.Disconnect:
                        OnDisconnected(DisconnectReason.Lostconnection);
                        break;

                    case EventType.Timeout:
                        OnDisconnected(DisconnectReason.Timedout);
                        break;

                    case EventType.Receive:
                        try { OnMessage(netEvent.Packet); }
                        finally { netEvent.Packet.Dispose(); }
                        break;
                }
            }
        }
    }
}
