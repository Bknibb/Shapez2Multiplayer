using Core.Localization;
using K4os.Compression.LZ4;
using Shapez2Multiplayer.Packets;
using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using System.IO;

namespace Shapez2Multiplayer
{
    public class ShapezSocketManager
    {
        private List<ISocketManager> _socketManagers = new List<ISocketManager>();
        public IReadOnlyCollection<ISocketManager> SocketManagers => _socketManagers;
        readonly Dictionary<uint, float> handshakes = new Dictionary<uint, float>();
        readonly Dictionary<uint, float> joins = new Dictionary<uint, float>();
        readonly Dictionary<uint, IConnection> admitted = new Dictionary<uint, IConnection>();
        public IReadOnlyCollection<IConnection> Connected => admitted.Values.ToArray();
        public List<IConnection> Connecting = new List<IConnection>();
        readonly List<(byte[] data, IConnection connection)> BufferedRawPackets = new List<(byte[], IConnection)>();
        readonly List<(byte[] routed, Packet kind, IConnection sender)> BufferedRelayedPackets = new List<(byte[], Packet, IConnection)>();
        public List<Tuple<IPacket, IConnection>> BufferedRecievePackets = new List<Tuple<IPacket, IConnection>>();
        public List<IPacket> BufferedSendToAllPackets = new List<IPacket>();
        public List<Tuple<IPacket, IConnection>> BufferedSendToAllExceptPackets = new List<Tuple<IPacket, IConnection>>();
        public List<Tuple<IPacket, List<IConnection>>> BufferedSendToAllExceptListPackets = new List<Tuple<IPacket, List<IConnection>>>();
        public List<Tuple<IPacket, IConnection>> BufferedSendToPackets = new List<Tuple<IPacket, IConnection>>();
        public List<Tuple<IPacket, List<IConnection>>> BufferedSendToListPackets = new List<Tuple<IPacket, List<IConnection>>>();
        public List<Tuple<IPacket, IConnection>> BufferedSendToAllFromPackets = new List<Tuple<IPacket, IConnection>>();
        public Dictionary<uint, OtherPlayerEntityPlacementDrawer> PlayersDrawers = new Dictionary<uint, OtherPlayerEntityPlacementDrawer>();
        public Dictionary<uint, OtherPlayerHUDBuildingMassSelection> PlayersBuildingMassSelections = new Dictionary<uint, OtherPlayerHUDBuildingMassSelection>();
        public Dictionary<uint, OtherPlayerHUDIslandMassSelection> PlayersIslandMassSelections = new Dictionary<uint, OtherPlayerHUDIslandMassSelection>();
        public static readonly List<Type> AlwaysAllowedToSend = new List<Type>()
        {
            typeof(SavegamePacket), typeof(PausePacket), typeof(DisconnectReasonPacket),
            typeof(UpdateConnectionInfoPacket), typeof(UniversalIDPacket)
        };
        public static readonly List<Type> AlwaysAllowedToRecieve = new List<Type>()
        {
            typeof(FinishedConnectingPacket)
        };
        public ShapezSocketManager(ISocketManager socketManager)
        {
            socketManager.ConnectedEvent += OnConnected;
            socketManager.DisconnectedEvent += OnDisconnected;
            socketManager.MessageEvent += OnMessage;
            lock (_socketManagers)
            {
                _socketManagers.Add(socketManager);
            }
        }
        public void AddSocketManager(ISocketManager socketManager)
        {
            socketManager.ConnectedEvent += OnConnected;
            socketManager.DisconnectedEvent += OnDisconnected;
            socketManager.MessageEvent += OnMessage;
            lock (_socketManagers)
            {
                _socketManagers.Add(socketManager);
            }
        }
        public void RemoveSocketManager(ISocketManager socketManager)
        {
            socketManager.Close();
            lock (_socketManagers)
            {
                _socketManagers.Remove(socketManager);
            }
        }
        public void OnConnected(IConnection connection)
        {
            handshakes[connection.UniversalId] = Time.realtimeSinceStartup + 20;
        }

        void Admit(IConnection connection, PlayerInfoPacket hello)
        {
            if (hello.Build != PlayerInfoPacket.LocalBuild)
            {
                Shapez2Multiplayer.logger.Warning?.Log($"Rejected client {connection.UniversalId}: build mismatch ({hello.Build} != {PlayerInfoPacket.LocalBuild})");
                Disconnect(connection, MultiplayerCore.DisconnectReason.Lostconnection);
                return;
            }
            handshakes.Remove(connection.UniversalId);
            admitted.Add(connection.UniversalId, connection);
            joins[connection.UniversalId] = Time.realtimeSinceStartup + 180;
            if (!string.IsNullOrWhiteSpace(hello.Name))
            {
                if (connection is ENetConnection) ENetConnection.NameCache[connection.Id] = hello.Name;
                else if (connection is SteamConnection &&
                    (string.IsNullOrWhiteSpace(SteamConnection.NameCache.GetValueOrDefault(connection.Id)) ||
                     SteamConnection.NameCache[connection.Id] == "[unknown]"))
                    SteamConnection.NameCache[connection.Id] = hello.Name;
            }
            Shapez2Multiplayer.logger.Info?.Log("Client connected: " + connection.UniversalId);
            HUDMultiplayerPausePanel.instance?.AddPlayer(connection);
            PlayersDrawers.Add(connection.UniversalId, Shapez2Multiplayer.CreateOtherPlayerEntityPlacementDrawer());
            PlayersBuildingMassSelections.Add(connection.UniversalId, HUDMultiplayerMassSelectionsHost.Instance.CreateOtherPlayerHUDBuildingMassSelection(connection));
            PlayersIslandMassSelections.Add(connection.UniversalId, HUDMultiplayerMassSelectionsHost.Instance.CreateOtherPlayerHUDIslandMassSelection(connection));
            if (!connection.Send(PacketExtensions.Encode(new UniversalIDPacket(connection.UniversalId)), Packets.Packet.UniversalID)) Shapez2Multiplayer.logger.Warning.Log($"Failed to send UniversalId Packet");
            SendToAll(new UpdateConnectionInfoPacket(Connected.Select(c => new InfoConnection(c)).ToList(), new List<uint>()));
            Connecting.Add(connection);
            if (Connecting.Count >= 1)
            {
                SendToAllExcept(new PausePacket(true, new CombinedText("multiplayer.paused-dialog.description-waitingforplayer".T(), new RawText("\n"+string.Join(", ", Connecting.Select(c => c.Name))))), Connecting);
                new PausePacket(true, new CombinedText("multiplayer.paused-dialog.description-waitingforplayer".T(), new RawText("\n" + string.Join(", ", Connecting.Select(c => c.Name))))).Handle(null);
            }
            Shapez2Multiplayer.YetToRecieveSavegame.Add(connection);
            if (!Shapez2Multiplayer.GameSessionOrchestrator.TrySaveCurrentAsync() &&
                Shapez2Multiplayer.YetToRecieveSavegame.Contains(connection))
                throw new IOException("Could not create the join snapshot.");
        }

        public void OnDisconnected(IConnection connection)
        {
            uint id = connection.UniversalId;
            handshakes.Remove(id);
            joins.Remove(id);
            if (!admitted.Remove(id)) return;
            Shapez2Multiplayer.YetToRecieveSavegame.RemoveAll(c => c.UniversalId == id);
            BufferedRawPackets.RemoveAll(p => p.connection.UniversalId == id);
            BufferedRelayedPackets.RemoveAll(p => p.sender.UniversalId == id);
            BufferedRecievePackets.RemoveAll(p => p.Item2.UniversalId == id);
            BufferedSendToAllFromPackets.RemoveAll(p => p.Item2.UniversalId == id);
            HUDMultiplayerPausePanel.instance?.RemovePlayer(connection);
            PlayersDrawers.Remove(connection.UniversalId);
            PlayersBuildingMassSelections.Remove(connection.UniversalId);
            PlayersIslandMassSelections.Remove(connection.UniversalId);
            HUDMultiplayerCursors.Instance?.RemoveCursor(connection);
            SendToAll(new UpdateConnectionInfoPacket(new List<InfoConnection>(), new List<uint>() { connection.UniversalId }));
            if (Connecting.Remove(connection) && Connecting.Count == 0)
            {
                SendToAllExcept(new PausePacket(false), connection);
                new PausePacket(false).Handle(null);
            }
            Shapez2Multiplayer.HUD.Events.ShowNotification.Invoke(new HUDNotificationData(HUDNotificationType.Info, "multiplayer.player-lost-connection".T().Bind("player-name", new RawText(connection.Name))));
        }
        public void Disconnect(IConnection connection, MultiplayerCore.DisconnectReason? reason = null)
        {
            if (reason.HasValue && (admitted.ContainsKey(connection.UniversalId) || handshakes.ContainsKey(connection.UniversalId)))
            {
                var encoded = PacketExtensions.Encode(new DisconnectReasonPacket(reason.Value));
                if (encoded != null) connection.Send(encoded, Packet.DisconnectReason);
                connection.Channel.Pump(64);
            }
            OnDisconnected(connection);
            connection.Close();
            lock (_socketManagers)
            {
                foreach (var sm in _socketManagers.ToList())
                {
                    if (sm is ENetSocketManager enetSm && enetSm.Valid) enetSm.host.Flush();
                }
            }
        }

        public void OnMessage(IConnection connection, byte[] frame)
        {
            try
            {
                var data = connection.Channel.Receive(frame);
                if (data == null) return;
                var kind = PacketExtensions.PacketFromData(data);
                if (data[0] != 0) throw new InvalidDataException("Unexpected sender tag.");
                if (handshakes.ContainsKey(connection.UniversalId))
                {
                    if (kind != Packet.PlayerInfo) throw new InvalidDataException("Expected join request.");
                    Admit(connection, (PlayerInfoPacket)PacketExtensions.Decode(data));
                    return;
                }
                if (!admitted.ContainsKey(connection.UniversalId)) return;
                if (kind != Packet.SendToAll && kind != Packet.FinishedConnecting &&
                    kind != Packet.LevelUpPlayerLevelGoal && kind != Packet.PlayerAction)
                    throw new InvalidDataException("Unexpected message from client.");
                // Defer decoding until all joining peers finish loading so map
                // coordinates and DeletedBuildingIds/DeletedIslandIds resolve at execution time.
                if (Connecting.Count > 0 && kind != Packet.FinishedConnecting)
                {
                    if (BufferedRawPackets.Count >= 2048) throw new InvalidDataException("Join backlog exceeded.");
                    BufferedRawPackets.Add((data, connection));
                    return;
                }
                Handle(connection, PacketExtensions.Decode(data));
            }
            catch (Exception ex)
            {
                Shapez2Multiplayer.logger.Exception.LogException(ex);
                Disconnect(connection);
            }
        }

        public void RelayRouted(byte[] routed, Packet kind, IConnection sender)
        {
            if (Connecting.Count > 0)
            {
                if (BufferedRelayedPackets.Count < 2048)
                    BufferedRelayedPackets.Add((routed, kind, sender));
                return;
            }
            foreach (var peer in Connected)
            {
                if (peer.UniversalId == sender.UniversalId || Connecting.Contains(peer)) continue;
                if (!peer.Send(routed, kind))
                    Shapez2Multiplayer.logger.Warning?.Log($"Dropped relayed packet {kind} to {peer.Name} because send failed");
            }
        }

        void Handle(IConnection connection, IPacket packet)
        {
            if (packet is FinishedConnectingPacket)
            {
                if (!joins.Remove(connection.UniversalId)) return;
            }
            if (Connecting.Count > 0 && !AlwaysAllowedToRecieve.Contains(packet.GetType()))
            {
                if (BufferedRecievePackets.Count >= 2048) throw new InvalidDataException("Join backlog exceeded.");
                BufferedRecievePackets.Add(new Tuple<IPacket, IConnection>(packet, connection));
                return;
            }
            packet.Handle(connection);
        }
        public bool SendToAll(IPacket packet)
        {
            if (Connecting.Count > 0 && !AlwaysAllowedToSend.Contains(packet.GetType()))
            {
                BufferedSendToAllPackets.Add(packet);
                return true;
            }
            var encoded = PacketExtensions.Encode(packet);
            if (encoded == null) return true;
            var type = PacketExtensions.GetFromType(packet.GetType());
            if (packet is SendToAllPacket sendToAllPacket) type = PacketExtensions.GetFromType(sendToAllPacket.Packet.GetType());
            bool success = true;
            foreach (var connection in Connected)
            {
                success &= connection.Send(encoded, type);
            }
            return success;
        }
        public void SendToAllExcept(IPacket packet, IConnection excluded)
        {
            if (Connecting.Count > 0 && !AlwaysAllowedToSend.Contains(packet.GetType()))
            {
                BufferedSendToAllExceptPackets.Add(new Tuple<IPacket, IConnection>(packet, excluded));
                return;
            }
            if (!Connected.Any(connection => connection != excluded)) return;
            var encoded = PacketExtensions.Encode(packet);
            if (encoded == null) return;
            var type = PacketExtensions.GetFromType(packet.GetType());
            if (packet is SendToAllPacket sendToAllPacket) type = PacketExtensions.GetFromType(sendToAllPacket.Packet.GetType());
            foreach (var connection in Connected)
            {
                if (connection == excluded) continue;
                if (!connection.Send(encoded, type)) Shapez2Multiplayer.logger.Warning.Log($"Dropped packet {packet.GetType().Name} to {connection.Name} because send failed");
            }
        }
        public void SendToAllFrom(IPacket packet, IConnection from)
        {
            if (Connecting.Count > 0 && !AlwaysAllowedToSend.Contains(packet.GetType()))
            {
                BufferedSendToAllFromPackets.Add(new Tuple<IPacket, IConnection>(packet, from));
                return;
            }
            if (!Connected.Any(connection => connection != from)) return;
            var encoded = PacketExtensions.Encode(packet, from.UniversalId);
            if (encoded == null) return;
            var type = PacketExtensions.GetFromType(packet.GetType());
            if (packet is SendToAllPacket sendToAllPacket) type = PacketExtensions.GetFromType(sendToAllPacket.Packet.GetType());
            foreach (var connection in Connected)
            {
                if (connection == from) continue;
                if (!connection.Send(encoded, type)) Shapez2Multiplayer.logger.Warning.Log($"Dropped packet {packet.GetType().Name} to {connection.Name} because send failed");
            }
        }
        public void SendToAllExcept(IPacket packet, List<IConnection> excluded)
        {
            if (Connecting.Count > 0 && !AlwaysAllowedToSend.Contains(packet.GetType()))
            {
                BufferedSendToAllExceptListPackets.Add(new Tuple<IPacket, List<IConnection>>(packet, excluded));
                return;
            }
            if (!Connected.Any(connection => !excluded.Contains(connection))) return;
            var encoded = PacketExtensions.Encode(packet);
            if (encoded == null) return;
            var type = PacketExtensions.GetFromType(packet.GetType());
            if (packet is SendToAllPacket sendToAllPacket) type = PacketExtensions.GetFromType(sendToAllPacket.Packet.GetType());
            foreach (var connection in Connected)
            {
                if (excluded.Contains(connection)) continue;
                if (!connection.Send(encoded, type)) Shapez2Multiplayer.logger.Warning.Log($"Dropped packet {packet.GetType().Name} to {connection.Name} because send failed");
            }
        }
        public void SendTo(IPacket packet, IConnection connection)
        {
            if (!Connected.Contains(connection) && !Connecting.Contains(connection)) return;
            if (Connecting.Count > 0 && !AlwaysAllowedToSend.Contains(packet.GetType()))
            {
                BufferedSendToPackets.Add(new Tuple<IPacket, IConnection>(packet, connection));
                return;
            }
            var encoded = PacketExtensions.Encode(packet);
            if (encoded == null) return;
            var type = PacketExtensions.GetFromType(packet.GetType());
            if (packet is SendToAllPacket sendToAllPacket) type = PacketExtensions.GetFromType(sendToAllPacket.Packet.GetType());
            if (!connection.Send(encoded, type)) Shapez2Multiplayer.logger.Warning.Log($"Dropped packet {packet.GetType().Name} to {connection.Name} because send failed");
        }
        public void SendTo(IPacket packet, List<IConnection> connections)
        {
            if (Connecting.Count > 0 && !AlwaysAllowedToSend.Contains(packet.GetType()))
            {
                BufferedSendToListPackets.Add(new Tuple<IPacket, List<IConnection>>(packet, connections));
                return;
            }
            var encoded = PacketExtensions.Encode(packet);
            if (encoded == null) return;
            var type = PacketExtensions.GetFromType(packet.GetType());
            if (packet is SendToAllPacket sendToAllPacket) type = PacketExtensions.GetFromType(sendToAllPacket.Packet.GetType());
            foreach (var connection in connections)
            {
                if (!Connected.Contains(connection) && !Connecting.Contains(connection)) continue;
                if (!connection.Send(encoded, type)) Shapez2Multiplayer.logger.Warning.Log($"Dropped packet {packet.GetType().Name} to {connection.Name} because send failed");
            }
        }
        public void ForceUpdateCursor()
        {
            SyncCursorTimer = 0.0f;
            var cursorState = Shapez2Multiplayer.GameCursorManager._State;
            if (ScreenUtils.TryGetWorldCoordinate(Shapez2Multiplayer.GameSessionOrchestrator.Viewport, Shapez2Multiplayer.GameSessionOrchestrator.Viewport.CursorScreenPosition, out var cursorWorldPosition))
            {
                LastCursorState = cursorState;
                LastCursorWorldPosition = (float3)cursorWorldPosition;
                SendToAll(new CursorPacket((float3)cursorWorldPosition, cursorState));
            }
            var viewportIslandLayer = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.IslandLayer;
            var viewportBuildingLayer = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.BuildingLayer;
            var viewportShowAllBuildingLayers = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.ShowAllBuildingLayers;
            var viewportShowAllIslandLayers = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.ShowAllIslandLayers;
            LastViewportIslandLayer = viewportIslandLayer;
            LastViewportBuildingLayer = viewportBuildingLayer;
            LastViewportShowAllBuildingLayers = viewportShowAllBuildingLayers;
            LastViewportShowAllIslandLayers = viewportShowAllIslandLayers;
            SendToAll(new ViewportPropertyChangedPacket(viewportIslandLayer, viewportBuildingLayer, viewportShowAllBuildingLayers, viewportShowAllIslandLayers));
            SendToAll(new PlayerInteractionStateChangedPacket(Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.InteractionState.State));
        }
        public float PingUpdateTimer = 0.0f;
        public float SyncResearchTimer = 0.0f;
        float MassSelectionsTimer = 0.0f;
        float SyncLobbyDataTimer = 0.0f;
        float SyncCursorTimer = 0.0f;
        const float PING_UPDATE_TIME = 5.0f;
        const float SYNC_RESEARCH_TIME = 60.0f * 3f;
        const float SYNC_MASS_SELECTIONS_TIME = 1.0f;
        const float SYNC_LOBBY_DATA_TIME = 60.0f * 5f;
        const float SYNC_CURSOR_TIME = 0.1f;
        CursorHoverState? LastCursorState;
        float3? LastCursorWorldPosition;
        short? LastViewportIslandLayer;
        short? LastViewportBuildingLayer;
        bool? LastViewportShowAllBuildingLayers;
        bool? LastViewportShowAllIslandLayers;
        public void Update()
        {
            lock (_socketManagers)
            {
                foreach (var sm in _socketManagers.ToList()) // the lock will not work for some reason so just use a copy
                {
                    if (sm.Valid) sm.Update();
                }
            }
            var now = Time.realtimeSinceStartup;
            foreach (var peer in _socketManagers.SelectMany(s => s.Connected).ToArray())
            {
                var id = peer.UniversalId;
                if (!admitted.ContainsKey(id) && !handshakes.ContainsKey(id)) continue;
                peer.Channel.Pump();
                if (peer.Channel.Failed || (handshakes.TryGetValue(id, out var hello) && now >= hello) ||
                    (joins.TryGetValue(id, out var join) && now >= join))
                    Disconnect(peer, MultiplayerCore.DisconnectReason.Timedout);
            }
            if (Connecting.Count > 0) return;
            PingUpdateTimer += Time.deltaTime;
            if (PingUpdateTimer >= PING_UPDATE_TIME)
            {
                PingUpdateTimer = 0.0f;
                SendToAll(new UpdateConnectionInfoPacket(Connected.Select(c => new InfoConnection(c)).ToList(), new List<uint>()));
            }
            SyncResearchTimer += Time.deltaTime;
            if (SyncResearchTimer >= SYNC_RESEARCH_TIME)
            {
                SyncResearchTimer = 0.0f;
                SendToAll(new SyncResearchManagerPacket(Shapez2Multiplayer.Research));
            }
            MassSelectionsTimer += Time.deltaTime;
            if (MassSelectionsTimer >= SYNC_MASS_SELECTIONS_TIME)
            {
                MassSelectionsTimer = 0.0f;
                SendToAll(new UpdateBuildingMassSelectionPacket(Shapez2Multiplayer.HUDBuildingMassSelection, Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.InteractionState.BuildingSelection.ToList()));
                SendToAll(new UpdateIslandMassSelectionPacket(Shapez2Multiplayer.HUDIslandMassSelection, Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.InteractionState.IslandSelection.ToList()));
            }
            SyncLobbyDataTimer += Time.deltaTime;
            if (SyncLobbyDataTimer >= SYNC_LOBBY_DATA_TIME)
            {
                SyncLobbyDataTimer = 0.0f;
                MultiplayerCore.RefreshLobbyData();
            }
            SyncCursorTimer += Time.deltaTime;
            if (SyncCursorTimer >= SYNC_CURSOR_TIME)
            {
                SyncCursorTimer = 0.0f;
                var cursorState = Shapez2Multiplayer.GameCursorManager._State;
                if (ScreenUtils.TryGetWorldCoordinate(Shapez2Multiplayer.GameSessionOrchestrator.Viewport, Shapez2Multiplayer.GameSessionOrchestrator.Viewport.CursorScreenPosition, out var cursorWorldPosition) && (cursorState != LastCursorState || !((float3)cursorWorldPosition).Equals(LastCursorWorldPosition)))
                {
                    LastCursorState = cursorState;
                    LastCursorWorldPosition = (float3)cursorWorldPosition;
                    SendToAll(new CursorPacket((float3)cursorWorldPosition, cursorState));
                }
                var viewportIslandLayer = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.IslandLayer;
                var viewportBuildingLayer = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.BuildingLayer;
                var viewportShowAllBuildingLayers = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.ShowAllBuildingLayers;
                var viewportShowAllIslandLayers = Shapez2Multiplayer.GameSessionOrchestrator.Viewport.ShowAllIslandLayers;
                if (viewportIslandLayer != LastViewportIslandLayer || viewportBuildingLayer != LastViewportBuildingLayer || viewportShowAllBuildingLayers != LastViewportShowAllBuildingLayers || viewportShowAllIslandLayers != LastViewportShowAllIslandLayers)
                {
                    LastViewportIslandLayer = viewportIslandLayer;
                    LastViewportBuildingLayer = viewportBuildingLayer;
                    LastViewportShowAllBuildingLayers = viewportShowAllBuildingLayers;
                    LastViewportShowAllIslandLayers = viewportShowAllIslandLayers;
                    SendToAll(new ViewportPropertyChangedPacket(viewportIslandLayer, viewportBuildingLayer, viewportShowAllBuildingLayers, viewportShowAllIslandLayers));
                }
            }
            if (Connecting.Count > 0) return;
            var rawBacklog = BufferedRawPackets.ToArray();
            BufferedRawPackets.Clear();
            foreach (var item in rawBacklog)
            {
                try
                {
                    if (admitted.ContainsKey(item.connection.UniversalId))
                        Handle(item.connection, PacketExtensions.Decode(item.data));
                }
                catch (Exception ex)
                {
                    Shapez2Multiplayer.logger.Exception.LogException(ex);
                    Disconnect(item.connection);
                }
            }
            var backlog = BufferedRecievePackets.ToArray();
            BufferedRecievePackets.Clear();
            foreach (var packet in backlog)
            {
                try
                {
                    if (admitted.ContainsKey(packet.Item2.UniversalId))
                        packet.Item1.Handle(packet.Item2);
                }
                catch (Exception ex)
                {
                    Shapez2Multiplayer.logger.Exception.LogException(ex);
                    Disconnect(packet.Item2);
                }
            }
            var relayedBacklog = BufferedRelayedPackets.ToArray();
            BufferedRelayedPackets.Clear();
            foreach (var item in relayedBacklog)
            {
                RelayRouted(item.routed, item.kind, item.sender);
            }
            foreach (var packet in BufferedSendToAllPackets)
            {
                SendToAll(packet);
            }
            BufferedSendToAllPackets.Clear();
            foreach (var packet in BufferedSendToAllExceptPackets)
            {
                SendToAllExcept(packet.Item1, packet.Item2);
            }
            BufferedSendToAllExceptPackets.Clear();
            foreach (var packet in BufferedSendToAllExceptListPackets)
            {
                SendToAllExcept(packet.Item1, packet.Item2);
            }
            BufferedSendToAllExceptListPackets.Clear();
            foreach (var packet in BufferedSendToPackets)
            {
                SendTo(packet.Item1, packet.Item2);
            }
            BufferedSendToPackets.Clear();
            foreach (var packet in BufferedSendToListPackets)
            {
                SendTo(packet.Item1, packet.Item2);
            }
            BufferedSendToListPackets.Clear();
            foreach (var packet in BufferedSendToAllFromPackets)
            {
                SendToAllFrom(packet.Item1, packet.Item2);
            }
            BufferedSendToAllFromPackets.Clear();
        }
    }
}
