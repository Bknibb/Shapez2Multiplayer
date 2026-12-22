using Core.Events;
using Core.Localization;
using Game.Core.Research;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Shapez2Multiplayer.Packets
{
    public class SyncResearchManagerPacket : IPacket
    {
        public ResearchManager.SerializedData ResearchManagerSerializedData;
        public SyncResearchManagerPacket() { }
        public SyncResearchManagerPacket(ResearchManager.SerializedData researchManagerSerializedData)
        {
            ResearchManagerSerializedData = researchManagerSerializedData;
        }
        public SyncResearchManagerPacket(ResearchManager researchManager)
        {
            ResearchManagerSerializedData = Encoding.SerializeResearchManager(researchManager);
        }

        public void Decode(Stream stream)
        {
            ResearchManagerSerializedData = Encoding.DecodeResearchManagerSerializedData(stream);
        }

        public bool Encode(Stream stream)
        {
            Encoding.Encode(ResearchManagerSerializedData, stream);
            return true;
        }
        public void Handle(IConnection? connection, InfoConnection? routedFrom = null)
        {
            if (connection != null)
            {
                Shapez2Multiplayer.logger.Warning.Log("Tried to handle SyncResearchManagerPacket on server");
                return;
            }
            var researchManager = Shapez2Multiplayer.Research;
            foreach (var id in ResearchManagerSerializedData.ResearchProgress.UnlockedUpgradeIds)
            {
                var upgradeId = new Game.Core.Research.ResearchUpgradeId(id);
                if (!researchManager.Progress.IsManuallyUnlocked(upgradeId))
                {
                    var upgrade = researchManager.Layout.GetUpgrade(upgradeId);
                    researchManager.UnlockManager._OnPlayerAboutToUnlockResearch.Invoke(upgrade);
                    researchManager.UnlockManager.TryUnlock(upgrade, true);
                    researchManager.UnlockManager._OnResearchManuallyUnlockedByPlayer.Invoke(upgrade);
                }
            }
            // Level rewards can change balances. Apply them before restoring host amounts.
            for (int i = researchManager.PlayerLevel.Level; i < ResearchManagerSerializedData.PlayerLevel.Level; i++)
                researchManager.PlayerLevel.GrantPlayerLevel();

            var storage = researchManager.ShapeStorage;
            var present = new HashSet<UnifiedShapeId>();
            foreach (var kvp in ResearchManagerSerializedData.Shapes.StoredShapes)
            {
                var id = storage.ShapeUnifier.TrimAndUnifyShape(storage.ShapeIdManager.Resolve(kvp.Key));
                present.Add(id);
                // A correction is not a new delivery. Do not fire delivery hooks.
                if (storage.GetAmount(id) != (ulong)kvp.Value) storage.Set(id, (ulong)kvp.Value);
            }
            foreach (var id in storage.StoredShapes.Keys.ToArray())
                if (!present.Contains(id) && storage.GetAmount(id) != 0) storage.Set(id, 0);
            researchManager.BlueprintCurrencyManager.SetBlueprintCurrency(ResearchManagerSerializedData.BlueprintCurrency.BlueprintCurrency);
            researchManager.BlueprintCurrencyManager.TotalAmountSpent = ResearchManagerSerializedData.BlueprintCurrency.TotalAmountSpent;
            if (researchManager.PointStorage.Points.Amount != ResearchManagerSerializedData.PointCurrency.Points) researchManager.PointStorage.Set(new ResearchPointCurrency(ResearchManagerSerializedData.PointCurrency.Points));
            researchManager.PointStorage.TotalSpent = new ResearchPointCurrency(ResearchManagerSerializedData.PointCurrency.TotalSpent);
            foreach (var kvp in ResearchManagerSerializedData.LinearUpgrades.UpgradeLevels)
            {
                var linearUpgradeId = new ResearchLinearUpgradeId(kvp.Key);
                if (!researchManager.LinearUpgradeManager.Levels.TryGetValue(linearUpgradeId, out int level) || level != kvp.Value)
                {
                    researchManager.LinearUpgradeManager.SetLevel(linearUpgradeId, kvp.Value);
                    //if (researchManager.LinearUpgradeManager.TryGetUpgrade(linearUpgradeId, out var _Upgrade))
                    //{
                    //    Shapez2Multiplayer.PassiveEventBus.Emit<PlayerUpgradedLinearUpgradeEvent>(new PlayerUpgradedLinearUpgradeEvent(Shapez2Multiplayer.GameSessionOrchestrator.LocalPlayer, _Upgrade));
                    //    Shapez2Multiplayer.HudEvents.ShowEpicNotification.Invoke(new HUDEpicNotificationData("research.research-linear-upgrade-improved-notification.title".T(),
                    //    "research.research-linear-upgrade-improved-notification.description".T().Bind("name", _Upgrade.Title).Bind("level", StringFormatting.FormatGenericCount(kvp.Value + 1))));
                    //}
                }
            }
            var levels = researchManager.PlayerLevelGoals.Levels;
            var ResearchPlayerLevelGoalManagerOnLeveledUp = researchManager.PlayerLevelGoals._OnLeveledUp;
            var ResearchPlayerLevelGoalManagerOnChanged = researchManager.PlayerLevelGoals._OnChanged;
            foreach (var kvp in ResearchManagerSerializedData.PlayerLevelGoals.GoalLevels)
            {
                var levelGoalId = new PlayerLevelGoalId(kvp.Key);
                var currentLevel = researchManager.PlayerLevelGoals.GetLevel(levelGoalId);
                if (currentLevel < kvp.Value)
                {
                    //for (int i = currentLevel; i < kvp.Value; i++)
                    //{
                    //    if (!researchManager.PlayerLevelGoals.TryLevelUp(levelGoalId))
                    //    {
                    //        Shapez2Multiplayer.logger.Warning.Log("Failed To Level Up, Likely Desync");
                    //        break;
                    //    }
                    //    else
                    //    {
                    //        Shapez2Multiplayer.GameSessionOrchestratorDependencyContainer.Resolve<IUISoundPlayer>().PlayResearchUnlocked();
                    //    }
                    //}
                    levels[levelGoalId] = kvp.Value;
                    ResearchPlayerLevelGoalManagerOnLeveledUp.Invoke(levelGoalId, kvp.Value);
                    ResearchPlayerLevelGoalManagerOnChanged.Invoke();
                    Shapez2Multiplayer.GameSessionOrchestratorDependencyContainer.Resolve<IUISoundPlayer>().PlayResearchUnlocked();
                } else if (currentLevel > kvp.Value)
                {
                    levels[levelGoalId] = kvp.Value;
                    ResearchPlayerLevelGoalManagerOnChanged.Invoke();
                }
            }
        }
    }
}
