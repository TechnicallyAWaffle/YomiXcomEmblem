# Architecture Audit — YomiXcomEmblem (Apotheom)

*Audit date: 2026-12-01 · Branch: `combat-rounds-and-refactor` · Scope: `Assets/Scripts/**` (~47k lines of C#), asmdefs, packages, content folders.*
*This is a read-only audit. No source code was changed.*

---

## 0. How to read this document

- **§1** is the executive summary.
- **§2–3** describe the architecture as it stands and which systems depend on which.
- **§4** lists the findings, sorted into **Critical**, **Significant** and **Optional**. Each one gives: affected files, the current pattern, why it's a problem, the practical consequences, an alternative, and the tradeoffs.
- **§5** lists patterns that work well and should become the project's standard. The refactor should consolidate *onto* them.
- **§6** separates real architectural problems from style preferences.
- **§7** covers risks, **§8** your decisions and what they change (including new critical item C4), **§9** the revised refactoring order, and **§10** the remaining open questions.

Confidence labels: **Confirmed** means I read the code path. **Plausible** means the code suggests it, but a test should verify it before anyone acts on it.

---

## 1. Executive summary

The project has a **strong core idea that is carried out well**: a headless, deterministic, fixed-tick `BattleSimulation` writes an append-only `BattleTimeline`, and the Unity scene only plays that timeline back (`PlaybackDirector` → views). Prediction works by replaying a journal into a forked simulation. Content is authored as ScriptableObject data (`ActionDefinition`, `UnitDefinition`) plus code strategies (`ActionBehavior`) chosen by id. These are good decisions and should stay.

The problems are mostly about **growth**. The project has added a lot of content (7 classes, ~22 enemy and boss kits, Etchings, map objectives). Each new mechanic was added with whichever extension mechanism was nearest, so the codebase now has **at least seven different ways to add a combat rule**. Many of them are hard-coded checks inside the simulation core. Three structural effects follow:

1. **`BattleSimulation` has become a 6,800-line, 31-file partial class.** It has 165 public mutable tuning fields, and content-specific logic is spread through it (for example, "Temperance" is mentioned 108 times across the sim partials). Partial classes split the code into files but don't encapsulate anything: every file can read and write every private field.
2. **Data identity is implicit.** Statuses, AI styles, behaviors, passives, Etching traits and forbidden actions are all **unvalidated strings**. Typos fall back silently; for example, an unknown `BehaviorId` quietly becomes `basic_attack`. A status's look and description are put together at runtime from four places.
3. **The safety net is outside the repository.** There are no in-repo tests. The sim tests live in a backup folder and use `SquadAssets.cs`'s init code (3,400 lines) as fixtures. But the project's own rules say the *assets* are the source of truth, so **the tests check numbers that may not be the numbers that ship.**

On the presentation side, everything runs on **IMGUI** (17 `OnGUI` files, including a 2,300-line `PlayerOrdersUI`). Dependencies are wired three different ways: serialized references, lazy `FindFirstObjectByType` (27 calls), and `AddComponent` at runtime. Input uses the legacy `Input` API with hard-coded keys spread across 9 files, while the Input System package is installed but unused.

**Recommended direction (detailed in §9):**
1. Bring the test harness into the repo and add golden determinism tests. Do this before any structural change.
2. Settle data identity: content validation, one AI configuration path, and one definition per status.
3. Pick **four** official extension mechanisms (`ActionBehavior`, `TriggerBus`/`HitRule` hooks, `ControlState`, and a new per-battle *rule module*) and migrate passives, Etching traits and boss parts onto them.
4. Move self-contained subsystems (Temperance, reinforcements, projectiles) out of `BattleSimulation` into owned objects, and replace reflection-by-name tuning with structured settings.
5. Give each scene one composition root, and separate UI *state* from IMGUI *drawing*. This way the decision on UI technology stays independent of the logic.

I'd advise against a DI framework, an ECS rewrite, an event-bus-for-everything, or converting every string id into a ScriptableObject reference. None of these solve a problem this project actually has.

---

## 2. The architecture as it stands

### 2.1 Assemblies and layers

| Assembly | Folder | Files / lines | References | Notes |
|---|---|---|---|---|
| `Core` (file: `Apotheom.Core.asmdef`) | `Scripts/Core` (+`Abilities/`) | 96 / ~23.5k | UnityEngine only | Simulation, content definitions, AI, campaign logic, progression. Uses `Vector3`, `Mathf`, `ScriptableObject`. No scene access. |
| `Apotheom.Presentation` | `Scripts/Presentation` | 63 / ~16.6k | Core, Cinemachine, (Input System) | Scene, views, VFX, IMGUI UI, camera, campaign screens, map loading, save I/O. |
| `Assembly-CSharp-Editor` (no asmdef) | `Scripts/Editor` | 11 / ~6.7k | everything | Scene builder, content generator (`SquadAssets`), Tuning & Text window, Map Builder, model import. |
| `Assembly-CSharp` (no asmdef) | `Scripts/Dev` | 1 / 14 | Presentation | `DevInput` (global namespace). |

Namespaces: `TacticsGame.Core` and `TacticsGame.Presentation`. Editor and Dev code sit in the global namespace.

The dependency direction **Core ← Presentation ← Editor** holds without exception. That's the most valuable structural property the project has.

### 2.2 Major systems and responsibilities

```
                         ┌─────────────────────────── CONTENT (ScriptableObjects) ───────────────────────────┐
                         │ UnitDefinition  ActionDefinition(+StatusSpec, Params)  EtchingDefinition           │
                         │ UpgradeDefinition  AIProfileDefinition  ProgressionConfig  ContentCatalog          │
                         │ BattleTuning  GameText      [Presentation:] CampaignDefinition EncounterDefinition │
                         │ MissionBuilderDefinition  TutorialDefinition  MapTemplate                          │
                         └───────────────▲───────────────────────────────▲──────────────────────────────────┘
                                         │ read                           │ read
┌──────────── CORE ──────────────────────┴───────────────┐   ┌──────────────┴──────── META (Core, static) ─────────┐
│ BattleSimulation (31 partials)                          │   │ Campaign (roster→units, results→roster)              │
│   ├ Tick loop, orders/queues, moves/paths, hits, statuses│   │ Progression (Etchings, Grasp, rituals, learning)     │
│   ├ Journal + Fork (prediction)                         │   │ MissionBuilder (procedural encounters)               │
│   ├ subsystems inline: Temperance, Reinforcements,      │   │ SquadRoster / RosterMember (JSON-serializable)       │
│   │  Projectiles, Grapple, Air, Tethers, Objectives ... │   └──────────────────────────────────────────────────────┘
│ ActionBehaviors (static registry, ~150 behaviors)       │
│ TriggerBus · HitRules · ControlStates                    │
│ Passives · EtchingTraits · DeliveranceParts · ...(static)│
│ AI: AIRouter → UnitAIs registry → BasicEnemyAI subclasses│
│ BattleTimeline (events + payloads) ──────────────────────┼──► consumed only by Presentation
└──────────────────────────────────────────────────────────┘
┌──────────── PRESENTATION ──────────────────────────────────────────────────────────────────────────────────┐
│ CampaignScreens (flow + IMGUI)  /  PreBattleSetup (alternative entry)                                     │
│   → BattleLauncher (deploy squad + encounter, map) → BattleContext (scene → BattleState, id→UnitView)      │
│   → BattleController (coroutine loop: RunUntilDecision → Director.PlayUntil → Input.RequestDecisions)     │
│ PlaybackDirector (timeline clock, dispatch OnEventDispatched, scrub/replay/branch)                         │
│   → UnitView, CombatVfx(+partials), BattleHUD, TimelineBar, BattleLogText, TacticalView, *Display/*Look    │
│ PlayerOrdersUI : PlayerInputProvider (order modes, targeting, previews; IMGUI)                             │
│ TacticsCamera / InteractionCamera (Cinemachine)                                                            │
│ RosterSave (JSON to persistentDataPath)                                                                    │
└────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
┌──────────── EDITOR ────────────────────────────────────────────────────────────────────────────────────────┐
│ CombatTestSceneBuilder ("Build Scene": wires CombatTest.unity in code)  SquadAssets (content init + history) │
│ TuningWindow (reflection over BattleSimulation / AI fields)  MapBuilderWindow  UnitModelImport  ...         │
└────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```

### 2.3 Data flow

1. **Startup.** `CampaignScreens.Start` loads `campaign.json` → `SquadRoster`. `ContentCatalog` comes from the serialized field, else `Resources`, else is built from the campaign.
2. **Battle setup.** `BattleLauncher.Deploy` spawns `UnitView`s and fills `BattleContext.Placements`. `BattleContext.BuildBattleState` turns each placement into a `Unit` (`Unit.FromDefinition`), reads `ElevationBlock`s and `MapLoader` heights for terrain, and builds the `id → UnitView` registry.
3. **Sim creation.** `BattleController.StartBattle` builds `BattleSimulation(state, seed, occlusion, paths)` and applies `Resources/BattleTuning` by reflection. It fires `OnSimCreated` (where the launcher schedules reinforcements and the tutorial adds rules), then adds five presentation components at runtime and calls `Director.Load(timeline, registry)`.
4. **Loop.** `Sim.RunUntilDecision()` runs instantly → `Director.PlayUntil(t)` plays the events in real or slowed time → `PlayerInputProvider.RequestDecisions` → `Sim.SubmitCommand`/`SubmitDodgeDash` → repeat.
5. **Views** never query the sim during playback. They rebuild state from `OnEventDispatched` and `OnPlaybackReset` (rebuilding from `Timeline.InitialState`). The order UI *does* query the live sim (`CanUse`, prediction), which is correct, because the sim and playback are aligned at decision points.
6. **End.** `Campaign.Finish` writes wounds, deaths and rewards into the roster → `RosterSave.Save`.

### 2.4 Configuration vs runtime state

| Kind | Where it lives |
|---|---|
| Per-ability numbers | `ActionDefinition` fields + `Params` (string-keyed per-behavior numbers) |
| Per-unit numbers | `UnitDefinition` fields |
| Battle rule numbers | Public fields on `BattleSimulation` (165), overridden by `BattleTuning` asset **by field name via reflection** |
| AI numbers | Public fields on AI classes, overridden by `AIProfileDefinition` **by field name via reflection** |
| Passive numbers | **`public static float`** fields on `Passives` and others: not in `BattleTuning`, and not per battle |
| Presentation look | `Palette` (static colours), plus colours in the Inspector on `PlayerOrdersUI`/`BattleHUD`, plus `ActionVisuals` on abilities, plus a built-in table in `StatusDisplay` |
| Wording | `GameText` asset (keyed overrides of inline defaults), `ActionDefinition.Description/Details/TipOverrides`, `StatusGlossary`, `StatusLook.Description` |
| Runtime battle state | `BattleState` → `Unit` (flat fields + `Statuses` + `ControlState`s), sim-private dictionaries in partials |
| Persistent state | `SquadRoster` JSON (ids only), `PlayerPrefs` (tutorial seen) |

### 2.5 Ways to add combat behavior today

This is the most important picture in the audit. One concern ("a rule that changes how combat works") currently has **seven** homes:

| # | Mechanism | Examples | Direction |
|---|---|---|---|
| 1 | `ActionBehavior` subclass, registered by string in `ActionBehaviors` | ~150 behaviors | push (sim calls the strategy) |
| 2 | `ActionBehavior.Attach` → `TriggerBus` subscription | Take Aim, Retaliate | push (event) |
| 3 | `HitRule` at a `HitStage` | built-in hit rules | push (staged pipeline) |
| 4 | Static rule classes with `Attach(sim)`: `Passives`, `EtchingTraits`, `DeliveranceParts`, `DeliverancePassives`, `StrategistPassives` | Karranos Sigil, Ascension | mixed |
| 5 | **Inline checks in the core sim** calling static helpers | `EtchingTraits.DashBlinks(unit)` in `DashUnitTo`; `ForsakenRules.CapsEntropy` / `EtchingTraits.SuffersPastMax` in `CanAfford`; `DeliveranceParts.LastAttachments` in `AttachBehaviors` | **pull** (the sim knows every rule) |
| 6 | Content-specific `partial class BattleSimulation` in files that aren't named `BattleSimulation.*` | `Deliverance.cs`, `Makina.cs`, `Void.cs`, `Weakpoints.cs`, `DeliveranceParts.cs` | direct access to sim internals |
| 7 | Per-unit state as **flat fields on `Unit`** vs **`ControlState` objects** | `BerserkLeft`, `FrenzyTargetId`, `CacophonyPending` (flat) vs `GrappleState`, `VoidState`, `MeldState` | inconsistent |

Plus `StatusFlags` checked inline wherever relevant, which is fine and stays (see §5).

---

## 3. System responsibilities and dependencies (holistic view)

| System | Owns | Depends on | Depended on by | Coupling notes |
|---|---|---|---|---|
| `BattleSimulation` | All battle state, tick order, effects, events, journal | Content SOs, behaviors, AI, static rule classes | Everything in Presentation, AI, behaviors, rules | **Bidirectional with behaviors, AIs and rules**: they get the whole sim and call its public API (~hundreds of methods). Any of them can change anything. |
| `ActionBehavior`s | Per-ability rules | `BattleSimulation` public API, `ActionDefinition` | Sim, UI (`Describe`, `Rotatable`, `FollowupOpen`…), AI (`DefaultRoles`) | They serve three consumers (sim, popup text, AI roles). That's acceptable cohesion: "everything about this ability", but it makes them large. |
| Static rule classes | Passive/trait/boss rules | Sim | Sim (pull calls) | Two-way: the sim calls into them and they call into the sim. |
| AI | Decisions | Sim (read and some writes: `Wake`, memory) | Sim (`IUnitAI`) | Three configuration paths (see S4). |
| `Campaign`/`Progression` | Roster rules | Content SOs, `ContentCatalog` | `CampaignScreens`, `BattleLauncher`, `BattleContext` | Clean: static functions over plain data. |
| `PlaybackDirector` | Playback clock, dispatch | Timeline, `UnitView` registry, `StatusDisplay` (static) | All views | Good hub. It also calls `StatusDisplay.Register` (global static mutation). |
| `BattleController` | Loop orchestration | Sim, Director, Input, and **five content-specific display components it adds itself** | Launcher, HUD, DevMenu, Tutorial | Boss mechanics (Freedom's Embrace, Time Unbound) are coded into the loop. |
| `CampaignScreens` | Screen flow + all metagame IMGUI | Launcher, Controller, Context, Progression, RosterSave, Tutorial | — | God-object: flow state, rendering, and game-rule calls mixed together. |
| `PlayerOrdersUI` | Order-input state machine + targeting previews + IMGUI | Sim, Director, Camera, Context | HUD, Tutorial, UnitPanel, DevMenu | 2,300 lines; other views find it with `FindFirstObjectByType`. |
| `SquadAssets` (Editor) | Content creation for missing assets, frozen migrations, **test fixtures** | Core | Scene builder, external simtest | Three jobs in one file (see C1). |

**Cross-system effects to keep in mind:**
- Changing how rules hook in (C2) changes the sim (C3), the AI (which reads rule state), and the popup text (behaviors' `Describe`). Plan these together.
- Changing status identity (S1) touches `ActionDefinition` assets, `StatusDisplay`, `StatusGlossary`, `GameText`, the Tuning window, and save data only if status ids are persisted (they aren't; rosters store action and Etching ids).
- Changing the composition root (S6) touches `CombatTestSceneBuilder`, because the builder *is* the scene wiring today.

---

## 4. Findings

### 4.1 Critical problems

#### C1. The test safety net is outside the repo, and its fixtures aren't the shipped content — **Confirmed**

- **Affected:** `Editor/SquadAssets.cs` (3,363 lines), the external `simtest` harness (`~/.claude/.../harness-backup/`), and all of `Core`.
- **Current pattern:** No in-repo tests (`com.unity.test-framework` is installed but unused). A .NET console project outside the repo compiles `Core/**` plus `SquadAssets.cs` and runs ~20 minutes of round tests. `SquadAssets` builds content *in memory* from init code. Separately, its own header says *"The assets are the source of truth … Change an existing ability by editing its asset … never here."* New abilities are written in `SquadAssets` first and then `Grant`ed onto assets.
- **Why it's a problem:** (a) The deterministic 6.8k-line sim is the riskiest thing to refactor, and nothing in version control guards it. (b) Once anyone tunes an asset in the Inspector or the Tuning window, the init code and the asset differ, and the tests keep passing against the *old* numbers. (c) `SquadAssets` mixes three jobs: asset bootstrap, frozen migration history (DataVersion 2–16 patches) and test fixtures.
- **Practical consequences:** Refactors can't be verified by anyone else, or by any other machine or session. Balance regressions in assets go undetected. The scratchpad copy of the harness has already been wiped once.
- **Proposed alternative:**
  1. Commit the harness to the repo now (`/Tests/SimTests/`, the .NET project as it is), with relative paths.
  2. Add **golden determinism tests**: for N fixed seeds plus scripted command journals, hash the resulting `Timeline` and compare to a stored value. This is the single best guard for C3-style refactors, because any change to tick order or rule order changes the hash.
  3. Split fixtures from bootstrap: tests should build their own small units and abilities through a `TestContent` builder, not depend on the full shipped kits. A separate *content test* (Unity EditMode, `AssetDatabase`) should load the **real assets** and run smoke battles.
  4. After that, retire the DataVersion history once every asset reports `DataVersion ≥ 16` (checkable with an editor script).
- **Tradeoffs:** Keeping the .NET harness is fast and already works, but it can't load real `.asset` files, so real-content tests must run in Unity EditMode (slower and needs the Editor). Golden hashes break on *every* intended behavior change, so they need a "re-bless" command and the discipline to look at diffs before re-blessing.

#### C2. Combat-rule extension is spread over seven mechanisms, many of them hard-coded checks in the core — **Confirmed**

- **Affected:** `BattleSimulation.*` (24 call sites into `EtchingTraits`/`ForsakenRules`/`DeliveranceParts`/`Passives` in the sim partials alone), `Passives.cs`, `Etchings.cs` (`EtchingTraits`, 674 lines), `Deliverance.cs`, `DeliveranceParts.cs`, `Makina.cs`, `Void.cs`, `Unit.cs`.
- **Current pattern:** See the table in §2.5. For example, `CanAfford` (in `BattleSimulation.cs`) has a strain check that asks a behavior, `ForsakenRules.HeldToLimit`, `def.UnravelsOverMaxStrain`, `EtchingTraits.SuffersPastMax` and `ForsakenRules.CapsEntropy`. `AttachBehaviors` special-cases `DeliveranceParts.LastAttachments`.
- **Why it's a problem:** The core sim has to know about every class, Etching and boss that changes a general rule. Each new piece of content edits shared hot paths, and nothing defines the order in which rules apply when several touch the same thing.
- **Practical consequences:** Content work keeps getting slower; changes to `CanAfford`, `DashUnitTo`, `ApplyStun` and similar are high-risk merge points; interaction bugs between Etchings and class rules are likely and hard to reason about; the same question ("can this unit go past max strain?") is answered in several places.
- **Proposed alternative:** Choose a **small, closed set of mechanisms** and write them down:
  1. **`ActionBehavior`** for rules that belong to one ability (unchanged).
  2. **Event and pipeline hooks** for rules that react to or change resolution: `TriggerBus` (after the fact) and **staged pipelines** in the style of `HitRule` for "change a number while it's being worked out". Add pipelines only where two or more rules already pull from the same place. Likely candidates from the code: `StrainCost`/`OverflowAllowed`, `DashResolution` (distance, speed, blink), `StunApplication`, `WindupScale`.
  3. **`ControlState`** for per-unit mechanic state.
  4. A **`BattleRule` module** interface (`Attach(BattleSimulation)` + optional `Tick`) that every static rule class becomes (`Passives`, `EtchingTraits`, `DeliveranceParts`, `StrategistPassives`, `DeliverancePassives`). The sim builds the modules for one battle from what's present (unit passives, traits, boss flags), instead of attaching every static class unconditionally.

  The rule: **the core sim may call hooks, never named content.**
- **Tradeoffs:** Pipelines add indirection, so "where does dash distance come from?" means looking at registered hooks instead of reading one method. Mitigate this with one file per hook type, and a debug dump of the hooks registered per battle. There's also a risk of over-generalising into a generic plugin bus. Avoid that by adding a hook only when an existing inline check moves into it. Tick and rule order must be preserved exactly (C1's golden tests catch this).

#### C3. `BattleSimulation` is a monolith with no internal boundaries, configured by reflection — **Confirmed**

- **Affected:** 31 `BattleSimulation.*.cs` partials plus 5 content files that extend it (~6.8k lines in the partials alone), `BattleTuning.cs`, `BattleSimulation.Journal.cs` (`CopySettings`), `Editor/TuningWindow.cs`.
- **Current pattern:** One class holds every subsystem's state (`pendingDashes`, `freeActions`, projectiles, tethers, Temperance, reinforcements, grapples, storms...) as private fields shared across partials. 165 `public` fields act as tuning knobs. `BattleTuning` writes overrides **by field name through reflection**. `Fork()` copies **every public primitive field** through reflection (`CopySettings`). The Tuning window lists fields through reflection.
- **Why it's a problem:**
  - Partials split files but **don't encapsulate**. Any partial can change any subsystem's state, so ownership is unclear.
  - **Renaming a field silently drops its tuning** (`ApplyTo` skips unknown names) and silently changes balance. `[FormerlySerializedAs]` can't help, because these are strings inside a list.
  - **Any new public field is automatically "tunable" and "fork-copied"**, including flags that are really runtime state. Any *non-primitive* setting (an object, a list, an AI with constructor arguments: `FreshAI` falls back to `AIRouter`) is silently *not* copied, so **predictions can differ from the real battle** without any error.
  - Content-specific subsystems (Temperance: 108 references) sit in the same namespace of fields as core mechanics.
- **Practical consequences:** It's hard to reason about or test subsystems on their own; tuning loss after renames goes unnoticed; prediction drift is a latent bug class; every developer needs to know the whole sim.
- **Proposed alternative:**
  - Pull **self-contained subsystems** into owned classes that the sim holds: `TemperanceSystem`, `ReinforcementSystem`, `ProjectileSystem`, `TetherSystem`, `GrappleSystem`... Each one owns its state, exposes `Tick(sim)`, and talks to the rest through the sim's emit, effect and hook API. Leave the core tick, effects, hits and statuses in the sim.
  - Replace the flat public fields with **`[Serializable]` settings classes per subsystem** (`FallRules`, `FocusRules`, `TemperanceRules`...), owned by a structured `BattleTuning`. The sim gets a `BattleRules` object at construction. `Fork()` passes the *same* `BattleRules` (or a deep copy) explicitly: no `CopySettings` reflection. The Tuning window can still use reflection *over the settings classes* for display, but storage becomes real serialized fields, which survive renames through `[FormerlySerializedAs]`.
  - Every non-data setting a fork needs (scripted AIs) is passed through an explicit `BattleSetup` record that both the real sim and `Fork()` use.
- **Tradeoffs:** This is a large mechanical move with real determinism risk, so do it subsystem by subsystem under golden tests. Moving `BattleTuning` from name-keyed entries to structured fields **needs a one-time migration** of `Resources/BattleTuning.asset` (an editor script that reads the old entries and writes the new fields). Extra classes mean more files, but each one is small and has one owner. Not recommended: splitting the sim into many interfaces or services. A handful of concrete subsystem classes is enough.

---

### 4.2 Significant improvements

#### S1. A status has no single definition — **Confirmed**

- **Affected:** `CombatTypes.cs` (`StatusIds`: 83 constants), `Unit.cs` (`StatusSpec`, `StatusLook`), `Presentation/StatusDisplay.cs`, `Core/StatusGlossary.cs`, `GameText`.
- **Current pattern:** A status is a string id. Its *behavior* is copied into each ability's `StatusSpec` (modifiers, flags). Its *look* is a built-in static table in `StatusDisplay`, **merged at battle load from every ability's `StatusLook`, last one wins, into a static dictionary** (`StatusDisplay.Register`). Its *description* is `StatusLook.Description` per spec, else a `GameText` override, else `StatusGlossary`'s built-in table.
- **Why it's a problem:** The same status can look different depending on which abilities happen to be in the battle and their load order. Statuses created in code (behaviors, Etchings) only get the built-in look. There's no one place to see "what is WRATH?". Global static state changes per battle.
- **Practical consequences:** Inconsistent presentation, hard-to-find authoring mistakes, and status meaning that drifts between abilities.
- **Proposed alternatives (pick one; see Q4):**
  - **(a) `StatusCatalog` asset:** one asset keyed by id holding look and description (and optionally default flags). `StatusSpec` keeps per-application numbers (duration, modifiers). Low migration cost, and the id stays a string.
  - **(b) `StatusDefinition` ScriptableObject** per status, referenced by `StatusSpec`. Strongest identity and validated by Unity, but every ability asset needs migrating, and code-created statuses need asset references.
  - Either way, `StatusDisplay` becomes an instance owned by the director (no static `Register`).
- **Tradeoffs:** (a) is the simplest change that fixes the actual problem; (b) is only worth it if statuses will gain more shared *behavior* data. My recommendation is (a), unless per-ability look overrides are an intended design feature.

#### S2. `ActionDefinition` is a ~110-field union type with two parallel ways to store behavior data — **Confirmed**

- **Affected:** `Core/ActionDefinition.cs`, `ActionBehavior.Param`, Inspector workflow.
- **Current pattern:** Every ability carries fields for every behavior family: aura, summon, charge, channel, aerial slam, traps, weakpoints, projectiles, transcend, chains, linked abilities. Some behavior numbers are dedicated fields; others are `Params` (string key → float) with defaults declared in code.
- **Why it's a problem:** The Inspector shows ~110 fields for a simple strike, and nothing says which ones a given `BehaviorId` reads. There are two equally valid places to put a new number. `Params` keys are unvalidated strings (`Param` throws only at runtime, when the code asks for a key that isn't declared).
- **Practical consequences:** Authoring mistakes (setting fields the behavior ignores), slow tuning, and a growing type.
- **Proposed alternatives:**
  - **(a) Recommended, cheap:** keep the flat data. Each behavior declares which *sections* it uses (`UsesSections => Aura | Projectile`), and a custom `ActionDefinition` inspector (or the existing Tuning window) shows only those, plus a validation pass. Rule: **shared concepts get fields; numbers only one behavior uses go in `Params`.**
  - **(b)** `[SerializeReference]` polymorphic modules (`ProjectileSettings`, `ChargeSettings`...). Cleanest data model, but a big asset migration and more awkward Inspector editing.
- **Tradeoffs:** (a) fixes discoverability without touching data; (b) fixes the model at a high migration cost. I'd advise against (b) unless the field count keeps climbing quickly.

#### S3. Unvalidated string ids everywhere, with silent fallbacks — **Confirmed**

- **Affected:** `ActionDefinition.BehaviorId` (`ActionBehaviors.Get` **silently returns `basic_attack`** for unknown ids), `UnitDefinition.AIProfile`, `ActionDefinition.SummonAIStyle`, `UnitDefinition.Passives`, `EtchingDefinition.Trait`/`RemovesBehaviors`, `StatusSpec.ForbidsActions`, `ActionDefinition.RequiredStatus` (pipe-separated), `UnitDefinition.ExcludedEtchings`.
- **Why it's a problem:** A typo makes an ability behave like a basic attack, or a passive just doesn't happen, with no error.
- **Practical consequences:** Content bugs that only show up in play.
- **Proposed alternative:** (1) Unknown behavior or AI ids **log an error once** (still fall back, so play isn't blocked). (2) One `Tools > Validate Content` command (extending `AbilityTextCheck`) that checks every id field against its registry. (3) Dropdown property drawers for the id fields that have registries (`BehaviorId`, AI style, trait). **Keep strings** as the storage format: they're save-friendly and diff-friendly.
- **Tradeoffs:** Small cost. Drawers need the registries to be listable, which they already are (`UnitAIs.Styles`, the behaviors map).

#### S4. Three ways to configure AI — **Confirmed**

- **Affected:** `UnitDefinition.AIProfile` (string), `UnitDefinition.AI` (`AIProfileDefinition` SO with reflection-by-name tuning), `ActionDefinition.SummonAIStyle` (string), `UnitAIs` (static registry with **shared static instances** in `Get`), `AIRouter` (per-sim cache of tuned instances).
- **Why it's a problem:** Two code paths decide which AI plays a unit. Shared static instances are safe only because AIs are written to keep no state (state lives in `BattleSimulation.Memory`), and nothing enforces that convention.
- **Proposed alternative:** One path: `AIProfileDefinition` (null → basic). Migrate the `AIProfile` strings to assets once, and make `SummonAIStyle` a reference. AIs are created per battle (`AIRouter` already caches them per sim), so the static `shared` dictionary goes away. Tuning storage follows C3's structured approach, or keeps name-keyed entries **with validation** in the content validator.
- **Tradeoffs:** Requires creating a few AI profile assets. In return it removes a whole branch of routing logic.

#### S5. Per-unit mechanic state: flat fields vs `ControlState` — **Confirmed**

- **Affected:** `Core/Unit.cs` (fields such as `BerserkLeft`, `BerserkOrigin`, `FrenzyTargetId`, `FrenzyStrikes`, `CacophonyPending`, `PsycheHysteria`, `StormDownUntil`, `SwayedFrom`...), `ControlStates.cs`, `Void.cs`, `Deliverance.cs`.
- **Why it's a problem:** `Unit` grows by every class's bookkeeping. `ControlState` exists exactly to avoid that, and it even carries the rule hooks (`OnStruck`, `OnDeath`, `OnDisplaced`).
- **Proposed alternative:** New mechanic state goes into `ControlState` subclasses. Migrate existing flat fields **when their mechanic is next touched** (not as a big-bang change). Keep generic fields (health, strain, phase, glide, jump) on `Unit`.
- **Tradeoffs:** `GetState<T>` is a short list scan, which is negligible. The behavior-specific fields will need explicit `Snapshot` and `Clone` handling (see S9).

#### S6. Three ways of wiring presentation, and two entry points — **Confirmed**

- **Affected:** `BattleController.StartBattle` (`GetComponent ?? AddComponent` for `DeliveranceDistortion`, `SummonViews`, `DodgeMoment`, `ReplayControls`, `TemperanceDisplay`), 27 `FindFirstObjectByType`/`FindObjectsByType` calls (`PlayerOrdersUI`, `UnitPanel`, `DevMenu`, `TutorialRunner`, `MakinaLooks` ×4, ...), serialized references, `CombatTestSceneBuilder` (writes the scene's wiring in code), `CampaignScreens` vs `PreBattleSetup` (one disables the other through `GetComponent`).
- **Why it's a problem:** Dependencies are hidden and depend on scene contents and lookup order. You can't tell from the scene or the code alone what a view needs. Boss-specific views are attached by the generic controller.
- **Practical consequences:** Fragile scene setup, extra work to add a second battle scene or a menu scene, and slow `Find` calls in hot paths (`MakinaLooks`).
- **Proposed alternative:** **One composition root per scene.** In the battle scene that means a `BattleScene` component (or `BattleController` grown into that role) that holds serialized references to every scene service and calls `Bind(BattleServices)` on views and displays that need them. Content-specific displays are **prefab children** of the battle root, enabled by data (for example "this encounter has Temperance"), not `AddComponent`ed. Remove `Find` fallbacks. The scene builder only lays out the map. Pick **one** entry flow (see Q6).
- **Tradeoffs:** More explicit `Bind` code, but no framework. Prefab-based wiring means the scene file must be kept correct, and `Build Scene` stops being the source of truth for wiring. That's a workflow change, so I'm asking about it (Q6).

#### S7. UI state machines are tangled with IMGUI drawing — **Confirmed** (the technology choice is a question)

- **Affected:** 17 `OnGUI` files. `PlayerOrdersUI` (2,338 lines: order mode state machine, targeting validity, previews, key handling, drawing), `CampaignScreens` (1,308 lines: screen flow, roster mutation calls, drawing, tooltips), `BattleHUD` (793 lines: rebuilds per-unit display state from events, then draws it).
- **Why it's a problem:** In IMGUI, state, input and layout all happen in one method that runs several times per frame. Logic (which order mode we're in, which campaign screen, what the player has picked) lives in the drawing code, so it can't be tested, reused or ported.
- **Practical consequences:** Any UI change risks logic regressions. Moving to UI Toolkit or uGUI would mean a rewrite. There's per-frame GC from IMGUI strings and styles.
- **Proposed alternative (independent of UI technology):** Extract plain C# **UI-state classes**: `OrderInputState` (mode, selected unit and ability, targeting validity using the sim), `CampaignFlow` (screen state machine and actions), `UnitHudModel` (per-unit display state built from events: `BattleHUD`'s inner class already is one). IMGUI then only draws them and forwards clicks. Whether to *then* move to UI Toolkit is Q1.
- **Tradeoffs:** This is a medium-sized extraction with no visible change. It's worth it whatever the final UI technology, because it's the step any migration needs first.

#### S8. Input: legacy API, hard-coded keys, collisions — **Confirmed**

- **Affected:** `PlayerOrdersUI`, `ReplayControls`, `TacticsCamera`, `InteractionCamera`, `ControlsLegend`, `DevMenu`, `TutorialRunner`, `UiDeclutter`, `Dev/DevInput`. `ProjectSettings.activeInputHandler = 2` (both). `InputSystem_Actions.inputactions` exists, unused.
- **Why it's a problem:** Keys are spread across 9 files with overlaps: `Space` (hold-Focus in orders; play/pause in replay), `R` (rotate while targeting; replay in `DevInput`). `ControlsLegend` has to be kept in sync with those files by hand. No rebinding or gamepad path.
- **Proposed alternative:** One binding source. Either (a) the Input System actions asset with action maps per context (Battle-Orders, Replay, Camera, Dev), or (b) a small static `Bindings` class that all code reads (and that `ControlsLegend` displays). (a) is the standard choice if gamepad or rebinding is ever planned; (b) is a one-hour change if not.
- **Tradeoffs:** (a) needs reworking each polling site into action reads, and IMGUI `Event.current` handling mixes awkwardly with it.

#### S9. Shared lists between `Timeline.InitialState` and live state (initial-state corruption) — **Confirmed by tests and FIXED (2026-12-01): `Snapshot()` copies every collection**

- **Affected:** `Unit.Snapshot()` (`Actions = Actions`, `Passives = Passives`, `Traits = Traits`... **shared references**), `BattleSimulation` ctor (`InitialState = start.Clone(); State = start.Clone();`: both snapshots share `start`'s lists), `BattleSimulation.Objectives.cs:61-62` (`u.Actions.Add/Remove` in place), `ForsakenAbilities.cs:317-318` (`u.Actions[i] = ...` in place). By contrast, `DeliveranceParts.cs:77` copies the list first, with a comment explaining why ("the opening snapshot keeps the old one"). So the hazard is known, but it's handled at each call site and missed at two of them.
- **Why it's a problem:** After a Forsaken changes form, or a proximity grant, the **initial state's** unit has the changed ability list. `Fork()` (prediction), `ScrubTo` (replay rebuild) and anything else that rebuilds from `InitialState` start from the wrong state.
- **Practical consequences (if confirmed):** Predictions that differ from what actually happens, and replays showing the wrong abilities. This is exactly the kind of bug that's very hard to trace.
- **Proposed alternative:** `Snapshot()` deep-copies the mutable collections (`new List<>(Actions)`, and so on), so call sites no longer need to remember. Add a determinism test: fork mid-battle after a form change, run both, compare timelines.
- **Tradeoffs:** A few extra list allocations per snapshot, which is negligible.

#### S10. Global mutable static state — **Confirmed**

- **Affected:** `Passives.AscensionHealth/Height/Seconds`, `NemesisSeconds`, `NemesisDamageBonus` (`public static float`: tuning that isn't in `BattleTuning` and that forks don't own); `StatusDisplay` (static, re-registered per battle); `UnitAIs.shared`; `ActionBehaviors.Register` (public changes to a static map); `GameText` static cache; `EtchingDefinition.Allocate` (a test seam); `UiDeclutter` (static toggle).
- **Why it's a problem:** Tuning is split between assets and statics. If Enter Play Mode Options (no domain reload) is ever turned on, state leaks between play sessions. Ownership of per-battle data is unclear.
- **Proposed alternative:** Rule numbers move into C3's structured rules. Per-battle registries become instances owned by the battle (`StatusDisplay`) or the sim (AIs). Static *immutable* registries (`ActionBehaviors`, the `UnitAIs` factory) are fine. Remove `Register` unless something external needs it. `GameText`'s static cache is acceptable (it's read-only content), but add a reset on domain reload.
- **Tradeoffs:** Small.

#### S11. A corrupt save is treated as no save — **Confirmed**

- **Affected:** `RosterSave.Load` (catches everything, returns null), `CampaignScreens.Start` (`roster == null → Screen.NewCampaign`).
- **Why it's a problem:** A JSON error (for example after a field rename) shows "New Campaign", and confirming it overwrites the player's file.
- **Proposed alternative:** Distinguish *missing* from *unreadable*. On unreadable, keep a `.bak` copy and tell the player. Save with write-temp-then-rename. Add a `SaveVersion` to `SquadRoster` for future migrations.
- **Tradeoffs:** None worth mentioning.

#### S12. Wording comes from five sources — **Confirmed** (whether it matters depends on Q5)

- **Affected:** `GameText` (keyed overrides; used in only 11 files), inline literals elsewhere (e.g. ~40 in `PlayerOrdersUI`), `ActionDefinition.Description/Details/TipOverrides`, `StatusGlossary` defaults, `StatusLook.Description`.
- **Why it's a problem:** It isn't one, *unless* localization or a wording pass by non-programmers is planned. Today the system works and is documented.
- **Proposed alternative:** If localization is planned, standardize on `GameText` keys for all UI text (or adopt `com.unity.localization`) and give content text its own table. If not, **leave it alone**, and only add a rule that new UI text goes through `GameText`.

---

### 4.3 Optional improvements

| # | Finding | Proposal | Tradeoff |
|---|---|---|---|
| O1 | **Asmdef hygiene.** `Apotheom.Core.asmdef` is named `Core`. Editor and Dev code have no asmdef (compiled into Assembly-CSharp), in the global namespace. A stale `NewAssembly.csproj` is at the repo root. | Rename to `Apotheom.Core`. Add `Apotheom.Editor` (editor-only) and `Apotheom.Dev` asmdefs plus namespaces. | Renaming the asmdef can break GUID references (they're GUID-based, so it's low risk). Faster iteration. |
| O2 | **`TimelineEvent.Payload` is `object`.** Structs get boxed, and consumers cast. | Leave it. Typed events would mean ~60 event types × consumers. Possibly add `TryGet<T>(out T)` helpers. | The boxing cost is trivial at this event volume. |
| O3 | **Very large presentation files:** `CombatVfx` (2,183 + 4 partials), `PlayerOrdersUI` (2,338). | Split along responsibilities *after* S7 extracts state, not before. | Splitting now would just spread the coupling across files. |
| O4 | **Unused packages:** `visualscripting`, `multiplayer.center`, probably `collab-proxy`. Input System is installed but unused (see S8). | Remove what isn't used. | Check that no assets reference Visual Scripting first. |
| O5 | **Repo hygiene:** untracked `Assets/_Recovery/` (scene recovery file), template `TutorialInfo`/`Readme.asset`. | Delete or ignore after checking. | — |
| O6 | **Core depends on UnityEngine.** It's "headless" in the sense of *no scene*, not *no engine*. Native-backed calls (`Quaternion.AngleAxis`) break the external harness. | Write down the rule: "Core may use UnityEngine *value types and ScriptableObject data only*; no native-backed APIs." Optionally `noEngineReferences: true` with a small math shim. That's a large change and not needed. | Documenting the rule costs nothing; enforcing it with an analyzer is optional. |
| O7 | **Definition assets split across assemblies and menus** (`TacticsGame/` vs `Tactics/` menu prefixes; `EncounterDefinition`, `CampaignDefinition`, `MissionBuilderDefinition`, `TutorialDefinition`, `MapTemplate` live in Presentation because they reference prefabs). | Make the menu prefix consistent. Leave the split: it follows the dependency rule correctly. | — |
| O8 | **`ActionBehavior` serves sim, popup text and AI roles.** | Keep it. Cohesion by ability is the right axis here. Only split if `Describe` overrides grow large: a parallel `AbilityTipWriter` per behavior. | — |

### 4.4 Deprecated systems (survey added 2026-12-01)

Found by searching the code for legacy and migration markers, scanning every asset for references by GUID, and comparing what the code supports with what the content uses. Every registered behavior id (127) is used by some asset, so there's no dead *behavior* code. The dead weight is in systems, migrations and assets.

**Dead systems: code with no content behind it**

| # | System | Evidence | Footprint | Notes |
|---|---|---|---|---|
| D1 | **Upgrades and currency** (`UpgradeDefinition`, `ContentCatalog.Upgrades`, `SquadRoster.Currency`/`OwnedUpgrades`/`GiveUpgrade`, `EncounterRewards`, enemy `Upgrades` lists, `ScheduleDrop` upgrades, `BattleContext.Placement.Upgrades`) | **0** `UpgradeDefinition` assets; every `Upgrades` list in assets and scenes is empty. Grasp, Etchings and rituals replaced it as the progression system. | ~42 references in 11 files; 6 test files | `Unit.UpgradeModifiers`/`UpgradeActionModifiers` **stay**: they also carry Etching modifiers (renaming them to `GrowthModifiers` is part of the retirement). Old saves keep working: JSON ignores fields that no longer exist. |
| D2 | **Energy resource** (`MaxEnergy`, `StartingEnergy`, `EnergyCost`, `EnergyGain`, `ActionBehavior.EnergyCost`, `EnergyChanged` event, HUD bar, tooltip lines) | All 39 units have `MaxEnergy: 0`; all 229 abilities have `EnergyCost: 0` and `EnergyGain: 0`. The Fighter moved to strain in data version 2. | ~50 references in ~18 files | 4 fields fewer on the two biggest definition types, before Phase 3 redesigns their Inspector. |

**Finished migrations: run-once code whose job is done**

| # | Migration | Evidence it's finished |
|---|---|---|
| D3 | `StatusSpec`'s old one-field-per-bonus layout (`OnAfterDeserialize`, 15 hidden fields) | No asset has a non-default value in any old field (85 assets still carry the keys at their defaults; Unity drops them on the next save). |
| D4 | `[FormerlySerializedAs("Block")]` on `UnitDefinition.Universal` | No unit asset has the old `Block:` key. |
| D5 | `ProgressionConfig.LegacyEtchings`, `EtchingData`, `EtchingAssets.MigrateLegacy`, the "Etchings no longer in the game" cleanup in `CombatTestSceneBuilder` | `LegacyEtchings: []` in `Progression.asset`; all 46 Etchings are assets. |
| D6 | `SquadAssets` DataVersion patch history (`ActionPatches`, unit patches, `PatchBaseline`, `Upgrade`, `OldDescriptions`, reset-to-defaults for assets before version 7) | Every asset in use is at version 15 or 16; the only older ones (versions 0 and 3) are the orphans in D7. The init code itself stays until Phase 8, because the tests build from it. |

**Orphaned assets: nothing references them**

| # | Assets | Status |
|---|---|---|
| D7 | `Units/Enemy Units/Gunner`, `Units/Enemy Units/Brawler` (replaced by the Caster and Brutebeast), `Actions/RifleShot.asset` (a root-level duplicate), `Fighter/FocusedStrike` + `FocusedStrikeEmpowered` (replaced by Steady Strikes in version 4) | Referenced by nothing, or only by `ContentCatalog`. Clearly superseded. |
| D8 | `Bosses/Alio/Strike`, `Bosses/Revl/Strike`, `Bosses/Wex/Strike`, `Bosses/Syne/Amahaltel`, `ScryTheMeek`, `WidenTheScope`, `Strategist/PressurePoints`, `Strategist/CompositionsOfDestruction` | Referenced by no asset. The two Strategist ones are still given out by the `SquadAssets` init code (the asset/init-code split from C1); the boss ones aren't created by any code. Deleting them also orphans `Ripples`, `HeavyStrike` (the Brawler's) and the Composition summon unit, and leaves the `scry`, `pressure_points` and `composition` behaviors unused. |
| D9 | `Units/Test/Test.asset` (+ `Test.prefab`) | Only in `ContentCatalog`; used by `Build Scene` as the placeholder unit. Retire with the scene-builder change in Phase 7. |
| D10 | `Assets/Readme.asset`, `Assets/TutorialInfo/` | Unity project-template leftovers (the URP sample readme). Unrelated to the game's `Assets/Tutorial`. |

**Small leftovers**

| # | Item | Proposal |
|---|---|---|
| D11 | `BattleSimulation.CanCancelMove(..., out float strainCost, ...)`: the cost is always 0, "kept for callers that show a cost" | Drop the parameter. |
| D12 | `Dev/DevInput` (R replays a finished battle) next to `ReplayControls`; `AutoPlayerInput` (enabled in the scene, but `PlayerOrdersUI` is the provider) and `PlayerOrdersUI.AutoPlay` | Dev stand-ins. Keep only the ones you still use; the rest go, or fold into the Dev action map in Phase 7. |

**Decisions (2026-12-01):** D1 upgrades and currency: **retire**. D2 energy: **retire**. D8: **delete all eight** (and their init code, so `Build Scene` can't recreate them). D12: **keep `DevInput`**; remove `AutoPlayerInput` and `PlayerOrdersUI.AutoPlay`.

**Superseded paths already retired by their own phase** (listed so the inventory is complete; not repeated in Phase 2): the `AIProfile` string (S4, Phase 3); per-ability `StatusLook` (S1, Phase 3); `PreBattleSetup` and `roster.json` (S6, Phase 7); legacy `Input.*` and IMGUI (Phase 7); `SquadAssets` init code, `ProgressionConfig.DefaultEtchings` (code-defined copies of the 46 Etching assets, used by 15 test files) and the `DataVersion` fields (Phase 8, once tests use their own fixtures). The placeholder looks (`UnitLooks`, `MakinaLooks`) aren't deprecated: several units still have no model.

---

## 5. What to keep: patterns that are already right

These are the **reference patterns** the refactor should consolidate onto, not replace:

1. **Sim → Timeline → Playback.** Headless deterministic simulation, append-only events, views rebuilt from events. Keep this boundary absolutely strict: views never write to the sim, and the sim never knows about views.
2. **Journal + Fork for prediction.** Elegant, and it gets correctness from the same code path. It needs S9 and C3's explicit setup to be fully trustworthy.
3. **`ActionBehavior` (strategy) + `ActionDefinition` (data).** The right split. It needs validation (S3) and Inspector discoverability (S2), not a redesign.
4. **`HitRule` with `HitStage`.** The model for C2's staged pipelines.
5. **`ControlState`.** The model for per-unit mechanic state (S5).
6. **`TriggerBus`.** Fine as is: synchronous, ordered by subscription, and copy-on-fire.
7. **`Campaign` / `Progression` as static functions over plain serializable data.** Simple and testable. No need for services or managers here.
8. **`Modifier`/`ActionModifier` + `StatFold`.** One stat-composition model for upgrades, statuses and Etchings. Good consolidation already in place.
9. **Assets as the tuning source of truth, edited through a Tuning & Text window.** A good workflow. C1 only asks that the tests respect it.

**What I'm not recommending:** a DI container (Zenject/VContainer), an ECS or DOTS rewrite, a global event bus replacing direct calls, converting every string id into SO references, or making `BattleSimulation` interface-heavy. Each one moves complexity around rather than reducing it at this project's scale (single-player, one battle scene, one developer plus AI).

---

## 6. Architectural problems vs style preferences

| Item | Type | Recommendation |
|---|---|---|
| C1–C3, S1, S3, S6, S9, S11 | **Architectural**: correctness, ownership or growth | Act |
| S2, S4, S5, S7, S8, S10 | **Architectural**: maintainability | Act, in order |
| S12, O7 | Depends on product plans | Decide first (Q5) |
| Long narrative XML doc comments that cite content names | **Style.** Valuable as design memory, but they go stale when content is renamed | Keep. Don't cite content in *core* comments once C2 removes content from the core |
| C# 4-era syntax (`if (X != null) X(...)` instead of `?.Invoke`, explicit `out` declarations, `{ get { return x; } }`) | **Style** | Leave. Optionally adopt modern syntax in new code only; don't churn existing code |
| Many small types in one file (`ActionBehavior.cs` holds effects, tips, instances) | **Style** (mild) | Leave |
| `partial class` file splitting by itself | **Style**. The problem is the missing encapsulation (C3), not the partial keyword | — |

---

## 7. Risks and potential regressions

| Risk | Where | Mitigation |
|---|---|---|
| **Determinism and tick-order drift** | Any move of code between subsystems or into hooks (C2, C3) | Golden timeline hashes per seed and journal (C1) *before* starting; one subsystem per change; never reorder hook registration without re-blessing on purpose |
| **Serialized data loss on rename** | `ActionDefinition`, `UnitDefinition`, `StatusSpec`, `BattleTuning` | `[FormerlySerializedAs]` on every renamed field; name-keyed stores (`BattleTuning`, `AIProfileDefinition`, `Params`) need explicit migration scripts; check `git diff` on assets after each step |
| **Inspector edits overwritten** | Migration scripts, `SquadAssets`, `Build Scene` | Migration scripts only *move* data and never write defaults; run them on a clean working tree and review the asset diffs |
| **Save compatibility** | `SquadRoster` stores ability, Etching, upgrade and class **ids** | Never rename ids without an alias table; add `SaveVersion` (S11) before anything else touches roster data |
| **Prediction diverging from reality** | Fork + C3 settings work | Fork-equivalence test: fork at random points, apply the same orders, compare timelines |
| **Scene wiring regressions** | S6 | Do it after S7 state extraction; play-test checklist (campaign → battle → replay → upgrades) |
| **Hidden coupling through statics** | S10 | Remove one static at a time; turn on "Enter Play Mode without domain reload" as a test after S10 |
| **Scope creep into a rewrite** | Everything | Each phase in §8 ships on its own and leaves the game playable |

---

## 8. Decisions (answered 2026-12-01) and what they change

| # | Question | Decision | Consequence for this audit |
|---|---|---|---|
| Q1 | UI technology | **IMGUI is a prototype; the target is UI Toolkit** | S7 extraction (UI state out of the drawing code) is a prerequisite. Screens then move to UI Toolkit one at a time. New UI is written in UI Toolkit from now on. |
| Q2 | Tests | **Commit the existing .NET harness** | Phase 0 step 1. EditMode content tests are added later (Phase 8). |
| Q3 | Content source of truth | **Assets only; retire the init code** | Tests build their own small fixtures. `SquadAssets` init code and the DataVersion history are removed once nothing depends on them. |
| Q4 | Status identity | **One look and description per status** | S1 option (a): a `StatusCatalog` asset keyed by id. `StatusLook` on `StatusSpec` is migrated into the catalog and then removed. |
| Q5 | Wording | **Wording edits by non-programmers; no localization** | S12 becomes an action item: all UI text goes through `GameText` keys (UI Toolkit screens included). Content text (ability descriptions, status descriptions) stays on its assets and catalog. |
| Q6 | Scene workflow | **Prefab wiring; drop `PreBattleSetup`** | S6 as proposed: one composition root on a battle-root prefab; Build Scene only lays out maps; `CampaignScreens` (later `CampaignFlow`) is the only entry point. A dev quick-battle can be a `CampaignFlow` option instead. |
| Q7 | Content scale | **A lot more content** | C2 goes all the way: `BattleRule` modules plus staged hook pipelines are the *only* way to add rules, and `EtchingTraits` moves fully onto hooks. S2 should be revisited if `ActionDefinition` keeps growing (option (b), polymorphic modules). Validation (S3) becomes more important. |
| Q8 | Replays | **Replays are saved to disk and shared** | **New critical item C4** (below). |
| Q9 | Input | **Gamepad and rebinding planned** | S8 option (a): Input System action maps per context. Legacy `Input.*` polling is removed, and `activeInputHandler` is set to Input System only. UI Toolkit navigation follows the same action maps. |
| Q10 | CLAUDE.md rule | **Keep protecting Inspector edits** | Migration scripts only *move* data and never reset or overwrite values. Every migration's asset diff is reviewed before commit. The CLAUDE.md line should be restored (your call: it's your file). |

### C4. Saved, shared replays need a data-only, versioned battle record — **Critical** (new from Q8)

- **Affected:** `BattleSimulation.Journal.cs` (the journal is `List<System.Action<BattleSimulation>>`: 19 call sites record **closures**), `BattleTimeline` (`object` payloads holding `List<Vector3>`, `ActionDefinition` references in places), `BattleState` (references ScriptableObjects directly), `EncounterSpec`, and every setup call made outside the sim (`OnSimCreated` handlers: reinforcements, tutorial rules).
- **Current pattern:** Prediction replays closures in memory. Nothing describes a battle as plain data.
- **Why it's a problem:** Closures can't be serialized. A replay file needs to be able to rebuild the battle as (initial setup + seed + ordered commands). Shared replays must also produce the *same* result on another machine and, ideally, after a content or tuning change.
- **Practical consequences:** Saved replays aren't possible without this. Any tuning edit silently breaks old replays unless the replay pins the content it was played with.
- **Proposed alternative:**
  1. **A battle record as data:** `BattleRecord { FormatVersion, GameVersion, ContentHash, Seed, Setup, Commands[] }`. `Setup` lists units by content ids (class, loadout, upgrades, Etchings, wounds), the map id, encounter rules and `BattleRules`. Each command is a tagged record with its sim time or tick (`SubmitCommand`, `SubmitDodgeDash`, `CancelMove`, `StopWait`, `RunUntil`, `ScheduleDrop`...). The in-memory journal and `Fork()` use the **same records**, so prediction and saved replays share one code path.
  2. **Replay from the record, not from the timeline.** The timeline is derived output. Storing it is optional (useful for scrubbing without re-simulating).
  3. **Content pinning:** a hash over the content the battle uses. On load, if the hash differs: either refuse ("made with an older version") or replay anyway with a warning. Decision needed (Q11).
  4. **Cross-machine determinism:** the sim uses `float` and `UnityEngine.Mathf`. Mono and IL2CPP on x64 are deterministic in practice for the same build, but not guaranteed across CPU architectures or compiler settings. Shared replays between desktop players on the same build are low risk. Cross-platform (for example ARM consoles or mobile) would need fixed-point math, which is a very large change. Decision needed (Q12).
- **Tradeoffs:** Command records are explicit and slightly more verbose than closures. Every new external entry point into the sim needs a record type, which acts as a useful guard: it makes "outside input" an explicit list. This work belongs together with C3's explicit `BattleSetup`/`BattleRules` (the same objects become the record's `Setup`).

---

## 9. Suggested refactoring order (revised for the decisions)

Each phase leaves the game playable and can be merged on its own. Later phases depend on earlier ones.

**Phase 0: Safety net**
1. Commit the .NET sim harness into `/Tests/SimTests` with relative paths (Q2).
2. Golden determinism tests (timeline hash per seed and journal) and a fork-equivalence test. Write the S9 test first.
3. Restore the Inspector-edits rule in `CLAUDE.md` (Q10, your edit) and write `Documentation/DesignPrinciples.md` (done alongside this revision).

**Phase 1: Cheap correctness and hygiene**
4. ~~S9: deep-copy collections in `Unit.Snapshot()`~~ **Done 2026-12-01.**
5. ~~S11: save robustness, `.bak` copy, `SaveVersion`.~~ **Done 2026-12-01:** unreadable saves are copied aside and reported over every campaign screen; writes go through a temp file, keeping the previous save as `.bak`; `SquadRoster.SaveVersion` (0 = older saves; newer than the build: unreadable, never overwritten).
6. ~~S3: errors on unknown ids, plus a `Validate Content` command.~~ **Done 2026-12-01:** unknown behavior and AI ids are reported once (`CoreLog`) and fall back as before; `Core/ContentIds.cs` lists passive and trait ids; **Tools > Combat Test > Validate Content** checks every asset (0 problems at the time). Dropdown drawers for id fields are still to do (moved to Phase 3, with S2's inspector).
7. ~~O1/O4/O5~~ **Done 2026-12-01 (as decided):** Core assembly renamed to `Apotheom.Core`; Editor and Dev keep no asmdef (the Editor eval scripts use their types directly); Visual Scripting and Version Control packages removed (Multiplayer Center kept); `Assets/_Recovery` deleted.

**Phase 2: Retire deprecated systems (§4.4)** *(inserted 2026-12-01; the later phases moved down one)*

It comes before data identity on purpose. Each later phase gets smaller with this dead weight gone:
- Phase 3's ability and unit Inspector (S2) won't have to design around four energy fields.
- Phase 3's status catalog (S1) won't stack a second migration on top of `StatusSpec`'s finished one.
- Phase 4's battle setup and replay records (C4) won't have to encode upgrades that no content uses.

Everything here is a deletion, guarded by the golden timelines. Energy is 0 and upgrade lists are empty everywhere, so **the hashes must not change**: any change means something wasn't dead after all.

8. ~~Finished migrations (D3–D6):~~ **Done 2026-12-01.** `StatusSpec` old layout, `FormerlySerializedAs("Block")`, legacy inline Etchings, `SquadAssets` patch history and `OldDescriptions`. Keep the init code itself (tests) and the `DataVersion` fields until Phase 8.
9. ~~Orphaned assets~~ **Done 2026-12-01:** D7, all of D8 plus its cascade (Ripples, HeavyStrike, the Composition unit; the `scry`, `pressure_points` and `composition` behaviors with their sim, VFX and look code; `InertAI`), D10. Files went to the Recycle Bin. Two golden hashes were re-blessed: the in-memory Strategist lost Pressure Points, and its random-order test battles diverge exactly there.
10. ~~Upgrades and currency (D1)~~ **Done 2026-12-01.** Was: remove the pipeline, rename `Unit.UpgradeModifiers`/`UpgradeActionModifiers` to `GrowthModifiers`/`GrowthActionModifiers`, and update or delete the 6 test files that cover it.
11. ~~Energy (D2)~~ **Done 2026-12-01** (the `ActionStat` slot stays as `RetiredEnergyCost`, since assets save that enum as a number). Was: remove the fields, the behavior hook, the event, the HUD bar and the tooltip lines.
12. ~~Leftovers~~ **Done 2026-12-01:** D11; D12 kept `DevInput`, removed `AutoPlayerInput` (and its scene component) and `PlayerOrdersUI.AutoPlay` (and its Dev Menu toggle).
13. ~~Verify~~ **Done 2026-12-01:** Validate Content 0 problems, Unity recompiles clean, golden hashes unchanged by D1, D2, D3–D6, D11 and D12. Was: run **Validate Content**, the full suite and a Unity recompile. Update `DesignPrinciples.md` if anything it names is gone.

**Phase 3: Data identity**
14. ~~S4: one AI configuration path.~~ **Done 2026-12-01 (decided: the style string).** `AIProfileDefinition` (no assets used it), the `AI` fields and the AI Profiles tab are gone; `AIProfile`/`SummonAIStyle` are dropdowns; `AIRouter` makes its own AI instances per battle (the static shared ones are gone; the golden hashes didn't change, so no AI kept hidden state).
15. ~~S1: `StatusCatalog`~~ **Done 2026-12-01 (decided: everything in the catalog asset).** `Assets/Resources/StatusCatalog.asset` holds all 106 statuses' looks and descriptions, migrated from the code tables, your 56 GameText description edits and the 18 per-ability looks with **zero differences** from what was shown before. The code tables, `StatusLook`, `StatusDisplay.Register` and the GameText status lines are gone; `StatusDisplay` is a read-only view of the catalog (no per-battle state), so it stays static. The Statuses tab edits the catalog.
16. ~~S2~~ **Done 2026-12-01.** Behaviors declare the specialist sections they read (`ActionBehavior.Sections`); the ability Inspector and the Tuning window show the common sections, the behavior's, and any section the asset has set (an ability hides 11 of 12 specialist sections on average; "Show every section" shows all). Id fields are dropdowns (behavior, AI style, passive, trait, status: + adds a new status to the catalog, as decided). Validate Content errors on status ids missing from the catalog.

**Phase 4: Simulation inputs as data (C4 + C3, first half)**

*Decisions (2026-12-01):* rules flat in one `BattleRules` class now (same field names, header groups; split per subsystem in Phase 6), stored in full on the BattleTuning asset. Replays: save/load API plus Dev Menu "Save replay" / "Load replay" only (player UI in Phase 7). The tutorial's "hold enemies" (HeldAI) and "squad always dodges", and the Dev Menu's god mode / one-hit kills, become recorded battle commands. Survey findings: 84 plain public sim fields (~76 tuning; per-battle: HoldVictory, AwaitReinforcements, Dev flags, PlayersAlwaysDodge, NoDodges); BattleTuning's `MoveCancelStrainPerSecond = 4` names no field (silently ignored today; drop it in the migration and say so); 19 journaled calls; `UnitCommand` holds ActionDefinition references (records need action ids).
17. ~~Structured rules, explicit setup~~ **Done 2026-12-02.** `BattleRules` (77 sim rules + the 6 static passive numbers) is a flat serialized class the battle gets a copy of; `BattleTuning` holds it in full (your 6 overrides migrated unchanged; the orphaned `MoveCancelStrainPerSecond` dropped). The per-battle switches (HoldVictory, AwaitReinforcements, dev cheats, tutorial rules, NoDodges, and the new HoldEnemies that replaced `HeldAI`) are journaled `BattleFlag` settings. `Fork()` passes the rules and replays the settings; `CopySettings` reflection is gone. Found and fixed on the way: `Unit.Snapshot()` dropped `ReactionSpeed`, so 14 tuned units reacted at the default.
18. ~~Command records, BattleRecord~~ **Done 2026-12-02.** The journal is a list of `BattleCall` data records (20 kinds); `BattleRecord` = header (format, build, platform, content hash) + seed + rules + every starting unit (`UnitRecord`) + map + calls. `BattleRecords` (Presentation) saves and loads JSON under `persistentDataPath/replays`, hashes the content a battle reaches, and refuses a record with another format, platform, build or content. Dev Menu: Save this battle / Play a saved one (player UI in Phase 7). Verified: a real 25 s battle replays from JSON ids alone to the same 1,098 events; the in-scene replay path works in Play mode.

**Phase 5: Rule extension consolidation (C2, full scope per Q7)**
*Decisions (2026-12-02):* hook points are typed pipelines like `HitRule` (a context object per point, handlers in a fixed order); the core gets its hooks now, and the content files themselves move in Phase 6. Named `RuleModule` (not `BattleRule`) so it isn't confused with the `BattleRules` settings class.

19. ~~Introduce rule modules~~ **Done 2026-12-02.** `Core/RuleModules.cs`: a stateless `RuleModule` (`Attach(sim)`) per rule set (Passives, Etchings, Deliverance's parts, the Forsaken, the Strategist, Deliverance's passives), attached in the fixed order `RuleModules.All`. The order is part of the rules, because scales multiplied in another order can round differently.
20. ~~Staged hook pipelines, then EtchingTraits~~ **Done 2026-12-02.** `Core/BattleHooks.cs`: `Hook<T>` plus 19 hook points (windup scale, ability start/windup/started, strain limit and spend, blocked damage, can-Unravel, Unravel prevent/scale/stun, dodging, dashing, cooldown scale, walk starting, unit arriving, tick, dev kill, Transcended guard). Each replaced an inline check that already existed. The core simulation (`BattleSimulation*.cs`) no longer names any passive, Etching, boss part or class. Golden hashes are unchanged.
21. ~~S5: flat `Unit` fields → `ControlState`s~~ **Done 2026-12-02 for the Forsaken's psyche:** the 10 Berserk/Frenzy/Cacophony/Hysteria/form fields moved into `PsycheState` (`Unit.Psyche`, created on first use). Still flat, and moving with their subsystems in Phase 6: `HomeTeam`/`SwayedFrom` (sway) and `StormDownUntil` (Temperance).

**Phase 6: Simulation structure (C3, second half)**
*Decisions (2026-12-02):* callers go through the subsystem (`sim.Temperance.Start(...)`), with no facades on the sim; `BattleRules` is split into a group per subsystem, with a one-time migration that keeps every BattleTuning value and the replay format raised to 2 (older replays are refused); and after the four subsystems, every content partial becomes an ordinary class.

22. ~~Extract subsystems~~ **Done 2026-12-02.** `Core/Systems/`: `TemperanceSystem`, `ReinforcementSystem`, `ProjectileSystem`, `TetherSystem` and `GrappleSystem`, then the generic mechanics that had been content partials: `VoidSystem` (VOIDED, Cross Beyond Thresholds), `WeakpointSystem`, `WallSystem` (Obstruction) and `MeldSystem` (Stitch). Each one ticks at the same place in the tick as before.
   - **Rules split:** `BattleRules` keeps the 35 core numbers flat and adds 8 `RuleSettings` groups (Grapples, Reinforcements, Temperance, Tethers, Weakpoints, Deliverance, DeliveranceParts, Passives). The BattleTuning asset was migrated value for value (48 values moved), and `BattleRecord.CurrentFormat` is now 2. The Tuning window draws the groups nested.
   - **Content partials:** all 10 are now ordinary classes.
     - Static classes taking the sim: `Passives.Ascend`, `StrategistPassives`, `Countersign`, `ForsakenRules`, `ForsakenPsyche`, `DeliverancePassives` (Split The Minds, Freedom's Embrace), and `DeliveranceParts` (Imprint, ghosts, the parts' tick).
     - Generic helpers moved into the core: `ForceAction`, `ForceBlock`, `ForceStart`, `FreeToAct`, `DropOrders`, `StunAllBut`, `HoldsOn`/`BackToOne`, `CreepWhileDeciding`, `WhenSettled`, `RestoreHealth`, `SwapUnits`, `NextSerial`.
     - Makina is a core unit kind, so its file became the core partial `BattleSimulation.Makina.cs`.
   - **New hook points**, each placed where the old call was: `Inviolable` (Split The Minds: no stun, void or weakpoint break), `HitIntercepting` (COUNTERSIGN), `TimersExpired` (the Forsaken's form tick), `CostsPaid` (Devour's HYSTERIA), `HoldingOn` (Split The Minds at death) and `PassivesTick` (Deliverance's parts).
   - **Results:** golden hashes unchanged throughout, and the full suite passes (new round `ONLY=sys`: rules clone deep, missing groups get defaults, forks get their own subsystems).
   - **Correction to S5/21:** `StormDownUntil` belongs to the map objectives' storms, not Temperance. It, `HomeTeam` (INSANITY, sway) and `SwayedFrom` are still flat `Unit` fields; no subsystem was extracted that owns them.

**Phase 7: Input and presentation**
*Decisions (2026-12-02):* do steps 23-25, then migrate the campaign screens as step 26's first screen and stop for review before the HUD and orders UI. Input: a new `GameControls.inputactions` with a generated C# class (the unused `InputSystem_Actions` template is deleted). Gamepad: full keyboard/mouse; gamepad bindings for camera, replay and menus (gamepad order targeting deferred: it needs a target-cycling or virtual-cursor design). Rebinding: overrides saved as JSON in PlayerPrefs, a Controls screen in UI Toolkit as the first new screen, and `ControlsLegend` shows the live bindings.
23. ~~S8: Input System action maps~~ **Done 2026-12-02.** `Assets/Input/GameControls.inputactions` (maps Orders, Camera, Replay, UI, Dev; schemes Keyboard&Mouse and Gamepad) with its generated `GameControls` class. `GameInput` (Presentation/Input) owns the one instance: `Take(action)` consumes a press once per frame, `Display(action)` names the live binding, and rebinding overrides are saved as JSON in PlayerPrefs. No legacy `Input.*` is left, and the player setting is Input System only (`activeInputHandler: 1`; the Editor needs a restart to pick it up). The unused `InputSystem_Actions` template is deleted. `ControlsLegend` lists the live bindings.
24. ~~S7: extract state from the IMGUI classes~~ **Done 2026-12-02.**
    - `OrderInputState` (Presentation/Orders) holds the order flow: mode, selection, the plan, picking, grapple and mesmer steps, and the messages. `PlayerOrdersUI` reads input, draws, and forwards a `WorldPick` to `State.Click`.
    - `CampaignFlow` holds the campaign loop: screen, roster, save, mission choice, upgrades and the Dev helpers. `CampaignScreens` draws it.
    - `UnitHudModel` holds the per-unit readouts and the log, rebuilt from the timeline. `BattleHUD` draws it.
    - New text goes through `GameText` (`hud.*`, `campaign.*`, `controls.*`). Still open: order hints that name literal keys, and the sim's reason codes ("out of range"), which are still English.
25. ~~S6: composition root~~ **Done 2026-12-02.**
    - `Assets/Prefabs/BattleRoot.prefab` holds the battle's components: controller, director, launcher, campaign screens, orders, HUD, effects, the content displays and the UI Toolkit screens.
    - `BattleScene` (`DefaultExecutionOrder(-1000)`) holds a `BattleServices` and calls `IBattleBound.Bind(services)` on every component under it, then on the scene pieces it names (Context, Maps, CameraRig, Interaction).
    - No component finds or adds another. The `Find` calls left are world-content queries, not wiring: `BattleContext` (elevation blocks), `BattleLauncher` (stray unit views), `TacticalView` (renderers) and the `UnitHighlighter` singleton.
    - `PreBattleSetup`, `roster.json` (`RosterSave` now takes the file it uses) and `DevInput` are removed. D12: the replay key moved to `ReplayControls` (Replay/Watch).
    - D9: `Units/Test` is removed from the catalog and trashed. `Build Scene` now instantiates the BattleRoot prefab instead of building the placeholder unit. It wasn't run on the current scene because it would rebuild the map; the scene was rewired in the Editor instead.
26. UI Toolkit migration screen by screen (Q1): campaign screens first (lowest risk), then HUD, then orders UI.
    - **First screens done 2026-12-02:**
      - `ControlsScreen` (Assets/UI/Controls) rebinds every action except the menu basics. Each action has a keyboard/mouse cell and a gamepad cell. Esc or B cancels a rebind. It warns about conflicts and has Reset all.
      - `NewCampaignView` (Assets/UI/Campaign) replaces the IMGUI new-campaign panel.
      - Both are UIDocuments on the BattleRoot prefab, using `Assets/UI/PanelSettings.asset` (1920x1080, scale with screen).
      - The theme is `Assets/UI/Theme/GameTheme.tss` importing `Common.uss`, and does not import Unity's default theme. Common.uss therefore carries the structure it needs: document root sizing, ScrollView and scroller, buttons, and `.hidden`.
      - The font is `GameFont.asset`, a dynamic OS font (Arial). Replace it with a shipped font file before a non-Windows build.
      - While a screen is modal (`UiModal`), the game's input maps are off and every IMGUI `OnGUI` returns early, because IMGUI draws over UI Toolkit.
    - **HUD done 2026-12-02** (decisions that day: BattleHUD only, TimelineBar and UnitPanel stay IMGUI for now; screen-space pooled nameplates; bars as nested elements styled in USS; stop for review before the orders UI):
      - `BattleHUD` is now a view over `Assets/UI/Hud/BattleHud.uxml` (UI/Hud on the BattleRoot prefab, sorting -10, under the screens).
      - One `HudNameplate` per unit (`Nameplate.uxml`), placed each frame with `RuntimePanelUtils.CameraTransformWorldToPanel`.
      - `HudBar` is a reusable `[UxmlElement]` bar: fill, shield stretch, Temperance tick, segment lines.
      - The details panel, the log (opens on hover, read from the cursor: nothing in the HUD takes the pointer), the outcome banner and the Alt hint are in the same document. `LogRect` is still reported in IMGUI units for the tutorial.
      - State is USS classes (`np--player`, `np--dead`, `np--declutter`, `windup--heavy`, `windup--flash`, `windup--pulse`). Code writes only per-frame geometry (place, fill widths, segment lines) and colours that come from data (a status's).
      - `PanelSettings` now uses UiScale's scale (1333x750, Expand), so UI Toolkit and IMGUI panels are the same size.
      - The IMGUI bar helpers UnitPanel still uses moved to `ImguiBars`. `UiDeclutter.DrawHint` is gone (the HUD shows the hint).
      - The activity line's choice (held by, suspended, airborne, holding) moved into `UnitHudModel.ShownActivity`, through GameText.
      - Not verified in Play mode: the hover details panel, because hover needs the Game view focused.
    - **Orders UI, UnitPanel and TimelineBar done 2026-12-02** (decisions that day: all three together; the ability popup becomes a UI Toolkit element; clicks over UI are filtered by a `UiPointer.OverUi` helper; the cooldown wipe is a Painter2D element):
      - One document, `Assets/UI/Orders/Orders.uxml` (UI/Orders on the BattleRoot prefab, sorting -5): the unit panel (`UnitPanel.uxml`, instanced), the orders, the timeline.
      - `PlayerOrdersUI` keeps the order logic and builds a pooled `OrdersFrame` each LateUpdate; `OrdersView` renders it (panel, `OrderTile`s, buttons, Transcend veil and banner, hold timer, marker, combo and move labels, cursor box).
      - Clicks are read in Update from `GameInput` (Select, Context) and hit-tested against the controls' `worldBound`. A tile's `Down` acts on the press, `Click` on the release.
      - `UiPointer.OverUi` says whether the pointer is over UI: a pick on every registered UI Toolkit panel, plus rects the remaining IMGUI panels register each frame (`UiPointer.Block`). World clicks check it.
      - `UiSpace` converts between panel units and IMGUI units (`BottomReserved`, `ScreenRect`, `LogRect`), and reads the cursor and world points in panel units.
      - `AbilityTipElement` is the ability popup everywhere; `CooldownWipe` is a Painter2D pie. The bar styles moved into the theme (`Theme/HudBar.uss`), so any document can use `HudBar`.
      - Not verified in Play mode (needs the Game view focused): hover popups, the expanded timeline, the Etchings popup, the cursor labels.
    - **Campaign screens done 2026-12-02:** class select, preparation, results, upgrades (Form, Cognition, Knowledge, the ability picker, hold to destroy), finished, the tutorial button and the save notice.
      - `CampaignScreens` builds them into `Assets/UI/Campaign/Campaign.uxml` (UI/Campaign on the BattleRoot prefab, sorting 1, over the new-campaign screen for the save notice). `CampaignFlow` stays the state.
      - A screen is rebuilt when what it shows changes: a stamp of the flow's state (`CampaignFlow.Version` goes up on every save and screen change, so the dev menu's edits show too), and after every button. The list keeps its scroll position across a rebuild unless the screen or tab changed.
      - Hover text: elements registered with their `Hover` (text, or an ability with the member's numbers); each frame the element under the cursor is picked and its popup placed by it. A two-form ability shows both `AbilityTipElement`s side by side.
      - Hold to destroy: pointer down on the row starts it, up or leaving stops it, and the red fill grows in Update.
      - The IMGUI `AbilityTipPanel` drawing and `ImguiBars` are gone (only the popup's width constants remain).
      - `ControlsLegend` is UI Toolkit since 2026-12-21 (`Assets/UI/Controls/ControlsLegend.uxml`, UI/ControlsLegend on the BattleRoot prefab): hidden until its key is pressed.
    - **Still IMGUI:** `DevMenu`, `ReplayControls`, `TutorialRunner`'s popups, and the editor windows.

**Phase 8: Content pipeline**
27. ~~EditMode content tests on real assets; tests use their own fixtures; retire the `SquadAssets` init code, `ProgressionConfig.DefaultEtchings` and the `DataVersion` fields (Q3).~~ **Done 2026-12-02.**
    - **Fixtures:** `SquadAssets.cs` moved to `Tests/SimTests/Fixtures/TestKits.cs` as a frozen test kit (it builds the kits in memory; nothing in Unity runs it). `DefaultEtchings` moved to `Fixtures/TestEtchings.cs`, and the old `CombatTestSceneBuilder` stub to `Fixtures/FixtureAssets.cs`. The tests and their golden timelines are unchanged.
    - **Retired:** the `DataVersion` fields, `UnitDefinition.GrantedActions`, `ProgressionConfig.FillDefaultEtchings`/`DefaultEtchings`/`Offered*`, the `Offered*` ledgers on `CampaignDefinition` and `MissionBuilderDefinition`, and the Editor content generators (`TutorialAssets`, `EtchingAssets`, `MissionBuilderAssets`, `BuiltAssets.txt`).
    - **Build Scene** (`CombatTestSceneBuilder`) no longer creates content. It wires the scene from the existing assets (the campaign, tutorial, catalog, maps, materials) and logs an error naming anything missing. New abilities, units and Etchings are made as assets in the Editor.
    - **Content checks:** the checks behind Validate Content moved to `Core/ContentChecks.cs` (asset lists in, problems out), plus a new class-list check: every class and squad member a campaign names is in the content catalog, and the Progression config's class starts match the campaign's classes. `Editor/ContentValidator.cs` is now the menu and the asset loading.
    - **EditMode content tests** (`Assets/Tests/EditMode`, assembly `Apotheom.ContentTests`, 200 tests, about 30 seconds):
      - Validate Content finds no errors, and the class lists agree.
      - Each class uses each ability once against a standing dummy: it must start, with no error and nothing stuck. What an ability needs first (a required status, the Diverged form) is given as the battle starts.
      - Each campaign mission is set out as the launcher sets it and played AI against AI to an outcome or 150 seconds.
      - Each Etching is taken by each class it can go on, on each ability it allows, and the ability is used once.
      - Run them from the Test Runner (EditMode) or with `unity command test run --filter TacticsGame.ContentTests`.

---

## 10. Remaining open questions

11. ~~**Replays after content changes (C4).**~~ **Decided 2026-12-01: refuse to play it.** A saved replay whose content hash doesn't match the current game is not played; the player is told it was made with a different version of the game.
12. ~~**Replay sharing scope (C4).**~~ **Decided 2026-12-01: same platform only.** The sim keeps `float` math; a replay records its platform and build, and one from another platform or build is refused like a content mismatch.
