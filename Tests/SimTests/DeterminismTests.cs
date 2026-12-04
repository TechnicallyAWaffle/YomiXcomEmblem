using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// Refactoring safety net (ArchitectureAudit.md, Phase 0):
///   1. The battle's opening state (Timeline.InitialState) is never changed by what happens later (audit S9).
///   2. A fork taken after a Forsaken changed form, or after a proximity grant, is the same battle.
///   3. Golden timelines: fixed battles hashed event by event and compared to Golden/timelines.txt. Any change to tick
///      order, rule order or numbers changes a hash. Run with BLESS=1 to write the current hashes after reviewing why
///      they changed (the run prints the first differing event against Golden/&lt;name&gt;.txt when a digest is kept).
/// ONLY=det runs this round alone.
/// </summary>
static partial class Program
{
    static void DeterminismTests()
    {
        Console.WriteLine("\nDeterminism: opening state untouched, forks equal, golden timelines");
        OpeningStateTests();
        SnapshotFieldTests();
        ForkAfterMutationTests();
        SettingsTests();
        GoldenTimelineTests();
    }

    // ------------------------------------------------------------------ 1. the opening state

    static string ActionIds(Unit u) { return u == null ? "(none)" : string.Join(",", u.Actions.Select(a => a != null ? a.Id : "null")); }

    static void OpeningStateTests()
    {
        // --- The Forsaken's form change swaps its abilities: the opening snapshot must keep the Composed ones.
        {
            var sim = DSim(U(squad.Forsaken, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            string opening = ActionIds(sim.Timeline.InitialState.GetUnit("f"));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f; f.Strain = f.MaxStrain;
            RunTo(sim, 1.7f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool diverged = sim.GetUnit("f").HasStatus(StatusIds.Diverged);
            string live = ActionIds(sim.GetUnit("f"));
            string after = ActionIds(sim.Timeline.InitialState.GetUnit("f"));
            Check(diverged && live != opening, "Forsaken diverged and its live abilities changed (" + live + ")");
            Check(after == opening, "S9: the opening state keeps the Composed abilities after the form change\n" +
                                    "        opening " + opening + "\n        now     " + after);
        }

        // --- A proximity grant (the Obliterator's Overwrite) adds an ability to a squad unit: not to its opening snapshot.
        {
            var ob = U(enemies.Obliterator, "ob", Team.Enemy, 0, 0);
            var p = Dummy("p", Team.Player, 0, 2f, 5000f);
            var sim = DSim(ob, p);
            string opening = ActionIds(sim.Timeline.InitialState.GetUnit("p"));
            RunTo(sim, 0.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            string live = ActionIds(sim.GetUnit("p"));
            string after = ActionIds(sim.Timeline.InitialState.GetUnit("p"));
            Check(live != opening, "Obliterator's proximity ability was granted (" + live + ")");
            Check(after == opening, "S9: the opening state is untouched by the proximity grant\n" +
                                    "        opening " + opening + "\n        now     " + after);
        }
    }

    static void SnapshotFieldTests()
    {
        // --- A battle's units keep what was set on them before it began (Unit.Snapshot copies every opening field):
        //     a unit's own reaction speed (UnitDefinition.ReactionSpeed) was once dropped there.
        var quick = U(enemies.Caster, "E_c", Team.Enemy, 0, 6); quick.ReactionSpeed = 0.05f;
        var sim = AISim(1, U(squad.Tank, "P_tk", Team.Player, 0, -6), quick);
        Check(Mathf.Abs(sim.GetUnit("E_c").ReactionSpeed - 0.05f) < 1e-6f && Mathf.Abs(sim.Timeline.InitialState.GetUnit("E_c").ReactionSpeed - 0.05f) < 1e-6f,
              "Snapshot: a unit's own reaction speed reaches the battle (" + sim.GetUnit("E_c").ReactionSpeed + ")");
    }

    // ------------------------------------------------------------------ 2. forks after the opening lists changed

    static void ForkAfterMutationTests()
    {
        // Control: the same battles with no form change fork cleanly, so a failure below is the form change's doing.
        for (int seed = 1; seed <= 3; seed++)
        {
            var sim = AISim(seed, U(squad.Forsaken, "P_f", Team.Player, 0, -8), U(squad.Tank, "P_tk", Team.Player, 3, -8),
                                  U(enemies.Caster, "E_c", Team.Enemy, -4, 8), U(enemies.Brutebeast, "E_b", Team.Enemy, 3, 7));
            var pick = new System.Random(seed * 13);
            var log = new List<Action<BattleSimulation>>();
            for (int guard = 0; guard < 400 && sim.Now < 6f && sim.Outcome == BattleOutcome.InProgress; guard++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
            }
            bool changed = sim.Timeline.Events.Any(e => e.Type == EventType.FormChanged && e.ActorId == "P_f");
            var fork = sim.Fork();
            string a = StateOf(sim), b = fork != null ? StateOf(fork) : "(no fork)";
            Check(changed || a == b, "control seed " + seed + ": no form change" + (changed ? " (it changed form anyway: control void)" : "") + ", the fork is the same battle\n        live " + a + "\n        fork " + b);
        }

        for (int seed = 1; seed <= 3; seed++)
        {
            // Set before the battle is built (part of its opening state): a change made to the live sim from outside isn't
            // journaled, so a fork couldn't make it.
            var f = U(squad.Forsaken, "P_f", Team.Player, 0, -8); f.Strain = f.MaxStrain - 1f;   // diverges with its first strain cost
            var sim = AISim(seed, f, U(squad.Tank, "P_tk", Team.Player, 3, -8),
                                  U(enemies.Caster, "E_c", Team.Enemy, -4, 8), U(enemies.Brutebeast, "E_b", Team.Enemy, 3, 7));
            var pick = new System.Random(seed * 13);
            var log = new List<Action<BattleSimulation>>();
            for (int guard = 0; guard < 400 && sim.Now < 6f && sim.Outcome == BattleOutcome.InProgress; guard++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
            }
            bool diverged = sim.Timeline.Events.Any(e => e.Type == EventType.FormChanged && e.ActorId == "P_f");
            var fork = sim.Fork();
            string a = StateOf(sim) + " | " + ActionIds(sim.GetUnit("P_f"));
            string b = fork != null ? StateOf(fork) + " | " + ActionIds(fork.GetUnit("P_f")) : "(no fork)";
            Check(diverged, "seed " + seed + ": the Forsaken changed form before the fork");
            Check(a == b, "seed " + seed + ": a fork after the form change is the same battle\n        live " + a + "\n        fork " + b);
        }
    }

    // ------------------------------------------------------------------ 2b. battle settings changed mid-battle

    static void SettingsTests()
    {
        // --- A setting changed mid-battle (the dev menu's one-hit kills) is journaled: a fork is still the same battle.
        {
            var sim = AISim(5, U(squad.Tank, "P_tk", Team.Player, 0, -6), U(squad.Sharpshooter, "P_ss", Team.Player, 4, -8),
                               U(enemies.Brutebeast, "E_b", Team.Enemy, 0, 6), U(enemies.Caster, "E_c", Team.Enemy, 5, 8));
            var pick = new System.Random(55);
            var log = new List<Action<BattleSimulation>>();
            for (int guard = 0; guard < 400 && sim.Now < 6f && sim.Outcome == BattleOutcome.InProgress; guard++)
            {
                if (sim.Now >= 2f) sim.DevOneHitKills = true;
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
            }
            var fork = sim.Fork();
            string a = StateOf(sim), b = fork != null ? StateOf(fork) : "(no fork)";
            Check(sim.DevOneHitKills && fork != null && fork.DevOneHitKills && a == b, "Settings: one-hit kills switched on mid-battle; the fork has it, at the same point\n        live " + a + "\n        fork " + b);
        }

        // --- Held enemies idle (the tutorial's hold) until they are let go.
        {
            var sim = AISim(6, Dummy("p", Team.Player, 0, 0, 5000f), U(enemies.Brutebeast, "E_b", Team.Enemy, 0, 4));
            sim.HoldEnemies = true;
            RunAI(sim, 3f);
            Func<TimelineEvent, bool> acted = e => e.ActorId == "E_b" && (e.Type == EventType.MoveStarted || (e.Type == EventType.ActionStarted && ((ActionStartedInfo)e.Payload).ActionId != "idle"));   // an idle pause isn't acting
            bool stood = !sim.Timeline.Events.Any(acted);
            sim.HoldEnemies = false;
            RunAI(sim, 6f);
            bool fought = sim.Timeline.Events.Any(acted);
            Check(stood && fought, "Settings: held enemies stand still (" + stood + "), and act once let go (" + fought + ")");
        }
    }

    // ------------------------------------------------------------------ 3. golden timelines

    static string GoldenDir
    {
        get
        {
            // The project folder: bin/Release/net8.0 -> ../../..
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "SimTests.csproj"))) return Path.Combine(dir.FullName, "Golden");
            return Path.Combine(Directory.GetCurrentDirectory(), "Golden");
        }
    }

    /// <summary>The fixed battles: a name, and how to build and play it (deterministic: seeded sim, seeded answers).</summary>
    static IEnumerable<KeyValuePair<string, Func<BattleSimulation>>> GoldenBattles()
    {
        Func<int, Func<Unit[]>, float, Func<BattleSimulation>> battle = (seed, units, seconds) => () =>
        {
            var sim = AISim(seed, units());   // fresh units every play: nothing shared between runs
            var pick = new System.Random(seed * 101);
            var log = new List<Action<BattleSimulation>>();
            for (int guard = 0; guard < 2000 && sim.Now < seconds && sim.Outcome == BattleOutcome.InProgress; guard++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
            }
            return sim;
        };
        Func<Unit[]> squad4 = () => new[]
        {
            U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11), U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f),
            U(squad.Tank, "P_tk", Team.Player, 2, -8), U(squad.Duelist, "P_du", Team.Player, 6, -8.5f),
        };
        Func<Unit[]> squad4b = () => new[]
        {
            U(squad.Melee, "P_mf", Team.Player, -4, -9), U(squad.Strategist, "P_st", Team.Player, 0, -11),
            U(squad.Forsaken, "P_f", Team.Player, 4, -9), U(squad.Tank, "P_tk", Team.Player, 1, -7),
        };
        yield return new KeyValuePair<string, Func<BattleSimulation>>("basics_s1", battle(1, () => squad4().Concat(new[]
        {
            U(enemies.Caster, "E_c", Team.Enemy, -5, 10), U(enemies.Brutebeast, "E_b", Team.Enemy, 2, 8),
            U(enemies.Assassin, "E_a", Team.Enemy, 5, 10), U(enemies.Sniper, "E_s", Team.Enemy, 0, 14),
        }).ToArray(), 20f));
        yield return new KeyValuePair<string, Func<BattleSimulation>>("basics_s2", battle(2, () => squad4b().Concat(new[]
        {
            U(enemies.Skirmisher, "E_k", Team.Enemy, -5, 10), U(enemies.Healer, "E_h", Team.Enemy, 2, 13),
            U(enemies.Howler, "E_w1", Team.Enemy, 5, 10), U(enemies.Howler, "E_w2", Team.Enemy, 7, 11),
        }).ToArray(), 20f));
        yield return new KeyValuePair<string, Func<BattleSimulation>>("bosses_s3", battle(3, () => squad4b().Concat(new[]
        {
            U(enemies.Monarch, "E_m", Team.Enemy, 0, 12), U(enemies.Matriarch, "E_ma", Team.Enemy, -6, 10),
            U(enemies.Obliterator, "E_ob", Team.Enemy, 6, 6),
        }).ToArray(), 20f));
        yield return new KeyValuePair<string, Func<BattleSimulation>>("deliverance_s4", battle(4, () => squad4().Concat(new[]
        {
            U(enemies.Deliverance, "R_d", Team.Rogue, 0, 12), U(enemies.Brutebeast, "E_b", Team.Enemy, 4, 8),
        }).ToArray(), 20f));
    }

    static void GoldenTimelineTests()
    {
        bool bless = Environment.GetEnvironmentVariable("BLESS") == "1";
        string dir = GoldenDir, file = Path.Combine(dir, "timelines.txt");
        var golden = new Dictionary<string, string>();
        if (File.Exists(file))
            foreach (var line in File.ReadAllLines(file))
            {
                var parts = line.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && !line.StartsWith("#")) golden[parts[0]] = parts[1].Trim();
            }

        var now = new List<string>();
        foreach (var kv in GoldenBattles())
        {
            var first = kv.Value();
            var lines = Digest(first.Timeline);
            string hash = Fnv(lines) + " events=" + lines.Count + " t=" + first.Now.ToString("0.000", CultureInfo.InvariantCulture);
            // The same battle built and played again in this process: the same timeline.
            var again = Digest(kv.Value().Timeline);
            Check(again.SequenceEqual(lines), kv.Key + ": played twice in one run, the same timeline" + FirstDiff(lines, again));
            now.Add(kv.Key + " " + hash);

            string want;
            string digestFile = Path.Combine(dir, kv.Key + ".txt");
            if (bless) { Directory.CreateDirectory(dir); File.WriteAllLines(digestFile, lines); continue; }
            if (!golden.TryGetValue(kv.Key, out want)) { Console.WriteLine("  note: " + kv.Key + " has no golden hash yet (run with BLESS=1): " + hash); continue; }
            string diff = File.Exists(digestFile) ? FirstDiff(File.ReadAllLines(digestFile).ToList(), lines) : "";
            Check(want == hash, kv.Key + ": matches its golden timeline (" + want + " vs " + hash + ")" + diff);
        }
        if (bless)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllLines(file, new[] { "# name hash events=<count> t=<end time>; written by BLESS=1 (DeterminismTests.cs)" }.Concat(now));
            Console.WriteLine("  blessed " + now.Count + " golden timelines into " + file);
        }
    }

    static string FirstDiff(List<string> a, List<string> b)
    {
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++) if (a[i] != b[i]) return "\n        first difference at event " + i + ":\n        was " + a[i] + "\n        now " + b[i];
        return a.Count == b.Count ? "" : "\n        lengths differ: " + a.Count + " vs " + b.Count;
    }

    static string Fnv(List<string> lines)
    {
        ulong h = 14695981039346656037UL;
        foreach (var l in lines)
        {
            foreach (byte c in Encoding.UTF8.GetBytes(l)) { h ^= c; h *= 1099511628211UL; }
            h ^= 10; h *= 1099511628211UL;
        }
        return h.ToString("x16");
    }

    /// <summary>Every event as one stable line: time, type, actor, target, and its payload's fields.</summary>
    static List<string> Digest(BattleTimeline t)
    {
        var lines = new List<string>(t.Events.Count);
        foreach (var e in t.Events)
            lines.Add(F(e.SimTime) + " " + e.Type + " " + (e.ActorId ?? "-") + " " + (e.TargetId ?? "-") + " " + Describe(e.Payload, 0));
        return lines;
    }

    static string F(float v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }

    static string Describe(object o, int depth)
    {
        if (o == null) return "null";
        if (depth > 3) return "...";
        switch (o)
        {
            case string s: return "\"" + s + "\"";
            case float f: return F(f);
            case double d: return F((float)d);
            case bool b: return b ? "1" : "0";
            case Enum en: return en.ToString();
            case Vector3 v: return "(" + F(v.x) + "," + F(v.y) + "," + F(v.z) + ")";
            case Vector2 v2: return "(" + F(v2.x) + "," + F(v2.y) + ")";
            case ActionDefinition a: return "act:" + a.Id;
            case UnitDefinition ud: return "unitdef:" + (string.IsNullOrEmpty(ud.Id) ? ud.DisplayName : ud.Id);
            case Unit u: return "unit:" + u.Id;
            case UnityEngine.Object uo: return uo.GetType().Name;
        }
        var type = o.GetType();
        if (type.IsPrimitive) return Convert.ToString(o, CultureInfo.InvariantCulture);
        if (o is IEnumerable list) return "[" + string.Join(";", list.Cast<object>().Select(x => Describe(x, depth + 1))) + "]";
        var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance);
        return type.Name + "{" + string.Join(" ", fields.Select(fi => fi.Name + "=" + Describe(fi.GetValue(o), depth + 1))) + "}";
    }
}
