using Core.Collections;
using Core.Collections.Scoped;
using HarmonyLib;
using Steamworks;
using Steamworks.Data;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine.UI;

namespace Shapez2Multiplayer
{
    public static class Extensions
    {
        public static List<KeyValuePair<TKey, TValue>> GetAllKVPs<TKey, TValue>(this DashMap<TKey, TValue> dashMap) where TKey : IEquatable<TKey>
        {
            List<KeyValuePair<TKey, TValue>> keyValuePairs = new List<KeyValuePair<TKey, TValue>>();
            dashMap.LockShards();
            var Shards = dashMap.Shards;
            foreach (ScopedDictionary<TKey, TValue> scopedDictionary in Shards)
            {
                foreach (var kvp in scopedDictionary)
                {
                    keyValuePairs.Add(kvp);
                }
            }
            dashMap.UnlockShards();
            return keyValuePairs;
        }
        public static bool TryScheduleActionNoDetection(this PlayerActionManager playerActionManager, IPlayerAction action)
        {
            bool previous = Shapez2Multiplayer.ActionDetection;
            Shapez2Multiplayer.ActionDetection = false;
            try { return playerActionManager.TryScheduleAction(action); }
            finally { Shapez2Multiplayer.ActionDetection = previous; }
        }
        public static string GetGenericFriendlyName(this Type type)
        {
            if (!type.IsGenericType) return type.Name;

            var genericArgs = string.Join(", ", type.GetGenericArguments().Select(GetGenericFriendlyName));
            return $"{type.Name.Split('`')[0]}<{genericArgs}>";
        }
        public static void SetInteractable(this HUDMenuButton button, bool interactable)
        {
            button.UIButton.interactable = interactable;
        }
        public static async Task RefreshAsync(this Lobby lobby)
        {
            TaskCompletionSource<bool> resultWaiter = new TaskCompletionSource<bool>();
            Action<Lobby> eventHandler = (Lobby queriedLobby) =>
            {
                if (lobby.Id != queriedLobby.Id) return;
                resultWaiter.TrySetResult(true);
            };

            SteamMatchmaking.OnLobbyDataChanged += eventHandler;
            try
            {
                lobby.Refresh();
                await Task.WhenAny(resultWaiter.Task, Task.Delay(5000));
            }
            finally { SteamMatchmaking.OnLobbyDataChanged -= eventHandler; }
        }
    }
}
