using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Player;
using DeadAlive.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace DeadAlive.Gameplay.AI
{
    /// <summary>
    /// Server: converts each settlement's abstract zombie population into live zombies when players approach
    /// and back again when they leave. Kills reduce the population; it slowly recovers (migration placeholder).
    /// </summary>
    public class ZombieDirector : MonoBehaviour, ISaveable
    {
        private class Population
        {
            public SettlementData Settlement;
            public float Killed;
            public readonly List<Zombie> Alive = new List<Zombie>();
            public bool NavReady;
        }

        [Header("References")]
        [SerializeField] private SettlementStamper _stamper;
        [SerializeField] private Zombie _zombiePrefab;
        [Tooltip("Definition weights, index-aligned with the Zombie prefab's definitions.")]
        [SerializeField] private float[] _definitionWeights = { 0.8f, 0.2f };

        [Header("Activation")]
        [SerializeField] private float _activationRadius = 260f;
        [SerializeField] private float _deactivationRadius = 360f;
        [SerializeField] private float _minSpawnDistance = 30f;
        [SerializeField] private float _spawnInterval = 0.35f;
        [Tooltip("Zombies spawn at lots within this distance of the closest player (large cities).")]
        [SerializeField] private float _lotSpawnRadius = 140f;

        [Header("Population")]
        [Tooltip("Fraction of killed zombies that return per in-game day.")]
        [SerializeField] private float _recoveryPerGameDay = 0.25f;
        [SerializeField] private int _maxAliveTotal = 60;

        private readonly Dictionary<int, Population> _pops = new Dictionary<int, Population>();
        private readonly Dictionary<int, float> _savedKilled = new Dictionary<int, float>();
        private float _spawnTimer;
        private int _aliveTotal;

        public string SaveId => "zombies";
        private static bool IsServer => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

        private void Awake() => SaveRegistry.Register(this);

        private void OnEnable()
        {
            if (_stamper == null) return;
            _stamper.SettlementSpawned += OnSettlementSpawned;
            _stamper.SettlementDespawned += OnSettlementDespawned;
            _stamper.NavMeshReady += OnNavReady;
        }

        private void OnDisable()
        {
            if (_stamper == null) return;
            _stamper.SettlementSpawned -= OnSettlementSpawned;
            _stamper.SettlementDespawned -= OnSettlementDespawned;
            _stamper.NavMeshReady -= OnNavReady;
        }

        private void OnDestroy() => SaveRegistry.Unregister(this);

        private Population GetPop(SettlementData s)
        {
            if (!_pops.TryGetValue(s.id, out var p))
            {
                p = new Population { Settlement = s, Killed = _savedKilled.TryGetValue(s.id, out var k) ? k : 0f };
                _pops[s.id] = p;
            }
            return p;
        }

        private void OnSettlementSpawned(SettlementStamper.SpawnedSettlement sp) => GetPop(sp.Data);
        private void OnNavReady(SettlementStamper.SpawnedSettlement sp) => GetPop(sp.Data).NavReady = true;

        private void OnSettlementDespawned(SettlementStamper.SpawnedSettlement sp)
        {
            if (!_pops.TryGetValue(sp.Data.id, out var p)) return;
            DespawnAll(p);
            p.NavReady = false;
        }

        private int TargetCount(Population p)
        {
            float budget = p.Settlement.zombieBudget * GameSession.Settings.zombieDensityMultiplier;
            return Mathf.Max(0, Mathf.RoundToInt(budget - p.Killed));
        }

        private void Update()
        {
            if (!IsServer) return;
            float gameDays = Time.deltaTime * EnvironmentQuery.GameHoursPerSecond / 24f;
            _spawnTimer -= Time.deltaTime;

            foreach (var p in _pops.Values)
            {
                p.Alive.RemoveAll(z => z == null || !z.IsSpawned);
                if (p.Killed > 0f) p.Killed = Mathf.Max(0f, p.Killed - p.Settlement.zombieBudget * _recoveryPerGameDay * gameDays);
                if (!p.NavReady) continue;

                float nearest = NearestPlayerDistanceToBounds(p.Settlement);
                if (nearest > _deactivationRadius) { DespawnAll(p); continue; }
                if (nearest > _activationRadius) continue;

                int alive = 0;
                foreach (var z in p.Alive) if (z.IsAlive) alive++;
                if (alive < TargetCount(p) - 0 && _spawnTimer <= 0f && _aliveTotal < _maxAliveTotal)
                {
                    _spawnTimer = _spawnInterval;
                    TrySpawn(p);
                }
            }
            _aliveTotal = 0;
            foreach (var p in _pops.Values) foreach (var z in p.Alive) if (z.IsAlive) _aliveTotal++;
        }

        private float NearestPlayerDistanceToBounds(SettlementData s)
        {
            float best = float.MaxValue;
            foreach (var pl in PlayerCharacter.All)
                if (pl != null) best = Mathf.Min(best, s.DistanceToBounds(pl.transform.position));
            return best;
        }

        private Vector3? NearestPlayerPosition(Vector3 pos)
        {
            float best = float.MaxValue; Vector3? r = null;
            foreach (var pl in PlayerCharacter.All)
            {
                if (pl == null) continue;
                float d = (pl.transform.position - pos).sqrMagnitude;
                if (d < best) { best = d; r = pl.transform.position; }
            }
            return r;
        }

        private readonly List<int> _nearLots = new List<int>();

        /// <summary>Lots within <see cref="_lotSpawnRadius"/> of the closest player (falls back to all lots).</summary>
        private int PickLotNearPlayer(SettlementData s)
        {
            if (s.lots.Count == 0) return -1;
            var player = NearestPlayerPosition(s.center);
            _nearLots.Clear();
            if (player.HasValue)
            {
                float r2 = _lotSpawnRadius * _lotSpawnRadius;
                for (int i = 0; i < s.lots.Count; i++)
                {
                    var d = s.lots[i].position - player.Value; d.y = 0f;
                    if (d.sqrMagnitude <= r2) _nearLots.Add(i);
                }
            }
            if (_nearLots.Count == 0) return UnityEngine.Random.Range(0, s.lots.Count);
            return _nearLots[UnityEngine.Random.Range(0, _nearLots.Count)];
        }

        private void TrySpawn(Population p)
        {
            var s = p.Settlement;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                int lot = PickLotNearPlayer(s);
                Vector3 basePos = lot >= 0 ? s.lots[lot].position : s.center;
                Vector3 candidate = basePos + new Vector3(UnityEngine.Random.Range(-12f, 12f), 0f, UnityEngine.Random.Range(-12f, 12f));
                if (!NavMesh.SamplePosition(candidate, out var hit, 5f, NavMesh.AllAreas)) continue;
                if (IsVisibleOrTooClose(hit.position)) continue;
                var z = Instantiate(_zombiePrefab, hit.position, Quaternion.Euler(0, UnityEngine.Random.Range(0, 360f), 0));
                z.ServerInit(PickDefinition(), hit.position, (uint)UnityEngine.Random.Range(1, int.MaxValue));
                z.SettlementId = s.id;
                z.ServerKilled += OnZombieKilled;
                z.NetworkObject.Spawn(true);
                p.Alive.Add(z);
                return;
            }
        }

        private int PickDefinition()
        {
            float total = 0f;
            foreach (var w in _definitionWeights) total += w;
            float r = UnityEngine.Random.value * total;
            for (int i = 0; i < _definitionWeights.Length; i++) { r -= _definitionWeights[i]; if (r <= 0f) return i; }
            return 0;
        }

        private bool IsVisibleOrTooClose(Vector3 pos)
        {
            foreach (var pl in PlayerCharacter.All)
            {
                if (pl == null) continue;
                Vector3 eye = pl.Motor.CameraPivot.position;
                float d = Vector3.Distance(eye, pos);
                if (d < _minSpawnDistance) return true;
                if (d < 80f && !Physics.Linecast(eye, pos + Vector3.up * 1.2f, ~LayerMask.GetMask("Player", "Zombie"), QueryTriggerInteraction.Ignore))
                {
                    Vector3 dir = (pos - eye).normalized;
                    if (Vector3.Dot(pl.Motor.CameraPivot.forward, dir) > 0.3f) return true;
                }
            }
            return false;
        }

        private void OnZombieKilled(Zombie z)
        {
            z.ServerKilled -= OnZombieKilled;
            if (_pops.TryGetValue(z.SettlementId, out var p)) p.Killed += 1f;
        }

        private void DespawnAll(Population p)
        {
            foreach (var z in p.Alive)
                if (z != null && z.IsSpawned) { z.ServerKilled -= OnZombieKilled; z.NetworkObject.Despawn(true); }
            p.Alive.Clear();
        }

        [Serializable]
        private class Save { public List<int> ids = new List<int>(); public List<float> killed = new List<float>(); }

        public string CaptureState()
        {
            var s = new Save();
            foreach (var kv in _savedKilled) if (!_pops.ContainsKey(kv.Key)) { s.ids.Add(kv.Key); s.killed.Add(kv.Value); }
            foreach (var p in _pops.Values) { s.ids.Add(p.Settlement.id); s.killed.Add(p.Killed); }
            return JsonUtility.ToJson(s);
        }

        public void RestoreState(string json)
        {
            var s = JsonUtility.FromJson<Save>(json);
            if (s == null) return;
            for (int i = 0; i < s.ids.Count && i < s.killed.Count; i++)
            {
                _savedKilled[s.ids[i]] = s.killed[i];
                if (_pops.TryGetValue(s.ids[i], out var p)) p.Killed = s.killed[i];
            }
        }
    }
}
