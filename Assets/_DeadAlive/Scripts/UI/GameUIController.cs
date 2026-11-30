using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Gameplay.Interaction;
using DeadAlive.Gameplay.Inventory;
using DeadAlive.Gameplay.Items;
using DeadAlive.Gameplay.Player;
using DeadAlive.Gameplay.Survival;
using DeadAlive.Networking;
using DeadAlive.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadAlive.UI
{
    /// <summary>In-game UI controller (single UIDocument): HUD, inventory, pause, death and sleep overlays.</summary>
    [RequireComponent(typeof(UIDocument))]
    public class GameUIController : MonoBehaviour
    {
        [Header("Messages")]
        [SerializeField] private float _messageDuration = 3.5f;
        [SerializeField] private int _maxMessages = 4;

        private VisualElement _root, _promptBox, _holdTrack, _holdFill, _statusRow, _hotbar, _messageLog;
        private VisualElement _healthFill, _bloodFill, _staminaFill, _hungerFill, _thirstFill;
        private VisualElement _sleepOverlay, _deathOverlay, _pauseOverlay, _crosshair;
        private Label _timeLabel, _locationLabel, _tempLabel, _promptLabel, _deathCause, _deathDays, _pauseInfo;
        private InventoryView _inventoryView;
        private LoadingOverlayView _loading;
        private DevMapView _devMap;

        private PlayerCharacter _player;
        private PlayerInteractor _interactor;
        private PlayerInventory _inventory;
        private StatusFlags _lastFlags = (StatusFlags)(-1);
        private bool _inventoryOpen, _pauseOpen, _deathOpen;
        private bool _hotbarDirty = true;
        private readonly List<(Label label, float until)> _messages = new List<(Label, float)>();

        // Item use timer
        private uint _useContainer, _useUid;
        private ItemDefinition _useDef;
        private float _useTimer = -1f;

        private void OnEnable()
        {
            _root = GetComponent<UIDocument>().rootVisualElement;
            _promptBox = _root.Q("promptBox");
            _promptLabel = _root.Q<Label>("promptLabel");
            _holdTrack = _root.Q("holdTrack");
            _holdFill = _root.Q("holdFill");
            _statusRow = _root.Q("statusRow");
            _hotbar = _root.Q("hotbar");
            _messageLog = _root.Q("messageLog");
            _healthFill = _root.Q("healthFill");
            _bloodFill = _root.Q("bloodFill");
            _staminaFill = _root.Q("staminaFill");
            _hungerFill = _root.Q("hungerFill");
            _thirstFill = _root.Q("thirstFill");
            _sleepOverlay = _root.Q("sleepOverlay");
            _deathOverlay = _root.Q("deathOverlay");
            _pauseOverlay = _root.Q("pauseOverlay");
            _crosshair = _root.Q("crosshair");
            _timeLabel = _root.Q<Label>("timeLabel");
            _locationLabel = _root.Q<Label>("locationLabel");
            _tempLabel = _root.Q<Label>("tempLabel");
            _deathCause = _root.Q<Label>("deathCause");
            _deathDays = _root.Q<Label>("deathDays");
            _pauseInfo = _root.Q<Label>("pauseInfo");
            _inventoryView = new InventoryView(_root, StartUse);
            _loading = new LoadingOverlayView(_root);
            _devMap = new DevMapView(_root);

            _root.Q<Button>("respawnButton").clicked += OnRespawn;
            _root.Q<Button>("deathQuitButton").clicked += QuitToMenu;
            _root.Q<Button>("resumeButton").clicked += () => SetPause(false);
            _root.Q<Button>("saveButton").clicked += () => { SaveManager.Instance?.SaveAll(); ShowMessage("Game saved"); };
            _root.Q<Button>("quitButton").clicked += QuitToMenu;

            GameEvents.LocalPlayerSpawned += OnLocalPlayerSpawned;
            GameEvents.LocalPlayerDespawned += OnLocalPlayerDespawned;
            GameEvents.LocalPlayerDied += OnLocalPlayerDied;
            _root.Q("hud").style.display = DisplayStyle.None;
            if (PlayerCharacter.Local != null) OnLocalPlayerSpawned(PlayerCharacter.Local.gameObject);
        }

        private void OnDisable()
        {
            GameEvents.LocalPlayerSpawned -= OnLocalPlayerSpawned;
            GameEvents.LocalPlayerDespawned -= OnLocalPlayerDespawned;
            GameEvents.LocalPlayerDied -= OnLocalPlayerDied;
            Unbind();
            _loading?.Dispose();
            _devMap?.Dispose();
        }

        #region Binding
        private void OnLocalPlayerSpawned(GameObject go)
        {
            Unbind();
            _player = go.GetComponent<PlayerCharacter>();
            _interactor = go.GetComponent<PlayerInteractor>();
            _inventory = go.GetComponent<PlayerInventory>();
            _player.Input.InventoryPressed += ToggleInventory;
            _player.Input.PausePressed += OnPausePressed;
            _player.Input.MapPressed += OnMapPressed;
            _inventory.ClientInventoryChanged += OnInventoryChanged;
            _inventory.ClientContainerOpened += OnContainerOpened;
            _inventory.ClientContainerClosed += OnInventoryChanged;
            _inventory.ClientMessage += ShowMessage;
            _root.Q("hud").style.display = DisplayStyle.Flex;
            UiFocus.Reset();
            ShowMessage("Find food, water and shelter. Stay quiet.");
        }

        private void OnLocalPlayerDespawned() => Unbind();

        private void Unbind()
        {
            if (_player != null && _player.Input != null)
            {
                _player.Input.InventoryPressed -= ToggleInventory;
                _player.Input.PausePressed -= OnPausePressed;
                _player.Input.MapPressed -= OnMapPressed;
            }
            if (_inventory != null)
            {
                _inventory.ClientInventoryChanged -= OnInventoryChanged;
                _inventory.ClientContainerOpened -= OnContainerOpened;
                _inventory.ClientContainerClosed -= OnInventoryChanged;
                _inventory.ClientMessage -= ShowMessage;
            }
            _player = null; _interactor = null; _inventory = null;
        }

        private void OnInventoryChanged()
        {
            _hotbarDirty = true;
            _inventoryView.Rebuild();
        }

        private void OnContainerOpened(uint id)
        {
            if (!_inventoryOpen) SetInventory(true);
            else _inventoryView.Rebuild();
        }
        #endregion

        #region Panels
        private void ToggleInventory()
        {
            if (_pauseOpen || _deathOpen) return;
            SetInventory(!_inventoryOpen);
        }

        private void SetInventory(bool open)
        {
            if (_inventoryOpen == open) return;
            _inventoryOpen = open;
            _inventoryView.SetOpen(open);
            _crosshair.EnableInClassList("hidden", open);
            if (open) UiFocus.Push();
            else
            {
                UiFocus.Pop();
                if (_inventory != null && _inventory.ClientEquipment.openedContainer != 0) _inventory.RequestCloseContainer();
            }
        }

        private void OnMapPressed()
        {
            if (_pauseOpen || _deathOpen || _inventoryOpen) return;
            _devMap.SetOpen(!_devMap.IsOpen);
            _crosshair.EnableInClassList("hidden", _devMap.IsOpen);
        }

        private void OnPausePressed()
        {
            if (_deathOpen) return;
            if (_devMap.IsOpen) { _devMap.SetOpen(false); _crosshair.RemoveFromClassList("hidden"); return; }
            if (_inventoryOpen) { SetInventory(false); return; }
            SetPause(!_pauseOpen);
        }

        private void SetPause(bool open)
        {
            if (_pauseOpen == open) return;
            _pauseOpen = open;
            _pauseOverlay.EnableInClassList("hidden", !open);
            var nm = NetworkManager.Singleton;
            bool isServer = nm != null && nm.IsServer;
            _root.Q<Button>("saveButton").SetEnabled(isServer);
            _pauseInfo.text = isServer
                ? (NetworkBootstrap.Instance != null && NetworkBootstrap.Instance.Mode == SessionMode.Host ? "Hosting – the world keeps running for other players." : "Single player – the world keeps running while paused.")
                : "Connected to a server.";
            if (open) UiFocus.Push(); else UiFocus.Pop();
        }

        private void OnLocalPlayerDied(string cause)
        {
            if (_deathOpen) return;
            SetInventory(false);
            SetPause(false);
            if (_devMap.IsOpen) { _devMap.SetOpen(false); _crosshair.RemoveFromClassList("hidden"); }
            _deathOpen = true;
            _deathCause.text = cause;
            var tod = TimeOfDayManager.Instance;
            _deathDays.text = tod != null ? $"Day {tod.Day}" : string.Empty;
            _deathOverlay.RemoveFromClassList("hidden");
            UiFocus.Push();
        }

        private void OnRespawn()
        {
            if (_player == null) return;
            _player.RequestRespawn();
            _deathOpen = false;
            _deathOverlay.AddToClassList("hidden");
            UiFocus.Pop();
        }

        private void QuitToMenu()
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.IsServer) SaveManager.Instance?.SaveAll();
            NetworkBootstrap.Instance?.Shutdown();
        }
        #endregion

        #region Item use
        private void StartUse(uint containerId, uint uid, ItemDefinition def)
        {
            if (_inventory == null || def == null) return;
            if (def.useTime <= 0f) { _inventory.RequestUse(containerId, uid); return; }
            _useContainer = containerId; _useUid = uid; _useDef = def; _useTimer = 0f;
        }

        private void UpdateUse()
        {
            if (_useTimer < 0f || _useDef == null) return;
            if (_player == null || _player.Stats.IsDead) { _useTimer = -1f; return; }
            _useTimer += Time.deltaTime;
            _promptBox.RemoveFromClassList("hidden");
            _promptLabel.text = $"{_useDef.GetUseVerb()}ing {_useDef.displayName}...";
            _holdTrack.RemoveFromClassList("hidden");
            _holdFill.style.width = Length.Percent(Mathf.Clamp01(_useTimer / _useDef.useTime) * 100f);
            if (_useTimer >= _useDef.useTime)
            {
                _inventory.RequestUse(_useContainer, _useUid);
                _useTimer = -1f;
                _useDef = null;
            }
        }
        #endregion

        private void Update()
        {
            _inventoryView.Tick();
            _loading.Tick();
            _devMap.Tick();
            UpdateMessages();
            if (_player == null) return;
            UpdateStats();
            UpdateClockAndLocation();
            UpdatePrompt();
            UpdateUse();
            if (_hotbarDirty) RebuildHotbar();
            _sleepOverlay.EnableInClassList("hidden", !_player.Stats.HasFlag(StatusFlags.Sleeping));
        }

        private void UpdateStats()
        {
            var s = _player.Stats;
            SetFill(_healthFill, s.Normalized(StatType.Health));
            SetFill(_bloodFill, s.Normalized(StatType.BloodVolume));
            SetFill(_staminaFill, s.Normalized(StatType.Stamina) * s.MaxStaminaMul);
            SetFill(_hungerFill, s.Normalized(StatType.Hunger));
            SetFill(_thirstFill, s.Normalized(StatType.Thirst));
            _tempLabel.text = $"Body {s.Get(StatType.BodyTemp):0.0}°C   Fatigue {s.Get(StatType.Fatigue):0}%";

            if (s.Flags != _lastFlags)
            {
                _lastFlags = s.Flags;
                _statusRow.Clear();
                AddStatus(StatusFlags.Bleeding, $"Bleeding x{s.Wounds}", true);
                AddStatus(StatusFlags.BloodLoss, "Blood loss", true);
                AddStatus(StatusFlags.Starving, "Starving", true);
                AddStatus(StatusFlags.Dehydrated, "Dehydrated", true);
                AddStatus(StatusFlags.Hypothermia, "Hypothermia", true);
                AddStatus(StatusFlags.Hyperthermia, "Overheating", true);
                AddStatus(StatusFlags.Exhausted, "Exhausted", true);
                AddStatus(StatusFlags.Overweight, "Overweight", false);
                AddStatus(StatusFlags.Hungry, "Hungry", false);
                AddStatus(StatusFlags.Thirsty, "Thirsty", false);
                AddStatus(StatusFlags.Cold, "Cold", false);
                AddStatus(StatusFlags.Tired, "Tired", false);
            }
        }

        private void AddStatus(StatusFlags f, string text, bool bad)
        {
            if ((_lastFlags & f) == 0) return;
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("status-icon");
            l.AddToClassList(bad ? "status-icon--bad" : "status-icon--warn");
            _statusRow.Add(l);
        }

        private static void SetFill(VisualElement e, float v) => e.style.width = Length.Percent(Mathf.Clamp01(v) * 100f);

        private void UpdateClockAndLocation()
        {
            var tod = TimeOfDayManager.Instance;
            if (tod != null)
            {
                float h = tod.HourOfDay;
                int hh = (int)h, mm = (int)((h - hh) * 60f);
                float t = EnvironmentQuery.AmbientTemperatureAt(_player.transform.position);
                _timeLabel.text = $"Day {tod.Day} • {hh:00}:{mm:00} • {t:0}°C";
            }
            var gen = Services.Get<WorldGenerator>();
            if (gen != null && gen.IsInitialized && Time.frameCount % 15 == 0)
            {
                var s = gen.GetSettlementAt(_player.transform.position, 60f);
                _locationLabel.text = s != null ? s.name : gen.BiomeAt(_player.transform.position).ToString();
            }
        }

        private void UpdatePrompt()
        {
            if (_useTimer >= 0f) return;
            string prompt = _interactor != null ? _interactor.CurrentPrompt : null;
            bool show = !string.IsNullOrEmpty(prompt) && !_inventoryOpen && !_pauseOpen && !_deathOpen;
            _promptBox.EnableInClassList("hidden", !show);
            if (!show) return;
            _promptLabel.text = _interactor.CurrentAvailable ? $"[E] {prompt}" : prompt;
            _promptLabel.EnableInClassList("prompt-label--disabled", !_interactor.CurrentAvailable);
            float p = _interactor.HoldProgress;
            _holdTrack.EnableInClassList("hidden", p < 0f);
            if (p >= 0f) _holdFill.style.width = Length.Percent(p * 100f);
        }

        private void RebuildHotbar()
        {
            _hotbarDirty = false;
            _hotbar.Clear();
            if (_inventory == null) return;
            var eq = _inventory.ClientEquipment;
            for (int i = 0; i < PlayerInventory.HotbarSize; i++)
            {
                var slot = new VisualElement { pickingMode = PickingMode.Ignore };
                slot.AddToClassList("hotbar-slot");
                if (eq.selected == i) slot.AddToClassList("hotbar-slot--selected");
                var key = new Label((i + 1).ToString()) { pickingMode = PickingMode.Ignore };
                key.AddToClassList("hotbar-key");
                slot.Add(key);
                uint uid = eq.hotbar != null && i < eq.hotbar.Length ? eq.hotbar[i] : 0;
                if (uid != 0 && _inventory.TryFindClientItem(uid, out _, out var entry))
                {
                    var def = entry.item.Def;
                    slot.AddToClassList(InventoryView.CategoryClass(def));
                    string extra = def != null && def.maxCharge > 0f ? $" {entry.item.charge / def.maxCharge * 100f:0}%" : entry.item.count > 1 ? $" x{entry.item.count}" : "";
                    var n = new Label((def != null ? def.displayName : "?") + extra) { pickingMode = PickingMode.Ignore };
                    n.AddToClassList("hotbar-name");
                    slot.Add(n);
                }
                _hotbar.Add(slot);
            }
        }

        #region Messages
        public void ShowMessage(string text)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList("message");
            _messageLog.Add(l);
            _messages.Add((l, Time.unscaledTime + _messageDuration));
            while (_messages.Count > _maxMessages) { _messages[0].label.RemoveFromHierarchy(); _messages.RemoveAt(0); }
        }

        private void UpdateMessages()
        {
            for (int i = _messages.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < _messages[i].until) continue;
                _messages[i].label.RemoveFromHierarchy();
                _messages.RemoveAt(i);
            }
        }
        #endregion
    }
}
