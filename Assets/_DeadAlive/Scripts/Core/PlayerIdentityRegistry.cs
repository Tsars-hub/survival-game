using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadAlive.Core
{
    [Serializable]
    public class ConnectionPayload
    {
        public string version;
        public string playerId;
        public string playerName;
    }

    /// <summary>Server-side map of NGO client IDs to persistent player IDs (used for saves).</summary>
    public static class PlayerIdentityRegistry
    {
        private static readonly Dictionary<ulong, ConnectionPayload> _byClient = new Dictionary<ulong, ConnectionPayload>();

        public static void Set(ulong clientId, ConnectionPayload p) => _byClient[clientId] = p;
        public static void Remove(ulong clientId) => _byClient.Remove(clientId);
        public static bool TryGet(ulong clientId, out ConnectionPayload p) => _byClient.TryGetValue(clientId, out p);

        public static string GetPlayerId(ulong clientId) => _byClient.TryGetValue(clientId, out var p) ? p.playerId : $"client_{clientId}";
        public static string GetPlayerName(ulong clientId) => _byClient.TryGetValue(clientId, out var p) ? p.playerName : $"Survivor {clientId}";

        public static bool IsPlayerIdConnected(string playerId)
        {
            foreach (var p in _byClient.Values) if (p.playerId == playerId) return true;
            return false;
        }

        public static void Clear() => _byClient.Clear();

        /// <summary>Local persistent identity of this machine/profile.</summary>
        public static string LocalPlayerId
        {
            get
            {
                const string key = "DeadAlive.PlayerId";
                string id = PlayerPrefs.GetString(key, string.Empty);
                if (string.IsNullOrEmpty(id))
                {
                    id = Guid.NewGuid().ToString("N");
                    PlayerPrefs.SetString(key, id);
                    PlayerPrefs.Save();
                }
                // Multiplayer Play Mode virtual players share PlayerPrefs; make IDs unique per process.
                string[] args = Environment.GetCommandLineArgs();
                foreach (var a in args) if (a.StartsWith("-playerIdSuffix=")) id += a.Substring(16);
                return id;
            }
        }

        public static string LocalPlayerName
        {
            get => PlayerPrefs.GetString("DeadAlive.PlayerName", "Survivor");
            set { PlayerPrefs.SetString("DeadAlive.PlayerName", value); PlayerPrefs.Save(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _byClient.Clear();
    }
}
