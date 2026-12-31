# Tests

## SimTests: headless simulation tests

A .NET console app that compiles `Assets/Scripts/Core/**` (plus three Presentation files with no GUI in them) and its own fixtures (`Fixtures/`) against `UnityEngine.CoreModule.dll`. It runs battles without Unity.

**Requirements:** .NET SDK 8 or newer, and a Unity 6000.3 Editor install (for `UnityEngine.CoreModule.dll`).
If your Editor isn't at `E:/Program Files/Unity/Hub/Editor/6000.3.20f1`, set `UNITY_MANAGED_DIR` to its `Editor/Data/Managed/UnityEngine` folder.

```powershell
cd Tests/SimTests
dotnet build -c Release
dotnet bin/Release/net8.0/SimTests.dll
```

- **Full run:** no environment variables, about 20 minutes.
- **One round:** set `ONLY=<id>` (for example `$env:ONLY = "det"`). The ids are listed in `Program.cs`'s `Main`.
- Rounds print `ok:` / `FAIL:` lines and end with `ALL CHECKS PASSED` or `N CHECK(S) FAILED` (exit code 1).

### Determinism round (`ONLY=det`, `DeterminismTests.cs`)

The safety net for the architecture refactor (`Documentation/ArchitectureAudit.md`):

1. **Opening state:** `Timeline.InitialState` must not change as the battle runs.
2. **Fork equivalence:** a fork taken after a Forsaken form change is the same battle, with a control case that has no form change.
3. **Golden timelines:** four fixed battles are hashed event by event and compared to `SimTests/Golden/timelines.txt`. When a hash differs, the run prints the first differing event against `Golden/<name>.txt`.

**Re-blessing:** an *intended* behavior change (new rule, retuned number) changes the hashes. Review the first difference the run prints. If it's what you meant to change, write the new hashes:

```powershell
$env:ONLY = "det"; $env:BLESS = "1"; dotnet bin/Release/net8.0/SimTests.dll
```

A pure refactor must never need a re-bless.

**History:** the `S9` opening-state and form-change fork checks failed until 2026-12-01 (audit finding S9: `Unit.Snapshot()` shared its lists with the opening state). `Snapshot()` now copies every collection. The checks pass, and the golden hashes didn't change.

### Content id round (`ONLY=ids`, `ContentIdTests.cs`)

Checks that unknown behavior and AI ids are reported once and still fall back as before, and that every id the test content uses (behaviors, AI styles, passives) is registered. The same check on the real assets is the Editor command **Tools > Combat Test > Validate Content**.

Core reports content mistakes through `CoreLog.Error`, which `Program.Main` points at the console (Unity's logger isn't available outside Unity).

### Battle record round (`ONLY=rec`, `RecordTests.cs`)

A unit's record turned back into a unit equals its `Snapshot()` on every public field (so a field added to one and not the other is caught), and a battle replayed from its `BattleRecord` gives the same events. Saving as JSON and the content-hash checks need Unity; they were verified with an Editor eval (see the Phase 4 entry in the audit).

### AI tactics round (`ONLY=aoe`, `AoeTests.cs`)

Measures the enemy AI against area attacks with its AI Tactics tier (`AITacticsDefinition`) at 0, 0.5 and 1, over six seeds each: enemies caught per blast and how bunched they stand, damage taken from a lingering zone, what their evasion does against chip damage (walks, dashes, guards and the strain on them), how many of a caster's slow blasts they break and how much of their damage goes to it, shooters caught while busy, and how many brawlers end up on one target. It also prints the AI's time per decision on a map with cover. The numbers are printed for tuning; the checks only ask that a sharper tier does better than tier 0 and still fights.

Tier 0 must play exactly as the AI did before tiers existed. To check that, run the determinism round with every test kit forced to tier 0 and compare the hashes it prints (`... vs <hash>`) with the ones blessed before tiers (2026-12-14, re-blessed since for the middle tier): `basics_s1 1b40d392ad9fb75c`, `basics_s2 62222213016f5d7d`, `bosses_s3 8bf1703ed3f96cd0`, `deliverance_s4 ec567ded1c55462b`. Its golden checks fail against the current hashes; the printed hashes must match these.

```powershell
$env:AI0 = "1"; $env:ONLY = "det"; dotnet bin/Release/net8.0/SimTests.dll
```

### Systems round (`ONLY=sys`, `SystemsTests.cs`)

`BattleRules.Clone()` copies every rule group (a change to the copy leaves the original), a group missing from older data comes back as its defaults, every owned subsystem (`sim.Temperance`, `sim.Reinforcements`, ...) exists, a `Fork()` gets its own with the same state (cancelling drops on the fork leaves the battle's), and the replay format is at least 2 (the grouped rules).

### Dashes and forks round (`ONLY=cg`, `RoundCGTests.cs`)

Lead and Overload reach their target when it walks off during the windup or stands behind cover, and the Duelist's other dashes up to an enemy follow one that walks off. A Duelist IMMOBILIZED during the windup does nothing from afar, but still lands on a target at arm's length. A `Fork()` (a copy of the running battle) is the same battle as `PlayAgain()` (its journal replayed), at the fork and 6 seconds on, leaves the original alone, and stays quick three minutes into a battle.

### Notes

- These tests never load the shipped `.asset` files. Their content is their own:
  - `Fixtures/TestKits.cs`: the squad and enemy kits, built in memory. It's a frozen copy of the content as it was when the tests were written, not the shipped content, so tuning an asset never changes these tests. Don't add new content here: new content is made as assets, and checked by the content tests below.
  - `Fixtures/TestEtchings.cs`: the Etchings, built in code. `Fixtures/FixtureAssets.cs`: the asset cache `TestKits` uses.
  - New tests should build their own small fixtures: see `TestFixtures.cs` (`ProbeStrike`, `StrategistWithProbe`, `FixtureCatalog`: the status catalog asset can't be loaded outside Unity, so a test that needs looks or descriptions sets one with `StatusCatalog.Use`) and the helpers `Dummy`, `DSim`, `AISim`.
- Unity native calls (`Quaternion.AngleAxis` and similar) throw outside Unity, so Core code must use plain math.
- Build output (`bin/`, `obj/`) is git-ignored.

## Content tests: the real assets, in Unity

EditMode tests in `Assets/Tests/EditMode` (assembly `Apotheom.ContentTests`). They load the shipped assets with `AssetDatabase` and run short battles on them without a scene: flat ground, straight-line paths, the project's `BattleTuning` rules. Any `Debug.LogError` during a test fails it, as does an exception or a battle that stops moving.

- `EveryAssetPassesValidateContent`: the checks behind Tools > Combat Test > Validate Content (`Core/ContentChecks.cs`) find no errors.
- `ClassListsAgree`: every class and squad member a campaign names is in the content catalog, and the Progression config's class starts match the campaign's classes.
- `Ability <class> / <id>`: the class uses the ability once against a standing dummy (or on itself, an ally, a point or two units), and it must start. What it needs first (a required status, the Diverged form) is given as the battle starts (`ContentKit.Prepare`).
- `Mission <campaign> #n`: the mission is set out as the launcher sets it (the starting squad, enemies, objectives, later waves, Temperance, mission rules) and played AI against AI to an outcome or 150 seconds. The result is logged.
- `Etching <id>`: each class that can take it takes it, on each ability it allows, and uses that ability once (a unit Etching: a short battle).

Run them from Window > General > Test Runner (EditMode), or with the Editor open:

```powershell
unity command test run --filter TacticsGame.ContentTests
```

All 200 take about 30 seconds.
