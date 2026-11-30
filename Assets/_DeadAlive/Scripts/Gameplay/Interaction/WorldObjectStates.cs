using System;
using System.Collections.Generic;
using DeadAlive.Core;
using Unity.Netcode;
using UnityEngine;

namespace DeadAlive.Gameplay.Interaction
{
    public struct StableState : INetworkSerializable, IEquatable<StableState>
    {
        public uint id;
        public byte state;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref id);
            s.SerializeValue(ref state);
        }

        public bool Equals(StableState o) => id == o.id && state == o.state;
    }

    /// <summary>
    /// Replicates a byte of state per stable-ID world object (doors open/forced, containers searched).
    /// Only objects that differ from their default appear in the list, so thousands of doors cost nothing until used.
    /// </summary>
    public class WorldObjectStates : NetworkBehaviour, ISaveable
    {
        private NetworkList<StableState> _states;
        private readonly Dictionary<uint, byte> _lookup = new Dictionary<uint, byte>();

        public static WorldObjectStates Instance { get; private set; }
        public string SaveId => "worldobjects";
        /// <summary>All peers: raised when an object's state changes. Args: id, state.</summary>
        public static event Action<uint, byte> StateChanged;

        private void Awake()
        {
            Instance = this;
            _states = new NetworkList<StableState>();
        }

        public override void OnNetworkSpawn()
        {
            _states.OnListChanged += OnListChanged;
            _lookup.Clear();
            foreach (var s in _states) _lookup[s.id] = s.state;
            foreach (var s in _states) StateChanged?.Invoke(s.id, s.state);
            if (IsServer) SaveRegistry.Register(this);
        }

        public override void OnNetworkDespawn()
        {
            _states.OnListChanged -= OnListChanged;
            SaveRegistry.Unregister(this);
        }

        public override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        private void OnListChanged(NetworkListEvent<StableState> e)
        {
            if (e.Type == NetworkListEvent<StableState>.EventType.Add || e.Type == NetworkListEvent<StableState>.EventType.Value || e.Type == NetworkListEvent<StableState>.EventType.Insert)
            {
                _lookup[e.Value.id] = e.Value.state;
                StateChanged?.Invoke(e.Value.id, e.Value.state);
            }
        }

        public byte Get(uint id, byte fallback = 0) => _lookup.TryGetValue(id, out var s) ? s : fallback;
        public bool Has(uint id) => _lookup.ContainsKey(id);

        public void ServerSet(uint id, byte state)
        {
            if (!IsServer) return;
            for (int i = 0; i < _states.Count; i++)
            {
                if (_states[i].id != id) continue;
                if (_states[i].state != state) _states[i] = new StableState { id = id, state = state };
                return;
            }
            _states.Add(new StableState { id = id, state = state });
        }

        [Serializable]
        private class Save { public List<uint> ids = new List<uint>(); public List<byte> states = new List<byte>(); }

        public string CaptureState()
        {
            var s = new Save();
            foreach (var st in _states) { s.ids.Add(st.id); s.states.Add(st.state); }
            return JsonUtility.ToJson(s);
        }

        public void RestoreState(string json)
        {
            var s = JsonUtility.FromJson<Save>(json);
            if (s == null) return;
            for (int i = 0; i < s.ids.Count && i < s.states.Count; i++) ServerSet(s.ids[i], s.states[i]);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => StateChanged = null;
    }
}
