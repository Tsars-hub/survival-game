using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using UnityEngine;

namespace DeadAlive.Gameplay.Player
{
    /// <summary>Server: spawns corpses on player death and persists them.</summary>
    public class PlayerDeathHandler : MonoBehaviour, ISaveable
    {
        [Header("Prefabs")]
        [SerializeField] private PlayerCorpse _corpsePrefab;

        public string SaveId => "corpses";

        private void Awake() => SaveRegistry.Register(this);

        private void OnEnable() => PlayerCharacter.ServerPlayerDied += OnPlayerDied;
        private void OnDisable() => PlayerCharacter.ServerPlayerDied -= OnPlayerDied;
        private void OnDestroy() => SaveRegistry.Unregister(this);

        private void OnPlayerDied(PlayerCharacter p, string cause)
        {
            var corpse = Instantiate(_corpsePrefab, p.transform.position + Vector3.up * 0.1f, p.transform.rotation);
            var container = corpse.ServerInit(p.DisplayName);
            corpse.NetworkObject.Spawn(true);
            var inv = p.GetComponent<PlayerInventory>();
            if (inv != null) inv.ServerDropAllInto(container);
        }

        [Serializable]
        private class Save
        {
            public List<string> names = new List<string>();
            public List<Vector3> positions = new List<Vector3>();
            public List<float> ages = new List<float>();
            public List<ContainerSaveData> contents = new List<ContainerSaveData>();
        }

        public string CaptureState()
        {
            var s = new Save();
            var cs = ContainerService.Instance;
            foreach (var c in PlayerCorpse.All)
            {
                var container = cs.Get(c.ContainerId);
                if (container == null) continue;
                s.names.Add(c.OwnerName);
                s.positions.Add(c.transform.position);
                s.ages.Add(c.Age);
                s.contents.Add(cs.CaptureContainer(container));
            }
            return JsonUtility.ToJson(s);
        }

        public void RestoreState(string json)
        {
            var s = JsonUtility.FromJson<Save>(json);
            if (s == null) return;
            var cs = ContainerService.Instance;
            for (int i = 0; i < s.names.Count; i++)
            {
                var corpse = Instantiate(_corpsePrefab, s.positions[i], Quaternion.identity);
                var c = corpse.ServerInit(s.names[i], 0, s.ages[i]);
                cs.RestoreInto(c, s.contents[i]);
                corpse.NetworkObject.Spawn(true);
            }
        }
    }
}
