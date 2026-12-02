# Tests

## SimTests: headless simulation tests

A .NET console app that compiles `Assets/Scripts/Core/**` (plus `Editor/SquadAssets.cs` and three Presentation files with no GUI in them) against `UnityEngine.CoreModule.dll`. It runs battles without Unity.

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

### Systems round (`ONLY=sys`, `SystemsTests.cs`)

`BattleRules.Clone()` copies every rule group (a change to the copy leaves the original), a group missing from older data comes back as its defaults, every owned subsystem (`sim.Temperance`, `sim.Reinforcements`, ...) exists, a `Fork()` gets its own with the same state (cancelling drops on the fork leaves the battle's), and the replay format is at least 2 (the grouped rules).

### Notes

- Tests still mostly use `SquadAssets`' in-memory content, not the shipped `.asset` files (audit C1). New tests should build their own small fixtures: see `TestFixtures.cs` (`ProbeStrike`, `StrategistWithProbe`, `FixtureCatalog`: the status catalog asset can't be loaded outside Unity, so a test that needs looks or descriptions sets one with `StatusCatalog.Use`) and the helpers `Dummy`, `DSim`, `AISim`.
- Unity native calls (`Quaternion.AngleAxis` and similar) throw outside Unity, so Core code must use plain math.
- Build output (`bin/`, `obj/`) is git-ignored.
