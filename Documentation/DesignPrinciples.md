# Design Principles

The architecture rules for all future work. They come from `ArchitectureAudit.md` and the decisions made on 2026-12-01.
Where existing code breaks a rule, it's migrated when it's next touched, or in the refactor phase listed in the audit (§9). New code follows these rules from now on.

## 1. Layers

- **Core** (`TacticsGame.Core`) is the deterministic battle simulation, content definitions, AI and metagame rules. It may use UnityEngine **value types and ScriptableObject data only** (`Vector3`, `Mathf`, `ScriptableObject`). No scene access, no `MonoBehaviour`, no native-backed APIs (`Quaternion.AngleAxis` and similar): write plain math instead.
- **Presentation** (`TacticsGame.Presentation`) is the scene, views, VFX, UI, input, camera and save I/O. It reads Core. It never changes battle state except through the sim's public command API.
- **Editor** is tools only. It is never needed for the game to run or for content to be correct.
- Dependencies point one way: Core ← Presentation ← Editor.

## 2. The battle simulation

- The sim is **deterministic**: one seeded random stream, fixed ticks, no wall-clock time, no Unity physics or scene queries except through the `IVisibilityService`/`IPathService`/`IStaticOcclusion` interfaces.
- **Everything that enters the sim from outside is a data record** (a command record with its tick). There are no closures in the journal. Saved replays are played from these records.
- **Prediction (`Fork`) copies the battle as it stands** (`BattleCopier`), so it costs the same however long the battle has gone on. New battle state is copied without being listed anywhere, on two conditions: a Core class marked `[Serializable]` is data the copy shares, so **live state is never marked `[Serializable]`**; and live state never sits in a static field. `PlayAgain` replays the journal instead, and the tests check that both give the same battle.
- **A battle is fully described by** `BattleRecord { FormatVersion, GameVersion, ContentHash, Seed, Setup, Commands }`. The timeline is derived output.
- Views **never** read the live sim during playback. They rebuild their state from timeline events and `OnPlaybackReset`. Only order input queries the live sim, at decision points.
- Battle rule numbers live in **structured `[Serializable]` settings classes** (`BattleRules`, with one `RuleSettings` group per subsystem or content set: `Rules.Temperance.BlastEvery`), not in public fields read by reflection. Renamed fields keep their data with `[FormerlySerializedAs]`; a reshaped group is moved by a migration that keeps every value, and raises `BattleRecord.CurrentFormat`.
- Self-contained mechanics (Temperance, reinforcements, projectiles, tethers, grapples, voids, weakpoints, walls, melds) are **owned subsystem classes** in `Core/Systems/`: `sim.Temperance.Start(...)`, no facade methods on the sim. Each takes the sim in an `internal` constructor, keeps its own state, and has an `internal Tick()` the sim calls at a fixed place in the tick. `partial class BattleSimulation` is for the core only (`BattleSimulation*.cs`); content never is one.
- Collections in snapshots and initial state are **never shared** with live state.

## 3. Adding combat rules: four mechanisms only

| What you're adding | Use |
|---|---|
| A rule that belongs to one ability | An **`ActionBehavior`** subclass, registered by id. Its numbers go on `ActionDefinition` (shared concepts) or `Params` (numbers only this behavior uses). |
| A rule that reacts after something happens (dodged, killed, damaged...) | A **`TriggerBus`** subscription inside a `RuleModule` or behavior. |
| A rule that changes a value while it is worked out (hit chance, damage, strain cost, dash reach, stun...) | A **staged hook pipeline**: `HitRule`/`HitStage` for hits, a `Hook<T>` on `BattleSimulation.Hooks` for everything else. Add a new hook point only to replace inline checks that already exist. |
| Per-unit state a mechanic keeps | A **`ControlState`** subclass on `Unit.States`, never a new flat field on `Unit`. |

Passives, Etching traits, boss parts and class-wide rules are **`RuleModule`s** (`Attach(sim)`, stateless; per-tick work goes on a tick hook: `Hooks.Tick`, or `TimersExpired`/`PassivesTick` where the rule has always run earlier in the tick), listed once in `RuleModules.All`, whose order is part of the rules. Their code is static classes taking the sim (`ForsakenRules`, `DeliveranceParts`, `Countersign`) that use its `internal` API. Questions any rule may answer yes to are `Hook<UnitCheck>` points (`Inviolable`, `HoldingOn`), asked through one sim method (`IsInviolable`).
**The core sim calls hooks; it never names specific content** (no class, boss, Etching or passive names in core sim code).

## 4. Content and data

- **Assets are the single source of truth** for content and tuning. Code never writes default values over existing assets. New content is new assets, made in the Editor: no code creates or fills content (Build Scene only wires the scene from existing assets and reports anything missing).
- **Inspector values are user edits.** Migration scripts only *move* data into a new shape; they never reset or overwrite values. Every migration's asset diff is reviewed before commit.
- **String ids are the storage format** (save-friendly, diff-friendly), but every id field is **validated** (`Tools > Validate Content`) and, where a registry exists, chosen from a dropdown. Unknown ids log an error; they never silently become something else.
- **One status, one identity:** a status's look and description live once, in the status catalog, keyed by id. Abilities set only how it's applied (duration, modifiers, flags).
- **AI** is configured one way: the style id `UnitDefinition.AIProfile` (empty → the basic AI; `auto` → picked from the kit's ability roles). AI instances are created per battle and keep their state in the sim (`sim.Memory<T>()`: `TacticalMap`, `SquadBook`, `PackBook`).
  - A decision is `React` (a hard reflex) and then the best of scored **options** (`BasicEnemyAI.Options.cs`): choosing is by score, carrying an option out is a fixed procedure. New behaviour is a new option, or a term in the scoring, not a new branch in a priority chain.
  - What a style plays by is its **weights** (`AIWeights`): code defaults per style, replaced for a unit by an **AI Style** asset (`AIStyleDefinition`, picked by `UnitDefinition.StyleWeights`, applied only while the unit plays that style). The generic styles (sniper, assassin, skirmisher, healer, caster, brutebeast) are weight presets whose role switches turn on plays found by ability role (`BasicEnemyAI.Roles.cs`); boss and kit styles keep their own scripts and fall back to the scored core. Weights are typed fields, never looked up by name.
  - How sharply it plays is a shared **AI Tactics tier** (`AITacticsDefinition`: hazard awareness, spacing, evasion judgment, caution, opportunism, coordination, 0..1 each) that `UnitDefinition.Tactics` picks; none → every knob at the middle. A knob at 0 is no judgment of that kind (it plays as the AI did before tiers). New AI judgment that should vary by enemy is a knob on the tier, not a per-style constant.
- **Saves** store ids, carry a `SaveVersion`, are written atomically, and are never overwritten after a failed read.
- **Replays** carry a content hash; a replay whose hash, platform or build doesn't match the running game is refused, never played (replays are shared on the same platform only; the sim keeps `float` math). Ids that appear in saves or replays are never renamed without an alias.
- **New Abilities** Write new ability content patches into existing scripts
- **Serialized Fields** Assume modified serialized fields are user edits

## 5. Presentation

- **One composition root per scene** holds the scene's services and passes them to views with `Bind(...)`. No `FindObjectOfType` lookups and no runtime `AddComponent` wiring. Content-specific displays are prefab children enabled by data.
- **`CampaignFlow` is the only game entry point.** A quick test battle is an option inside it, not a separate scene setup.
- **UI state is separate from UI drawing.** Plain C# state classes (`OrderInputState`, `CampaignFlow`, `UnitHudModel`) hold logic; the view only draws and forwards input.
- **New UI is UI Toolkit.** IMGUI is a prototype layer, migrated screen by screen.
- **All UI text goes through `GameText` keys** so wording can be edited without code. Ability and status text stays on their assets and the status catalog.
- **Colours come from `Palette`** (or USS variables that mirror it), not from per-component Inspector colours.
- **Input goes through Input System action maps** (per context: Orders, Replay, Camera, UI, Dev) with rebinding. No direct `Input.*` or device polling.
  - Read through `GameInput`: `Take(action)` for a press (once per frame), and `Display(action)` for the key it is bound to now.
  - Never write a key's name into text. Rebinding overrides live in PlayerPrefs and are edited on the Controls screen.
- **The battle scene's composition root is `BattleScene`** on the BattleRoot prefab.
  - A component that needs another implements `IBattleBound` and takes it from `BattleServices` in `Bind`, which runs before any `Awake`.
  - A new service is a `BattleServices` field set on the prefab, or on the scene instance for scene pieces.
- **UI Toolkit screens use the game's own theme** (`Assets/UI/Theme`: `GameTheme.tss` importing `Common.uss`). Unity's default theme is not imported, so `Common.uss` styles the built-in controls a screen uses.
  - Styling lives in USS and visibility is the `hidden` class. No inline `style` in code or UXML.
  - The one exception: values that change every frame or come from data. These are a world-anchored element's place (`translate`), a bar's fill width and a status's own colour. Everything else is a class.
  - UI Toolkit and IMGUI share one scale: `PanelSettings` matches `UiScale`, so sizes in USS are the same units as the IMGUI panels.
  - A screen over the battle pushes `UiModal` while open. IMGUI views check `UiModal.Open` first, because IMGUI draws on top of UI Toolkit.
  - A click in the world first checks `UiPointer.OverUi`. A UI Toolkit document registers its panel (`UiPointer.Register`) and makes only what should take the pointer pickable; an IMGUI panel calls `UiPointer.Block(rect)` each frame it draws.
  - Positions in panel units go through `UiSpace` (the cursor, world points, sizes, and rects other code still reads in IMGUI units).
  - Shared elements live in the theme: `HudBar` (`Theme/HudBar.uss`), a unit's statuses `StatusList` (`StatusIcons` over its head), its windup `WindupBar`, its icon `UnitIcon`, and the ability popup `AbilityTipElement` (`Theme/AbilityTip.uss`). Use them rather than drawing one again: a status effect looks the same everywhere.

## 6. Tests

- Sim tests live in the repo (`/Tests/SimTests`) and build **their own fixtures** (`Fixtures/`). They don't depend on shipped content. The frozen kits in `Fixtures/TestKits.cs` are never a place for new content.
- **Golden determinism tests** guard every structural change. Re-blessing a hash is a deliberate act, done after reviewing why it changed.
- Content tests (Unity EditMode, `Assets/Tests/EditMode`) load the **real assets**: Validate Content, the class lists, and smoke battles for every ability, mission and Etching. New content should pass them before it's committed.
- Content checks live in Core (`ContentChecks`) so the Editor menu and the tests run the same ones.

## 7. Simplicity rules

- Choose the simplest thing that satisfies a real requirement. Add an abstraction when a second real use exists, not in advance.
- No DI framework, no ECS rewrite, no global event bus for direct calls, no blanket conversion of ids into ScriptableObject references.
- Static state is allowed only for immutable registries (behavior and AI factories) and read-only content caches.
