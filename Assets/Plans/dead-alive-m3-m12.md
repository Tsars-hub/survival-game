# Dead Alive – Milestones M3–M12 (detailed plan)

> Companion to `Assets/Plans/dead-alive-roadmap-and-m1.md` (roadmap, M1 and M2 plans).
> Order: **numbered, phased** (each milestone = **a) playable core** + **b) expansion**). Cross-cutting tracks (saves, security, performance, tests) run in **every** milestone instead of being left for M11/M12.

## Decisions taken with the user
| Topic | Decision |
|---|---|
| Scheduling | Numbered order M3 → M12, each split into a playable core (a) and an expansion (b). Every phase ends playable and tested. |
| Vehicle / cart / trailer networking | **Driver-authoritative**: ownership moves to the driver on entering; the server validates speed, teleports, collision damage and fuel use; empty vehicles return to server ownership and sleep. Others interpolate. |
| Character progression | **Use-based skills + recipe books/magazines** (introduced in M3, extended by every later milestone). |
| Zombie bite | **Treatable infection** by default (server option: `None` / `Treatable` / `Lethal`). |
| Final art | **AI-generated + custom** assets behind the existing prefab/ScriptableObject hooks (pipeline set up early, bulk replacement in M12). |

## Prerequisite: finish M2
M3 starts after **M2a** (A7–A13) is done: procedural buildings + sockets (first and second archetype waves, required building sets), multi-tile settlement activation + chunked NavMesh, server-sent layout + persistence, editor preview, loading UI, and **dense layered forests with trails**. **M2b** (bridges, intersections, roadside wrecks, POI library, **railway/harbor/dam/quarry/lumber mill**, **hospital/mall/prison/military base**) can run in parallel with M3a because it only touches World code and data. The M2 resume point is in the roadmap file.

## Hooks from dense forests and the expanded building catalog
| Milestone | Uses |
|---|---|
| M3 | Library/school/bookstore loot carries **skill books and recipe magazines**; pharmacies, clinics and the hospital carry the medical tiers (antivirals only in hospitals/military); bank vaults, gun stores and armories use the **lock system** (keys, lockpicks, forcing); restaurants/diners have stoves and pro kitchens for cooking; forest undergrowth gives sticks/kindling for campfires. |
| M4 | Forest density drives **wildlife habitat** (deer/boar/wolves in dense cores, rabbits/foxes at edges and clearings), foraging spawns use undergrowth (berries, mushrooms, herbs), **sight occlusion** from vegetation applies to animals; seasonal leaf/needle variants per species; snow load on dense canopies (cosmetic). Fire lookout towers and ranger stations give map reveal + weather radio. |
| M5 | Police stations, gun stores, prisons and military bases are the ammo/weapon tiers; dense forests make long-range firearms less dominant (occlusion), favoring shotguns/bows; hunting lodges hold hunting rifles. |
| M6 | **Tree felling** at real forest density (logs → planks at the lumber mill or workbench), clearing undergrowth for building sites (per-tile removal sets from A12); hardware stores and lumber yards supply nails, tools, sheet metal; quarry gives stone/gravel for higher material tiers. |
| M7 | Car dealerships, auto repair shops and fuel depots are the vehicle/parts/fuel sources; gas stations need power or hand pumps; **trails and logging roads** are the offroad routes through dense forest; bicycles and motorcycles fit trails. |
| M8 | Rail yards and harbors offer heavy cargo (containers, freight) to winch/tow; lumber mill logs are hauling targets; harbor boats are the boat stretch goal. |
| M9 | Greenhouses, farm stands, silos and barns support farming; power plant, substation, dam control building and water treatment plant are late-game **grid restoration** objectives (server option: restoring the plant re-powers a town grid). |
| M10 | Prison breakout and military base fall as events (inmate/soldier zombie hordes), wildfires spread through **dense forest cores** much faster (fuel density from the canopy function), derailed trains and harbor fires as event sets, evacuation camps at stadiums/hospitals. |
| M11 | Landmark POIs (hospital, military base, prison) as PvP hot zones / optional safe zones in server config. |
| M12 | Art manifest gains: 9 tree species × 3 size classes × seasonal variants, undergrowth set (~25 meshes), building kit families per facade type (siding, brick, concrete, corrugated metal) and per category interior props (~300 props), landmark POI hero assets; GPU-instanced vegetation shaders with wind; HLOD/impostors for forests seen from mountains. |

---

# Project Overview (M3–M12 delta)
- **Game:** Dead Alive – first-person (optional third-person) open-world zombie survival in a procedurally generated 8×8 km region; solo (local host) or co-op/PvP on dedicated servers (NGO, server-authoritative).
- **What M3–M12 add:** deep survival and medicine, weather/seasons/wildlife, firearms, crafting and base building, vehicles, carts/trailers/winches, power and farming, a living world with hordes and events, production-grade server operations, and the final art/performance pass.
- **Target:** PC (Windows 64-bit) + Dedicated Server (Windows/Linux), URP (`PC_RPAsset`), Unity 6000.6.0f1, 1920×1080 reference.
- **Art direction:** grounded, semi-realistic, bleak. Greybox until M12; AI-generated + custom assets replace placeholders through the existing `ItemDefinition.worldPrefab`, `BuildingKit`, `ZombieDefinition`, etc.

### Current project facts that shape this plan (investigated)
- Assemblies: `DeadAlive.Core`, `World`, `Gameplay`, `Networking`, `UI`, `Editor`, `Tests.EditMode`. **World cannot reference Gameplay.**
- Items: `ItemDefinition` (category, tags, size, weight, condition, consumable `ConsumableEffect`, equip slot + container, melee stats, charge, `insulation` stub); `ItemInstance` (uid, defIndex, count, condition, charge) + flat `ItemSaveData`/`ContainerSaveData` (nested containers via parent index).
- Survival: `SurvivalStats` (7 `StatType`s as individual NetworkVariables), `StatusEffect` SOs (Bleeding, BloodLoss, Starving, Dehydrated, Exhausted, Hypo/Hyperthermia, Overweight), `SurvivalConfig`; `ConsumableEffect.sicknessChance` is an M3 hook.
- Interaction: `IInteractable`, `PlayerInteractor`, `Door` (deterministic locked chance + forced bit), `LootContainer`, `SleepSpot`, `WorldObjectStates` (state by stable ID, `ISaveable`).
- AI: `Zombie`, `ZombieDefinition`, `ZombieDirector` (per-settlement abstract budget).
- Persistence: `SaveManager` (world.json keyed blobs from `SaveRegistry` `ISaveable`s + per-player files), `SaveSystemPaths`.
- Server config: `ServerSettings.Data` (seed, world name/size, day length, start hour, zombie/loot/survival multipliers, corpse despawn, loot respawn, pvp, maxPlayers, autosave).
- UI: UI Toolkit (`GameUI.uxml`, `MainMenu.uxml`, `DeadAlive.uss`) driven by `GameUIController`, `InventoryView`, `ItemDragManipulator`.
- Input: generated `InputSystem_Actions` wrapper in Gameplay; `PlayerInputHandler` blocks gameplay while `UiFocus.HasFocus`.
- **Enter Play Mode Options disable Domain + Scene Reload** → automated Play Mode tests need a runtime test runner (track T5).

---

# Cross-cutting tracks (run in every milestone)

**T1 – Save versioning & migration.** Add `SaveVersion` (int) to world/player/chunk files and a `SaveMigrator` chain (`v → v+1` functions) in Networking. Every milestone that changes a save format bumps the version and adds a migrator + round-trip test. Never break existing worlds silently; unknown future versions refuse to load with a clear message.

**T2 – Network budget & interest.** Each new replicated system declares its bandwidth class (per-tick, on-change, on-demand). From M3 on, large state (containers, building chunks, crops, power networks) replicates **only to clients in range** (NGO `CheckObjectVisibility` / custom per-client messages keyed by 256 m interest cells). Budget: < 20 KB/s per client steady state with 8 players; measured with the NGO Network Profiler at each milestone end.

**T3 – Server validation.** Every client request RPC validates: distance/line of sight, item ownership, cooldowns/rates, recipe/tool requirements, permissions. A shared `ServerGuard` helper logs and rate-limits violations (feeds M11 anti-cheat).

**T4 – Performance budgets** (checked with the Profiler at each milestone end): 60 FPS at 1080p on the reference PC in a city with 30 zombies + 9 tiles; main-thread spikes < 16 ms during streaming; server tick (50 Hz) < 8 ms with 8 players; GC alloc < 1 KB/frame in steady gameplay.

**T5 – Test harness.** EditMode tests for all pure logic (formulas, graphs, recipes, simulations). Add a runtime **`AutoTestRunner`** (Networking assembly, enabled with `-autotest <suite>` or a dev menu) that starts single player, runs scripted scenarios through the real game loop and writes `autotest-results.json`. It runs in standalone dev builds and in the editor without relying on domain reload. Every milestone adds scenarios.

**T6 – Data & IDs.** Every new SO type has a stable string `id`, a database asset and an editor validator (extending `ItemDatabaseValidator`). Loot tables, recipes and spawn tables reference IDs, never scene objects. Server config keys are added to `ServerSettings.Data` and `serverconfig.json` with defaults that keep old configs valid.

**T7 – Assemblies.** Medical, nutrition, skills and firearms stay in `DeadAlive.Gameplay` (tightly coupled to the player). Larger self-contained features get their own assemblies to keep compile times low: `DeadAlive.Wildlife` (M4), `DeadAlive.Building` (M6), `DeadAlive.Vehicles` (M7–M8), `DeadAlive.Power` (M9), `DeadAlive.WorldSim` (M10), `DeadAlive.Admin` (M11). Each references Core/World/Gameplay; UI references them.

**T8 – Item state extension (M3, used by all later milestones).** `ItemInstance` gains compact fields: `ushort freshness` (spoilage), `byte liquidType`, `ushort liquidMl`, `byte ammoType`, `ushort ammoCount`, `uint lockId` (keys), `byte quality`. Attachments, magazines-in-weapon, batteries-in-device and seeds-in-packet use the **existing nested-container mechanism** (items with `containerSize`), so no new structure is needed. `ItemSaveData` gains the same fields (T1 migrator).

**T9 – Asset pipeline (for the AI-generated + custom art decision).** From M3 on, every new item/building/creature ships with a greybox prefab **and** a `ArtSlot` entry (name, category, scale reference, poly/texture budget, style notes) collected in an `ArtManifest` SO. M12 bulk-generates against this manifest; earlier milestones may already swap hero assets.

---

# Game Mechanics

## Core gameplay loop evolution
| Milestone | Moment-to-moment | Session | Long-term |
|---|---|---|---|
| M3 | Treat specific injuries, manage food freshness, boil water, dress for temperature, pick locks | "I need antibiotics and clean water" runs | Skill growth, learning recipes from books |
| M4 | Read the weather, hunt/fish/forage, avoid wolves and bears | Planning around storms, nights and seasons | Preparing for winter |
| M5 | Gunfights with real ammo scarcity, noise trade-offs | Raiding police/military POIs | Weapon kits, attachments, cleaning |
| M6 | Craft, barricade, build | Gathering materials, fortifying | Bases, storage, defenses |
| M7 | Driving, repairing, refueling | Long trips between cities | Vehicle as mobile base |
| M8 | Towing, winching, hauling | Salvage and logistics runs | Moving entire stockpiles |
| M9 | Wiring, tending crops | Fuel/part runs for generators | Self-sufficient homestead ("solved state") |
| M10 | Reacting to events and hordes | Heli crashes, supply drops, convoys | A world that pushes back |
| M11 | – (infrastructure) | Clan raids, shared bases | Persistent community servers |
| M12 | – (feel) | – | Immersion and performance |

**Design rules kept from M1:** every need gets a **solved state through investment** (fridge + power → spoilage solved; rain collector + filter → water solved; greenhouse → winter food). Risk scales with reward. No modal pauses in multiplayer.

**Engagement (MDA/SDT):** M3–M5 deepen **Challenge** and **Competence** (skills, medicine, weapon mastery); M6–M9 deliver **Expression/Autonomy** (settler, nomad, vehicle-dweller playstyles); M10 adds **Discovery** (events); M11 strengthens **Fellowship** (groups, shared bases); skills + books create co-op role splits (medic, mechanic, farmer, gunsmith).

## Controls and Input Methods (additions to `InputSystem_Actions`)
| Action | KB/M | Gamepad | Milestone | Notes |
|---|---|---|---|---|
| Health panel | H | D-pad down (hold) | M3 | Opens body/medical tab of the inventory screen |
| Lean left / right | Q / E-alt (Alt+Q/Alt+E) | – | M5 | Peeking in combat |
| Reload | R | X (tap) | M5 | Already used for "rotate" inside the inventory UI map only (no conflict: different action map) |
| Fire mode | B | D-pad left | M5 | |
| Inspect / check ammo | T (hold) | – | M5 | |
| Crafting tab | C (in inventory) / Tab→Crafting | – | M6 | Tab inside inventory screen; crouch stays C in gameplay map |
| Build mode | N | D-pad right (hold) | M6 | Ghost placement; LMB place, RMB cancel, R rotate, wheel cycle pieces |
| Vehicle: throttle/brake/steer | W/S/A/D | RT/LT/LS | M7 | Separate `Vehicle` action map |
| Handbrake / horn / lights / engine | Space / H / L / I | A / LS click / D-pad up / Y | M7 | |
| Change seat / exit | F1–F4 / F | – / B | M7 | |
| Attach / detach hitch, winch | G / J | – | M8 | Context interactions |
| Map | M | Select (hold) | M2 → M4 | Paper map item from M4 (see UI) |
| Radio PTT | V-alt (Caps Lock) | – | M10 | In-game radio (text/voice optional M11) |
| Admin console | ` (backquote) | – | M11 | Admins only |

New action maps: `Vehicle` (M7), `Build` (M6). `PlayerInputHandler` switches maps by mode; gamepad bindings kept secondary.

---

# UI
All new screens use UI Toolkit (existing `GameUI.uxml` / `DeadAlive.uss` conventions, `GameUIController` binding by events).

**M3 – Health tab (inventory screen, H)**
```
┌ HEALTH ─────────────────────┬ CONDITIONS ─────────────────────┐
│        ( head )             │ ▸ Left arm: Deep wound (bleeding)│
│   [L arm][torso][R arm]     │   [Bandage] [Stitch*] (*needle)  │
│        [L leg][R leg]       │ ▸ Right leg: Fracture – splinted │
│  colored by worst condition │ ▸ Infection: mild ▮▮▯▯▯ 2d left  │
├─────────────────────────────┼──────────────────────────────────┤
│ Nutrition: Calories ▮▮▮▯  Protein ▮▮▯  Vitamins ▮▯  Sleep ▮▮▮▯ │
│ Body temp 36.4°C · Wetness ▮▯▯ · Clothing insulation 2.4        │
└──────────────────────────────────────────────────────────────────┘
```
**M3 – Skills/Books tab:** list of 8 skills with level bar and perks; read books (timed, interruptible).

**M4 – Paper map (item):** the `WorldMapRenderer` map with fog-of-war revealed by visiting; player marker only if a compass/GPS is carried. HUD gains a small weather/temperature readout and a wetness icon.

**M5 – Weapon HUD:** ammo count only when inspecting or with a "HUD level" setting; fire mode text; crosshair hidden while ADS. Inventory shows a weapon detail panel with attachment slots (drag mods onto slots).

**M6 – Crafting tab + build mode**
```
┌ CRAFTING ─────────────┬ Recipe: Wooden Barricade ─────────────┐
│ [Search…]             │ Needs: 4× Plank ✓  12× Nails ✓ Hammer ✓│
│ ▸ Building (12)       │ Station: none · Time 8 s · Carpentry 1 │
│ ▸ Tools (9)           │ Uses items from nearby containers ✓    │
│ ▸ Medical (6)         │ [Craft]  [Craft ×5]  queue: 2          │
└───────────────────────┴────────────────────────────────────────┘
Build mode HUD: piece name · material · cost · stability preview (green→red) · [R] rotate [Wheel] piece
```
**M7 – Vehicle HUD:** speed, fuel, engine temp, damage warnings; vehicle inspection screen (hood open) lists components with condition and swap slots (drag parts).

**M9 – Power panel** on breaker boxes (sources, storage, load, breakers); crop tooltip (stage, water, health).

**M10 – Radio UI** (frequency dial, event broadcasts) and event map markers when heard on the radio.

**M11 – Server browser** (main menu), group/clan panel, permissions dialog for doors/containers/land claims, admin console.

**M12 – Settings** expansion (graphics presets, audio mixer sliders, keybinding rebinding UI).

---

# Key Asset & Context (shared new systems)

```csharp
// M3 – body health (Gameplay/Medical)
public enum BodyPart : byte { Head, Torso, LeftArm, RightArm, LeftLeg, RightLeg }
public enum WoundType : byte { Scratch, Laceration, DeepWound, Bite, Fracture, Burn, Gunshot /*M5*/ }
public struct Wound : INetworkSerializable { public BodyPart part; public WoundType type; public float severity; public byte flags; /*Bandaged,Disinfected,Stitched,Splinted,BulletRemoved*/ public float infection; public double createdHours; }
public class BodyHealth : NetworkBehaviour { NetworkList<Wound> Wounds; public void ServerAddWound(...); public bool ServerTreat(int woundIdx, TreatmentDefinition t, ...); }
[CreateAssetMenu] public class TreatmentDefinition : ScriptableObject { public string id; public WoundType[] treats; public byte setsFlag; public float time; public SkillId skill; public int minSkill; }

// M3 – nutrition, spoilage, liquids
public struct Nutrition { public float calories, protein, vitamins; }        // replaces plain hunger refill
[CreateAssetMenu] public class LiquidDefinition : ScriptableObject { public string id; public bool drinkable; public float sicknessChance; public ConsumableEffect perLitre; public bool flammable; }
public static class Spoilage { public static float Freshness(in ItemInstance i, double nowHours, float tempC); } // lazy, evaluated on access

// M3 – skills and books
public enum SkillId : byte { Medicine, Cooking, Carpentry, Mechanics, Electrical, Farming, Firearms, Stealth }
public class PlayerSkills : NetworkBehaviour { public int Level(SkillId s); public void ServerAddXp(SkillId s, float xp); /* learned recipe ids */ }
[CreateAssetMenu] public class BookDefinition : ScriptableObject { public SkillId skill; public int minLevel, maxLevel; public float xpMultiplier; public string[] teachesRecipes; public float readHours; }

// M3/M6 – recipes (cooking + purification in M3, all crafting in M6)
[CreateAssetMenu] public class RecipeDefinition : ScriptableObject {
  public string id; public Ingredient[] inputs; public ItemTag toolTags; public StationType station; public float seconds;
  public Output[] outputs; public SkillId skill; public int minSkill; public bool requiresLearning; }

// M4 – environment
public struct WeatherState : INetworkSerializable { public WeatherType type; public float intensity, windDirDeg, windSpeed, fog, wetnessRate, tempOffset; }
public class WeatherSystem : NetworkBehaviour { public WeatherState Current; public Season Season; public float LocalTemperature(Vector3 p); public float Precipitation(Vector3 p); }

// M5 – firearms
[CreateAssetMenu] public class FirearmDefinition : ScriptableObject { public string id; public AmmoCaliber caliber; public FireMode modes; public float rpm, damage, range, falloff, spreadHip, spreadAds;
  public Vector2[] recoilPattern; public float sway, adsFov, adsTime, noiseRadius, durabilityPerShot; public AttachmentSlot slots; }
public class HitboxHistory : MonoBehaviour { /* 1 s ring buffer of hitbox poses for lag compensation */ }

// M6 – building
[CreateAssetMenu] public class BuildPieceDefinition : ScriptableObject { public string id; public GameObject prefab; public SnapSocket[] sockets; public MaterialTier tier; public float maxHealth; public Ingredient[] cost; public float supportStrength; }
public class BuildingChunkService : NetworkBehaviour { /* server data per 64 m chunk; replicated to clients in interest range; rendered via combined meshes */ }

// M7 – vehicles
[CreateAssetMenu] public class VehicleDefinition : ScriptableObject { public string id; public GameObject prefab; public float mass; public WheelSpec[] wheels; public EngineSpec engine; public ComponentSlot[] components; public Vector2Int trunkGrid; public SeatSpec[] seats; }
public class VehicleController : NetworkBehaviour { /* owner-simulated WheelColliders, NetworkTransform (owner auth), server validation */ }

// M9 – power graph
public interface IPowerNode { float Produce(double dtHours); float Demand { get; } float StorageWh { get; } }
public class PowerNetworkService : MonoBehaviour, ISaveable { /* server: union-find graphs of wired nodes, tick 1 Hz, breakers, overload */ }

// M10 – world simulation
public class WorldSimulation : MonoBehaviour, ISaveable { /* abstract tier: hordes, events, timers; 1 Hz; spawns active-tier objects near players */ }
```

---

# Implementation Steps

Each milestone: **dependencies**, steps for **(a) core** and **(b) expansion**, then **tests** and **definition of done (DoD)**. Every phase also runs T1–T9 (save version bump if needed, validation, interest, perf check, autotest scenarios, validators, art slots).

## M3 – Survival Depth & Medical  (depends: M1, M2a)

### M3a – core
1. **Item state (T8):** extend `ItemInstance`, `ItemSaveData`, container sync, UI tooltips; save v2 migrator; round-trip tests.
2. **Body health:** `BodyHealth` (wounds per body part) beside `SurvivalStats`. Damage sources (zombie hits, falls, melee, later guns) roll wound type by damage type (`DamageType` exists) and body part (hit location or random weighted). Existing Bleeding/BloodLoss effects read wounds instead of a single bleed counter. Fractures slow movement (leg) / weapon handling (arm); head wounds cause blurred vision.
3. **Treatments:** `TreatmentDefinition` assets: Bandage (stop bleeding), Rag (dirty bandage, infection risk), Disinfectant/alcohol (clean), Suture kit (deep wounds), Splint (fractures; craftable later), Painkillers (pain overlay), Antibiotics (infection). Timed hold actions; skill speeds them up.
4. **Infection model:** wound infection grows when untreated/dirty, causes fever (temperature + stamina penalty), sepsis kills. **Zombie infection** (server option `zombieInfection`: None/Treatable/Lethal, default Treatable): bites (and a small scratch chance) start an infection timeline (incubation → fever → critical over ~3 in-game days); cured by rare antivirals within a window.
5. **Nutrition:** hunger becomes **calories + protein + vitamins**. Deficiencies give slow effects (vitamin: slower healing; protein: lower max stamina). `ConsumableEffect` gains nutrition fields; existing items updated.
6. **Spoilage:** freshness via lazy evaluation (`Spoilage.Freshness(item, now, temp)`): Fresh → Stale → Rotten, rate × container temperature (outdoor temp from TimeOfDay/Weather; fridges in M9). Eating rotten food → food poisoning (vomiting = thirst/calorie loss). Canned food never spoils until opened.
7. **Water:** `LiquidDefinition` (clean water, dirty water, later fuel, milk, juice). Containers: bottle, canteen, cooking pot, kettle, jerry can (M7 fuel). Fill from rivers/lakes (`WorldGenerator.WaterLevelAt`) and house taps (first days only, server option). Purification: boil (pot over fire), tablets, filter bottle. Dirty water → `sicknessChance` (diarrhea/cholera-light).
8. **Cooking:** placeable **campfire** (crafted from sticks/stones; fuel burn time, light + heat source, smoke visible at distance, noise none) and **house stoves** (gas canister / wood stove sockets in generated buildings – requires the A7 kit). `RecipeDefinition` (first use): cook meat, boil water, make soup. Cooking skill improves calories/quality.
9. **Clothing & temperature:** insulation per slot, **wetness** (swimming now; rain in M4), drying near fire/indoors, layering; body temperature model uses environment temperature + wind (stub until M4) + clothing + wetness + activity. New clothing items (winter jacket, raincoat, wool hat, gloves, boots).
10. **Sleep quality:** bed/sleeping bag/ground modifiers, temperature, pain and hunger reduce recovery; nightmares/disturbance stub; sleeping outdoors near fire is better.
11. **Keys, lockpicks, forced entry:** generated buildings give doors a `lockId` (deterministic from building seed); keys spawn in that building's containers or on nearby zombie corpses. **Lockpicking** (lockpick/bobby pin, timed with failure chance by Stealth skill, can break pick). **Forcing** with crowbar/axe/kick (loud NoiseEvent, damages door → `ForcedBit`). Locked containers (safes, gun cabinets, cash registers) reuse the same system.

### M3b – expansion
12. **Skills system:** `PlayerSkills` (8 skills, XP from use, level 0–10, perks: action speed, success chance, unlocks), partial loss on death (server option `skillLossOnDeath` 0–100 %, default 50 %), saved per player. HUD toast on level up; Skills tab.
13. **Books & magazines:** `BookDefinition` (skill books raise XP multiplier for a level range; recipe magazines teach recipes). Reading takes in-game time (interruptible, needs light). Loot tables updated (libraries, schools, houses).
14. **Medical depth:** blood transfusion (blood bag, blood type stub), bullet removal (prep for M5), pain system (screen effects), surgery kit; medicine skill gating.
15. **Status UX:** Health tab (UI above), new HUD icons (infection, fever, fracture, poisoning, wet, cold/hot), condition tooltips.
16. **Loot rebalance** for new items (≈ 40 new items: medical, food, liquids, clothing, tools, books, keys); `ItemDatabaseValidator` checks new fields.

**Tests:** EditMode – wound generation probabilities, infection timeline, nutrition math, spoilage curves (deterministic for given hours/temps), purification rules, insulation/wetness formulas, skill XP curve, save v1→v2 migration. Autotest – get bitten → infection progresses → antivirals cure; drink dirty water → sickness chance; cook meat on campfire; lockpick and force doors (noise emitted, zombies investigate); 2-player check that wounds/treatments replicate to the owner and spectators see bandage visuals.
**DoD:** a player can survive a week by boiling water, cooking, treating a fracture and a deep wound, curing a bite infection with found antivirals, dressing for a cold night, and breaking into a locked house with a key, a lockpick or a crowbar – all saved and synced.

## M4 – Weather, Seasons & Wildlife  (depends: M1, M2a biomes, M3 temperature/wetness)

### M4a – core
1. **WeatherSystem (server):** Markov state machine (Clear, Overcast, LightRain, HeavyRain, Storm, Fog, LightSnow, Blizzard) weighted by season + climate; transitions over minutes; wind direction/speed; replicated `WeatherState`. Regional variation: mountains (altitude) turn rain into snow; coast is foggier.
2. **Seasons:** world day → season (configurable season length, default 7 in-game days each; server option `startSeason`). Temperature curves per season/biome; day length per season (TimeOfDay sun path).
3. **Visuals:** rain/snow particle volume around the camera (occluded indoors via ceiling raycast/interior volumes), wet surface shader parameter (global `_Wetness`), snow cover global (`_SnowAmount` on terrain + building roofs), lightning flashes + thunder, fog and exposure via the URP Volume used by `TimeOfDayManager`/`WorldLighting`.
4. **Gameplay effects:** wetness accumulation (M3 model), temperature, visibility (fog reduces zombie and player sight), rain dampens noise propagation (NoiseSystem multiplier) and footstep noise, snow leaves footprints (cosmetic) and slows movement; wind affects body temp.
5. **Vegetation seasons:** terrain splat tint and tree leaf color via global shader params; autumn leaves, bare deciduous trees in winter (tree prototype swap per tile on season change).
6. **Wildlife framework:** `AnimalDefinition` (species, habitat biomes, herd size, speeds, senses, temperament: Prey/Skittish/Territorial/Predator, health, harvest table), `AnimalBrain` (Graze, Wander, Alert, Flee, Stalk, Attack, Sleep), server-only AI on NavMesh **outside settlements** (requires terrain NavMesh chunks around players → reuse the M2 chunked NavMesh baker for wilderness at lower resolution).
7. **Spawning (abstract → active):** `WildlifeDirector` with 512 m habitat cells (budget by biome, time of day, season, hunting pressure); spawns out of sight within 200–350 m of players; despawns beyond 450 m; populations recover over days.
8. **Species:** rabbit, deer, boar, fox (prey/skittish), wolf (pack predator, night), bear (territorial, rare). Animals react to NoiseSystem and player scent (wind direction!).

### M4b – expansion
9. **Hunting:** animal damage by weapon, blood trails, wounded animals flee; snares/traps for small game (placeable, checked over time – abstract tier).
10. **Butchering & harvest:** knife + timed interaction on carcass → meat (raw, spoils fast), hide, fat, bones, feathers; skill improves yield; raw meat risk (parasites) unless cooked.
11. **Fishing:** fishing rod/line/hook/bait items, cast at water (`WaterLevelAt`), simple timing minigame, catch tables by water body (river/lake/sea), season and time.
12. **Foraging:** berries, mushrooms (some poisonous), herbs (medical: chamomile, plantain – M3 hooks), seasonal availability; spawned as harvestable world props by biome.
13. **Paper map item + compass/GPS** (UI section).
14. **Server options:** weather frequency, season length, wildlife density, predator aggression.

**Tests:** EditMode – weather Markov stationary distribution per season, temperature function, snow vs rain by altitude, wildlife budget per cell, scent/wind detection math, harvest table rolls. Autotest – force storm → wetness rises, noise radius shrinks, zombie sight reduced; spawn wolf pack at night → attacks; hunt deer → butcher → cook; fish in a lake. Perf: 20 animals + 30 zombies within budget (T4).
**DoD:** seasons visibly change the world; a blizzard is dangerous without proper clothing and shelter; players hunt, butcher, fish and forage; wolves and bears are a real threat; all weather/season/wildlife state survives save/load and syncs to late joiners.

## M5 – Firearms & Combat  (depends: M1, M3 body parts)

### M5a – core
1. **Weapon framework:** `FirearmDefinition` + `AmmoDefinition` (caliber, damage, penetration, velocity), `PlayerWeaponController` (equip/holster, ADS, fire, reload states). First-person viewmodel rig (greybox arms + weapon prefabs, animation via an Animator with generic states: idle/walk/sprint/ADS/fire/reload/empty-reload/inspect).
2. **Networked firing:** client sends `FireRpc(shotId, origin, dir, clientTime)`; server validates ammo/rpm/state, performs **lag-compensated raycast** using `HitboxHistory` (1 s ring buffer for players, zombies, animals at 20 Hz), applies damage with range falloff and body-part multipliers (M3 wounds: gunshot). Clients play muzzle/tracer/impact FX immediately (cosmetic prediction).
3. **Ballistics:** hitscan up to 120 m; beyond, server-simulated projectiles with gravity/drag for rifles (sniping). Penetration through thin cover (wood doors, car doors) by material tag.
4. **Recoil/sway/spread:** per-weapon recoil pattern + random, breathing sway (stamina dependent), movement spread, ADS FOV; all client-side feel, server uses deterministic spread seeded by shotId (prevents spread hacks).
5. **Magazines & ammo:** magazine items (nested ammo via T8 `ammoType/ammoCount`), loading/unloading mags in inventory, internal-magazine weapons (shotguns, bolt rifles) load per round; ammo boxes; caliber compatibility.
6. **Weapon roster (greybox):** pistols (9mm, .45), revolver (.357), pump shotgun (12ga), double-barrel, hunting rifle (.308 bolt), .22 rifle, SMG (9mm), assault rifle (5.56), battle rifle (7.62), sniper (.308), crossbow + bow (arrows, retrievable, silent).
7. **Noise & hordes:** gunshot NoiseEvents with large radii (suppressors reduce), zombies from neighbouring settlements investigate (ZombieDirector reacts by **pulling zombies from abstract population toward the sound** – M10 extends to migrating hordes).
8. **Durability & malfunction:** condition loss per shot, jam chance rising as condition drops (clear jam action), cleaning kits restore condition (Firearms/Mechanics skill).

### M5b – expansion
9. **Attachments:** optics (red dot, 4x), suppressor, flashlight/laser, extended mags, grips, stocks – attachment slots as nested containers; stat modifiers; visuals on the viewmodel.
10. **Zombie breaching:** doors and windows get health; zombies bash doors (ZombieBrain Attack-Obstacle state), climb through broken windows (window sockets from the A7 generator become breakable glass + opening), break wooden barricades (M6). Hordes (M10) bash faster.
11. **Melee upgrade:** shove (stamina), block with AimBlock, heavy attack, stealth takedown from behind (Stealth skill), weapon reach/arc per weapon.
12. **Armor:** helmets/vests with protection per body part and durability (gunshot/melee/bite reduction).
13. **Loot & scarcity:** ammo distribution by POI tier (police tier 2, military tier 3), server option `firearmScarcity`.
14. **PvP readiness:** friendly-fire rule (server option), hit markers optional, kill feed off by default (immersion).

**Tests:** EditMode – damage falloff, body-part multipliers, deterministic spread from shotId, ballistic drop table, magazine load/unload, jam probability curve. Autotest – shoot a zombie at 10/50/150 m (hit counts as expected), lag compensation with simulated 150 ms latency (MPPM + Network Simulator), gunshot attracts zombies within radius, zombie breaks a door, jam + clear. Security: client cannot fire faster than rpm or without ammo (server rejects; logged by `ServerGuard`).
**DoD:** firearms feel weighty, ammo is scarce, noise has consequences, zombies breach doors/windows, attachments and armor work, and two players can fight fairly at 150 ms ping.

## M6 – Crafting & Base Building  (depends: M1, M3 recipes/skills, M5 breaching)

### M6a – core
1. **Crafting service:** extend `RecipeDefinition` (inputs with tags or IDs, tool tags, station, time, outputs, skill requirement, `requiresLearning`). Server `CraftingService` validates and consumes inputs from inventory **and nearby containers** (configurable radius, permission-checked); craft queue per player; skill XP.
2. **Stations:** hand, campfire, workbench, metal workbench (welding), chemistry bench (meds/tablets), sewing kit (clothing repair), ammo press (M5 reloading, rare). Stations are placeables.
3. **Recipe content:** ~80 recipes: tools (stone axe, hammer, saw), building materials (planks from logs, nails from scrap, sheet metal), medical (splints, rags → bandages), clothing repair, traps, campfire/stoves, storage boxes, barricades.
4. **Resource gathering:** chop trees (terrain trees become harvestable via `TreeInstance` removal per tile, persisted as a removed-tree delta set per tile), rocks/ore nodes, scrap from wrecks/furniture (salvage interaction on props in generated buildings).
5. **Barricading existing buildings:** barricade sockets on generated doors/windows (planks, metal sheets), health and repair; zombies target them (M5 breaching).
6. **Build mode & pieces:** client ghost with snap sockets (foundation, wall, half-wall, doorway, window frame, floor, ceiling, stairs, roof, door, gate, fence, palisade), rotate/cycle; server validates placement (overlap, terrain, permissions, cost). Material tiers: wood → reinforced wood → metal → brick/concrete (late).
7. **Persistence & replication:** `BuildingChunkService` stores pieces per 64 m chunk (server), saves chunk files, replicates chunk contents to clients in interest range (T2) as compact piece lists; clients render combined meshes + colliders per chunk; doors/containers on pieces get stable IDs and use `WorldObjectStates`.

### M6b – expansion
8. **Structural integrity:** support graph: grounded foundations = 100 %, stability decreases per piece by material; pieces below 0 collapse (debris loot); preview color in build mode.
9. **Health, repair, reinforce, upgrade:** damage from zombies/hordes (M10), weapons, fire (M10 wildfires); repair with hammer + materials; upgrade tiers in place.
10. **Permissions:** owner + friends list on a placeable **claim post** (radius 30 m): who can build, open doors, open storage; lockable doors with codes/keys (M3 lock system). Groups/clans in M11 replace the friends list.
11. **Storage organization:** crates, shelves, lockers, labels (text), filtered quick-stack from inventory to nearby storage.
12. **Base defenses:** spike traps, alarm cans (noise when tripped), watchtower pieces.
13. **Decay rule (server option):** unattended structures slowly lose health unless a claim post is maintained (prevents server clutter).

**Tests:** EditMode – recipe validation (tags, tools, nearby containers), stability propagation, socket snapping math, chunk serialization round-trip, permission checks. Autotest – craft hammer from gathered materials, build a 2-room wooden house with door + lock, save/reload, zombie breaks a barricade, collapse when foundation destroyed. MPPM: two players build concurrently in one chunk without desync; late joiner receives the base.
**DoD:** players can gather, craft, barricade a town house or build a fortified base from scratch, store and organize loot, protect it with permissions, and it all persists and syncs efficiently.

## M7 – Vehicles  (depends: M1, M2a roads, M6 workshop)

### M7a – core
1. **Vehicle simulation:** `VehicleController` with WheelColliders (sub-stepping tuned), engine torque curve, gearbox (auto + manual), differential, brakes/handbrake, steering assist, mass/CoM. Fixed timestep raised to 60 Hz (0.0166 s) as noted in M1.
2. **Networking (decision: driver-authoritative):** entering the driver seat requests ownership (`ChangeOwnership`), the driver simulates; `NetworkTransform` (owner authority, interpolation for others) + replicated wheel state for visuals. Server validates max speed/acceleration, teleport distance, fuel consumption and collision damage plausibility; on violation it snaps back and takes ownership. Empty vehicles: server owns, Rigidbody sleeps; parked vehicles are persisted.
3. **Seats & interaction:** driver/passenger seats, enter/exit animations (placeholder), exit safety checks, passengers can shoot from windows (M5), vehicle interior storage (trunk/glovebox grids).
4. **Fuel & batteries:** fuel tank (jerry can uses `LiquidDefinition` fuel), gas station pumps (need power M9 or hand pump), siphoning; battery needed to start; alternator charges.
5. **Keys & hotwiring:** vehicles spawn locked/unlocked with keys in nearby houses or on zombie corpses; hotwiring (Mechanics/Electrical skill, time, noise of alarm).
6. **Vehicle spawning:** parked vehicles in towns/driveways (lot sockets from A7) and roadside wrecks (M2b) spawn as **abstract records** (type, condition, fuel) and become active vehicles when near players; persistent once touched.
7. **Roster (greybox):** hatchback, sedan, pickup, SUV, van, offroad 4×4, motorcycle (balance assist), bicycle (no fuel), box truck, military truck (M10 convoys).

### M7b – expansion
8. **Component damage:** engine, transmission, radiator (overheating), alternator, battery, fuel tank (leaks), tires (flat/puncture, spare), windows/doors/hood/trunk (break), lights; collision damage per zone; performance degrades realistically.
9. **Repair:** inspection screen (UI), remove/install parts (tools, Mechanics skill), salvage parts from wrecks, repair kits, tire patch/inflate, workshop station (M6) for heavy repairs.
10. **Customization:** roof racks (extra storage grid), bull bars/bumpers (zombie impact protection), extra lights, armor plates (weight), upgraded suspension/tires (offroad); attachment points defined per vehicle.
11. **Zombies vs vehicles:** zombies hit by vehicles take damage based on speed/mass and damage the vehicle; zombies grab/bang on doors when stopped; noise attracts.
12. **Traction:** surface type (asphalt, dirt, grass, mud, snow, ice from M4) affects grip via `TerrainComposer.Surface` + weather wetness.

**Tests:** EditMode – torque/gear math, damage model formulas, fuel consumption, validation limits. Autotest – spawn sedan, hotwire, drive 1 km on highway, refuel from jerry can, crash → radiator damage → overheating, repair. MPPM with 150 ms latency: driver feels responsive, passenger sees smooth motion, server catches a speed-hacked driver (test mode).
**DoD:** players find, start, drive, fuel, damage, repair and customize vehicles; vehicles persist; co-op passengers work; driving across the map along M2 roads is smooth at 60 FPS with tiles streaming.

## M8 – Transport Equipment  (depends: M7)

### M8a – core
1. **Carts:** wheelbarrow, shopping cart, garden cart, hand truck: push/pull via a physics joint attached to the player (configurable joint with limits); capacity grid + max mass; slows the player; cargo spills on rough terrain above thresholds (optional server setting).
2. **Trailers:** small utility trailer, car trailer, camper trailer (storage + sleep spot); hitch points on vehicles (`HitchPoint` + `ConfigurableJoint` ball joint); attach/detach interactions; trailer brakes; ownership follows the towing vehicle's driver (same authority model as M7).
3. **Physical cargo:** large items (crates, barrels, generators, engines, logs) are physical objects with mass that can be loaded onto beds/trailers; tie-down straps convert them into kinematic children (stable at speed); mass and center of mass affect handling.

### M8b – expansion
4. **Winches:** vehicle-mounted and portable winches; rope as segmented joints (Verlet visual + limited joint count on the authority), anchors on trees, rocks, vehicles, structures; pull force, load limits, snapping when overloaded (dangerous whip damage); used to recover stuck vehicles and drag heavy loot.
5. **Towing vehicles:** tow rope/chain between vehicles (broken car towed home).
6. **Boats (stretch, optional):** rowboat/small motorboat on lakes/rivers using the M2 water data and simple buoyancy.
7. **Persistence:** attached state, cargo positions relative to the carrier, rope anchors saved.

**Tests:** EditMode – joint limit configs, load limit and snap math. Autotest – load a generator onto a pickup with a cart, tow a trailer 500 m without jitter, winch a car out of mud, overload a rope → snaps. MPPM: trailer motion matches for observers.
**DoD:** players move heavy loot and equipment with carts, trailers and winches; everything is stable, synced and persistent.

## M9 – Power & Farming  (depends: M4 seasons/weather, M6 building)

### M9a – core
1. **Power graph:** `PowerNetworkService` (server, 1 Hz): nodes (sources, storage, consumers, junctions, breakers) connected by placed **wires** (cable item, max length, visible as catenary meshes); union-find networks; supply/demand balance, battery charge/discharge, overload trips breakers, short circuits damage devices.
2. **Sources:** gasoline/diesel generators (fuel, noise → zombies!, maintenance/oil, condition), car battery bank, solar panels (sun angle from TimeOfDay, weather cloudiness), small wind turbine (wind from WeatherSystem). Electrical skill affects efficiency and safety.
3. **Consumers:** lights (interior lighting finally makes nights livable), fridge/freezer (slow spoilage via container temperature – plugs into M3 lazy spoilage), electric stove, water pump (well → running water), heater, radio (M10), security lights/alarms, workbench tools (M6 power tools), electric fence (M6 defenses).
4. **Town grid:** buildings have dead wiring; reviving a building = connecting to its breaker box (from generated building sockets). Server option: grid shut-off day (power works the first N days, then dies).

### M9b – expansion
5. **Farming:** tilling (hoe/shovel) on field soil (M2 farm `FieldRect`s are ideal, any dirt/grass works with a penalty), 10 crops (potato, carrot, cabbage, tomato, corn, wheat, beans, pumpkin, strawberry, herbs) with growth stages, water need (watering can, rain from M4), temperature/season windows, pests/disease, yield by Farming skill; seeds from loot or harvested crops.
6. **Crop simulation (abstract tier):** crops are data records per 64 m chunk (growth evaluated lazily from time/weather history summary), rendered when in range, saved per chunk.
7. **Greenhouses:** build pieces (M6) that create a sheltered climate (winter growing), plus raised beds.
8. **Irrigation:** water pump (power) + pipes/sprinklers, rain collectors (M4) feeding barrels → purification (M3) → "water solved".
9. **Livestock (stretch):** chickens (eggs), goats (milk) in pens – optional if time allows.
10. **Food preservation:** canning (jars + stove), smoking, drying, salting – shelf-stable food from harvests.

**Tests:** EditMode – power balance per tick, breaker trip, battery charge curve, solar/wind output functions, crop growth function by season/water/temp, spoilage with fridge temperatures. Autotest – wire a generator to a fridge and lights, fridge slows spoilage, generator noise attracts zombies, grow potatoes over a season with rain + watering, harvest and can. Perf: 200 crops + 3 networks in budget; power ticks off the main frame budget.
**DoD:** a group can build a self-sufficient homestead with power, refrigeration, running water and farming through winter in a greenhouse.

## M10 – Dynamic World & Hordes  (depends: M2a, M4, M5)

### M10a – core
1. **WorldSimulation (abstract tier):** server service ticking at 1 Hz over the whole map: settlement populations, migrating **hordes** (groups of 20–200 zombies as abstract records with position, heading, target), event scheduler, timers. Saved as one `ISaveable`.
2. **Horde behavior:** hordes drift between settlements along roads/valleys, are attracted by large noise (gunfire, generators, explosions – M5/M9), light at night (M9 lights), and smell of corpses; when within ~300 m of players they materialize as active zombies around a leader position (budget-limited, streaming in waves); they despawn back into the abstract record when far.
3. **Horde mechanics:** hordes bash structures (M6 health) collectively, break barricades faster; a horde passing a base is a major event.
4. **Events (core set):** helicopter crash (military loot, burning wreck, zombies in uniforms), airdrop/supply drop (flare, contested loot), military convoy (moving abstract event, ends in wreck/checkpoint), wildfire (M4 dry weather + lightning; spreads across forest tiles, burns trees permanently, damages structures, smoke reduces visibility).
5. **Radio:** radio item/station (M9 powered); broadcasts announce events (approximate location), weather forecasts (M4), lore; frequency scanning UI; map markers when heard.

### M10b – expansion
6. **More events:** flooding (rivers rise after storms using M2 hydrology; low-lying areas and roads flood temporarily), survivor camps (NPC traders – **simple non-combat trader NPCs** with barter tables; hostile bandit NPCs flagged as stretch), quarantine zones/checkpoints, blackout/infrastructure collapse timeline (water/power shut-off days).
7. **World progression timeline:** server option controlling escalation (zombie density/aggression rises with world age, loot respawn shrinks, special zombies appear: Brute, Crawler, Screamer that calls hordes, Infected animals).
8. **Event framework:** `WorldEventDefinition` SO (trigger conditions, weight, cooldown, spawn package, duration, broadcast text) so admins/modders add events via data.
9. **Admin configurability:** event frequencies, horde size/frequency, escalation curve in `serverconfig.json` (M11 admin commands can trigger events).

**Tests:** EditMode – horde movement/attraction scoring, event scheduler determinism with a seed, wildfire spread cellular automaton, flood levels from hydrology. Autotest – fire 20 shots → horde within 1 km changes course; trigger heli crash → loot + zombies spawn; wildfire burns a forest tile and persists burnt trees; horde breaks into a barricaded house. Perf: 300 active zombies stress test sets the cap and AI LOD requirements for M12.
**DoD:** the world feels alive and threatening: hordes roam and respond to players, events create contested goals, the radio guides players, and everything persists across restarts.

## M11 – Multiplayer & Server Operations  (depends: M1 onward; parts of T2/T3 already done each milestone)

### M11a – core
1. **Dedicated builds:** Windows + Linux Dedicated Server build profiles, headless optimizations (no rendering, audio, UI; server-only assemblies stripped of client code paths), Docker image + start scripts, graceful shutdown with save (SIGTERM).
2. **Full `serverconfig.json`:** every option added in M3–M10 (validated, documented, defaults), hot-reload of safe options, MOTD, server name/password/region.
3. **Authentication:** Unity Authentication player IDs (replaces local GUID; migration maps old GUIDs on first login for existing saves), Steam/Epic sign-in later; ban lists by player ID.
4. **Server browser / matchmaking:** Unity Multiplayer Services sessions for player-hosted games + dedicated server listing (query port or Multiplayer Services), join by IP stays; Relay for player-hosted NAT traversal.
5. **Interest management:** NGO object visibility by distance per client (players, zombies, animals, vehicles, items), chunked replication for buildings/crops/containers (finalizing T2), update rates by distance (far zombies at 5 Hz).
6. **Admin tools:** in-game console (`/kick`, `/ban`, `/tp`, `/give`, `/spawn`, `/time`, `/weather`, `/event`, `/save`, `/announce`), RCON over TCP with password, server logs and metrics (players, tick time, memory) exported for monitoring.

### M11b – expansion
7. **Groups/clans:** create/invite/kick, ranks, shared permissions (replaces M6 friends lists), group map markers, group chat.
8. **PvP rules:** global PvP toggle, PvP zones/safe zones (data on map), base raiding windows (time-based raid protection option), friendly fire rule, combat logging protection (player body stays in world N seconds after disconnect).
9. **Anti-cheat (server-side):** consolidate `ServerGuard` – movement validation (speed/teleport/fly), fire validation (M5), interaction distance, inventory transaction audit log, rate limits; suspicious-score per player → auto-kick thresholds; optional client integrity (EAC later).
10. **Chat:** text chat (global/local/group/radio), profanity filter option; voice chat via Vivox (proximity + radio) as optional package.
11. **Load testing:** headless bot clients (AutoTestRunner in client mode) – 32 bots on a dedicated server, measure tick time and bandwidth; tune `maxPlayers` defaults.

**Tests:** EditMode – config parsing/validation, permission resolution with groups, anti-cheat validators with recorded traces. Autotest/infra – Linux server in Docker, 2 real + 30 bot clients for 1 h soak, auth login + save mapping, admin commands, PvP zone rules. Security review checklist (all RPCs validated).
**DoD:** communities can run stable, secure, configurable 32-player dedicated servers with authentication, groups, admin tools and PvP rules.

## M12 – Immersion, Art & Performance  (depends: all)

### M12a – core (art)
1. **Art pipeline (decision: AI-generated + custom):** process the `ArtManifest` (T9): generate concept → 3D mesh → retopology/LODs → textures (PBR) per slot with consistent style guide (bleak, desaturated, worn); human review pass for consistency; batch import presets (scale, colliders, LODGroup, materials).
2. **Environment:** terrain layers (PBR textures), trees/grass/bushes with seasonal variants (M4), rocks, road meshes/markings, bridges, water shader (rivers flowing along M2 flow direction, lakes, sea with shoreline foam).
3. **Buildings:** `BuildingKit` art (walls, floors, roofs, windows, doors, trims, interiors, furniture, decay variants) – the A7 generator automatically uses the new kit pieces.
4. **Characters & creatures:** player models (male/female + clothing items as skinned meshes), zombie variants (civilian, worker, police, military, special) with shared humanoid rig + generated animations, animals (M4 roster).
5. **Items & weapons:** item models + icons (render icons automatically from models), FP weapon models + animations.
6. **Audio:** footsteps by surface (TerrainComposer surface + building materials), ambient beds per biome/weather/time, zombie vocals, weapon sounds with distance layers, vehicles (engine RPM blend), UI sounds; Audio Mixer with snapshots (indoor/outdoor, underwater, injured).

### M12b – expansion (immersion & performance)
7. **Lighting & atmosphere:** interior darkness (light probes/APV per building module, no baked GI dependency at runtime), volumetric fog, flashlight cookies, fire light flicker; post-processing per weather/time.
8. **Decay & storytelling:** decay levels per settlement (time since collapse), graffiti/notes/bodies props, environmental storytelling sets in generated buildings.
9. **Zombie mass rendering:** GPU instancing/animation baking (vertex animation textures) for distant zombies, AI LOD (far zombies tick at low rate, no NavMesh path recalcs), possibly Entities for hordes if the M10 stress test requires it.
10. **Distance rendering:** HLOD/impostors for settlements and forests (8 km sightlines from mountains), terrain basemap tuning, occlusion culling for interiors.
11. **Profiling pass:** CPU/GPU/memory on min-spec and recommended PCs, loading-time optimization (async instantiation, asset bundles/Addressables for art), streaming hitch removal, server memory/tick optimization.
12. **Settings & accessibility:** graphics presets, FOV, keybinding rebinding UI (Input System), subtitles for radio/voice, colorblind-safe HUD icons, motion sickness options (head bob off).

**Tests:** automated screenshot comparisons for key scenes (catch broken materials), performance regression autotests (fixed camera paths through city/forest with FPS + frame-time capture), memory budget checks, audio mixer snapshot tests.
**DoD:** the game looks and sounds like the target (grounded, semi-realistic, bleak), runs at 60 FPS on recommended hardware with hordes and long sightlines, and supports the full feature set from M1–M11.

---

# Verification & Testing (global)

**Per phase gate (every a/b phase):**
1. All EditMode tests pass (new tests for every pure-logic system listed per milestone).
2. `AutoTestRunner` suite for the phase passes in the editor and in a development build.
3. MPPM 2-player check (+ Network Simulator 150 ms / 2 % loss): new state syncs, late joiner correct, no duplication exploits.
4. Save/load: new state persists; previous-version saves migrate (T1 test fixtures stored under `Tests/SaveFixtures/vN`).
5. Profiler capture against T4 budgets; NGO Network Profiler against T2 budget.
6. Validators: item/recipe/loot/spawn databases have no missing IDs, prefabs or art slots.
7. Manual playtest checklist for the milestone DoD (30–60 min session notes).

**Milestone gates (DoD summary):** M3 survive a week with medicine/water/cooking/locks · M4 seasons, storms, hunting, predators · M5 fair, scarce, noisy gunplay + breaching · M6 craft/barricade/build/persist · M7 drive/fuel/repair/customize · M8 haul/tow/winch · M9 power + farming homestead · M10 hordes + events + radio · M11 32-player secure dedicated servers · M12 final art, audio and 60 FPS.

**Risk register (watch items):**
| Risk | Mitigation |
|---|---|
| Physics desync for vehicles/trailers | Driver authority + server validation; tune NetworkTransform interpolation; early MPPM tests in M7a |
| Bandwidth growth with dense content | T2 interest cells from M3; chunked replication; profiler gate each milestone |
| Save format churn | T1 versioning + migrators + fixtures |
| Server tick cost (zombies + animals + hordes + power + crops) | Abstract tiers, lazy evaluation (spoilage, crops), AI LOD, M10 stress test sets caps |
| Play Mode test fragility (domain reload disabled, editor unfocused) | `AutoTestRunner` in dev builds/CLI (T5) |
| AI-generated art consistency | Style guide + review pass + manifest budgets (T9) from M3 |
| Scope creep (stretch items: boats, livestock, bandit NPCs) | Explicitly marked stretch; only after the phase DoD passes |
