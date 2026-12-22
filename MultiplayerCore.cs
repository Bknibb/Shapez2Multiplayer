using Core.Localization;
using Cysharp.Threading.Tasks;
using ENet;
using Game.Core.Modding;
using Shapez2Multiplayer.Packets;
using Steamworks;
using Steamworks.Data;
using System;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace Shapez2Multiplayer
{
    public static class MultiplayerCore
    {
        public static ShapezSocketManager? socketManager;
        public static ShapezConnectionManager? connectionManager;
        public static Lobby? Lobby;
        public static bool InLobby => Lobby != null || socketManager != null || connectionManager != null;
        public static bool Hosting => socketManager != null;
        public static bool Client => connectionManager != null;
        public static uint CurrentUniversalId = 1;
        public static HUDDialogSimpleInfo? ConnectingDialog;
        //public static ServiceProfile? serviceProfile;
        //public static ServiceDiscovery? serviceDiscovery;
        private static void OnGameLobbyJoinRequested(Lobby lobby, SteamId friend)
        {
            Shapez2Multiplayer.logger.Info?.Log("Received lobby join request from friend: " + friend + " for lobby: " + lobby.Id);
            _ = JoinLobby(lobby);
        }
        public static void Initialize()
        {
            SteamFriends.OnGameLobbyJoinRequested -= OnGameLobbyJoinRequested;
            SteamFriends.OnGameLobbyJoinRequested += OnGameLobbyJoinRequested;
            if (SteamClient.IsValid) SteamNetworkingUtils.SendBufferSize = 1024 * 1024;
        }
        public static void Shutdown()
        {
            SteamFriends.OnGameLobbyJoinRequested -= OnGameLobbyJoinRequested;
        }
        public static async Task JoinLobby(Lobby lobby)
        {
            if (!CanJoin())
            {
                Shapez2Multiplayer.logger.Info?.Log("Cannot join lobby in this state");
                return;
            }
            ConnectingDialog = Shapez2Multiplayer.MainMenuOrchestratorDialogStack.Show<HUDDialogSimpleInfo>(Globals.Resources.UIDialogSimpleInfoPrefab);
            ConnectingDialog.Init("multiplayer.connecting-dialog.title".T(), "multiplayer.connecting-dialog.description".T(), "multiplayer.connecting-dialog.cancel".T());
            ConnectingDialog.OnClosed.Register(DialogClosed);
            var dialog = ConnectingDialog;
            var enter = await lobby.Join();
            if (ConnectingDialog != dialog)
            {
                if (enter == RoomEnter.Success) lobby.Leave();
                return;
            }
            if (enter == RoomEnter.Success)
            {
                Shapez2Multiplayer.logger.Info?.Log("Successfully joined lobby: " + lobby.Id);
                try
                {
                    if (ConnectingDialog == null)
                    {
                        lobby.Leave();
                        return;
                    }
                    Lobby = lobby;
                    connectionManager = new ShapezConnectionManager(SteamNetworkingSockets.ConnectRelay<SteamConnectionManager>(lobby.Owner.Id, 0));
                    connectionManager.Disconnected += reason => Disconnect(reason);
                }
                catch (Exception ex)
                {
                    ConnectingDialog.OnClosed.Unregister(DialogClosed);
                    ConnectingDialog.Close();
                    ConnectingDialog = null;
                    Shapez2Multiplayer.MainMenuOrchestratorDialogStack.Show<HUDDialogSimpleInfo>(Globals.Resources.UIDialogSimpleInfoPrefab).Init("multiplayer.failedtoconnect-dialog.title".T(), "multiplayer.failedtoconnect-dialog.description".T());
                    Shapez2Multiplayer.MainMenuStateManagerUISoundPlayer.PlayError();
                    Shapez2Multiplayer.logger.Error.Log("Failed to connect to server");
                    Shapez2Multiplayer.logger.Exception.LogException(ex);
                    lobby.Leave();
                    Lobby = null;
                }
            }
            else
            {
                ConnectingDialog.OnClosed.Unregister(DialogClosed);
                ConnectingDialog.Close();
                ConnectingDialog = null;
                Shapez2Multiplayer.logger.Error?.Log("Failed to join lobby: " + lobby.Id + " with error: " + enter);
                Shapez2Multiplayer.MainMenuOrchestratorDialogStack.Show<HUDDialogSimpleInfo>(Globals.Resources.UIDialogSimpleInfoPrefab).Init("multiplayer.failedtoconnect-dialog.title".T(), "multiplayer.failedtoconnect-dialog.description".T());
                Shapez2Multiplayer.MainMenuStateManagerUISoundPlayer.PlayError();
                Lobby = null;
            }
        }
        public static void DialogClosed()
        {
            ConnectingDialog = null;
            Disconnect(canReturnToMenu: false);
        }
        public static bool CanJoin()
        {
            return ConnectingDialog == null && !InLobby && Shapez2Multiplayer.Game.IsGameInMainMenu();
        }
        public static async Task CreateLobby(bool steam = true, bool ENet = true)
        {
            if (!Shapez2Multiplayer.Game.IsGameInSession(out IGameStartOptions _) || !(Shapez2Multiplayer.CurrentSubOrchestrator is GameSessionOrchestrator GameSessionOrchestrator) || (InLobby && !Hosting))
            {
                return;
            }
            // Steam hosts do not listen on a LAN port unless explicitly requested.
            steam &= SteamClient.IsValid;
            ENet &= !steam || System.IO.File.Exists(System.IO.Path.Combine(Application.persistentDataPath, "enable-lan.txt"));
            if (steam && !(Hosting && socketManager.SocketManagers.Any(s => s is SteamSocketManager)))
            {
                if (Hosting)
                {
                    socketManager.AddSocketManager(SteamNetworkingSockets.CreateRelaySocket<SteamSocketManager>(0));
                } else
                {
                    Shapez2Multiplayer.SimulationSpeed.Speed = 1f;
                    socketManager = new ShapezSocketManager(SteamNetworkingSockets.CreateRelaySocket<SteamSocketManager>(0));
                }
                var creating = socketManager;
                var lobby = await SteamMatchmaking.CreateLobbyAsync();
                if (socketManager != creating)
                {
                    lobby?.Leave();
                    return;
                }
                if (!lobby.HasValue)
                {
                    Shapez2Multiplayer.logger.Error?.Log("Failed to create lobby");
                    Disconnect(canReturnToMenu: false);
                    return;
                }
                Lobby = lobby;
                lobby.Value.SetFriendsOnly();
                lobby.Value.SetJoinable(true);
                Shapez2Multiplayer.logger.Info?.Log("Lobby created with id: " + lobby.Value.Id);
            }
            if (ENet && !(Hosting && socketManager.SocketManagers.Any(s => s is ENetSocketManager)))
            {
                EnsureENet();
                var server = new Host();
                server.Create(new Address() { Port = 7777 }, 100);
                if (Hosting)
                {
                    socketManager.AddSocketManager(new ENetSocketManager(server));
                }
                else
                {
                    Shapez2Multiplayer.SimulationSpeed.Speed = 1f;
                    socketManager = new ShapezSocketManager(new ENetSocketManager(server));
                }
                Shapez2Multiplayer.logger.Info?.Log("Started ENet server on port 7777");
                //serviceDiscovery = new ServiceDiscovery();
            }
            try
            {
                RefreshLobbyData();
            }
            catch (Exception ex)
            {
                Shapez2Multiplayer.logger.Warning?.Log("Failed to refresh lobby data");
                Shapez2Multiplayer.logger.Warning?.LogException(ex);
            }
            if (Hosting)
            {
                Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.HUDData.Pins.OnPinAdded.Register(MultiplayerEvents.OnPinAdded);
                Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.HUDData.Pins.OnPinRemoved.Register(MultiplayerEvents.OnPinRemoved);
                ((IEntityPlacementStateController)Shapez2Multiplayer.EntityPlacementRunner).OnPlacementDataChanged.Register(MultiplayerEvents.OnPlacementDataChanged);
                Shapez2Multiplayer.Research.LinearUpgradeManager.OnChanged.Register(MultiplayerEvents.OnResearchLinearUpgradeManagerChanged);
                Shapez2Multiplayer.Research.PlayerLevel.OnLevelChanged.Register(MultiplayerEvents.OnResearchPlayerLevelManagerChanged);
                Shapez2Multiplayer.Research.PlayerLevelGoals.OnChanged.Register(MultiplayerEvents.OnResearchPlayerLevelGoalManagerChanged);
                Shapez2Multiplayer.Research.Progress.OnChanged.Register(MultiplayerEvents.OnResearchUnlockProgressManagerChanged);
                Shapez2Multiplayer.Research.UnlockManager.OnResearchManuallyUnlockedByPlayer.Register(MultiplayerEvents.OnResearchUnlockManagerResearchManuallyUnlockedByPlayer);
                Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.InteractionState.OnStateChanged.Register(MultiplayerEvents.OnPlayerInteractionStateChanged);
                Shapez2Multiplayer.PlayerWaypoints.OnWaypointAdded.Register(MultiplayerEvents.OnWaypointAdded);
                Shapez2Multiplayer.PlayerWaypoints.OnWaypointChanged.Register(MultiplayerEvents.OnWaypointChanged);
                Shapez2Multiplayer.PlayerWaypoints.OnWaypointRemoved.Register(MultiplayerEvents.OnWaypointRemoved);
            }
        }
        public static void RefreshLobbyData()
        {
            if (Lobby.HasValue)
            {
                Lobby.Value.SetData("factorycoop", PlayerInfoPacket.LocalBuild);
                Lobby.Value.SetData("name", Shapez2Multiplayer.Savegame.Name);
                Lobby.Value.SetData("gamever", ((int)Savegame.CurrentVersion).ToString());
                Lobby.Value.SetData("appsourceversion", GameEnvironmentManager.Version);
                Lobby.Value.SetData("appsourceenvironment", GameEnvironment.BuildConfiguration.ToString());
                Lobby.Value.SetData("appsourcestore", GameEnvironment.Store.ToString());
                IModdingFramework moddingFramework = Shapez2Multiplayer.GameSessionOrchestratorDependencyContainer.Resolve<IModdingFramework>();
                Lobby.Value.SetData("modver", moddingFramework.Context.ExecutableMods.FirstOrDefault(mod => mod.EntryPoint is Shapez2Multiplayer).Metadata.Version.ToString());
                Lobby.Value.SetData("mode", Shapez2Multiplayer.Mode.BaseId.Id);
                Lobby.Value.SetData("scenario", Shapez2Multiplayer.Mode.Scenario.UniqueId.Id);
                Lobby.Value.SetData("difficultyresearchshapecost", Shapez2Multiplayer.Mode.Parameters.DifficultyParameters.ResearchShapeCostMultiplier.ToString());
                Lobby.Value.SetData("difficultychunklimit", Shapez2Multiplayer.Mode.Parameters.DifficultyParameters.ChunkLimitMultiplier.ToString());
                Lobby.Value.SetData("difficultyblueprintcost", Shapez2Multiplayer.Mode.Parameters.DifficultyParameters.BlueprintCostMultiplier.ToString());
                Lobby.Value.SetData("playtime", Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.TotalPlaytime.ToString());
                Lobby.Value.SetData("research", Shapez2Multiplayer.Research.Progress.ComputeProgress().ToString());
                Lobby.Value.SetData("structurecount", Shapez2Multiplayer.MapModel.BuildingCount.ToString());
                Lobby.Value.SetData("gamerules", Shapez2Multiplayer.ActiveRules.Count.ToString());
                Lobby.Value.SetData("mods", JsonUtility.ToJson(Savegame.SerializeModSignature(Shapez2Multiplayer.CreateModSignature(moddingFramework.Context.ResolvedMods), moddingFramework)));
                Lobby.Value.SetData("cheatsused", Shapez2Multiplayer.Savegame.CheatsEnabled.ToString());
                Lobby.Value.SetData("completed", Shapez2Multiplayer.Research.Layout.Levels.All(l => Shapez2Multiplayer.Research.Progress.IsUnlocked(l)).ToString());
                Lobby.Value.SetData("uid", Shapez2Multiplayer.SavegameOptionsManager.Uid);
            }
            //if (serviceDiscovery != null)
            //{
            //    var newProfile = new ServiceProfile(
            //        Shapez2Multiplayer.Savegame.Name,
            //        "_Shapez2Multiplayer._udp",
            //        7777
            //    );
            //    newProfile.AddProperty("name", Shapez2Multiplayer.Savegame.Name);
            //    newProfile.AddProperty("gamever", ((int)Savegame.CurrentVersion).ToString());
            //    newProfile.AddProperty("appsourceversion", GameEnvironmentManager.Version);
            //    newProfile.AddProperty("appsourceenvironment", GameEnvironment.BuildConfiguration.ToString());
            //    newProfile.AddProperty("appsourcestore", GameEnvironment.Store.ToString());
            //    IModdingFramework moddingFramework = Shapez2Multiplayer.GameSessionOrchestratorDependencyContainer.Resolve<IModdingFramework>();
            //    newProfile.AddProperty("modver", moddingFramework.Context.ExecutableMods.FirstOrDefault(mod => mod.EntryPoint is Shapez2Multiplayer).Metadata.Version.ToString());
            //    newProfile.AddProperty("mode", Shapez2Multiplayer.Mode.BaseId.Id);
            //    newProfile.AddProperty("scenario", Shapez2Multiplayer.Mode.Scenario.UniqueId.Id);
            //    newProfile.AddProperty("difficultyresearchshapecost", Shapez2Multiplayer.Mode.Parameters.DifficultyParameters.ResearchShapeCostMultiplier.ToString());
            //    newProfile.AddProperty("difficultychunklimit", Shapez2Multiplayer.Mode.Parameters.DifficultyParameters.ChunkLimitMultiplier.ToString());
            //    newProfile.AddProperty("difficultyblueprintcost", Shapez2Multiplayer.Mode.Parameters.DifficultyParameters.BlueprintCostMultiplier.ToString());
            //    newProfile.AddProperty("playtime", Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.TotalPlaytime.ToString());
            //    newProfile.AddProperty("research", Shapez2Multiplayer.Research.Progress.ComputeProgress().ToString());
            //    newProfile.AddProperty("structurecount", Shapez2Multiplayer.MapModel.BuildingCount.ToString());
            //    newProfile.AddProperty("gamerules", Shapez2Multiplayer.ActiveRules.Count.ToString());
            //    newProfile.AddProperty("mods", JsonUtility.ToJson(Savegame.SerializeModSignature(Shapez2Multiplayer.CreateModSignature(moddingFramework.Context.ResolvedMods), moddingFramework)));
            //    newProfile.AddProperty("cheatsused", Shapez2Multiplayer.Savegame.CheatsEnabled.ToString());
            //    newProfile.AddProperty("completed", Shapez2Multiplayer.Research.Layout.Levels.All(l => Shapez2Multiplayer.Research.Progress.IsUnlocked(l)).ToString());
            //    newProfile.AddProperty("uid", Shapez2Multiplayer.SavegameOptionsManager.Uid);
            //    if (serviceProfile != null) serviceDiscovery.Unadvertise(serviceProfile);
            //    serviceProfile = newProfile;
            //    serviceDiscovery.Advertise(serviceProfile);
            //    serviceDiscovery.Announce(serviceProfile);
            //}
        }
        public static bool SendToAll(IPacket packet)
        {
            return (socketManager?.SendToAll(packet) ?? false) || ((connectionManager?.SendToAll(packet)) ?? false);
        }
        static bool enetReady;
        static void EnsureENet()
        {
            if (!enetReady) enetReady = ENet.Library.Initialize();
            if (!enetReady) throw new InvalidOperationException("ENet initialization failed.");
        }
        public static async Task DirectConnect(string addressStr)
        {
            if (!CanJoin()) return;
            ConnectingDialog = Shapez2Multiplayer.MainMenuOrchestratorDialogStack.Show<HUDDialogSimpleInfo>(Globals.Resources.UIDialogSimpleInfoPrefab);
            ConnectingDialog.Init("multiplayer.connecting-dialog.title".T(), "multiplayer.connecting-dialog.description".T(), "multiplayer.connecting-dialog.cancel".T());
            ConnectingDialog.OnClosed.Register(DialogClosed);
            if (!System.Net.IPAddress.TryParse(addressStr, out var ip) ||
                ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                throw new ArgumentException("Enter a valid IPv4 address.");
            EnsureENet();
            var client = new Host();
            var address = new Address() { Port = 7777 };
            address.SetIP(addressStr);
            try
            {
                client.Create();
                Peer peer = client.Connect(address);
                connectionManager = new ShapezConnectionManager(new ENetConnectionManager(client, peer));
            }
            catch
            {
                client.Dispose();
                throw;
            }
            connectionManager.Disconnected += reason => Disconnect(reason);
        }
        public static void Disconnect(DisconnectReason disconnectReason = DisconnectReason.None, bool canReturnToMenu = true)
        {
            try
            {
                if (socketManager != null)
                {
                    Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.HUDData.Pins.OnPinAdded.Unregister(MultiplayerEvents.OnPinAdded);
                    Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.HUDData.Pins.OnPinRemoved.Unregister(MultiplayerEvents.OnPinRemoved);
                    ((IEntityPlacementStateController)Shapez2Multiplayer.EntityPlacementRunner).OnPlacementDataChanged.Unregister(MultiplayerEvents.OnPlacementDataChanged);
                    Shapez2Multiplayer.Research.LinearUpgradeManager.OnChanged.Unregister(MultiplayerEvents.OnResearchLinearUpgradeManagerChanged);
                    Shapez2Multiplayer.Research.PlayerLevel.OnLevelChanged.Unregister(MultiplayerEvents.OnResearchPlayerLevelManagerChanged);
                    Shapez2Multiplayer.Research.PlayerLevelGoals.OnChanged.Unregister(MultiplayerEvents.OnResearchPlayerLevelGoalManagerChanged);
                    Shapez2Multiplayer.Research.Progress.OnChanged.Unregister(MultiplayerEvents.OnResearchUnlockProgressManagerChanged);
                    Shapez2Multiplayer.Research.UnlockManager.OnResearchManuallyUnlockedByPlayer.Unregister(MultiplayerEvents.OnResearchUnlockManagerResearchManuallyUnlockedByPlayer);
                    Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer.InteractionState.OnStateChanged.Unregister(MultiplayerEvents.OnPlayerInteractionStateChanged);
                    Shapez2Multiplayer.PlayerWaypoints.OnWaypointAdded.Unregister(MultiplayerEvents.OnWaypointAdded);
                    Shapez2Multiplayer.PlayerWaypoints.OnWaypointChanged.Unregister(MultiplayerEvents.OnWaypointChanged);
                    Shapez2Multiplayer.PlayerWaypoints.OnWaypointRemoved.Unregister(MultiplayerEvents.OnWaypointRemoved);
                    if (PausePacket.Dialog != null || socketManager.Connecting.Count > 0)
                    {
                        if (Shapez2Multiplayer.SimulationSpeed != null)
                        {
                            new PausePacket(false).Handle(null);
                        }
                        else
                        {
                            PausePacket.Dialog?.Close();
                            PausePacket.Dialog = null;
                        }
                    }
                    MultiplayerCore.socketManager.SendToAll(new DisconnectReasonPacket(MultiplayerCore.DisconnectReason.SessionClosed));
                    foreach (var peer in socketManager.Connected) peer.Channel.Pump(64);
                    foreach (var sm in socketManager.SocketManagers)
                    {
                        sm.Update();
                        sm.Close();
                    }
                    HUDMultiplayerPausePanel.instance?.ClearPlayers();
                    socketManager = null;
                }
                bool wasClient = Client;
                if (connectionManager != null)
                {
                    var leaving = connectionManager;
                    connectionManager = null;
                    try
                    {
                        if (leaving.FinishedConnecting && Shapez2Multiplayer.GameSessionOrchestrator != null)
                        {
                            var player = Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer;
                            player.HUDData.Pins.OnPinAdded.Unregister(MultiplayerEvents.OnPinAdded);
                            player.HUDData.Pins.OnPinRemoved.Unregister(MultiplayerEvents.OnPinRemoved);
                            ((IEntityPlacementStateController?)Shapez2Multiplayer.EntityPlacementRunner)?.OnPlacementDataChanged.Unregister(MultiplayerEvents.OnPlacementDataChanged);
                            player.InteractionState.OnStateChanged.Unregister(MultiplayerEvents.OnPlayerInteractionStateChanged);
                            Shapez2Multiplayer.PlayerWaypoints?.OnWaypointAdded.Unregister(MultiplayerEvents.OnWaypointAdded);
                            Shapez2Multiplayer.PlayerWaypoints?.OnWaypointChanged.Unregister(MultiplayerEvents.OnWaypointChanged);
                            Shapez2Multiplayer.PlayerWaypoints?.OnWaypointRemoved.Unregister(MultiplayerEvents.OnWaypointRemoved);
                        }
                    }
                    finally { leaving.ConnectionManager.Close(); }
                }
                ConnectingDialog?.OnClosed.Unregister(DialogClosed);
                ConnectingDialog?.Close();
                ConnectingDialog = null;
                Shapez2Multiplayer.YetToRecieveSavegame.Clear();
                Shapez2Multiplayer.WaitingActions.Clear();
                Encoding.DeletedBuildingIds.Clear();
                Encoding.DeletedIslandIds.Clear();
                Shapez2Multiplayer.IgnorePinEvents = false;
                Shapez2Multiplayer.IgnoreWaypointEvents = false;
                PlacementIndicatorDataPacket.SentToAllConnections = false;
                ENetConnection.NameCache.Clear();
                SteamConnection.NameCache.Clear();
                Lobby?.Leave();
                Lobby = null;
                //if (serviceProfile != null) serviceDiscovery?.Unadvertise(serviceProfile);
                //serviceProfile = null;
                //serviceDiscovery?.Dispose();
                //serviceDiscovery = null;
                if (wasClient && canReturnToMenu && Shapez2Multiplayer.Game.IsGameInSession(out IGameStartOptions _))
                {
                    Shapez2Multiplayer.GameSessionOrchestrator.AudioManager.FadeOutMusic();
                    Shapez2Multiplayer.GameFlowNavigator.LoadMainMenu().ContinueWith(async _ =>
                    {
                        if (disconnectReason == DisconnectReason.None) return;
                        await UniTask.DelayFrame(1);
                        Shapez2Multiplayer.MainMenuOrchestratorDialogStack.Show<HUDDialogSimpleInfo>(Globals.Resources.UIDialogSimpleInfoPrefab).Init("multiplayer.disconnected-dialog.title".T(), GetReasonTranslation(disconnectReason));
                        Shapez2Multiplayer.MainMenuStateManagerUISoundPlayer.PlayError();
                    });
                }
                else if (wasClient && Shapez2Multiplayer.Game.IsGameInMainMenu())
                {
                    if (disconnectReason == DisconnectReason.None) return;
                    Shapez2Multiplayer.MainMenuOrchestratorDialogStack.Show<HUDDialogSimpleInfo>(Globals.Resources.UIDialogSimpleInfoPrefab).Init("multiplayer.disconnected-dialog.title".T(), GetReasonTranslation(disconnectReason));
                    Shapez2Multiplayer.MainMenuStateManagerUISoundPlayer.PlayError();
                }
            } catch (Exception ex)
            {
                Shapez2Multiplayer.logger.Error.Log("Error while Disconnecting");
                Shapez2Multiplayer.logger.Exception.LogException(ex);
            }
        }
        public static IText GetReasonTranslation(DisconnectReason reason)
        {
            return reason switch
            {
                DisconnectReason.Timedout => "multiplayer.disconnected-dialog.description-timedout".T(),
                DisconnectReason.Kicked => "multiplayer.disconnected-dialog.description-kicked".T(),
                DisconnectReason.SessionClosed => "multiplayer.disconnected-dialog.description-sessionclosed".T(),
                _ => "multiplayer.disconnected-dialog.description-lostconnection".T(),
            };
        }
        public enum DisconnectReason : byte
        {
            None,
            Timedout,
            Lostconnection,
            Kicked,
            SessionClosed
        }
        public static async Task<Lobby[]?> FindFriendLobbies()
        {
            try
            {
                if (!SteamClient.IsValid) return Array.Empty<Lobby>();
                return SteamFriends.GetFriends().Where(friend => friend.IsPlayingThisGame).Where(friend => friend.GameInfo?.Lobby.HasValue ?? false).Select(friend => friend.GameInfo.Value.Lobby.Value).ToArray();
            } catch (Exception ex)
            {
                Shapez2Multiplayer.logger.Error.Log("Failed to load friend lobbies.");
                Shapez2Multiplayer.logger.Exception.LogException(ex);
                return null;
            }
        }
        public static void Update()
        {
            socketManager?.Update();
            connectionManager?.Update();
        }
    }
}
