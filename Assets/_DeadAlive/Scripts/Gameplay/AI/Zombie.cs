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
    public enum ZombieState : byte { Idle, Wander, Investigate, Chase, Attack, Dead }

    /// <summary>
    /// Server-simulated zombie: sight/hearing/proximity perception and a simple FSM on a NavMeshAgent.
    /// Clients only receive transform + state (for visuals). Corpses persist for the configured time.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Zombie : NetworkBehaviour, IDamageable
    {
        [Header("References")]
        [SerializeField] private Transform _eye;
        [SerializeField] private Transform _visual;
        [SerializeField] private Renderer _bodyRenderer;

        [Header("Data")]
        [SerializeField] private ZombieDefinition[] _definitions;

        [Header("Perception")]
        [SerializeField] private float _perceptionInterval = 0.25f;
        [SerializeField] private LayerMask _sightBlockers = ~0;
        [Tooltip("Lowest sight-range factor forest canopy can reduce vision to (0..1).")]
        [SerializeField] [Range(0f, 1f)] private float _minVegetationVisibility = 0.25f;

        private WorldGenerator _world;

        /// <summary>Share of the sight line not blocked by trees/undergrowth (1 = open ground).</summary>
        private float VegetationVisibility(Vector3 target)
        {
            if (_world == null) _world = Services.Get<WorldGenerator>();
            return VegetationQuery.SightVisibility(_world, _eye.position, target);
        }

        private readonly NetworkVariable<byte> _state = new NetworkVariable<byte>();
        private readonly NetworkVariable<byte> _defIndex = new NetworkVariable<byte>();

        private NavMeshAgent _agent;
        private ZombieDefinition _def;
        private float _health;
        private PlayerCharacter _target;
        private Vector3 _lastKnownPos;
        private float _lastSeenTime;
        private float _stateTimer;
        private float _perceptionTimer;
        private float _attackTimer;
        private Vector3 _home;
        private DeterministicRandom _rng;
        private float _deathTime;
        private bool _deadPoseApplied;

        private static readonly List<Zombie> _active = new List<Zombie>();
        public static IReadOnlyList<Zombie> Active => _active;

        public ZombieState State => (ZombieState)_state.Value;
        public bool IsAlive => State != ZombieState.Dead;
        public int SettlementId { get; set; } = -1;
        public ZombieDefinition Definition => _def;
        /// <summary>Server: raised on death. Arg: this zombie.</summary>
        public event Action<Zombie> ServerKilled;

        private void Awake() => _agent = GetComponent<NavMeshAgent>();

        /// <summary>Server: choose a definition before spawning.</summary>
        public void ServerInit(int definitionIndex, Vector3 home, uint seed)
        {
            _pendingDefIndex = (byte)Mathf.Clamp(definitionIndex, 0, _definitions.Length - 1);
            _home = home;
            _rng = new DeterministicRandom(seed);
        }

        private byte _pendingDefIndex;

        private void ApplyDefinition(byte index)
        {
            _def = _definitions[Mathf.Clamp(index, 0, _definitions.Length - 1)];
            if (_bodyRenderer != null) _bodyRenderer.material.color = _def.placeholderColor;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) _defIndex.Value = _pendingDefIndex;
            ApplyDefinition(_defIndex.Value);
            _defIndex.OnValueChanged += (_, v) => ApplyDefinition(v);
            _state.OnValueChanged += OnStateChanged;
            _agent.enabled = IsServer;
            if (!IsServer) { ApplyDeadPose(); return; }
            _active.Add(this);
            _health = _def.maxHealth;
            if (_home == Vector3.zero) _home = transform.position;
            if (_rng.NextUInt() == 0) _rng = new DeterministicRandom((uint)NetworkObjectId * 2654435761u + 1u);
            _agent.angularSpeed = _def.turnSpeed;
            _agent.stoppingDistance = 0.2f;
            _agent.autoBraking = true;
            NoiseSystem.OnNoise += OnNoise;
            SetState(ZombieState.Idle);
        }

        public override void OnNetworkDespawn()
        {
            _state.OnValueChanged -= OnStateChanged;
            if (!IsServer) return;
            _active.Remove(this);
            NoiseSystem.OnNoise -= OnNoise;
        }

        private void OnStateChanged(byte a, byte b) => ApplyDeadPose();

        private void ApplyDeadPose()
        {
            if (State != ZombieState.Dead || _deadPoseApplied) return;
            _deadPoseApplied = true;
            // Placeholder "ragdoll": tip the capsule over. Real ragdolls arrive with character art (M12).
            if (_visual != null) { _visual.localRotation = Quaternion.Euler(90f, 0f, 0f); _visual.localPosition = new Vector3(0f, 0.35f, 0f); }
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
        }

        #region Damage
        public void ApplyDamage(in DamageInfo info)
        {
            if (!IsServer || !IsAlive) return;
            _health -= info.Amount;
            if (info.Instigator != null && info.Instigator.TryGetComponent<PlayerCharacter>(out var p)) StartChase(p);
            if (_health <= 0f) Die();
        }

        private void Die()
        {
            SetState(ZombieState.Dead);
            _agent.enabled = false;
            _deathTime = Time.time;
            ApplyDeadPose();
            NoiseSystem.OnNoise -= OnNoise;
            ServerKilled?.Invoke(this);
        }
        #endregion

        private void SetState(ZombieState s)
        {
            _state.Value = (byte)s;
            _stateTimer = 0f;
            if (!_agent.enabled) return;
            switch (s)
            {
                case ZombieState.Idle: _agent.ResetPath(); _stateTimer = -_rng.Range(_def.idleTime.x, _def.idleTime.y); break;
                case ZombieState.Wander: _agent.speed = _def.wanderSpeed; break;
                case ZombieState.Investigate: _agent.speed = _def.investigateSpeed; break;
                case ZombieState.Chase: _agent.speed = _def.chaseSpeed; break;
            }
        }

        private void Update()
        {
            if (!IsServer || !IsSpawned) return;
            if (State == ZombieState.Dead)
            {
                if (Time.time - _deathTime > GameSession.Settings.corpseDespawnSeconds) NetworkObject.Despawn(true);
                return;
            }
            if (!_agent.isOnNavMesh) return;

            _stateTimer += Time.deltaTime;
            _attackTimer -= Time.deltaTime;
            _perceptionTimer -= Time.deltaTime;
            if (_perceptionTimer <= 0f) { _perceptionTimer = _perceptionInterval; Perceive(); }

            switch (State)
            {
                case ZombieState.Idle:
                    if (_stateTimer >= 0f) PickWanderPoint();
                    break;
                case ZombieState.Wander:
                case ZombieState.Investigate:
                    if (!_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.3f)
                    {
                        if (State == ZombieState.Investigate && _stateTimer < 4f) break; // look around a bit
                        SetState(ZombieState.Idle);
                    }
                    else if (_stateTimer > 40f) SetState(ZombieState.Idle);
                    break;
                case ZombieState.Chase:
                    UpdateChase();
                    break;
                case ZombieState.Attack:
                    UpdateAttack();
                    break;
            }
        }

        private void PickWanderPoint()
        {
            var p = _home + new Vector3(_rng.Range(-1f, 1f), 0f, _rng.Range(-1f, 1f)) * _def.wanderRadius;
            if (NavMesh.SamplePosition(p, out var hit, 6f, NavMesh.AllAreas))
            {
                _agent.SetDestination(hit.position);
                SetState(ZombieState.Wander);
            }
            else SetState(ZombieState.Idle);
        }

        #region Perception
        private void Perceive()
        {
            float daylight = EnvironmentQuery.Daylight;
            PlayerCharacter best = null;
            float bestDist = float.MaxValue;
            foreach (var p in PlayerCharacter.All)
            {
                if (p == null || p.Stats.IsDead) continue;
                Vector3 chest = p.transform.position + Vector3.up * 1.2f;
                float d = Vector3.Distance(_eye.position, chest);
                if (d < _def.proximitySense) { if (d < bestDist) { best = p; bestDist = d; } continue; }

                float range = _def.sightRange * Mathf.Lerp(0.35f, 1f, daylight);
                if (p.Motor.IsCrouching) range *= 0.6f;
                var light = p.GetComponent<PlayerFlashlight>();
                if (light != null && light.IsOn) range = Mathf.Max(range, _def.sightRange * 1.3f);
                if (d > range) continue;
                if (State != ZombieState.Chase && Vector3.Angle(transform.forward, chest - _eye.position) > _def.fieldOfView * 0.5f) continue;
                if (d > range * Mathf.Max(_minVegetationVisibility, VegetationVisibility(chest))) continue; // dense forest hides players
                if (Physics.Linecast(_eye.position, chest, out var hit, _sightBlockers, QueryTriggerInteraction.Ignore)
                    && hit.collider.GetComponentInParent<PlayerCharacter>() != p) continue;
                if (d < bestDist) { best = p; bestDist = d; }
            }

            if (best != null) StartChase(best);
        }

        private void StartChase(PlayerCharacter p)
        {
            if (!IsAlive) return;
            _target = p;
            _lastKnownPos = p.transform.position;
            _lastSeenTime = Time.time;
            if (State != ZombieState.Chase && State != ZombieState.Attack) SetState(ZombieState.Chase);
        }

        private void OnNoise(NoiseEvent e)
        {
            if (!IsAlive || State == ZombieState.Chase || State == ZombieState.Attack) return;
            if (e.Source == gameObject) return;
            float radius = e.Radius * _def.hearingMultiplier;
            float d = Vector3.Distance(transform.position, e.Position);
            if (d > radius) return;
            // Walls and closed doors dampen sound.
            if (Physics.Linecast(_eye.position, e.Position + Vector3.up * 0.5f, _sightBlockers, QueryTriggerInteraction.Ignore) && d > radius * 0.5f) return;
            if (NavMesh.SamplePosition(e.Position, out var hit, 4f, NavMesh.AllAreas) && _agent.isOnNavMesh)
            {
                SetState(ZombieState.Investigate);
                _agent.SetDestination(hit.position);
            }
        }
        #endregion

        #region Chase & attack
        private void UpdateChase()
        {
            if (_target == null || _target.Stats.IsDead) { _target = null; SetState(ZombieState.Idle); return; }
            if (CanSee(_target)) { _lastKnownPos = _target.transform.position; _lastSeenTime = Time.time; }
            if (Time.time - _lastSeenTime > _def.loseTargetTime)
            {
                _target = null;
                SetState(ZombieState.Investigate);
                if (NavMesh.SamplePosition(_lastKnownPos, out var h, 4f, NavMesh.AllAreas)) _agent.SetDestination(h.position);
                return;
            }
            if (_stateTimer > 0.2f || !_agent.hasPath)
            {
                _stateTimer = 0f;
                if (NavMesh.SamplePosition(_lastKnownPos, out var hit, 3f, NavMesh.AllAreas)) _agent.SetDestination(hit.position);
            }
            if (Vector3.Distance(transform.position, _target.transform.position) <= _def.attackRange)
            {
                _agent.ResetPath();
                SetState(ZombieState.Attack);
            }
        }

        private void UpdateAttack()
        {
            if (_target == null || _target.Stats.IsDead) { _target = null; SetState(ZombieState.Idle); return; }
            Vector3 to = _target.transform.position - transform.position; to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), _def.turnSpeed * Time.deltaTime);
            if (to.magnitude > _def.attackRange + 0.4f) { SetState(ZombieState.Chase); return; }
            if (_attackTimer > 0f) return;
            _attackTimer = _def.attackCooldown;
            if (Vector3.Angle(transform.forward, to) < 60f)
            {
                _target.Stats.ApplyDamage(new DamageInfo
                {
                    Amount = _def.attackDamage, Type = DamageType.Bite, Point = _target.transform.position + Vector3.up,
                    Direction = to.normalized, Instigator = gameObject, BleedChance = _def.bleedChance
                });
                NoiseSystem.Emit(new NoiseEvent(transform.position, 8f, NoiseType.Voice, gameObject));
            }
        }

        private bool CanSee(PlayerCharacter p)
        {
            Vector3 chest = p.transform.position + Vector3.up * 1.2f;
            float d = Vector3.Distance(_eye.position, chest);
            if (d < _def.proximitySense) return true;
            if (d > _def.sightRange * 1.2f) return false;
            if (d > _def.sightRange * 1.2f * Mathf.Max(_minVegetationVisibility + 0.2f, VegetationVisibility(chest))) return false;
            return !Physics.Linecast(_eye.position, chest, out var hit, _sightBlockers, QueryTriggerInteraction.Ignore)
                   || hit.collider.GetComponentInParent<PlayerCharacter>() == p;
        }
        #endregion

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _active.Clear();
    }
}
