using System;
using System.Collections.Generic;
using DeadAlive.Core;
using DeadAlive.Networking;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadAlive.UI
{
    /// <summary>
    /// Main menu: Continue, New Game, Load Game, Multiplayer (join/host), Settings and Exit.
    /// A left navigation column switches between panels on the right; Esc / gamepad back closes the current panel.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MainMenuController : MonoBehaviour
    {
        private enum MenuScreen { None, NewGame, Load, Multiplayer, Settings }

        [Header("Defaults")]
        [SerializeField] private string _defaultAddress = "127.0.0.1";
        [SerializeField] private ushort _defaultPort = 7777;

        private VisualElement _root, _newGameScreen, _loadScreen, _multiplayerScreen, _settingsScreen, _confirmModal;
        private Button _navContinue, _navNewGame, _navLoad, _navMultiplayer, _navSettings;
        private Button _diffRelaxed, _diffSurvivor, _diffHardcore, _loadButton, _deleteButton, _startNewButton;
        private Label _status, _continueInfo, _difficultyDesc, _newGameTitle, _loadTitle, _confirmTitle, _confirmText;
        private TextField _worldName, _seed, _newHostPort, _loadHostPort, _address, _port, _playerName;
        private ScrollView _saveList;
        private Slider _sensitivity, _volume;
        private SliderInt _fov;
        private Toggle _invertY, _vsync;
        private DropdownField _quality, _displayMode, _resolution;
        private Button _confirmYes;

        private MenuScreen _current = MenuScreen.None;
        private bool _hostMode;
        private bool _busy;
        private WorldDifficulty _difficulty = WorldDifficulty.Survivor;
        private string _selectedSave;
        private readonly List<SaveSummaryRow> _saveRows = new List<SaveSummaryRow>();
        private Action _confirmAction;
        private List<string> _resolutionValues = new List<string>();

        private static readonly FullScreenMode[] DisplayModes = { FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen, FullScreenMode.Windowed };
        private static readonly List<string> DisplayModeNames = new List<string> { "Borderless Fullscreen", "Exclusive Fullscreen", "Windowed" };

        private class SaveSummaryRow { public string World; public VisualElement Element; public DateTime SavedAt; }

        #region Setup
        private void OnEnable()
        {
            UiFocus.Reset();
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;

            _root = GetComponent<UIDocument>().rootVisualElement;
            QueryElements();
            BindEvents();
            InitSettingsChoices();

            _address.value = _defaultAddress;
            _port.value = _defaultPort.ToString();
            _root.Q<Label>("versionLabel").text = $"Dead Alive {NetworkBootstrap.GameVersion}  •  Unity {Application.unityVersion}";

            RefreshSaves();
            ShowScreen(MenuScreen.None);

            var bootstrap = NetworkBootstrap.Instance;
            if (bootstrap == null) SetStatus("Start the game from the Bootstrap scene (networking not initialized).");
            else
            {
                if (!string.IsNullOrEmpty(bootstrap.LastDisconnectReason)) SetStatus(bootstrap.LastDisconnectReason);
                bootstrap.Disconnected += OnDisconnected;
            }
        }

        private void OnDisable()
        {
            if (NetworkBootstrap.Instance != null) NetworkBootstrap.Instance.Disconnected -= OnDisconnected;
        }

        private void QueryElements()
        {
            _newGameScreen = _root.Q("newGameScreen");
            _loadScreen = _root.Q("loadScreen");
            _multiplayerScreen = _root.Q("multiplayerScreen");
            _settingsScreen = _root.Q("settingsScreen");
            _confirmModal = _root.Q("confirmModal");

            _navContinue = _root.Q<Button>("navContinue");
            _navNewGame = _root.Q<Button>("navNewGame");
            _navLoad = _root.Q<Button>("navLoad");
            _navMultiplayer = _root.Q<Button>("navMultiplayer");
            _navSettings = _root.Q<Button>("navSettings");

            _status = _root.Q<Label>("statusLabel");
            _continueInfo = _root.Q<Label>("continueInfo");
            _difficultyDesc = _root.Q<Label>("difficultyDesc");
            _newGameTitle = _root.Q<Label>("newGameTitle");
            _loadTitle = _root.Q<Label>("loadTitle");
            _confirmTitle = _root.Q<Label>("confirmTitle");
            _confirmText = _root.Q<Label>("confirmText");
            _confirmYes = _root.Q<Button>("confirmYes");

            _worldName = _root.Q<TextField>("worldName");
            _seed = _root.Q<TextField>("seedField");
            _newHostPort = _root.Q<TextField>("newHostPort");
            _loadHostPort = _root.Q<TextField>("loadHostPort");
            _address = _root.Q<TextField>("addressField");
            _port = _root.Q<TextField>("portField");
            _playerName = _root.Q<TextField>("playerName");

            _diffRelaxed = _root.Q<Button>("diffRelaxed");
            _diffSurvivor = _root.Q<Button>("diffSurvivor");
            _diffHardcore = _root.Q<Button>("diffHardcore");
            _startNewButton = _root.Q<Button>("startNewButton");
            _saveList = _root.Q<ScrollView>("saveList");
            _loadButton = _root.Q<Button>("loadButton");
            _deleteButton = _root.Q<Button>("deleteSaveButton");

            _sensitivity = _root.Q<Slider>("sensitivitySlider");
            _volume = _root.Q<Slider>("volumeSlider");
            _fov = _root.Q<SliderInt>("fovSlider");
            _invertY = _root.Q<Toggle>("invertYToggle");
            _vsync = _root.Q<Toggle>("vsyncToggle");
            _quality = _root.Q<DropdownField>("qualityDropdown");
            _displayMode = _root.Q<DropdownField>("displayModeDropdown");
            _resolution = _root.Q<DropdownField>("resolutionDropdown");
        }

        private void BindEvents()
        {
            _navContinue.clicked += ContinueLatest;
            _navNewGame.clicked += () => OpenNewGame(false);
            _navLoad.clicked += () => OpenLoad(false);
            _navMultiplayer.clicked += () => ShowScreen(MenuScreen.Multiplayer);
            _navSettings.clicked += () => ShowScreen(MenuScreen.Settings);
            _root.Q<Button>("navExit").clicked += () => Confirm("EXIT GAME", "Quit to desktop?", "Exit", QuitGame);

            // New game
            _root.Q<Button>("randomSeedButton").clicked += () => _seed.value = UnityEngine.Random.Range(1, 999999).ToString();
            _diffRelaxed.clicked += () => SetDifficulty(WorldDifficulty.Relaxed);
            _diffSurvivor.clicked += () => SetDifficulty(WorldDifficulty.Survivor);
            _diffHardcore.clicked += () => SetDifficulty(WorldDifficulty.Hardcore);
            _startNewButton.clicked += StartNewGame;
            _root.Q<Button>("newGameBack").clicked += GoBack;

            // Load
            _loadButton.clicked += () => LoadSelected();
            _deleteButton.clicked += DeleteSelected;
            _root.Q<Button>("loadBack").clicked += GoBack;

            // Multiplayer
            _root.Q<Button>("joinButton").clicked += Join;
            _root.Q<Button>("hostNewButton").clicked += () => OpenNewGame(true);
            _root.Q<Button>("hostSavedButton").clicked += () => OpenLoad(true);
            _root.Q<Button>("multiplayerBack").clicked += GoBack;

            // Settings
            _root.Q<Button>("applySettingsButton").clicked += ApplySettings;
            _root.Q<Button>("resetSettingsButton").clicked += () => Confirm("RESET SETTINGS", "Restore all settings to their defaults?", "Reset", () =>
            {
                GameSettings.ResetToDefaults();
                LoadSettingsIntoUI();
                SetStatus("Settings reset to defaults.");
            });
            _root.Q<Button>("settingsBack").clicked += GoBack;

            // Confirm dialog
            _root.Q<Button>("confirmNo").clicked += CloseConfirm;
            _confirmYes.clicked += () => { var a = _confirmAction; CloseConfirm(); a?.Invoke(); };

            // Esc / gamepad back
            _root.RegisterCallback<NavigationCancelEvent>(_ => GoBack());
        }
        #endregion

        #region Navigation
        private void ShowScreen(MenuScreen screen)
        {
            _current = screen;
            _newGameScreen.EnableInClassList("hidden", screen != MenuScreen.NewGame);
            _loadScreen.EnableInClassList("hidden", screen != MenuScreen.Load);
            _multiplayerScreen.EnableInClassList("hidden", screen != MenuScreen.Multiplayer);
            _settingsScreen.EnableInClassList("hidden", screen != MenuScreen.Settings);

            _navNewGame.EnableInClassList("mm-nav-btn--active", screen == MenuScreen.NewGame && !_hostMode);
            _navLoad.EnableInClassList("mm-nav-btn--active", screen == MenuScreen.Load && !_hostMode);
            _navMultiplayer.EnableInClassList("mm-nav-btn--active", screen == MenuScreen.Multiplayer || (_hostMode && screen != MenuScreen.None && screen != MenuScreen.Settings));
            _navSettings.EnableInClassList("mm-nav-btn--active", screen == MenuScreen.Settings);

            if (screen == MenuScreen.Settings) LoadSettingsIntoUI();
        }

        private void GoBack()
        {
            if (!_confirmModal.ClassListContains("hidden")) { CloseConfirm(); return; }
            if (_hostMode && (_current == MenuScreen.NewGame || _current == MenuScreen.Load))
            {
                _hostMode = false;
                ShowScreen(MenuScreen.Multiplayer);
                return;
            }
            ShowScreen(MenuScreen.None);
        }

        private void SetStatus(string text) => _status.text = text ?? string.Empty;

        private void OnDisconnected(string reason)
        {
            _busy = false;
            SetStatus(reason);
        }
        #endregion

        #region Continue / New game
        private void ContinueLatest()
        {
            if (_saveRows.Count == 0) return;
            StartSession(_saveRows[0].World, 0, false, false, _defaultPort);
        }

        private void OpenNewGame(bool host)
        {
            _hostMode = host;
            _newGameTitle.text = host ? "HOST NEW WORLD" : "NEW GAME";
            _startNewButton.text = host ? "Host Game" : "Start Game";
            _newHostPort.EnableInClassList("hidden", !host);
            _newHostPort.value = _defaultPort.ToString();
            _worldName.value = SuggestWorldName();
            _seed.value = UnityEngine.Random.Range(1, 999999).ToString();
            SetDifficulty(_difficulty);
            ShowScreen(MenuScreen.NewGame);
        }

        private static string SuggestWorldName()
        {
            for (int i = 1; i < 1000; i++)
            {
                string n = $"World {i}";
                if (!SaveSystemPaths.WorldExists(n)) return n;
            }
            return $"World {DateTime.Now:yyyyMMdd_HHmmss}";
        }

        private void SetDifficulty(WorldDifficulty d)
        {
            _difficulty = d;
            _diffRelaxed.EnableInClassList("mm-choice--selected", d == WorldDifficulty.Relaxed);
            _diffSurvivor.EnableInClassList("mm-choice--selected", d == WorldDifficulty.Survivor);
            _diffHardcore.EnableInClassList("mm-choice--selected", d == WorldDifficulty.Hardcore);
            _difficultyDesc.text = d.Describe();
        }

        private void StartNewGame()
        {
            string world = SaveSystemPaths.Sanitize(_worldName.value);
            if (string.IsNullOrWhiteSpace(_worldName.value)) { SetStatus("Enter a world name."); return; }
            if (SaveSystemPaths.WorldExists(world)) { SetStatus($"A world named '{world}' already exists. Choose another name or load it."); return; }
            string seedText = string.IsNullOrWhiteSpace(_seed.value) ? UnityEngine.Random.Range(1, 999999).ToString() : _seed.value.Trim();
            int seed = int.TryParse(seedText, out int s) ? s : (int)StableHash.Fnv1a(seedText);
            StartSession(world, seed, true, _hostMode, ParsePort(_newHostPort.value));
        }
        #endregion

        #region Load
        private void OpenLoad(bool host)
        {
            _hostMode = host;
            _loadTitle.text = host ? "HOST SAVED WORLD" : "LOAD GAME";
            _loadButton.text = host ? "Host" : "Load";
            _loadHostPort.EnableInClassList("hidden", !host);
            _loadHostPort.value = _defaultPort.ToString();
            RefreshSaves();
            ShowScreen(MenuScreen.Load);
        }

        private void RefreshSaves()
        {
            _saveRows.Clear();
            _saveList.Clear();
            foreach (var world in SaveSystemPaths.ListWorlds())
            {
                if (!WorldSaveFile.TryReadSummary(world, out var sum)) continue;
                var row = new VisualElement();
                row.AddToClassList("mm-save-row");
                var name = new Label(world) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("mm-save-name");
                var meta = new Label($"Day {sum.day}  •  {sum.difficulty}  •  Seed {sum.seed}  •  {sum.playerCount} survivor(s)  •  Saved {sum.savedAtLocal:g}") { pickingMode = PickingMode.Ignore };
                meta.AddToClassList("mm-save-meta");
                row.Add(name);
                row.Add(meta);
                string w = world;
                row.RegisterCallback<PointerDownEvent>(e =>
                {
                    SelectSave(w);
                    if (e.clickCount == 2) LoadSelected();
                });
                _saveRows.Add(new SaveSummaryRow { World = world, Element = row, SavedAt = sum.savedAtLocal });
            }
            _saveRows.Sort((a, b) => b.SavedAt.CompareTo(a.SavedAt));
            foreach (var r in _saveRows) _saveList.Add(r.Element);

            if (_saveRows.Count == 0)
            {
                var empty = new Label("No saved worlds yet. Start a New Game.");
                empty.AddToClassList("mm-empty");
                _saveList.Add(empty);
            }

            bool hasSaves = _saveRows.Count > 0;
            _navContinue.SetEnabled(hasSaves);
            _navLoad.SetEnabled(hasSaves);
            _continueInfo.text = hasSaves ? $"{_saveRows[0].World}  •  {_saveRows[0].SavedAt:g}" : "No saved games";
            if (_selectedSave == null || !_saveRows.Exists(r => r.World == _selectedSave)) _selectedSave = hasSaves ? _saveRows[0].World : null;
            SelectSave(_selectedSave);
        }

        private void SelectSave(string world)
        {
            _selectedSave = world;
            foreach (var r in _saveRows) r.Element.EnableInClassList("mm-save-row--selected", r.World == world);
            _loadButton.SetEnabled(world != null);
            _deleteButton.SetEnabled(world != null);
        }

        private void LoadSelected()
        {
            if (string.IsNullOrEmpty(_selectedSave)) return;
            StartSession(_selectedSave, 0, false, _hostMode, ParsePort(_loadHostPort.value));
        }

        private void DeleteSelected()
        {
            if (string.IsNullOrEmpty(_selectedSave)) return;
            string w = _selectedSave;
            Confirm("DELETE WORLD", $"Permanently delete '{w}' and all of its survivors? This cannot be undone.", "Delete", () =>
            {
                if (SaveSystemPaths.DeleteWorld(w)) SetStatus($"Deleted '{w}'.");
                _selectedSave = null;
                RefreshSaves();
                if (_saveRows.Count == 0) GoBack();
            });
        }
        #endregion

        #region Sessions
        private ushort ParsePort(string text) => ushort.TryParse(text, out ushort p) && p > 0 ? p : _defaultPort;

        private void SaveName()
        {
            string n = string.IsNullOrWhiteSpace(_playerName.value) ? PlayerIdentityRegistry.LocalPlayerName : _playerName.value.Trim();
            if (string.IsNullOrWhiteSpace(n)) n = "Survivor";
            PlayerIdentityRegistry.LocalPlayerName = n.Length > 24 ? n.Substring(0, 24) : n;
        }

        private void StartSession(string world, int seed, bool isNew, bool host, ushort port)
        {
            var b = NetworkBootstrap.Instance;
            if (b == null || _busy) return;
            _busy = true;
            SetStatus(host ? $"Hosting '{world}' on port {port}..." : $"Loading '{world}'...");
            if (host) b.StartHost(world, seed, isNew, port, _difficulty);
            else b.StartSinglePlayer(world, seed, isNew, _difficulty);
        }

        private void Join()
        {
            var b = NetworkBootstrap.Instance;
            if (b == null || _busy) return;
            if (string.IsNullOrWhiteSpace(_address.value)) { SetStatus("Enter the host address."); return; }
            ushort port = ParsePort(_port.value);
            _busy = true;
            SetStatus($"Connecting to {_address.value.Trim()}:{port}...");
            b.StartClient(_address.value.Trim(), port);
        }

        private void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        #endregion

        #region Settings
        private void InitSettingsChoices()
        {
            _quality.choices = new List<string>(QualitySettings.names);
            _displayMode.choices = DisplayModeNames;

            _resolutionValues = new List<string> { string.Empty };
            var labels = new List<string> { "Native" };
            var seen = new HashSet<string>();
            var resolutions = Screen.resolutions;
            for (int i = resolutions.Length - 1; i >= 0; i--)
            {
                string key = $"{resolutions[i].width}x{resolutions[i].height}";
                if (!seen.Add(key)) continue;
                _resolutionValues.Add(key);
                labels.Add($"{resolutions[i].width} × {resolutions[i].height}");
            }
            _resolution.choices = labels;
            _sensitivity.lowValue = 0.1f; _sensitivity.highValue = 3f;
            _fov.lowValue = 55; _fov.highValue = 100;
            _volume.lowValue = 0f; _volume.highValue = 1f;
        }

        private void LoadSettingsIntoUI()
        {
            _playerName.value = PlayerIdentityRegistry.LocalPlayerName;
            _sensitivity.value = GameSettings.MouseSensitivity;
            _invertY.value = GameSettings.InvertY;
            _fov.value = Mathf.RoundToInt(GameSettings.FieldOfView);
            _quality.index = GameSettings.QualityLevel;
            _displayMode.index = Mathf.Max(0, Array.IndexOf(DisplayModes, GameSettings.DisplayMode));
            _resolution.index = Mathf.Max(0, _resolutionValues.IndexOf(GameSettings.Resolution));
            _vsync.value = GameSettings.VSync;
            _volume.value = GameSettings.MasterVolume;
        }

        private void ApplySettings()
        {
            SaveName();
            GameSettings.MouseSensitivity = _sensitivity.value;
            GameSettings.InvertY = _invertY.value;
            GameSettings.FieldOfView = _fov.value;
            GameSettings.QualityLevel = Mathf.Max(0, _quality.index);
            GameSettings.DisplayMode = DisplayModes[Mathf.Clamp(_displayMode.index, 0, DisplayModes.Length - 1)];
            GameSettings.Resolution = _resolution.index > 0 && _resolution.index < _resolutionValues.Count ? _resolutionValues[_resolution.index] : string.Empty;
            GameSettings.VSync = _vsync.value;
            GameSettings.MasterVolume = _volume.value;
            GameSettings.Apply();
            SetStatus("Settings applied.");
        }
        #endregion

        #region Confirm dialog
        private void Confirm(string title, string text, string confirmLabel, Action onConfirm)
        {
            _confirmTitle.text = title;
            _confirmText.text = text;
            _confirmYes.text = confirmLabel;
            _confirmAction = onConfirm;
            _confirmModal.RemoveFromClassList("hidden");
            _confirmYes.Focus();
        }

        private void CloseConfirm()
        {
            _confirmAction = null;
            _confirmModal.AddToClassList("hidden");
        }
        #endregion
    }
}
