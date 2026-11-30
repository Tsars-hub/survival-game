# Dead Alive – Full Roadmap + Milestone 1 (Vertical Slice) + Milestone 2 (World Gen II) Plan

> Scope note: the design document describes a multi-year production. This plan delivers (A) a milestone roadmap covering all 15 design pillars, (B) a **detailed, step-by-step plan for Milestone 1** – a networked, playable vertical slice that every later system plugs into (✅ complete), and (C) a **detailed plan for Milestone 2 – World Gen II** (see the section "MILESTONE 2" at the end of this document). Later milestones get their own detailed plans when we reach them.

---

## ▶ M1 Implementation Status (resume point)

**Done and compiling (Steps 0–12 + EditMode tests):**
- Packages: NGO 2.14, Transport, Multiplayer Play Mode, Cinemachine, ProBuilder, Burst/Mathematics/Collections.
- Assemblies under `Assets/_DeadAlive/Scripts`: Core, World, Gameplay, Networking, UI, Editor; plus `Tests/EditMode`.
- Input actions extended (AimBlock, Inventory, ToggleView, Flashlight, Drop, Pause, Hotbar1-5); C# wrapper generated into the Gameplay assembly.
- World: Burst height/splat jobs, 16×16 streamed tiles, biomes, coast boundary, lakes, test town with flatten zone and road, runtime NavMesh, water, day/night with temperature.
- Gameplay: player motor (FP/TP), survival stats with 8 effects, grid inventory with equipment/hotbar/world items, doors, loot containers and tables, beds, corpses, zombies with director, melee, flashlight.
- Networking/persistence: NetworkBootstrap (SP/Host/Client/Dedicated), PlayerSpawnManager, SaveManager (world.json + player files).
- UI Toolkit: main menu, HUD, drag-and-drop inventory, pause, death, sleep.
- Generated assets via `Dead Alive/Setup/*` menus: world assets, 26 items, 8 loot tables, survival config, 2 zombie types, prefabs (Player, Zombie, WorldItem, PlayerCorpse, 4 greybox buildings), NetworkPrefabs list, and the Bootstrap/MainMenu/World scenes added to the build list.
- **EditMode tests: 13/13 pass** (grid inventory, world-gen determinism, coast, flatten zones, item DB, loot determinism and distribution).

**Blocking issue found by the Play Mode end-to-end test:**
Bootstrap → MainMenu → `StartSinglePlayer` works and the World scene loads. However, the in-scene `World` NetworkObject (WorldState, TimeOfDayManager, WorldObjectStates) never spawns: `SpawnedObjects=0`, the generator is never initialized, and no player spawns. Its serialized data is correct (`GlobalObjectIdHash` is non-zero and `m_InScenePlaced: 1`), and no errors are logged. The project runs with *Enter Play Mode Options: Disable Domain + Scene Reload*. The test also drove NGO from `EditorApplication.update` instead of the player loop. Either could interfere with NGO's scene-load completion callback.

**Resolved:** World network systems now spawn from `WorldNetworkSystems.prefab` through `WorldSystemsSpawner`, so they no longer depend on an in-scene NetworkObject. The Play Mode end-to-end test passes 16/16 with 0 warnings and 0 errors. The test also exposed three bugs, all now fixed:
- SurvivalStats kept its NetworkVariables in an array, which NGO doesn't discover, so stats wouldn't replicate to clients. They are now declared as individual fields.
- Zombie wrote a NetworkVariable before spawning. It now does so in `OnNetworkSpawn`.
- The save format was recursive and hit JsonUtility's depth limit. It is now flat with parent indices, covered by a new round-trip test.
- EditMode tests: 14/14 pass.

## ▶ Remaining Steps (R1–R4 completed; R5 = manual checks for the user)

R1. **Diagnose (one run):** Rewrite `Assets/Editor/PlayModeTestRunner.cs` so it sets `NetworkManager.LogLevel = Developer`, subscribes to `SceneManager.OnSceneEvent` and logs every event. Start the session from a temporary runtime `MonoBehaviour` (player loop) instead of `EditorApplication.update`.

R2. **Robust fix (do regardless of the diagnosis):** Stop relying on in-scene NetworkObjects for world systems.
- Create the prefab `Prefabs/Systems/WorldNetworkSystems.prefab` (NetworkObject + WorldState + TimeOfDayManager + WorldObjectStates). Add it to the NetworkPrefabs list.
- Add a `WorldSystemsSpawner` MonoBehaviour to the World scene. On the server, it instantiates and spawns the prefab once the scene is active. It passes scene references (WorldGenerator, Sun, Moon) through a `Services` lookup, so serialized scene references aren't needed.
- WorldState/TimeOfDayManager get `_generator`/`_sun`/`_moon` from `Services`/tags when unassigned.
- `SaveManager` and `PlayerSpawnManager` already wait for `WorldState.Instance.IsSpawned`, so no change is needed there.
- Update `SceneSetup`/`PrefabSetup` so regeneration produces this layout, then regenerate the World scene.

R3. **Re-run the Play Mode end-to-end test:** spawn on terrain, tiles streamed, starter kit synced, town and NavMesh, door state, loot generation, zombies spawn/perceive/die, hunger drain, clock, save files, and a third-person screenshot. Fix whatever it reveals. Stop after 4 consecutive failures and report.

R4. **Cleanup:** delete `Assets/Editor/PlayModeTestRunner.cs`, the screenshot PNG, `Art/Debug/WorldPreview.png` and any `PMTest_*` save folders. Remove the unused `_buildingLayer` field in `SettlementStamper`.

R5. **Manual checks for the user:** Multiplayer Play Mode with 2 players (door/container sync, late join) and a Dedicated Server build run with `-server -seed 1234 -port 7777`.

---

# Project Overview
- **Game Title:** Dead Alive
- **High-Level Concept:** A first-person (optional third-person) open-world zombie survival game in a procedurally generated 8×8 km world. Scavenge, craft, build, farm, power a base and haul supplies with carts, trailers and vehicles, solo or co-op on persistent dedicated servers.
- **Players:** Single player (runs as a local host) + online co-op / optional PvP via player-hosted or dedicated servers (Netcode for GameObjects, server-authoritative).
- **Inspiration / Reference Games:** DayZ, Project Zomboid, 7 Days to Die, SCUM, The Long Drive / My Summer Car (mechanical depth), Valheim (building/persistence), Arma (scale/realism).
- **Tone / Art Direction:** Grounded, semi-realistic, bleak but beautiful. Realistic lighting, fog and weather; abandoned and decaying world. **Greybox placeholders first** (primitives/ProBuilder/capsules) behind prefab + ScriptableObject definitions so real art can be swapped in later.
- **Target Platform:** PC (Windows 64-bit, StandaloneWindows64) + Dedicated Server build target (Windows/Linux).
- **Screen Orientation / Resolution:** Landscape, 1920×1080 reference, scalable to 2560×1440 / 4K and ultrawide.
- **Render Pipeline:** URP (existing `PC_RPAsset` / `PC_Renderer`), Unity 6000.6.0f1.

### Current project state (investigated)
- Fresh URP template: `SampleScene` (Main Camera, Directional Light, Global Volume), `TutorialInfo`, `Settings/*`.
- New Input System 1.20.0 active; `Assets/InputSystem_Actions.inputactions` has a `Player` map (Move, Look, Attack, Interact, Crouch, Jump, Previous, Next, Sprint) and a `UI` map.
- Installed packages relevant to us: AI Navigation 2.0.14, Input System, URP 17.6, Test Framework, uGUI, terrain + vehicles + physics modules.
- **Not installed yet:** Netcode for GameObjects (current is 3.x for Unity 6.6), Unity Transport, Multiplayer Play Mode, Cinemachine, ProBuilder, Burst/Mathematics/Collections (Collections comes with NGO).
- Fixed timestep 0.02 s (will be set to 0.0166 s / 60 Hz for vehicles later; 50 Hz is OK for M1).

---

# Game Mechanics

## Core Gameplay Loop
**Moment-to-moment (seconds):** move → scan with sight and sound → interact (loot, open, fight, consume) → manage stats.
**Session loop (minutes to hours):** pick a goal (food, water, medicine, parts) → travel (on foot, later by cart or vehicle) → scavenge a POI where risk scales with reward → get back to safety → store, craft, consume.
**Long-term loop (days to weeks, persistent):** set up a base, a vehicle or a nomad kit → automate survival (farms, rain catchers, power) → take on bigger towns, cities and military sites for rare loot → the world pushes back (hordes, events, seasons).

**Why it's engaging (MDA / SDT):**
- *Aesthetics targeted:* Challenge, Discovery, Expression (playstyle choice), Fellowship (co-op).
- *SDT:* **Autonomy** comes from free playstyle choice (settler, nomad or vehicle-dweller). **Competence** comes from mastering stats, combat and mechanics. **Relatedness** comes from co-op role splitting (farmer, mechanic, scout).
- *Bartle:* Explorers (procedural world, POIs, events), Achievers (base, vehicle and power progression), Socializers (shared bases), Killers (optional PvP).
- *Anti-tedium rule:* every survival need gets a "solved state" through investment (fridge + power fixes spoilage, rain catcher + filter fixes water). Needs push you to explore without becoming chores.

## Controls and Input Methods
Extend the existing `InputSystem_Actions.inputactions` (keep its current actions, add the new ones). Event-driven via `PlayerInput`/generated C# wrapper. Gamepad bindings are kept as a secondary option.

| Action | KB/M | Gamepad | Notes |
|---|---|---|---|
| Move / Look | WASD / Mouse | LS / RS | existing |
| Sprint / Crouch / Jump | Shift / C / Space | LS-click / B / A | existing; sprint drains stamina |
| Attack / Aim-Block | LMB / RMB | RT / LT | Attack existing, **AimBlock new** |
| Interact (tap) / Interact (hold) | E | X | existing; hold interaction for search/lockpick |
| Inventory | Tab | Select | **new** |
| ToggleView (1st/3rd) | V | RS-click | **new** |
| Flashlight | F | D-pad up | **new** |
| Hotbar 1-5 | 1-5 | D-pad L/R (Previous/Next existing) | **new Hotbar1..5** |
| Drop held item | G | – | **new** |
| Pause | Esc | Start | `UI/Cancel` |

Controls principles: contextual single-key interaction with a clear prompt, hold-to-confirm for slow or risky actions (searching, eating), and no modal menus that pause time in multiplayer.

---

# UI
UI Toolkit (UXML/USS) for all screens. It suits data-heavy grid inventories and keeps styling consistent. World-space prompts use a small screen-space overlay.

**HUD (in-game)**
```
┌────────────────────────────────────────────────────────────────────┐
│ [Day 3 • 14:20 • ☀ 18°C]                         [Noise ▮▮▯▯▯]      │
│                                                                    │
│                                                                    │
│                              +                                     │
│                      [E] Search Kitchen Cabinet                    │
│                      ▓▓▓▓▓▓▓░░░ (hold progress)                     │
│                                                                    │
│ ♥▮▮▮▮▮▮▯  ⚡▮▮▮▮▯▯                                                  │
│ 🍖▮▮▮▮▯  💧▮▮▯▯▯  🌡 Cold  😴 Tired  🩸 Bleeding   [1][2][3][4][5]     │
└────────────────────────────────────────────────────────────────────┘
```
- Stats appear in the bottom-left, compact. Status-effect icons only show when active, to keep the screen clean and immersive.
- The hotbar sits bottom-right. The interaction prompt and hold-progress bar sit at screen center, below the crosshair.

**Inventory screen (Tab, game keeps running)**
```
┌──────────────┬──────────────────────────┬──────────────────────────┐
│ EQUIPMENT    │ MY STORAGE               │ NEARBY / CONTAINER       │
│ [Head]       │ Pockets  ▢▢▢▢            │ Kitchen Cabinet (4x3)    │
│ [Torso][Vest]│ Jacket   ▢▢▢▢▢▢          │ ▢▢▢▢                     │
│ [Back][Belt] │ Backpack ▢▢▢▢▢▢▢▢        │ ▢▢▢▢                     │
│ [Legs][Feet] │          ▢▢▢▢▢▢▢▢        │ Ground (items in 2 m)    │
│ [Hands]      │                          │ ▢▢▢▢▢▢                   │
├──────────────┴──────────────────────────┴──────────────────────────┤
│ Weight 18.4 / 25.0 kg ▮▮▮▮▮▮▮▯▯  [Overweight at 25] | Item tooltip  │
└────────────────────────────────────────────────────────────────────┘
```
- Grid (Tetris-style) containers. Drag and drop, R rotates, double-click quick-moves, right-click opens a context menu (Use, Drop, Split).

**Menus:** Main Menu (Single Player → New/Continue world with a seed field and settings; Host; Join with IP; Settings; Quit). Pause (Resume, Settings, Save & Quit). Death screen (cause of death, days survived, Respawn).

---

# Key Asset & Context

## Architecture principles (apply to every milestone)
1. **Server-authoritative, one code path.** Single player = NGO Host. All game state changes run on the server, and clients send requests via `[Rpc(SendTo.Server)]`. M1 movement is owner-authoritative (NetworkTransform in Owner authority mode) with server sanity checks. Proper prediction for vehicles is handled in M6.
2. **Data-driven.** Items, loot tables, zombies, stats, biomes and buildings are ScriptableObjects with stable string IDs, which saves and the network depend on.
3. **Two simulation tiers.** *Abstract tier* means pure C# data the server simulates for the whole map (hordes, events, loot state, crop growth). *Active tier* means spawned NetworkObjects only within ~300 m of some player. Spawn and despawn convert between the tiers.
4. **Determinism.** World generation is a pure function of `(seed, WorldGenSettings)`. Clients regenerate terrain locally, so only the seed and the deltas are sent over the network.
5. **Precision.** The 8×8 km world is centered at the origin (±4 km), so float error stays under ~0.5 mm and no floating origin is needed.
6. **Assemblies.** asmdefs keep compile times low and dependencies clean.

## Folder & assembly layout
```
Assets/_DeadAlive/
  Scripts/
    Core/          DeadAlive.Core.asmdef        (services, settings, IDs, events, save interfaces)
    Networking/    DeadAlive.Networking.asmdef  (bootstrap, connection, spawn)
    Gameplay/      DeadAlive.Gameplay.asmdef    (Player, Survival, Inventory, Items, Interaction, Combat, AI, Loot)
    World/         DeadAlive.World.asmdef       (WorldGen, Streaming, TimeOfDay, POI)
    UI/            DeadAlive.UI.asmdef
    Editor/        DeadAlive.Editor.asmdef      (world preview window, item DB validator)
  Tests/EditMode/  DeadAlive.Tests.EditMode.asmdef
  Tests/PlayMode/  DeadAlive.Tests.PlayMode.asmdef
  Data/            Items/, LootTables/, Zombies/, Stats/, Biomes/, Buildings/, Settings/
  Prefabs/         Player/, Zombies/, Items/, Buildings/, Interactables/, Systems/
  UI/              UXML/, USS/, Icons/
  Art/Placeholders/ Materials (URP Lit greys/colors), ProBuilder meshes
  Scenes/          Bootstrap.unity, MainMenu.unity, World.unity
```

## Packages to add (Step 0)
- `com.unity.netcode.gameobjects` (3.x, matches Unity 6.6; see the NGO docs at https://docs.unity3d.com/Packages/com.unity.netcode.gameobjects@latest/) + `com.unity.transport` (pulled in)
- `com.unity.multiplayer.playmode` (test several clients in the editor)
- `com.unity.cinemachine` (3.x) for the third-person camera
- `com.unity.probuilder` for greybox buildings
- `com.unity.burst`, `com.unity.mathematics`, `com.unity.collections` for job-based terrain generation
- Already present: `com.unity.ai.navigation` (runtime NavMeshSurface baking), Input System, URP, Test Framework.

## Key scripts & signatures (M1)

**Core**
```csharp
public sealed class ServerSettings : ScriptableObject   // + JSON override: serverconfig.json
{ public int worldSeed; public int worldSizeMeters = 8192; public float dayLengthMinutes = 60;
  public float zombieDensityMultiplier = 1, lootMultiplier = 1, survivalDrainMultiplier = 1;
  public float corpseDespawnSeconds = 600; public bool lootRespawn; public float lootRespawnHours;
  public bool pvp; public int maxPlayers = 8; /* later: weather, farming, fuel, events, building */ }
public static class Services { public static T Get<T>(); public static void Register<T>(T s); }
public interface ISaveable { string SaveId { get; } object CaptureState(); void RestoreState(object s); }
public readonly struct NoiseEvent { public readonly Vector3 Position; public readonly float Radius; public readonly NoiseType Type; }
public static class NoiseSystem { public static void Emit(NoiseEvent e); public static event Action<NoiseEvent> OnNoise; } // server only
```

**Networking**
- `NetworkBootstrap : MonoBehaviour`: `StartSinglePlayer(worldId)`, `StartHost(port)`, `StartClient(ip, port)`, `StartDedicated()` (auto when the `-server` CLI arg is set or on the dedicated-server build target). Handles connection approval (version check, max players), spawns player prefabs at a saved or random safe position.
- `NetworkManager` prefab with a Unity Transport, the player prefab, and a network prefab list SO.

**Player**
- `PlayerMotor : NetworkBehaviour` (CharacterController): walk 1.6, jog 3.5, sprint 5.5 m/s, crouch 1.2. Speed is multiplied by `SurvivalModifiers.MoveSpeedMul` (weight, fatigue, injuries). Footsteps emit `NoiseEvent` (radius scales with speed and crouch).
- `PlayerCameraRig`: FP camera on the head bone, TP via Cinemachine `ThirdPersonFollow`, toggled with `ToggleView`. Owner only.
- `PlayerInputHandler`: wraps the generated `InputSystem_Actions` class and raises C# events. Swaps to the UI map while the inventory is open (Look disabled, Move kept).
- `PlayerFlashlight : NetworkBehaviour`: on/off state is a NetworkVariable, drains battery item charge.

**Survival** (server-authoritative; values sent via `NetworkVariable<float>` at reduced send rate)
```csharp
public enum StatType { Health, Stamina, Hunger, Thirst, BodyTemp, Fatigue, BloodVolume }
[CreateAssetMenu] public class StatDefinition : ScriptableObject { public StatType type; public float min, max, start, baseRatePerGameHour; }
public class SurvivalStats : NetworkBehaviour { public float Get(StatType t); public void ServerModify(StatType t, float delta); }
public abstract class StatusEffect : ScriptableObject { public abstract void Tick(SurvivalContext ctx, float dt); } // Bleeding, Starving, Dehydrated, Exhausted, Hypothermia, Hyperthermia, Overweight
public struct SurvivalModifiers { public float MoveSpeedMul, StaminaRegenMul, MaxStaminaMul; }
```
- Hunger and thirst drain over game time (scaled by activity and temperature). Fatigue builds with activity and recovers with sleep (M1: sleep on a bed or sleeping bag fast-forwards personal recovery; in multiplayer, time is not skipped). Body temperature moves toward an environment temperature based on time of day, biome and altitude (clothing insulation in M3). Bleeding drains BloodVolume until bandaged; low blood causes blurred vision, then death.
- Weight is derived from inventory. `capacity = baseCarryKg (25) + backpack/vest bonuses`. Over capacity gives the Overweight effect: speed and stamina scale down, and above 150% you can't sprint.

**Items & Inventory**
```csharp
[CreateAssetMenu] public class ItemDefinition : ScriptableObject {
  public string id; public string displayName; public Sprite icon; public GameObject worldPrefab;
  public float weightKg; public Vector2Int size; public int maxStack; public ItemCategory category;
  public float maxCondition = 100; public ItemTag[] tags; public ItemAction[] actions; // Consume, Equip, Bandage...
  public ContainerSpec providesContainer; public EquipSlot equipSlot; public float carryBonusKg; }
[Serializable] public struct ItemInstance : INetworkSerializable { public FixedString64Bytes defId; public int count; public float condition; public uint instanceId; /* + ammo/charge/liquid */ }
public class GridContainer { public int W,H; public bool TryPlace(ItemInstance i, Vector2Int pos, bool rotated); public bool TryAutoPlace(ItemInstance i); public bool Remove(uint instanceId); public float TotalWeight; }
public class InventoryNetwork : NetworkBehaviour // server holds GridContainers; RPC requests: MoveItem, SplitStack, UseItem, DropItem, EquipItem; deltas sent to owner + viewers
public class ItemDatabase : ScriptableObject { public ItemDefinition Get(string id); } // validated by editor tool for duplicate IDs
```
- `WorldItem : NetworkBehaviour` is an item physically lying in the world (Rigidbody, pickup interaction, despawn rules).
- M1 item set (~25): canned beans/soup/peaches, crackers, chocolate bar, water bottle (clean), water bottle (dirty), soda, bandage, rag, painkillers, kitchen knife, crowbar, fire axe, baseball bat, flashlight, battery, small backpack, hiking backpack, jacket, cargo pants, sleeping bag, can opener, lighter, nails, wood plank.

**Interaction**
```csharp
public interface IInteractable { string GetPrompt(PlayerContext p); float HoldDuration { get; } bool CanInteract(PlayerContext p); void ServerInteract(PlayerContext p); }
```
- `PlayerInteractor`: camera raycast (2.5 m) shows the prompt, then the client sends an RPC and the server re-validates distance and line of sight.
- `NetworkDoor` (open/closed/locked state, physical hinge rotation, emits noise; lock key IDs prepared for M3). `LootContainer` (container type → loot table, timed search, contents generated on first search). `Bed`/`SleepingBag`.

**Loot**
```csharp
[CreateAssetMenu] public class LootTable : ScriptableObject { public LootEntry[] entries; public Vector2Int rolls; }
[Serializable] public struct LootEntry { public ItemDefinition item; public LootTable subTable; public float weight; public Rarity rarity; public Vector2Int count; public Vector2 conditionRange; }
public enum Rarity { Common, Uncommon, Rare, VeryRare, Legendary }
```
- Building type → container types → loot tables (e.g. `House_Kitchen`, `House_Bedroom`, `Store_Shelf`, `Garage_Toolbox`). Rolls use a server RNG seeded by `(worldSeed, containerId)`, so results are reproducible and save state is small. Settlement tier multiplies the rare weights.

**World generation (M1 subset)**
- `WorldGenSettings` SO: noise octaves, continent scale, mountain mask (ridged noise), hill noise, domain warp, sea level, biome thresholds.
- `HeightmapJob : IJobParallelFor` (Burst): fBM + ridged + domain-warped noise → normalized height. Biome map from temperature (latitude + altitude) and moisture noise → Plains, Forest, Hills, Mountains, Wetland/Swamp, Coast/Beach, Lake.
- `TerrainTileGenerator`: 8192 m / 512 m = **16×16 Unity Terrain tiles** (heightmap 513, splat 512). Neighbors are linked with `SetNeighbors`; terrain layers (grass, dirt, rock, sand, mud) are assigned by slope, height and biome; trees and detail grass come from biome rules.
- `WorldStreamer`: loads or unloads tiles within radius R (clients: around the local player; server: the union around all players). Async generation via jobs plus a time-sliced main-thread apply.
- `WaterPlane`s at sea level and in lake basins (rivers come in M2).
- `SettlementStamper` (M1: **one test town** chosen on flat land near spawn): flattens the terrain under a grid, places 6-10 greybox buildings (house variants, a convenience store, a garage) with enterable interiors, doors, and LootContainer markers.
- `RuntimeNavMeshBaker`: a NavMeshSurface per active tile around towns, rebuilt async with `UpdateNavMesh` on load (server only).

**Zombies (server-only AI)**
- `ZombieDefinition` SO: health, walk/run speed, sight range/FOV, hearing multiplier, damage, attack rate, behavior flags (Shambler, Runner).
- `ZombieBrain : NetworkBehaviour`: FSM with Idle → Wander → Investigate(noise position) → Chase → Attack → LostTarget → Search. `ZombiePerception`: sight cone + raycast (the player's crouch and darkness reduce detection), hearing via `NoiseSystem` (falloff with distance, doors and walls dampen it), proximity sense within 2 m.
- `ZombieSpawner` (abstract to active): each settlement has a population budget = building count × density × `zombieDensityMultiplier`. Zombies spawn out of sight when a player comes within 250 m and despawn back to the budget beyond 350 m (the killed count is remembered).
- Death leaves a ragdoll corpse (lootable later) that despawns after `corpseDespawnSeconds`.
- `MeleeWeapon` + `Damageable`: server-side sphere-cast hit, stamina cost per swing, durability loss, noise.

**Time**
- `TimeOfDayManager : NetworkBehaviour`: `NetworkVariable<double> worldTimeHours`. Drives sun and moon rotation, light color and intensity, ambient light, fog density, and the URP volume (exposure, color adjustments). Day length comes from ServerSettings. Exposes `CurrentAmbientTemperature(position)`.

**Persistence**
- `SaveManager` (server): JSON files in `persistentDataPath/Worlds/{worldName}/`: `world.json` (seed, settings, time), `players/{playerId}.json` (position, stats, inventory, equipment), `containers.json` (searched flags + contents), `worlditems.json`, `zombies.json` (per-settlement killed counts). Autosaves every 5 min plus on quit. Player ID = local GUID for now; Unity Authentication in M10.

**UI**
- `HUDController` (UIDocument), `InventoryScreen` (grid drag/drop), `InteractionPromptView`, `MainMenuController`, `PauseMenu`, `DeathScreen`. Each binds to the local player's NetworkBehaviours through events, never by polling the server.

---

# Implementation Steps

## Part A – Full Roadmap (each milestone gets its own detailed plan)

> Detailed plans for **M3–M12** (phased a/b, cross-cutting tracks, decisions: driver-authoritative vehicles, skills + books, treatable infection, AI-generated + custom art) are in `Assets/Plans/dead-alive-m3-m12.md`.

| # | Milestone | Main content | Depends on |
|---|---|---|---|
| **M1** | **Foundation & Vertical Slice** | Networking (host/client/dedicated), FP/TP controller, all 8 base survival stats, grid inventory + weight, items, interaction, doors, looting, melee, basic zombies (shambler/runner, sight/sound), procedural terrain + biomes + streaming, one test town, day/night, save/load, HUD/inventory/menus | – |
| M2 | World Gen II | Hydrology (flow accumulation → rivers/streams, lakes), road network (A* over a slope-cost graph: highways between cities, dirt roads to farms/cabins), settlement placement by terrain (rural/town/city/industrial/farm/remote), lot subdivision + modular building generator, bridges/tunnels/intersections, roadside wrecks/roadblocks, POI library | M1 |
| M3 | Survival Depth & Medical | Injuries (fractures, deep wounds, infection), treatments (splint, antiseptic, stitches), food nutrition and spoilage, cooking (campfire/stove), water sources + contamination + purification, containers (canteen, jerry can), clothing insulation/wetness, sleep quality, keys/lockpicks/forced entry | M1 |
| M4 | Weather, Seasons & Wildlife | Weather state machine (rain, storm, fog, snow by climate), seasons (vegetation, temperatures), weather effects on visibility/temperature/traction; wildlife (deer, rabbit, fox, wolf, bear, boar) with habitat-based spawns, behaviors, hunting, butchering, fishing | M1, M2 (biomes) |
| M5 | Firearms & Combat | Weapon framework (pistols to sniper rifles), recoil/sway/ADS, reload animations, ammo types/scarcity, durability + cleaning kits, attachments (scope, suppressor, light, ext. mag), gunshot noise to horde response, zombie breaching of doors/windows | M1 |
| M6 | Crafting & Base Building | Recipes + workbenches, snap-based building (foundation/wall/floor/roof/door/window/fence/gate), material tiers (wood/metal/brick/concrete), structural health + repair/reinforce, barricading existing buildings, storage organization, building permissions | M1, M3 |
| M7 | Vehicles | Server-authoritative WheelCollider vehicles with client prediction/interpolation, vehicle data SOs (sedan to military truck, motorcycles), component damage model (engine, transmission, radiator, alternator, battery, tires), fuel, keys/hotwiring, interior storage, repair/replace, customization (roof racks, bumpers, lights, suspension) | M1, M2 (roads), M6 (workshop) |
| M8 | Transport Equipment | Physics carts (push/pull via joints, capacity by type), trailers (hitch joints, physical cargo with mass and CoM effects), winches (Verlet/segment rope with joints, load limits, snapping, anchors on trees/vehicles) | M7 |
| M9 | Power & Farming | Electrical graph (sources, storage, consumers, wires, breakers, overload), generators (fuel + maintenance), solar/wind tied to weather, fridges and freezers slowing spoilage; farming (tilling, 10 crops, water/temperature/season needs), greenhouses, irrigation, reclaiming farms | M4, M6 |
| M10 | Dynamic World & Hordes | Abstract world simulation: horde migration between settlements, noise-attracted hordes, wildfires, flooding, military convoys, heli crashes, supply drops, survivor camps, radio broadcasts, admin-configurable frequency | M2, M4, M5 |
| M11 | Multiplayer & Server Ops | Dedicated server builds (Linux/Windows), full `serverconfig.json`, groups/clans, shared storage permissions, PvP toggles/zones, admin commands, server-side anti-cheat validation, Unity Authentication player IDs, interest management/relevancy for large maps | M1 onward (continuous) |
| M12 | Immersion, Art & Performance | Replace placeholders with semi-realistic art, surface-based footsteps, interior darkness and lighting, decay/deterioration, ambient audio, zombie mass rendering (GPU instancing/AI LOD, possibly Entities), HLOD/impostors for 8 km sightlines, profiling pass | All |

## Part B – Milestone 1 Detailed Steps

**Step 0 – Project setup**
1. Add packages: NGO 3.x, Multiplayer Play Mode, Cinemachine 3.x, ProBuilder, Burst, Mathematics (verify compatibility with 6000.6 in Package Manager).
2. Create the `Assets/_DeadAlive/...` folder tree and the asmdefs listed above, with references Core ← Networking/World/Gameplay ← UI, plus Editor and Tests.
3. Create scenes `Bootstrap`, `MainMenu`, `World` and add them to Build Profiles (Bootstrap first). Keep `SampleScene` untouched.
4. Extend `InputSystem_Actions.inputactions` with AimBlock, Inventory, ToggleView, Flashlight, Hotbar1-5, Drop (keep existing actions) and enable "Generate C# Class".
5. Tag/layer setup: layers `Player`, `Zombie`, `Interactable`, `WorldItem`, `Terrain`, `Building`, `Ragdoll`; physics matrix (Ragdoll ignores Player/WorldItem).

**Step 1 – Core framework** (Dependency: 0)
- `Services`, `ServerSettings` SO + `ServerSettingsLoader` (JSON override, CLI args `-seed`, `-port`, `-server`), `GameIds` (string ID utilities), `NoiseSystem`, `ISaveable`, `GameEvents` (C# event hub), `DeterministicRandom` (xorshift seeded by hash).

**Step 2 – Networking bootstrap** (Dependency: 1)
- `NetworkManager` prefab in `Bootstrap` (DontDestroyOnLoad), Unity Transport, `NetworkPrefabsList` SO.
- `NetworkBootstrap` with SinglePlayer/Host/Client/Dedicated modes. NGO scene management loads `World` after start. Connection approval with version + capacity checks.
- `PlayerSpawnService` (server): uses the saved position or a random safe spawn on land, away from towns.
- Verify: Multiplayer Play Mode with 2 virtual players, both see each other's capsule.

**Step 3 – Player controller & camera** (Dependency: 2)
- `Player.prefab`: NetworkObject, NetworkTransform (Owner authority), CharacterController, placeholder capsule body + head pivot, `PlayerInputHandler`, `PlayerMotor`, `PlayerCameraRig` (FP camera + Cinemachine TP camera, owner-only enable), `PlayerFlashlight` (Spot Light).
- Sprint/crouch/jump with stamina hooks (stubbed until Step 4). Footstep noise emission is relayed by the server for remote players.
- Verify: FP/TP toggle, movement replicated, gamepad works.

**Step 4 – Survival stats** (Dependency: 3)
- `StatDefinition` assets for all 7 StatTypes (+ weight derived in Step 5). `SurvivalStats` (server tick at 2 Hz, NetworkVariables with owner read). `StatusEffect` assets: Bleeding, Starving, Dehydrated, Exhausted, Hypothermia, Hyperthermia, Overweight.
- `SurvivalModifiers` are applied in `PlayerMotor`. Death handling: ragdoll, inventory drops into a lootable `PlayerCorpse` container, respawn flow.
- Rates are tuned so an idle player gets hungry in ~1.5 in-game days and thirsty in ~1 day (configurable via `survivalDrainMultiplier`).

**Step 5 – Items, inventory, equipment, weight** (Dependency: 4)
- `ItemDefinition`, `ItemDatabase`, `ItemInstance`, `GridContainer` (pure C#, unit-testable), `EquipmentSlots`, `InventoryNetwork` (server-authoritative, request RPCs, delta sync to owner and to anyone viewing a shared container).
- Create the ~25 M1 item assets and placeholder world prefabs (colored primitives with Rigidbody + `WorldItem`).
- Item actions: Consume (food/water stat effects; dirty water adds a sickness-chance hook for M3), Bandage (stops bleeding), Equip (backpack/clothes add containers + carry bonus), Drop (spawns a `WorldItem`).
- `CarryWeightCalculator` feeds the Overweight effect.
- Editor tool `ItemDatabaseValidator` (duplicate IDs, missing prefabs/icons).

**Step 6 – Interaction, doors, containers, loot** (Dependency: 5)
- `PlayerInteractor`, `IInteractable`, `NetworkDoor` (hinged, noise, lock flag), `LootContainer` (hold-to-search, generated on first search, contents persisted), `WorldItem` pickup, `SleepSpot`.
- `LootTable` assets: House_Kitchen, House_Bedroom, House_Bathroom, Store_Shelf, Store_Counter, Garage_Toolbox, Garage_Shelf, Generic_Trash.
- Verify loot distribution with an EditMode test (10k rolls stay within ±2% of expected weights).

**Step 7 – Procedural terrain, biomes, streaming** (Dependency: 1; can run in parallel with Steps 3-6)
- `WorldGenSettings` SO, `BiomeDefinition` SOs (terrain layers, tree prefabs, detail density, base temperature, zombie/animal density hooks).
- Burst `HeightmapJob`, `BiomeMapJob`, `TerrainTileGenerator` (16×16 tiles of 512 m), `SplatmapBuilder`, `VegetationPlacer` (Poisson-disc trees by biome, detail grass), `WorldStreamer` (client: local player; server: all players; load radius 1.5 km visual / 600 m collider on server).
- Editor `WorldPreviewWindow`: renders height/biome maps for a seed as textures to iterate quickly without play mode.
- Placeholder tree prefab (cylinder + cone, with LODGroup) and 5 terrain layers (flat colored textures).

**Step 8 – Test town (settlement stamper) + NavMesh** (Dependency: 6, 7)
- `SettlementSite` finder (flat area, above sea level, near spawn region), `TerrainFlattener` (smooth falloff), `SettlementStamper` placing 6-10 greybox building prefabs on a street grid.
- Greybox building prefabs (ProBuilder): `House_Small`, `House_TwoStory`, `ConvenienceStore`, `Garage`. Each has enterable rooms, `NetworkDoor`s, `LootContainer`s by room, light sources off, interior darkness.
- Since the town is deterministic from the seed, buildings are not NetworkObjects. Only doors and containers are, each spawned with a deterministic ID.
- `RuntimeNavMeshBaker` (server): NavMeshSurface over the town tile(s), rebuilt async when loaded.

**Step 9 – Zombies & melee combat** (Dependency: 3, 8)
- `ZombieDefinition` assets: Shambler (1.0 m/s walk, 3.0 m/s chase), Runner (1.4 / 6.0 m/s), Crawler optional.
- `Zombie.prefab`: NetworkObject, NetworkTransform (server), NavMeshAgent, `ZombieBrain`, `ZombiePerception`, `Damageable`, placeholder capsule (green) + ragdoll.
- `ZombieSpawner` with the per-settlement abstract budget and activation radius. A few rural wanderers spawn near the player in wilderness at a low rate.
- `MeleeWeapon` behaviour for the knife, crowbar, axe and bat (damage, reach, stamina cost, durability). Zombie attacks deal damage plus a bleeding chance.
- Doors block zombies in M1 (bashing doors comes in M5).
- Corpse persistence timer.

**Step 10 – Day/night & ambient temperature** (Dependency: 2, 7)
- `TimeOfDayManager` (server-owned NetworkVariable time), sun/moon directional lights, URP volume profile blending (day/dusk/night), fog density curve, night darkness tuned so the flashlight matters.
- Temperature = biome base + day/night curve − altitude lapse (6.5 °C per km), which feeds BodyTemp.

**Step 11 – Persistence** (Dependency: 5, 6, 8, 9, 10)
- `SaveManager` with `ISaveable` registry; save/load player, containers, world items, settlement zombie budgets, time. Autosave + Save&Quit.
- Dedicated server saves on shutdown signal.

**Step 12 – UI** (Dependency: 4, 5, 6; menus depend on 2)
- UXML/USS: `HUD.uxml`, `Inventory.uxml`, `ItemSlot.uxml`, `Tooltip.uxml`, `MainMenu.uxml`, `Pause.uxml`, `Death.uxml`, shared `DeadAlive.uss` (muted, readable, high contrast).
- Controllers: `HUDController`, `InventoryScreen` (drag/drop, rotate, split, context menu, nearby panel), `InteractionPromptView`, `MainMenuController` (seed input, host/join), `PauseMenu`, `DeathScreen`.

**Step 13 – Integration & polish pass** (Dependency: all)
- Tuning pass (stat rates, zombie perception, loot rarity), placeholder SFX hooks (footsteps, doors, zombie groans), debug console/cheats (`/give`, `/time`, `/spawnzombie`, `/tp`) behind a dev flag, performance check (target 60 FPS with 30 active zombies + 9 loaded tiles).

---

# Verification & Testing

**EditMode unit tests (`DeadAlive.Tests.EditMode`)**
- `GridContainerTests`: place, rotate, overlap rejection, auto-place, stack merge/split, weight totals.
- `LootTableTests`: weighted distribution within tolerance over 10k rolls; same seed + containerId gives identical results; rarity multiplier works.
- `SurvivalMathTests`: drain rates per game-hour, overweight thresholds, bleeding → blood loss → death time.
- `WorldGenDeterminismTests`: the same seed produces byte-identical heightmap and biome map for tiles (0,0), (7,7), (15,15); different seeds differ; tile seam edges match neighbors.
- `ItemDatabaseTests`: no duplicate IDs, every item has a world prefab and a positive weight.
- `SaveSerializationTests`: round-trip of player/container/world state.

**PlayMode tests (`DeadAlive.Tests.PlayMode`)**
- Host start → player spawns on land above sea level.
- Interact with a container → search completes → items generated → state persists after save/load.
- Zombie hears an emitted NoiseEvent within radius and moves to Investigate.

**Multiplayer checks (Multiplayer Play Mode, 2-4 players)**
- Both clients see the same terrain from the seed; door state syncs; container contents sync between two viewers with no duplication when both grab the same item at once (server resolves it).
- Late joiner sees correct door states, dropped items, time of day.
- Client disconnect/reconnect restores inventory and position.
- Dedicated server: build the Dedicated Server target and run it with `-server -seed 1234 -port 7777`; connect 2 clients.

**Manual checks / edge cases**
- Walk to the world edge (±4096 m): no jitter, edge barrier present.
- Streaming: sprint across 3 tiles with no hitches over 50 ms (Profiler).
- Overweight at 25 kg / 37.5 kg thresholds affects speed and sprint.
- Night: interiors are dark without a flashlight; flashlight drains its battery.
- Zombie can't path through closed doors; corpse despawns after the configured time.
- Death: corpse container holds the full inventory; respawn works.

**Definition of done for M1:** From the main menu, start a single-player world with a seed, spawn in the procedural landscape, walk to the test town, loot houses, eat, drink, bandage, fight shamblers and runners with melee weapons, get through a night with a flashlight, save, quit, reload and keep everything. A second player can join and do the same together.

---
---

# MILESTONE 2 – World Gen II (detailed plan)

## ▶ M2 Status (resume point)
Split into **M2a (playable core)** and **M2b (crossings, roadside and POI library)**.

**Done (A0–A6), compiling, EditMode tests 29/29 pass:**
- A0 `Layout/WorldLayout.cs`, `LayoutSerializer` (binary + Deflate, FNV-1a 64 hash), `LayoutCache`; `SettlementData`/`LotData` extended (bounds, yaw, entrances, fields, lot size/seed/kind).
- A1 `LayoutGrid` (32 m, Burst `BaseHeightJob`); `WorldGenSettings.legacyNoiseLakes` (default off).
- A2 `Hydrology/HydrologySolver` (priority-flood, D8, accumulation, ranked lakes ≤ `maxLakes`, river chains with monotonic surfaces, outlets); ~50 ms; ~20 km rivers, 9 lakes per seed.
- A3 `LayoutNative` (64 m spatial buckets), `Terrain/TerrainComposer` (natural → lot flatten → river carve → road grade; water level; surface masks), tile jobs updated, `ITileContentProvider` + `WorldStreamer.RegisterProvider`, `Water/WaterMeshBuilder`. `WorldGenerator` is now a facade (`Initialize(WorldLayout)`, `Layout`, `Native`, `WaterLevelAt`, `SurfaceAt`, bounds-based `GetSettlementAt`).
- A4 `SettlementDensityProfile` (dense defaults), `NameParts` + `NameGenerator`, `SiteSelector` (115–130 sites/seed, all within profile ranges).
- A5 `RoadSettings`, `RoadNetworkBuilder` (MST + RNG highways, secondary/dirt connectors with early-stop T-junctions, overlap splitting, grading, culverts/beam bridges, entrances), `RoadMeshBuilder` (asphalt ribbons + MeshColliders, greybox bridges). ~90 km of roads, ~12 bridges per seed.
- A6 `BuildingPicker`, `SettlementLayouter` (grid towns/cities, ribbon hamlets, farm yards + fields, industrial yards, remote lots) – ~950 lots/seed using the 4 catalog prefabs until A7. Full layout ≈ 1.0 s, ≈ 265 KB.
- Also done early: `Map/WorldMapRenderer` (A10/A11 shared map), `BuildingArchetype`/`RoomType` data types (A7), World scene wired (hydrology/road/density/name assets, WaterMeshBuilder, RoadMeshBuilder), `SceneSetup`/`WorldAssetsSetup` updated (`Dead Alive/Setup/Generate M2 World Gen Assets`).

**Runtime smoke test (Play Mode, seed 1234):** layout built on the host in ~0.93 s, world systems spawned, player spawned, settlements spawned and NavMesh baked, 0 errors/warnings. A full end-state report couldn't be collected because the editor stops ticking while unfocused (Domain Reload is disabled, so the standard bootstrap test can't run).

**Done since (A7–A9), EditMode tests 35/35:**
- A7 `Buildings/GreyboxMeshKit`, `BuildingKit`, `BuildingLibrary`, `FloorPlanner` (weighted room split, switch-back stairwell, walls from adjacency, door spanning tree, windows, furniture clear of doorways), `BuildingGenerator` (combined meshes per material, box colliders, socket prefabs in deterministic order, ramps, flat/parapet/gable roofs, LOD shell), `BuildingFactory` (time-sliced, 4 ms/frame, stable IDs). Editor: `Dead Alive/Setup/Generate Building Assets` (`BuildingAssetsSetup`: door + 22 container socket prefabs + bed, 13 greybox props, 21 room types, **20 first-wave archetypes**, 9 new loot tables). ~1.7 ms per building; a 116-building city builds in ~0.2 s total. M1 house prefabs kept at low weight. *Deferred:* refactoring the editor `PrefabSetup.Builder` onto `GreyboxMeshKit` (only affects the 4 M1 prefabs).
- A8 `SettlementStamper`: activation by player distance to settlement **bounds** (650 m in / 850 m out) when any overlapping tile is loaded; NavMesh per settlement sized to bounds, baked after all lots are built and **re-baked as more tiles stream in** (256 m chunks were dropped: separate NavMeshData don't stitch). `ZombieDirector`: bounds activation + spawns at lots within 140 m of the closest player. `FindSpawnPoint`: rural, beside a road, 300–900 m from towns/cities, never inside settlements (20/20 valid).
- A9 `WorldLayoutService` (load `Worlds/{name}/layout.dalayout` or generate on a worker thread, then save + cache), `WorldLayoutSync` (3 KB chunks over named messages, hash verification, stall retry), `WorldState` (replicates layout hash/size; clients use `LayoutCache` or download), `GameEvents.LayoutProgress`, `PlayerSpawnManager` re-validates restored positions (old saves with regenerated layouts, underwater, far from ground). **Play Mode verified:** single player ready 1.8 s after start, layout saved, rural spawn on ground, settlements building via the factory, 0 errors. *Not yet verified:* the client download path (needs a 2-player MPPM session).

**Done since (A10–A11), EditMode tests 36/36:**
- A10 `WorldPreviewWindow` rebuilt on `WorldLayoutBuilder` + `WorldMapRenderer`: inputs foldout, seed/size/resolution, overlay toggles, per-stage timings, road km by class, bridges/culverts, settlements by type (lots, zombie budgets), building mix, warnings, **settlement zoom** (region rendering, Burst `RegionHeightJob`, ~0.35 s), hover info, PNG export. New menu `Dead Alive/Setup/Generate All M2 Assets`. Found and fixed via the zoom view: city/town street grids sprawled past the built-up area → `SettlementLayouter.TrimStreets` keeps only street sections within ~34 m of a lot (layout 266 → 233 KB).
- A11 `Map` input action (M) + `PlayerInputHandler.MapPressed`; UI Toolkit `loadingOverlay` (`LoadingOverlayView`: layout generation/download progress → "Generating terrain" → hides when the ground under the local player is built) and dev-only `mapOverlay` (`DevMapView`: world render cached per layout hash, live player marker, hover settlement info; editor/development builds only); settlement entrance signs (`SettlementSigns`, greybox post + board + legacy `TextMesh` – TMP Essentials are not imported). New test `TerrainCompositionTests` (jobified heightmap vs `TerrainComposer` within 0.5 m – Burst fast-math differs ~0.13 m from managed – and exact tile seams). **Play Mode verified:** loading overlay shown, hidden 0.7 s after spawn, signs built, 0 errors. *Perf numbers:* layout ~1.0 s (worker thread), ~1.7 ms per building, map renders ~0.3 s. *Not yet measured:* in-game FPS walking through a city with 30 zombies (needs a focused manual Play Mode session).

**Done since (A12 – dense layered forests), EditMode tests 42/42:**
- A12.1 Data: `BiomeDefinition` gained `densityRange` (trees/ha), `speciesWeights`, `undergrowthDensity`, `grassDensity`, `treeLine`; `WorldGenSettings` gained `treeSpecies` (9 greybox species: pine, spruce, fir, birch, oak, beech, maple, dead snag, willow – LOD0/LOD1 + trunk-only capsule), forest noise params, `undergrowth` entries (bush, sapling, fern, deadfall log, stump, boulder) and 2 grass detail prefabs. Menu `Dead Alive/Setup/Generate Forest Assets` (also part of *Generate All M2 Assets*). `ForestNative` = Burst lookup tables built by `WorldGenSettings.BuildForest(seed)` and owned by `WorldGenerator`.
- A12.2 `TerrainComposer.ForestDensity` (biome range × cluster noise × moisture edge band × clearings × tree line) + Burst `TreePlacementJob` (4 m jittered grid, re-jitter on spacing conflicts, species-specific spacing, sapling/young/mature size classes, slope ≤ 42°, masks + settlement bounds) scheduled in parallel with the splat job; legacy M1 path kept when no species are set. Measured (seed 1234): forest ≈ 41 % of land, mean 232/ha, flat cores 250–400/ha; plains ≈ 15/ha; ~4 ms per tile job.
- A12.3 `RoadClass.Trail` (layout **format v2** – older saved layouts regenerate from their seed): `TrailBuilder` stage after settlement layout links every remote site to its nearest remote/hamlet neighbour plus ~30 % of hamlet pairs (slope-tolerant A*, fords only small streams, avoids settlements); trails stop at settlement edges (trailheads), are splat-only, never grade terrain, mask trees/undergrowth/grass and are drawn dashed on maps. ≈ 39 trails / 38 km per seed, stage ≈ 33 ms.
- A12.4 `VegetationScatterProvider` (`ITileContentProvider`, on the World object + `SceneSetup`): Burst `UndergrowthJob` (5 m grid, density by biome × canopy, type weights × forest bias), GPU-instanced in 64 m chunks with per-type draw distance (no rendering on dedicated servers), pooled BoxColliders for logs/stumps/boulders within 60 m of any streaming focus, `CountSoftUndergrowth` hook (M3/M4 slow-down + rustle noise) and `RemoveInstance` removal sets (M6 clearing; not yet persisted).
- A12.5 Grass detail layers: Burst `GrassDetailJob` (256² per tile, instance-count mode, green + dry prototypes from splat × biome grass density, thinned under canopy, excluded on roads/trails/lots/fields/water), `detailObjectDistance` 110 m; skipped on headless servers.
- A12.6 `VegetationQuery.SightVisibility` (optical depth from the canopy function along the ray, no raycasts; dense core ≈ 0.7 at 10 m, ≈ 0.34 at 30 m); `Zombie` perception scales sight range by it (acquire + keep-sight), floor `_minVegetationVisibility` 0.25.
- A12.7 `WorldMapRenderer` canopy tint (Burst `ForestMapJob`, `Options.forest`), World Preview “Forest density” toggle.
- A12.8 `ForestTests` (core 250–400/ha, plains < 40/ha, no trees on roads/trails/lots/water, per-tile determinism of trees + undergrowth, trails outside settlements and dry, dense forest occludes sight / plains do not).
- **Verification:** Play Mode could not be automated (Enter Play Mode Options disable Domain Reload – the bootstrap test needs it). An editor integration run of the real runtime classes (WorldGenerator → TerrainTile → VegetationScatterProvider) confirmed trees (3,380 on a forest tile, none on the trail), 2 grass layers (~76k instances on a mixed tile), 778 undergrowth instances, 33 pooled colliders near a focus released when it leaves. *Perf note:* warm main-thread tile build ≈ 30–56 ms (≈ 30 ms of it pre-dates A12: SetHeights/SetAlphamaps/terrain creation) – over the 8 ms budget; time-slicing `TerrainTile.Build` is a follow-up for the A11/B6 perf pass. *Not yet measured:* in-game FPS / vegetation CPU on a fly-through (needs a manual Play Mode session or the T5 AutoTestRunner).
- Tooling: `Assets/_DeadAlive/Scripts/Editor/GitTools.cs` (`CommitAndPush`, menu *Dead Alive/Git/Status*) keeps the GitHub repo in sync after each step. When M2 is complete and M3 starts, the upload is labelled **Build B.1.3**.

**▶ A13 status (resume point – A13 in progress, stopped after A13.1):**

*Done – A13.1 generator features (compiling, pushed):*
- `BuildingArchetype` new fields: `shape` (`FootprintShape` Rect/L/T/U, wings behind the main block: `wingDepthRange`, `wingWidthFraction`), `layout` (`LayoutStyle` Rooms/Corridor, `moduleWidth`, `moduleRoom`), `wideDoorCount` (service bays), dressing flags `trusses`, `porch`, `balconies`, `fireEscape`, `fence`, `outfit` (`ZombieOutfit` Civilian/Police/Medic/Worker/Inmate/Soldier/Firefighter/Farmer – data only, not yet used by `ZombieDirector`), `MaxFootprint` (incl. wings; used by `BuildingPicker`). `RoofStyle` gained `Hip`, `Sawtooth` (appended). `RoomType.locked`. `BuildingKit.lockedDoor`.
- `FloorPlanner` (rewritten, same API): footprint `parts` (main + wings) with spec distribution by area; generalized exterior walls (uncovered room edges); **corridor layout** (stairwell at the corridor's left end, double-/single-loaded corridor, repeated modules, program rooms on front modules from the centre – first one becomes a 2-module lobby, wing corridors joined by connector halls, **non-functional elevator shaft** from 5 floors, `PlannedRoom.corridor/shaft`); corridor-first door spanning tree; **exterior door at every ground-floor corridor end** (≥ 2 exits); **locked rooms** always get real doors, are dead ends, get no windows/loops; multiple **service bays**; `BuildingPlan.ExteriorExitCount`.
- `BuildingGenerator`: per-part foundation/slabs/corner posts/roofs/LOD shell; stair hole also handles centred (corridor) stairwells; `BuildHip`, `BuildSawtooth`, `BuildTrusses`, `BuildDressing` (porch, decorative balconies, fire escape, yard fence); locked rooms use `kit.lockedDoor`.
- **Regression check:** all 20 first-wave archetypes × 6 seeds produce byte-identical plans to before (RNG call order preserved for the rect/rooms path), so stable door/container IDs in existing worlds are unchanged. Smoke test (in-memory archetypes): 6-floor U-shaped corridor hotel – all rooms reachable, 4–5 exits, shafts; L-shaped 2-floor mansion with hip roof/porch/fence; bank with a locked vault (1 security door).
- `BuildingPicker` recreated (same behaviour, wings-aware footprint). Note: Unity's file edit tool could not match some lines in older files (invisible characters) – `BuildingPicker.cs` and `FloorPlanner.cs` were rewritten whole (plain classes, no GUID references).

*Partially done – A13.2 data:*
- `DataAssetsSetup.CreateA13LootTables()` written (28 tables, existing items only: Clothing_Rack, Bar_Counter, Bank_Teller, Bank_Vault, Motel_Room, Hotel_Room, School_Classroom, School_Gym, Library_Stacks, Clinic_Shelf, Police_Office, Police_Armory, Fire_Station, Church, PostOffice_Sorting, Daycare, Mechanic_Bay, Cold_Storage, Storage_Depot, Campground, Ranger_Station, Hunting_Lodge, Stable, Greenhouse, Farm_Stand, Gas_Station, TownHall_Office, Mansion_Study). Assets are created the next time *Dead Alive/Setup/Generate Building Assets* runs.
- `BuildingZone` gained `Civic` (128, required-set buildings) and `Campground` (256).
- `BuildingAssetsSetup`: archetype helper `A(..., extra)` resets all A13 fields to defaults before overrides; `Door_Locked` prefab (100 % locked, metal leaf) is assigned to `kit.lockedDoor`; `CreateSocketsA13`, `CreateRoomTypesA13`, `CreateArchetypesA13` exist as **empty placeholders with TODO lists** – the setup menu has **not** been re-run, so no assets changed yet.

*Remaining for A13:*
1. **A13.2** fill the three placeholders: ~21 container sockets + props, ~29 room types (Vault/Armory/PharmacyBackRoom locked; light `HotelRoom`/`MotelRoom` modules – a 6-floor hotel with Bedroom modules produced ~400 sockets, too many), ~26 archetypes: Res_ApartmentTower (corridor 5–8 floors, balconies, fire escape), Res_Mansion (L, hip, porch, fence), Rem_HuntingLodge, Farm_Stable/ChickenCoop/Greenhouse/Stand, Com_ClothingStore/Bar/Bank/Motel (corridor, U)/Hotel (corridor, T, 4–6 floors), Civ_PostOffice/Library/TownHall/Church/Daycare, Ind_Workshop/StorageDepot/ColdStorage, Camp_Cabin/ToiletBlock, Rem_RangerStation, plus **interim generated civic stand-ins** until the B5/B8 POIs exist: Civ_School, Civ_Clinic, Civ_PoliceStation, Civ_FireStation, Com_GasStation, Com_AutoRepair (service bays). Add trusses/sawtooth to warehouse/factory/barn (roof-only, socket-neutral) and outfits to existing archetypes. Then run *Generate Building Assets* and the EditMode suite.
2. **A13.3** `BuildingDistribution` SO (required sets per settlement type, chance, superblock flag) + `SettlementLayouter` placing required sets first (larger lots spanning block depth), hamlet chances, farm farmhouse first, remote one-of list, industrial anchor; `SettlementType.TrailerPark`/`Campground` (appended), profile entries, `SiteSelector` scoring, `NameGenerator`, layouts (mobile-home grid, cabins + toilet block), trails to campgrounds.
3. **A13.4** zombie outfit tint: `ZombieDirector` looks up the lot's archetype outfit, `Zombie` replicates it (NetworkVariable) and tints.
4. **A13.5** tests: every archetype × 20 seeds (shafts excluded from reachability), stairwells link all floors, corridor buildings ≥ 2 exits, required sets present in every city/town for 5 seeds; perf check of the largest buildings in `BuildingFactory`; plan update + push.

**Next:** finish **A13** (steps above), then M2b: B1–B8. Still open: 2-player MPPM check of the layout download; manual Play Mode fly-through for forest FPS; time-sliced tile build.

**Decisions taken with the user:**
| Topic | Decision |
|---|---|
| Scope | Phased: **M2a** = hydrology, roads, settlement placement, lots, procedural buildings, simple bridges/fords, playable end to end. **M2b** = proper bridges, intersections, tunnels (optional), wrecks/roadblocks, POI library. |
| Rivers / lakes | **Simulated drainage**: priority-flood depression filling + D8 flow accumulation on a coarse 32 m world grid. |
| Network model | **Server sends the layout.** The server generates a `WorldLayout` blob, compresses it and streams it to clients, which cache it on disk. Clients still generate heightmaps and meshes locally from seed + layout. |
| Buildings | **Hybrid**: a runtime modular generator for generic buildings, with handmade greybox prefabs for special POIs (existing ConvenienceStore/Garage, plus the M2b POI library). |
| Density | **Dense / DayZ-like** (see `SettlementDensityProfile` values below). |
| Forests (added) | **Dense + layered**: forest cores at ~250–400 trees/ha with clustering noise (thick stands, clearings, edges), multiple species and size classes, an undergrowth layer (bushes, saplings, ferns, deadfall, boulders) and grass detail. Footpath/forest trails cut through. Tree LOD/billboards + instanced undergrowth keep 60 FPS. See "Forests" below and step **A12**. |
| Building catalog (added) | **All four categories**: residential & rural variety, commercial & retail, civic & services, industrial & infrastructure (~60 building types). Generic types are generated (A7 + A13), landmark/complex ones are handmade POIs (B5, B8), and infrastructure that needs terrain features (railway, harbor, dam, quarry, lumber mill) gets its own layout stage (B7). See "Building catalog" below. |

## Project Overview (M2 delta)
Same as the M1 Project Overview above (Dead Alive, PC + dedicated server, URP, 1920×1080, greybox-first). M2 turns the single test town into a **believable, navigable 8×8 km region**. Rivers run downhill to lakes and the sea, a road hierarchy links ~100–140 settlements, and every building is enterable and lootable.

### Investigated current state (what M2 replaces or extends)
- `WorldGenerator` (MonoBehaviour, `Services`-registered) plans **one** town in `PlanSettlements()`/`LayoutTown()` and exposes `NativeArray<FlattenZone> Zones` and `NativeArray<RoadSegment> Roads`, which `TerrainTile` passes straight into `HeightmapJob`/`SplatmapJob`.
- `WorldNoise.NaturalHeight()` carves **noise lakes** below sea level that are filled by one global sea plane (`WorldState.CreateWater`). `WorldNoise.Height()` blends circular `FlattenZone`s.
- `SplatmapJob` and `TerrainTile.IsNearRoad` loop over **all** roads per texel/tree. That's fine for 1 road, but too slow for thousands of segments, so M2 needs a spatial index.
- `SettlementStamper` spawns a settlement when the **tile containing its center** loads and bakes one `NavMeshSurface` (radius + 120 m). Large cities spanning several tiles break this assumption.
- `ZombieDirector` activates by distance to `Settlement.center` and spawns near `lots[i].position`. It uses `zombieBudget` and keys its saves by settlement `id`.
- `LootContainer` reads the tier from `GetSettlementAt(pos, 30)`. `GameUIController` shows the location name from `GetSettlementAt(pos, 60)`.
- Buildings: 4 greybox prefabs built in the editor by `PrefabSetup.Builder` (Wall with openings, Floor, Roof, Container, Bed, Prop, Ramp, Door). Interactables implement `IStableIdentity` and receive `hash(settlement, lot, componentIndex)`. **They are not NetworkObjects**; state replicates through `WorldObjectStates` keyed by stable ID, which scales to thousands of containers.
- Assembly constraint: **DeadAlive.World cannot reference DeadAlive.Gameplay** (Gameplay references World). The runtime building generator therefore places Gameplay components only via **socket prefabs** (door, container, bed prefabs referenced from a World-side ScriptableObject).
- `WorldState` (NetworkBehaviour inside `WorldNetworkSystems.prefab`) replicates seed + size and calls `_generator.Initialize(seed, size)`.
- EditMode tests live in `Tests/EditMode/CoreLogicTests.cs` (world-gen determinism, coast, flatten zones, etc.).

---

## Game Mechanics (M2)

### Core Gameplay Loop impact
- **Navigation & exploration (Explorer aesthetic, Discovery):** rivers, lakes and the road hierarchy give natural landmarks and routes ("follow the river to the coast", "the highway leads to the city"). Players can plan routes, which adds Competence (SDT).
- **Risk/reward gradient (Challenge):** settlement type drives loot tier and zombie budget: Remote/Farm (tier 0, few zombies) → Hamlet → Town (tier 1) → Industrial (tier 1, tools/parts) → City (tier 2, many zombies, best civilian loot). Military POIs (M2b) are tier 3. Players pick risk consciously, which supports Autonomy.
- **Travel meaning:** dense settlements keep looting frequent, while the roads set up M7 vehicles and M8 carts (long hauls between cities). Rivers form natural barriers that bridges cross, creating chokepoints for PvP and horde funnels (M10).
- **Readable world:** a dirt track means a farm or cabin, asphalt means a hamlet or town, a highway means a city. Players learn this "world grammar" quickly.

### Controls and Input Methods
No new gameplay controls. One addition:
- `Map` action (**M** / gamepad **Select-hold**) added to `InputSystem_Actions` now. In M2 it opens a **dev-only world map overlay** (behind the existing dev flag) for testing generation. The real paper-map item comes later.

---

## UI (M2)
```
Loading screen (client joining a dedicated server)
┌────────────────────────────────────────────────────────────┐
│                       DEAD ALIVE                           │
│                                                            │
│   Connecting… ✓                                            │
│   Downloading world layout  ▓▓▓▓▓▓▓▓░░░░  62 % (148/240 KB) │
│   Generating terrain…                                      │
│                                                            │
│                         [Cancel]                           │
└────────────────────────────────────────────────────────────┘

Dev map overlay (M, dev flag only)
┌────────────────────────────────────────────────────────────┐
│ ┌──────────────────────────────────┐  Legend               │
│ │  ~~~ river   ═══ highway         │  ■ City  ■ Town       │
│ │  ─── secondary  ··· dirt         │  ■ Hamlet ■ Farm      │
│ │  ● you   ■ settlements  ▲ POI    │  ■ Industrial ▲ POI   │
│ └──────────────────────────────────┘  Seed 1234  [Teleport]│
└────────────────────────────────────────────────────────────┘
```
- Loading progress is added to the existing loading/main-menu flow (UI Toolkit). Stages: *Generating layout* (server/host), *Downloading layout x %* (client), *Generating terrain*.
- HUD location label (already in `GameUIController`) keeps working via `GetSettlementAt`, now backed by settlement bounds. Settlement **entrance signs** (greybox post + world-space TextMeshPro text) show the name at road entrances.
- The dev map reuses the editor preview renderer logic (moved into a runtime `WorldMapRenderer` in World). Click-to-teleport works only with the dev flag.

---

## Key Asset & Context (M2)

### Generation pipeline (deterministic, pure C#)
```
seed + WorldGenSettings (+ Hydrology/Road/Density/Archetype SOs)
  └─ Stage 0  BaseHeightGrid      Burst job: NaturalHeight on 32 m grid (257×257)        [main thread, ~20 ms]
  └─ Stage 1  Hydrology           priority-flood fill → D8 flow → accumulation → rivers + lakes
  └─ Stage 2  SiteSelection       suitability map → place City→Town→Industrial→Hamlet→Farm→Remote
  └─ Stage 3  RoadNetwork         graph (RNG/MST + loops) → A* on cost grid → splines → grading → crossings
  └─ Stage 4  SettlementLayout    street grids / ribbons / clusters → lots → flatten rects → local streets
  └─ Stage 5  BuildingPlans       per lot: archetype id or POI prefab id + building seed (geometry NOT stored)
  ⇒ WorldLayout (serializable, versioned, hashed)  ── server only, worker thread, target < 3 s (dense)
Every peer: WorldLayout → LayoutNative (NativeArrays + spatial hash) → TerrainComposer.Height/Splat jobs,
            water meshes, road meshes, buildings (generated from archetype + seed on demand).
```
Stages 1–5 run on a **worker thread** (`Task.Run`) and must not use UnityEngine APIs except `Debug.Log`. They use `Unity.Mathematics`, `System.*` and `WorldNoise` (pure math), plus `DeterministicRandom`/`StableHash` from Core with a sub-seed per stage.

### Folder layout additions
```
Scripts/World/
  Layout/       WorldLayout.cs, LayoutSerializer.cs, LayoutHash.cs, WorldLayoutBuilder.cs, LayoutGrid.cs,
                LayoutNative.cs, LayoutSpatialIndex.cs, WorldLayoutService.cs, WorldLayoutSync.cs, LayoutCache.cs
  Hydrology/    HydrologySettings.cs, PriorityFlood.cs, FlowRouting.cs, RiverExtractor.cs, LakeExtractor.cs
  Roads/        RoadSettings.cs, RoadGraphBuilder.cs, RoadPathfinder.cs, RoadSpline.cs, RoadGrading.cs,
                RoadMeshBuilder.cs, CrossingBuilder.cs
  Settlements/  SettlementDensityProfile.cs, SiteSelector.cs, SettlementLayouter.cs, LotSubdivider.cs,
                NameGenerator.cs, SettlementData.cs (extended), SettlementStamper.cs (reworked)
  Buildings/    BuildingArchetype.cs, RoomType.cs, BuildingKit.cs, BuildingGenerator.cs, FloorPlanner.cs,
                OpeningPlacer.cs, Furnisher.cs, GreyboxMeshKit.cs, BuildingFactory.cs
  Terrain/      TerrainComposer.cs (replaces WorldNoise.Height), TerrainJobs.cs (updated)
  Water/        WaterMeshBuilder.cs
  Streaming/    ITileContentProvider.cs, WorldStreamer.cs (updated), TerrainTile.cs (updated)
  Map/          WorldMapRenderer.cs, DevMapOverlay (UI assembly)
Data/World/     HydrologySettings, RoadSettings, SettlementDensityProfile, Archetypes/, RoomTypes/, BuildingKit, NameParts
Prefabs/Sockets/ Door_Single, Door_Double, Container_* (one per loot table/furniture type), Bed, Sign_Entrance
```

### Key data types (signatures)
```csharp
// ---- Layout (World assembly, serialized with BinaryWriter + DeflateStream) ----
public sealed class WorldLayout {
  public const int FormatVersion = 1;
  public int seed, worldSize; public ulong settingsHash, contentHash;
  public List<RiverPath> rivers; public List<LakeData> lakes;
  public List<RoadPath> roads; public List<RoadCrossing> crossings;
  public List<SettlementData> settlements; public List<FlattenRect> flattenRects;
  public List<PoiPlacement> pois; public List<RoadsideProp> roadside;   // M2b
}
public struct RiverPath   { public float2[] points; public float[] width, surfaceY, depth; public int outletKind; } // 0 sea,1 lake,2 river
public struct LakeData    { public float2[] outline; public float surfaceY; public float2 center; public float maxDepth; }
public enum RoadClass : byte { Highway, Secondary, Dirt, Street }
public struct RoadPath    { public RoadClass cls; public float3[] points; public float width; public int fromNode, toNode; } // resampled every 8 m, Y = graded height
public struct RoadCrossing{ public byte kind; /*Ford, Culvert, Bridge, Tunnel*/ public int road; public int startIdx, endIdx; public float deckY; }
public struct FlattenRect { public float2 center, halfExtents; public float yaw, height, falloff; }
public struct LotData     { public string buildingId; public Vector3 position; public float yaw; public float2 size; public uint seed; public byte kind; /*0 Generated,1 Prefab*/ }
public class SettlementData { /* existing fields + */ public float2 boundsMin, boundsMax; public float yaw; public List<float2> entrances; }

// ---- Runtime acceleration (built on every peer from the layout) ----
public struct LayoutNative : IDisposable {
  public NativeArray<CarveSegment> riverSegs, roadSegs; public NativeArray<FlattenRect> rects; public NativeArray<LakeNative> lakes;
  public LayoutSpatialIndex index; // 64 m buckets: NativeArray<int2> cellRange + NativeArray<int> items, per category
}
public static class TerrainComposer {  // Burst-compatible
  public static float Height(in WorldGenParams g, in LayoutNative l, float x, float z); // natural → river/lake carve → lot flatten → road grade
  public static SurfaceInfo Surface(in LayoutNative l, float x, float z);              // roadClass/riverBank/field weights for splat + tree masking
}

// ---- Buildings ----
[CreateAssetMenu] public class BuildingArchetype : ScriptableObject {
  public string id; public SettlementType[] allowedIn; public Vector2 widthRange, depthRange; public Vector2Int floors;
  public RoomSpec[] program; public RoofStyle roof; public float zombieWeight; public float spawnWeight; }
[Serializable] public struct RoomSpec { public RoomType type; public float minArea, weight; public bool required; public int floor; } // floor -1 = any
[CreateAssetMenu] public class RoomType : ScriptableObject { public string id; public FurnitureRule[] furniture; } // e.g. Kitchen → Container_KitchenCabinet x1-2, Fridge x1
[CreateAssetMenu] public class BuildingKit : ScriptableObject { public GameObject doorSingle, doorDouble, bed, entranceSign; public SocketEntry[] containers; public Material wall, floor, roof, trim, metal, furniture; }
public sealed class BuildingGenerator { public GameObject Build(BuildingArchetype a, LotData lot, BuildingKit kit, Transform parent); } // deterministic from lot.seed
public sealed class BuildingFactory { public void Enqueue(SettlementData s, int lotIndex); public bool Pump(float budgetMs); } // time-sliced
```
- `GreyboxMeshKit` is the runtime port of `PrefabSetup.Builder` (Wall with openings, Floor, Roof, Ramp). Static geometry is **combined per material** into one mesh per building + one per floor-collider set (BoxColliders kept for walls, so NavMesh baking from physics colliders keeps working). `PrefabSetup` is refactored to call `GreyboxMeshKit` so there is one implementation.
- Stable IDs stay `hash(settlementId+1, lotIndex+1, socketIndex+1)`. Socket order is deterministic because generation is deterministic from `lot.seed`.

### Dense `SettlementDensityProfile` defaults (all tunable)
| Type | Count | Buildings each | Loot tier | Zombie weight/building | Road link |
|---|---|---|---|---|---|
| City | 2 | 80–120 (2–4 floors downtown) | 2 | 4–6 | Highway |
| Town | 8–10 | 25–50 | 1 | 3–4 | Highway/Secondary |
| Industrial | 4–6 | 6–14 (warehouses, halls) | 1 | 3 | Secondary |
| Hamlet | 16–22 | 5–12 | 0–1 | 2–3 | Secondary |
| Farm | 30–40 | 3–6 + fields | 0 | 1–2 | Dirt |
| Remote | 40–60 | 1–2 (cabin, tower, camp) | 0 | 0–1 | Dirt / none |
Expected total: ~1,300–1,800 buildings and a ~150–350 KB compressed layout.
Added special sites (A13/B7/B8): trailer parks 3–5, campgrounds 3–5, lumber camps 1–2, quarries 1–2, harbor 1 (coastal town), military bases 1–2, prison 1, power plant 1, water works 1, rail stations 3–6 – roughly +150–250 buildings and +40–80 KB layout (railway paths included).

### Hydrology details
- Grid 32 m (257×257). **Priority-flood with epsilon** (Barnes et al. 2014), seeded from ocean border cells, fills depressions. Filled cells deeper than `lakeMinDepth` (3 m) and larger than `lakeMinArea` (0.04 km²) become **lakes**. Other fills are drained.
- D8 flow directions on the filled surface. Accumulation runs in descending height order. A cell is a river where `accum × cellArea > riverThresholdKm2` (default 1.2 km² for streams, 8 km² for rivers). Width = `clamp(a·sqrt(area), 2 m, 28 m)`, and depth scales with width.
- Paths are traced from sources to the outlet, then Chaikin-smoothed and resampled every 8 m. **Water surface Y decreases monotonically downstream** (enforced). Channels carve into the height via `TerrainComposer` (V/U profile + bank falloff). Lakes flatten their bed below `surfaceY` and get their own water mesh. The M1 noise-lake term is disabled (`WorldGenSettings.legacyNoiseLakes = false`). The global sea plane remains for the ocean.

### Road network details
- Nodes are settlement entrances and POIs. Highways come from a **minimum spanning tree over cities + towns** plus ~20 % extra Relative-Neighborhood-Graph edges, which creates loops. Secondary roads connect each hamlet and industrial site to the nearest highway or secondary road. Dirt tracks connect farms and remote POIs to the nearest road.
- **A\*** runs on the 32 m cost grid (8-connected + 16-direction "knight" moves for smoother curves). Cost = `len × (1 + k·slope²) + curvaturePenalty`. Lakes and the ocean are impassable. River cells add `bridgeCost` scaled by river width, which is cheap only where roughly perpendicular. Cells already on an existing road get a **0.4× discount**, so roads merge into natural networks. Mountains above `maxGrade` are expensive (M2b adds tunnel edges).
- Paths are smoothed (Catmull-Rom → resample 8 m), then **graded**: height = moving average of the terrain clamped to the class max grade (Highway 7 %, Secondary 10 %, Dirt 14 %). The corridor blends into the terrain over `width/2 + shoulder`.
- Crossings: river width < 4 m → **ford/culvert** (road graded across). Otherwise a **simple greybox beam bridge** in M2a (deck + rails + 2 piers). M2b upgrades bridge types.
- Rendering: **ribbon meshes** for Highway/Secondary/Street per tile (UV along length, center-line material), with MeshColliders ready for M7. Dirt tracks are splat-only (Mud + DryGrass mix). The splat layer count stays at 8 to keep 2 URP terrain passes.

### Settlement layouts
- **City/Town:** a local grid aligned to the arrival road direction. Blocks are subdivided by recursive OBB split into lots of 12–30 m frontage. Zoning by distance from center: commercial core (shops, supermarket, offices, apartments in cities), then residential ring, then outskirts (garages, sheds). Required specials: ≥1 ConvenienceStore and ≥1 Garage (existing prefabs); in M2b gas station, police and clinic.
- **Hamlet:** ribbon development, with lots alternating along the road.
- **Farm:** farmhouse + barn + 1–3 sheds/silo around a yard, plus 2–6 **field rects** (splat-painted DryGrass/Mud stripes; M9 crops will use these).
- **Industrial:** warehouses and a factory hall on a large flattened yard with a perimeter fence (greybox) and container props.
- **Remote:** single lot (cabin, ranger tower, hunting stand, campsite).
- Grading uses **per-lot `FlattenRect`s** with small falloff and streets graded as `Street` roads. Towns can sit on gentle slopes (terraced look) instead of one big flat disc.
- **Large & required buildings first (added with the catalog):** before the normal frontage slots, the layouter places each settlement's *required set* (see "Building catalog → distribution") on **superblock lots** (merging 1–4 grid blocks for malls, hospitals, schools with yards, prisons, rail yards). Normal lots then fill the remaining frontage. Lot sizes come from the archetype footprint ranges, not a fixed size.
- **Special sites (new site kinds, appended to `SettlementType` so existing saves stay valid):** `TrailerPark`, `Campground`, `LumberCamp` (forest edge), `Quarry` (mountain foot), `Harbor` (coast, attached to a town), `MilitaryBase`, `Prison` (remote, walled), `PowerPlant`/`WaterWorks` (near rivers/lakes), `RailStation` (on the B7 railway). Each has a `SettlementTypeSpec` entry (count, radius, relief, spacing, tier, zombie density, road link) in the density profile.

### Building catalog (all four categories, ~60 types)
**G** = generated archetype (A7 first wave, A13 second wave) · **P** = handmade greybox POI prefab (B5/B8) · **I** = infrastructure site with its own layout stage (B7).

| Category | Building types |
|---|---|
| **Residential** | G: small house, medium house, two-story house, bungalow, duplex, row/terraced houses (attached lots), apartment block (2–4 floors), apartment tower (5–8 floors, city core), mansion (large lot with garage), mobile home (trailer park clusters), cabin, hunting lodge |
| **Rural & farm** | G: farmhouse, barn, machine shed, stable, chicken coop, greenhouse frame, farm stand · P: grain silo + elevator, windmill/water tower |
| **Commercial & retail** | G: convenience store, supermarket, hardware store, pharmacy, clothing store, restaurant/diner, bar/pub, office building, bank (vault room, locked), motel (row of rooms + office), hotel (multi-floor corridors) · P: gas station (pumps, canopy), auto repair shop (service bays, lift), gun store (barred, armory loot), shopping mall (city superblock), car dealership |
| **Civic & services** | G: post office, library (book loot – M3), town hall, church (+ cemetery yard), daycare · P: school (classrooms, gym, yard), clinic, hospital (multi-floor, wards, surgery, morgue – city), police station (cells, armory), fire station (bays, trucks), prison (walled compound, cell blocks, guard towers), military base parts (barracks, depot, checkpoint, helipad), radio station |
| **Industrial & infrastructure** | G: warehouse, factory hall, workshop, storage depot, cold storage · I: lumber mill (log piles, saws, forest edge), quarry (terraced terrain cut, crusher), power plant + substation (M9 hook), water treatment plant (river/lake), train station + rail yard (on the railway), harbor/docks (coast: piers, cranes, containers, boats – M8 stretch), dam (lake outflow on a river), fuel depot (tanks), radio/cell tower, lighthouse |
| **Leisure & outdoor** | G: campground (cabins, toilets, tents), ranger station, gas-station-motel combo on highways · P: sports field/stadium (city), playground/park props, fire lookout tower |

**Generator features needed for the catalog (A7 + A13):** multi-floor up to 8 floors with stairwells (and a non-functional elevator shaft), L/U/T footprints and wings, double-loaded corridors with repeated rooms (motel, hotel, school wing, hospital ward, cell block), large-span open halls with roof trusses (warehouse, factory, barn, gym), attached row lots (shared side walls), wide openings (garage/service bays, barn doors), locked special rooms (bank vault, armory, pharmacy back room – M3 lock system), roof variants (flat with parapet, gable, hip, sawtooth for factories), facade variants (siding, brick, concrete, corrugated metal tints), porches/balconies/fire escapes, fenced yards and parking lots as lot dressing.

**Distribution rules (`BuildingDistribution` SO, per settlement type and zone):**
| Settlement | Required set (placed first, superblocks where needed) | Weighted filler |
|---|---|---|
| City | hospital, police station, fire station, school ×2, mall, hotel, bank, library, church, town hall, post office, gas station ×2, auto repair, supermarket ×2, office ×4–8, apartment towers ×3–6, train station (if railway) | apartments, row houses, shops, restaurants, bars, pharmacies, clothing, hardware, motels on the edge |
| Town | police or sheriff, clinic, school, church, gas station, supermarket or convenience store, diner, post office | houses, duplexes, shops, bar, hardware, pharmacy, auto repair, motel on highway entrances |
| Hamlet | church or chapel (50 %), convenience store (40 %), gas station if on a highway | houses, mobile homes, barns |
| Industrial | 1 anchor by terrain: lumber mill (forest), quarry (mountain), factory (default), power plant/water works (river) | warehouses, workshops, storage depots, cold storage, fuel tanks |
| Farm | farmhouse | barn, machine shed, stable, coop, greenhouse, silo |
| Remote | 1 of: cabin, hunting lodge, ranger station, fire lookout, radio tower | – |
| Special sites | trailer park (8–20 mobile homes), campground, prison, military base, harbor, rail station | – |

**Room types (expanded):** Kitchen, Living, Bedroom, Bathroom, Hallway, Storage, ShopFloor, Stockroom, Office, Classroom, Gym, Ward, Surgery, Morgue, Cell, Armory, Vault, Garage/Bay, WarehouseFloor, Workshop, Barn, Utility, Lobby, Restaurant/Kitchen-pro, Bar, Chapel, Library stacks.

**Loot tables (expanded, ~35 new):** per room/building: `Pharmacy_Shelf`, `Pharmacy_BackRoom`, `Hardware_Shelf`, `GunStore_Rack`, `Clothing_Rack`, `Restaurant_Kitchen`, `Bar_Counter`, `Office_Desk`, `Bank_Vault`, `Motel_Room`, `Hotel_Room`, `School_Classroom`, `School_Gym`, `Library_Stacks` (books – M3), `Hospital_Ward`, `Hospital_Surgery`, `Police_Office`, `Police_Armory`, `Fire_Station`, `Prison_Cell`, `Prison_Guard`, `Military_Barracks`, `Military_Depot`, `Mechanic_Bay` (vehicle parts – M7), `Farm_Barn`, `Farm_Seeds` (M9), `Lumber_Mill`, `Quarry_Office`, `Warehouse_Shelf`, `Factory_Floor`, `Harbor_Container`, `Rail_Freight`, `Campground`, `Cabin_Shelf`, `Apartment_Kitchen`. Items beyond the current 26 are added by M3+ (tables reference IDs; validators warn about missing items until then).

**Zombie flavor hooks:** each archetype/POI can list a zombie outfit set (police, medic, worker, inmate, soldier, firefighter) used by `ZombieDirector` when spawning near that lot. Greybox = tint; real outfits arrive in M12.

### Forests (dense + layered)
- **Canopy density function** (pure, deterministic, Burst-compatible, part of `TerrainComposer`): `density = biomeBase × clusterNoise(1/350 m, 3 oct) × moistureFactor × edgeFalloff × (1 − clearingMask)`. Forest biome cores reach **250–400 trees/ha**; edges thin out over 40–80 m; clearings (meadows) and old burn scars give natural openings. Swamps get sparse twisted trees, mountains get thinning conifers up to the tree line (~520 m).
- **Placement:** per tile, jittered-grid Poisson approximation with 4 m cells (cell skipped by density roll), species-specific min spacing, size classes (sapling 15 %, young 35 %, mature 50 %) as width/height scale bands. Same masks as today (roads, rivers, lots, fields, water), plus **trails**.
- **Species (greybox now, art in M12):** pine, spruce, fir, birch, oak, beech, maple, dead snag, swamp willow; per-biome species weights in `BiomeDefinition` (extended: `speciesWeights`, `densityRange`, `undergrowthDensity`, `grassDensity`).
- **Undergrowth layer:** bushes, saplings, ferns, deadfall logs, stumps, boulders via a new `VegetationScatterProvider` (`ITileContentProvider`): rendered with GPU instancing (`Graphics.RenderMeshInstanced` per tile batch), **colliders only for logs/boulders and only within ~60 m of a player** (pooled). Ferns/bushes have no colliders but slow movement slightly and add rustle noise when passed through (hooks for M3/M4).
- **Grass detail:** Terrain detail layers (instanced mesh details) by biome and splat, excluded from roads/lots/water; `detailObjectDistance` ≈ 100–120 m, density scaled by quality setting.
- **Trails:** a new `RoadClass.Trail` (1.5–2.5 m, splat-only footpaths) connecting remote sites, hamlets, campgrounds and lookouts through forests; trees and undergrowth are masked along trails (also the future routes for bikes/ATVs in M7).
- **AI & gameplay:** perception queries sample the same density function along the sight ray (no raycasts against bushes): dense forest reduces zombie/animal sight range and increases player stealth; open clearings do the opposite. Vehicles (M7) are blocked by mature trunks but can flatten saplings/bushes (stretch).
- **Performance:** tree LODGroups (LOD0–LOD2) + Terrain billboards beyond 120–150 m, `treeDistance` 900 m (quality-scaled), max ~25k tree instances per tile; budget check: client load radius with 9–16 tiles ≤ 250k trees total and ≤ 3 ms CPU for vegetation culling. Server never renders vegetation; it keeps tree colliders only within `serverLoadRadius` tiles.
- **Persistence:** forests are a pure function of seed + layout (nothing stored); felled trees and cleared undergrowth (M6) are saved as per-tile removal sets.

### Networking & persistence
- `WorldLayoutService` (server): when the world starts, loads `Worlds/{name}/layout.dalayout` if present (so **existing worlds keep their layout after generator updates**). Otherwise it generates on a worker thread and saves. It computes `contentHash` (xxHash64/FNV-1a 64 over the uncompressed bytes).
- `WorldState` gains `NetworkVariable<ulong> _layoutHash` and `NetworkVariable<int> _layoutSize`. It only calls `WorldGenerator.Initialize(layout)` once a layout with a matching hash is available locally.
- `WorldLayoutSync`: the client checks `LayoutCache` (`persistentDataPath/LayoutCache/{hash}.dalayout`). On a miss, it sends `RequestLayoutRpc` and the server streams chunks via `CustomMessagingManager` named message `DA_LayoutChunk`. Chunk size stays ≤ the UnityTransport `MaxPayloadSize` minus header, using `NetworkDelivery.ReliableFragmentedSequenced`, with a few chunks per frame so other traffic isn't starved. The client reassembles, verifies the hash, caches, then initializes. Progress is raised through `GameEvents` for the loading UI.
- Host/single player: same service, no transfer. Dedicated: same as host.
- `PlayerSpawnManager` already waits for the world. The local player stays frozen or hidden on clients until `WorldGenerator.IsInitialized` and the tile under them is built (reuse `WorldStreamer.IsReadyAt`).
- Save compatibility: M1 save folders without `layout.dalayout` regenerate a layout from their seed (player positions are re-validated with a safe-spawn fallback).

---

## Implementation Steps

### Part M2a – Playable core

**A0 – Layout data model & serialization** (Dependency: M1)
1. Create `Layout/WorldLayout.cs` with all structs above, plus the extended `SettlementData` (bounds, yaw, entrances) and `LotData` (size, seed, kind).
2. `LayoutSerializer` (BinaryWriter/Reader + `DeflateStream`, explicit field order, `FormatVersion`), `LayoutHash` (64-bit), `LayoutCache` (read/write by hash).
3. EditMode tests: round-trip equality, hash stability, version mismatch rejected.

**A1 – Base height grid** (Dependency: A0)
1. `LayoutGrid` (cell size 32 m, index helpers, world↔cell) and a Burst `BaseHeightJob` sampling `WorldNoise.NaturalHeight` with `legacyNoiseLakes` off.
2. Add `legacyNoiseLakes` (default false) to `WorldGenSettings`/`WorldGenParams` and skip the lake term in `NaturalHeight` when off.

**A2 – Hydrology** (Dependency: A1)
1. `HydrologySettings` SO (thresholds, width/depth curves, lake min depth and area, carve profile).
2. `PriorityFlood` (min-heap, epsilon), `FlowRouting` (D8 + accumulation), `LakeExtractor` (fill-depth regions → outline via marching squares + surfaceY), `RiverExtractor` (trace, merge at confluences, Chaikin smoothing, 8 m resample, monotonic surface).
3. EditMode tests: rivers are monotonic downhill and every river ends at sea, a lake or another river; determinism (same seed → identical layout hash); no river crosses the ocean border.

**A3 – Terrain composition & water** (Dependency: A2)
1. `LayoutNative` + `LayoutSpatialIndex` (64 m buckets) built from `WorldLayout` in `WorldGenerator.Initialize(WorldLayout)`. The old `Initialize(seed,size)` becomes a thin path that builds a layout locally (editor/tests).
2. `TerrainComposer.Height/Surface`, then update `HeightmapJob`/`SplatmapJob` to take `LayoutNative` (river banks → Mud/Sand, roads by class, fields). Remove the O(n) road loop.
3. `TerrainTile.PlaceTrees` uses `TerrainComposer.Surface` masks (roads, rivers, lots, fields) instead of `IsNearRoad`/`GetSettlementAt`.
4. `Water/WaterMeshBuilder` builds river ribbons and lake polygons (triangulated outline) per tile, using the existing `waterMaterial`. The ocean plane stays in `WorldState`.
5. `Streaming/ITileContentProvider` (`OnTileBuilt(Vector2Int)`, `OnTileUnloading(Vector2Int)`). `WorldStreamer` iterates registered providers (stamper, water, roads) instead of the hard-coded `_stamper`.
6. Update `WorldGenerator` queries: `HeightAt`, `SlopeAt`, `BiomeAt` (rivers/lakes → `Lake` biome), `IsUnderwater` (sea **or** lake/river surface), `BaseTemperatureAt`.

**A4 – Settlement site selection** (Dependency: A2)
1. `SettlementDensityProfile` SO with the dense defaults, and `NameParts` SO + `NameGenerator` (prefix/suffix lists, unique names).
2. `SiteSelector`: suitability per cell (flatness over the settlement footprint radius, height above water, river proximity bonus for towns/cities, coast and mountain penalties, distance to the world edge). Placement in type order with per-type min spacing, plus a fallback relaxation if counts aren't met.
3. EditMode test: counts within the profile ranges for 5 seeds; no settlement in water; min spacing respected.

**A5 – Road network & simple crossings** (Dependency: A3, A4)
1. `RoadSettings` SO (widths, grades, costs, discount, bridge cost).
2. `RoadGraphBuilder` (MST + RNG extra edges + connector edges by class), `RoadPathfinder` (A* on the cost grid, reuse discount), `RoadSpline` (smoothing/resampling), `RoadGrading` (class max grade, corridor blend), `CrossingBuilder` (ford/culvert vs simple beam bridge records).
3. `RoadMeshBuilder` (ITileContentProvider): ribbon meshes per tile for Highway/Secondary/Street with MeshColliders on the `Terrain` layer (or a new `Road` layer included in the NavMesh layer mask). Simple greybox bridge meshes.
4. Terrain grading and splat via `TerrainComposer`.
5. EditMode tests: every settlement except Remote is reachable from city 0 via the road graph; graded slopes ≤ class max + tolerance; roads never enter lakes or the ocean.

**A6 – Settlement layouts & lots** (Dependency: A5)
1. `SettlementLayouter` per type (grid/ribbon/cluster/yard/single) and `LotSubdivider` (recursive OBB split, frontage to a street). Outputs lots, `FlattenRect`s, local `Street` roads, field rects and entrance points (where the external road meets the bounds).
2. Building choice per lot: zoning → weighted archetype (`allowedIn`, footprint fits lot) or a required special prefab. Set `lot.seed = hash(seed, settlementId, lotIndex)`. Compute `zombieBudget` and `lootTier` from the profile.
3. Replace `WorldGenerator.PlanSettlements/LayoutTown` with `WorldLayoutBuilder` (stages 0–5).
4. EditMode tests: lots don't overlap each other, roads or rivers; every lot touches a street; layout hash is deterministic.

**A7 – Runtime building generator** (Dependency: A6; can run in parallel with A5/A6 once the A0 types exist)
1. `GreyboxMeshKit` (port of `PrefabSetup.Builder` geometry into the World assembly, mesh output into per-material lists). Refactor `PrefabSetup` to use it.
2. `BuildingArchetype`, `RoomType`, `BuildingKit` SOs. `FloorPlanner` (footprint → BSP rooms following the program; stairwell reserved for multi-floor), `OpeningPlacer` (spanning tree of interior doors + extra loops, front door facing the street, back door, windows on exterior walls), `Furnisher` (socket placement along walls per `RoomType` rules, clearance checks), `BuildingGenerator` (assembles and combines meshes, BoxColliders, LODGroup with an exterior shell LOD at > 250 m, interior props culled).
3. `BuildingFactory`: picks a prefab (`BuildingCatalog`) or generated building, time-sliced queue (`Pump(budgetMs = 4)`), then assigns stable IDs in the same way as `SettlementStamper.AssignStableIds`.
4. Editor setup: `PrefabSetup` creates the socket prefabs (`Prefabs/Sockets/*`, each a `Door`/`LootContainer` configured with its loot table, `SleepSpot` bed, entrance sign). `WorldAssetsSetup` creates the archetype/room/kit assets and the new loot tables via `DataAssetsSetup`.
5. EditMode tests: same seed → identical mesh vertex count, socket count and order; every room is reachable from the front door (door graph connectivity); doors ≥ 0.9 m wide; no socket overlaps a door swing.

**A8 – Streaming, NavMesh & zombie integration** (Dependency: A3, A7)
1. Rework `SettlementStamper` as an `ITileContentProvider`: a settlement activates when **any** tile overlapping its bounds is built and a focus is within `activationRadius`. Lots are enqueued to `BuildingFactory` nearest-first and the settlement deactivates when all its tiles unload. Keep the `SettlementSpawned/Despawned/NavMeshReady` events (ZombieDirector depends on them).
2. NavMesh (server): **256 m chunked `NavMeshSurface`s** covering settlement bounds + margin, baked async only when a player is within the activation radius. `NavMeshReady` fires per settlement when its chunks are done.
3. `ZombieDirector`: activation by distance to settlement **bounds** (not center). Spawn at lots near the closest player (within 120 m) instead of a random lot. Budget per type from the profile. Save format unchanged (keyed by settlement id).
4. `LootContainer` tier lookup unchanged (`GetSettlementAt` now uses bounds). `GameUIController` location label unchanged.
5. `WorldGenerator.FindSpawnPoint`: rural spawn 300–900 m from the nearest town, near a road, never inside a city.

**A9 – Layout replication & persistence** (Dependency: A0, A6)
1. `WorldLayoutService` (server: load from save or generate on a worker thread → hash → ready event). `WorldState`: layout hash/size NetworkVariables, and initialization waits for the local layout.
2. `WorldLayoutSync` (named messages, chunking, progress, retry on timeout, hash verify) + `LayoutCache`.
3. `SaveManager`: write/read `layout.dalayout` in the world folder. M1-save fallback.
4. `GameEvents`: `LayoutProgress(stage, progress01)`, and a loading UI hook in the existing menu/HUD controllers.

**A10 – Editor tooling** (Dependency: A6)
1. `WorldPreviewWindow`: a "Generate Layout" button using `WorldLayoutBuilder`, overlays (rivers, lakes, roads by class, settlements by type with names, lots at high zoom), per-stage timing, settlement counts, and PNG export.
2. Move the render logic into a runtime `Map/WorldMapRenderer` (shared with the dev map overlay).
3. `Dead Alive/Setup/*` menus: create all new assets; `SceneSetup` regenerates the World scene with the new providers wired up.

**A11 – UI, polish & perf** (Dependency: A8, A9)
1. Loading progress UI, `Map` input action + dev map overlay (UI assembly), settlement entrance signs.
2. Perf pass: layout gen < 3 s on the server (dense), tile build main-thread work < 8 ms per frame, building factory ≤ 4 ms per frame, 60 FPS walking through a city with 30 zombies.
3. Update the EditMode world-gen determinism tests to use `TerrainComposer` with a layout.

**A12 – Dense, layered forests** (Dependency: A3, A5; can run in parallel with A7–A9)
1. Extend `BiomeDefinition` (`densityRange`, `speciesWeights`, `undergrowthDensity`, `grassDensity`, `treeLine`) and `WorldGenSettings` (cluster/clearing noise params, tree prefab list with species + size class); new greybox tree prefabs (pine, spruce, fir, birch, oak, beech, maple, dead snag, willow) with LODGroups and trunk-only capsule colliders; regenerate via `WorldAssetsSetup`.
2. `TerrainComposer.ForestDensity(x, z)` (Burst) + use it in `TerrainTile.PlaceTrees` (4 m jittered grid, species spacing, size classes). Move tree placement into a Burst job (candidate generation + masks) with the main thread only filling `TreeInstance[]`.
3. `RoadClass.Trail` in the road network (A5 extension): connect remote sites/campgrounds/lookouts and some hamlet pairs through forest with low-cost A* (slope-tolerant), splat-only, masks trees and undergrowth. Layout format version bump (+ round-trip test update).
4. `VegetationScatterProvider` (`ITileContentProvider`): deterministic undergrowth per tile (bushes, saplings, ferns, logs, stumps, boulders) rendered with GPU instancing; pooled colliders for logs/boulders near players; removal-set hook for M6.
5. Grass detail layers on terrain tiles (detail prototypes per biome; density from splat/biome, masked like trees).
6. `VegetationQuery.SightOcclusion(from, to)` (samples density along the ray) for zombie/animal perception and player stealth; `ZombiePerception` uses it.
7. Map renderer: forest canopy tint; World Preview overlay for density.
8. Tests: EditMode – density within 250–400/ha in sampled forest cores, < 40/ha in plains, no trees on roads/trails/lots/water, determinism per tile; perf autotest – fixed flight path through forest at 60 FPS, vegetation CPU ≤ 3 ms.

**A13 – Building catalog, second wave** (Dependency: A7)
- A7 ships the first wave of generated archetypes (houses, bungalow, duplex, row houses, apartment block, mobile home, cabin, convenience store, supermarket, hardware, pharmacy, diner, office, warehouse, factory hall, farmhouse, barn, machine shed).
1. Generator features: L/U/T footprints and wings, double-loaded corridors with repeated room modules, up to 8 floors (stairwell + elevator shaft), large-span halls with trusses, attached row lots, service-bay/barn openings, locked special rooms (vault/armory/back room), roof variants (parapet/gable/hip/sawtooth), facade materials, porches/balconies/fire escapes, yard/parking dressing.
2. Remaining generated archetypes: apartment tower, mansion, hunting lodge, stable, chicken coop, greenhouse, farm stand, clothing store, bar, bank, motel, hotel, post office, library, town hall, church + cemetery, daycare, workshop, storage depot, cold storage, campground buildings, ranger station.
3. `BuildingDistribution` SO + layouter support for required sets, superblocks and the special site kinds (trailer park, campground layouts generated here; the others in B7/B8).
4. Expanded room types, socket prefabs and the ~35 loot tables (validators allow not-yet-existing items with a warning).
5. Zombie outfit-set hook per archetype (tint in greybox).
6. Tests: every archetype generates for 20 seeds without errors, all rooms reachable (door graph), stairwells connect all floors, corridor buildings have ≥ 2 exits, required sets present in every city/town of 5 seeds.

### Part M2b – Crossings, roadside & POI library

**B1 – Proper bridges** (Dependency: A5): types by span (culvert < 6 m, beam ≤ 40 m, truss/arch > 40 m), piers spaced by span, approach ramps, guard rails, deck colliders; NavMesh coverage across decks; road A* bridge-angle constraint refined.

**B2 – Intersections** (Dependency: A5): junction detection (T, X, merge), junction pad meshes with clean edges, city roundabout option, stop signs, center-line breaks.

**B3 – Tunnels (feature flag `enableTunnels`, default off until stable)** (Dependency: A5): A* tunnel edges through cells where going around or over exceeds a cost ratio; portals with `TerrainData.SetHoles`, tunnel tube mesh + colliders, interior darkness; streaming of both portal tiles.

**B4 – Roadside content** (Dependency: A5, A8): `RoadsideProp` placements in the layout. Car wrecks (greybox, lootable trunk/glovebox containers via sockets), abandoned traffic jams on highways near cities, police roadblocks at town entrances, military checkpoints at city entrances (tier 3 loot), guard rails on steep sections, road signs with settlement names and distances. New loot tables: `Car_Trunk`, `Car_Glovebox`, `Roadblock_Police`, `Checkpoint_Military`.

**B5 – POI library** (Dependency: A6, A7, A13): `PoiDefinition` SO (prefab or archetype, placement rules: biome, slope, near road/river/coast/forest, min spacing, count range, tier, zombie budget, outfit set). Handmade greybox POIs (~20): gas station, auto repair shop, gun store, car dealership, school, clinic, police station, fire station, radio station, radio/cell tower, fire lookout tower, grain silo + elevator, windmill/water tower, lighthouse (coast), fuel depot, sports field, playground/park sets, military checkpoint, helicopter crash site (static; dynamic in M10). New loot tables as listed in the catalog.

**B7 – Infrastructure sites with terrain features** (Dependency: A2, A5, A13)
1. **Railway:** one main line (plus 1–2 branches) connecting both cities and 2–4 towns: A* on the cost grid with a much stricter grade (≤ 2.5 %) and large curve radius, graded corridor via `TerrainComposer` (new `RailPath` in the layout, format bump), rail ribbon/sleeper meshes per tile, level crossings with roads, rail bridges (B1 types), short tunnels when `enableTunnels`. Train stations (POI) + rail yards (freight wagons as lootable containers, `Rail_Freight`) in cities/towns on the line; derailed train set pieces along the line.
2. **Harbor:** for a coastal town (or a new coastal hamlet), flatten a waterfront strip, piers/docks meshes extending over the sea, cranes, container stacks (lootable `Harbor_Container`), warehouses, boats as props (M8 stretch: usable boats).
3. **Dam:** at the outflow of the largest lake on a river: dam wall mesh across the valley, spillway, control building (M9 hydro-power hook), raises/keeps the lake level (hydrology stage adds the dam before river extraction).
4. **Quarry:** terraced pit carved into a mountain foot (negative `FlattenRect` terraces), crusher/conveyor props, office, haul road (Dirt).
5. **Lumber mill / lumber camp:** at a forest edge: log piles, saw building, cleared yard; logging roads (Dirt) into the forest with cut areas (stumps, tree removal masks from A12).
6. **Power plant & substation, water treatment plant:** near rivers/lakes; pylons along roads (prop line) feeding towns (visual + M9 grid hook).
7. Tests: railway grade ≤ 2.5 % and connected stations, harbor piers over water and walkable, dam spans the valley and lake level stays consistent, quarry terraces have no steep seams, lumber mill clearing masks trees.

**B8 – Large landmark POIs & special sites** (Dependency: A13, B5)
1. City landmarks (handmade, superblock): **hospital** (3–5 floors, wards, surgery, morgue, roof helipad), **shopping mall** (2 floors, atrium, anchor stores, parking), **prison** (walled compound, cell blocks, yard, guard towers, armory, gate – remote special site), **military base** (barracks, depot, motor pool, helipad, perimeter fence, checkpoints – tier 3), **stadium/sports field** (city outskirts).
2. Special-site layouts: trailer park, campground, harbor town, rail yard, lumber camp, quarry, prison, military base (density profile entries).
3. Environmental storytelling stubs (barricaded hospital entrance, overrun checkpoint, evacuation camp tents) as prop sets referenced by POIs (decay variants in M12).
4. Tests: every landmark navigable (NavMesh connectivity from entrance to all rooms), placement rules respected on 10 seeds, loot tiers correct.

**B6 – Integration & DoD pass** (Dependency: B1–B5, B7, B8): tuning, perf re-check (dense forests + full catalog in a city), MPPM multiplayer verification, documentation update of this plan's status section.

---

## Verification & Testing (M2)

**EditMode tests (new files in `Tests/EditMode/`: `LayoutTests.cs`, `HydrologyTests.cs`, `RoadTests.cs`, `SettlementLayoutTests.cs`, `BuildingGeneratorTests.cs`)**
- Layout serialization round-trip; hash stable across runs; format version guard.
- Determinism: same seed + settings → identical `contentHash` (5 seeds); different seeds differ.
- Hydrology: monotonic surface downstream; valid outlets; lakes have positive depth; no water at spawn points.
- Sites: counts within dense profile ranges; spacing; no settlement in water or on slopes > 12°.
- Roads: connectivity of all non-remote settlements; max grade per class; no road in lakes/ocean; every river crossing has a crossing record.
- Lots/buildings: no overlaps; street frontage; door-graph connectivity; deterministic socket order (stable IDs).
- Terrain: tile seam heights match with layout carving (tiles (0,0), (7,7), (15,15)); `TerrainComposer.Height` equals the jobified heightmap sample.
- Perf guard test: full layout generation for seed 1234 < 5 s in the editor (logged; soft-fail warning above 3 s).

**PlayMode / multiplayer checks**
- Host start → layout generated → player spawns rurally near a road; tiles stream with rivers, lakes, roads and buildings.
- Multiplayer Play Mode (2 players): client downloads the layout (progress shown); hash matches; doors and containers in a **generated** building sync between both; a second join uses the cache (no download).
- Corrupt the cache file → client re-downloads (hash mismatch handled).
- Save & quit → reload → identical layout loaded from `layout.dalayout` (no regeneration) and container state preserved.
- Dedicated server run with `-server -seed 1234 -port 7777`; client joins and sees an identical world.

**Manual checks / edge cases**
- Follow a river from source to sea: no uphill water, no floating water surface, banks blend.
- Drive-ready roads: walk a highway across a bridge; no gaps between ribbon mesh and terrain at tile seams; no trees on roads.
- City: walk downtown; building generation never hitches > 16 ms (Profiler); interiors enterable, stairs climbable, every room reachable.
- Zombies spawn near you in a large city (not only at the center), path through streets, can't pass closed doors.
- World preview: 10 random seeds produce plausible maps (no failed placements; warnings logged when the profile is relaxed).

**Definition of done for M2a:** start a new world, see rivers running to lakes and the sea, walk through **dense, layered forests with clearings and trails**, follow a road from a farm to a hamlet to a town to a city, loot procedurally generated buildings of **~40 generated types** (houses, apartments, towers, motels, schools-wings, shops, pharmacies, banks, libraries, churches, warehouses, factories, farm buildings…), find each town's required set (police/clinic/school/church/gas station/store), fight zombies across the city, cross rivers via fords or simple bridges, save and reload with an identical world, and have a second player join and download the same layout – at 60 FPS.

**Definition of done for M2b:** proper bridges and intersections, roadside wrecks and roadblocks with loot, ~20 handmade POIs and the landmark sites (hospital, mall, prison, military base, stadium), a railway with stations and rail yards, a harbor, a dam, a quarry and a lumber mill, and optional tunnels behind a flag, all verified in multiplayer.

---

# GitHub Upload — Current Task

## Project Overview
- Game Title: Dead Alive.
- High-Level Concept: Existing open-world zombie survival project; this task publishes its current source project to GitHub without implementing additional gameplay milestones.
- Players: Existing single-player and online multiplayer design, unchanged.
- Inspiration / Reference Games: Existing references above, unchanged.
- Tone / Art Direction: Existing grounded greybox-first direction, unchanged.
- Target Platform: Windows 64-bit; existing dedicated-server plans unchanged.
- Screen Orientation / Resolution: Landscape, 1920×1080 reference, unchanged.
- Render Pipeline: Existing URP PC_RPAsset, Unity 6000.6.0f1.
- Destination selected by user: `https://github.com/Tsars-hub/survival-game.git`.
- Visibility selected by user: Public. Verify actual repository visibility and write access before publishing; do not silently change an existing repository's visibility.

## Game Mechanics
### Core Gameplay Loop
No gameplay changes. Upload the existing project so it can be backed up and collaborated on through GitHub.
### Controls and Input Methods
No control or Input System changes.

## UI
No game UI changes. Use Git/GitHub tooling for publication. Authentication, if required, must be completed by the user through a trusted GitHub browser or credential-manager flow; never request tokens or passwords in chat or store credentials in project files.

## Key Asset & Context
- Project root: `F:/projects/survival/Open world survival game`.
- Read-only inspection found no `.git` repository, `.gitignore`, or `.gitattributes` at the root.
- Commit `Assets/` including all necessary `.meta` files, `Packages/manifest.json`, `Packages/packages-lock.json`, and `ProjectSettings/`.
- Include the existing plan documentation. Review its content before public publication.
- Root generated folders observed: `Library/`, `Logs/`, `Temp/`, `UserSettings/`, `UIElementsSchema/`; exclude them.
- Force Text serialization and Visible Meta Files are already configured; no setting changes needed.
- No current Assets files at or above 50 MiB were found. Git LFS is not required by the observed file sizes; reassess the full commit candidate set before staging.
- New root `.gitignore`: standard Unity ignores plus generated IDE files, builds, local saves/cache, crash dumps, environment files and credential material. Do not ignore Unity `.meta` files globally or remove required project assets.
- New root `README.md`: project summary, exact Unity version, project-opening instructions and Bootstrap scene path. No new software license without the user's selection.
- Root `.git/`: initialize only after approval. Do not modify gameplay scripts, scenes, prefabs or packages.
- Perform read-only dependency/impact inspection for any Unity asset that would need changes; no such edits are planned for this upload.

## Implementation Steps
1. **Verify local tooling and destination** (Dependency: approval).
   - Check Git availability, current filesystem state, GitHub authentication and write permission for the selected repository.
   - Inspect remote refs/default branch and actual visibility. Determine whether it is empty or already has commits.
   - If missing or inaccessible, stop and ask the user to create the repository or complete authentication. Do not create a different destination.
2. **Review publication safety** (Dependency: Step 1).
   - Inspect all candidate tracked files for tokens, private keys, passwords, machine-specific paths and sensitive server/config data without displaying secrets.
   - Review third-party asset/package redistribution rights, embedded packages and registry credentials. Public publication requires rights to every included asset; stop for user decisions where ownership/license is uncertain.
   - A filename scan did not report credential-like filenames, but this is not a content-level security audit.
3. **Prepare repository files** (Dependency: Step 2).
   - Add root `.gitignore` with Unity-generated/local-file exclusions and root `README.md` with setup instructions.
   - Preserve all existing project content. Verify excluded patterns do not omit necessary assets, configuration or package lockfiles.
   - Recheck all candidate file sizes. If necessary, propose Git LFS for relevant binary asset types before committing; do not add blanket LFS patterns or silently omit large required files.
4. **Initialize and stage safely** (Dependency: Step 3).
   - For an empty remote, initialize local Git on `main` and set `origin` to the selected URL.
   - If the remote is nonempty, fetch and inspect its history and files first. Use a compatible import branch/history strategy; stop for conflicts or ambiguous overwrite choices. Never force-push or overwrite remote history.
   - Stage only reviewed project files and repository documentation. Inspect `git status`, staged file list, ignored files, diff and credential scan results before committing.
   - If Git author identity is missing, ask the user for their chosen name/email; do not invent identity or alter global Git configuration.
5. **Commit and upload** (Dependency: Step 4).
   - Create a descriptive initial/import commit and push the agreed branch with upstream tracking.
   - Do not include build outputs, generated caches, runtime saves or credentials.
   - If pushing to a new import branch instead of the default branch is needed, report it and offer a pull request; do not claim the default branch was updated.
6. **Verify and report** (Dependency: Step 5).
   - Compare the local commit SHA with the remote branch ref, verify expected project folders appear remotely, and inspect repository visibility.
   - Report repository URL, branch, commit and any remaining warnings. Only claim upload success after confirmed push and remote-ref verification.

## Verification & Testing
- `git status --short`: no unexpectedly untracked or modified deliverable files after commit; ignored generated files remain local.
- `git ls-files`: contains Assets with required metadata, Packages manifests/lockfile, ProjectSettings and README; excludes Library, Temp, Logs, UserSettings, UIElementsSchema, local credentials and save/cache data.
- Review staged content and file sizes before push; resolve GitHub file-size limits before publishing.
- `git ls-remote origin refs/heads/<uploaded-branch>` must match the uploaded local commit SHA.
- Confirm public visibility matches the user's selection; if actual visibility differs, report and seek authorization before changing it.
- Optional clean-clone verification outside the original project: confirm the expected Unity version and package manifests, open Bootstrap, and check that references survive. Opening a clone can require package/network access and time; report if this check is not performed.
- No gameplay tests or builds are required solely for repository publication; do not report previously documented tests as newly executed.

**Definition of done:** The reviewed, redistributable Unity source project is pushed to the selected GitHub repository, remote commit verification succeeds, and the user receives the branch and repository link. No destructive Git operations or gameplay changes.
