using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// Round CG (ONLY=cg): the abilities that dash up to an enemy get there (Lead, Overload), and a fork costs the same
/// however long the battle has gone on.
/// </summary>
static partial class Program
{
    /// <summary>Open ground with one pillar: a dash or walk that would cross it stops short of it.</summary>
    class PillarPaths : IPathService
    {
        readonly Vector3 at; readonly float radius;
        public PillarPaths(Vector3 at, float radius) { this.at = at; this.radius = radius; }
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path) { path.Clear(); path.Add(from); path.Add(to); return true; }
        public Vector3 ClampDash(Vector3 from, Vector3 desired)
        {
            Vector3 d = desired - from; d.y = 0f;
            float len = d.magnitude;
            for (float t = 0f; t < len; t += 0.05f)
            {
                Vector3 p = from + d / len * t - at; p.y = 0f;
                if (p.magnitude < radius) return from + d / len * Mathf.Max(0f, t - 0.05f);
            }
            return desired;
        }
    }

    static ActionDefinition LeadLike()
    {
        var follow = Ability("follow", "follow", TargetType.Enemy, 12f, 0.6f, 0.2f);
        var lead = Ability("lead", "lead", TargetType.Enemy, 12f, 0.6f, 0.2f);
        lead.Damage = 14f; lead.StunDuration = 0.4f; lead.LinkedAction = follow;
        lead.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Fated, Duration = 3f });
        return lead;
    }

    static ActionDefinition OverloadLike()
    {
        var o = Ability("overload", "overload", TargetType.Enemy, 15f, 0.4f, 0.8f);
        o.Damage = 28f; o.StunDuration = 1.5f; o.Shape = AreaShape.Circle; o.AreaRadius = 6f;
        return o;
    }

    /// <summary>One use of 'def' by 'd' on 'e' ('metres' ahead): how close 'd' ended to it, and the damage it did to 'e' and 'x' (3m beside it).</summary>
    static string DashOnce(ActionDefinition def, float metres, IPathService paths, Vector3? walksTo, Action<BattleSimulation> midway, out float gap, out float hit, out float splash, Action<BattleSimulation> after = null)
    {
        var st = new BattleState();
        var d = Made("d", Team.Player, 0, 0, 500f, null, def);
        st.Units.AddRange(new[] { d, Dummy("e", Team.Enemy, 0, metres, 5000f), Dummy("x", Team.Enemy, 3, metres, 5000f) });
        var sim = new BattleSimulation(st, 7, null, paths, new ScriptAI()) { HoldVictory = true };
        bool used = false, walked = false, done = false; float closest = 999f;
        Func<Unit, UnitCommand> decide = u =>
        {
            if (u.Id == "d" && !used) { used = true; return UnitCommand.UseAction("d", def, "e"); }
            if (u.Id == "e" && !walked && walksTo.HasValue) { walked = true; return UnitCommand.MoveTo("e", walksTo.Value); }
            return UnitCommand.Idle(u.Id, 0.1f);
        };
        RunTo(sim, 1.6f, decide, () =>
        {
            if (!done && midway != null && sim.Now >= def.Windup * 0.5f) { done = true; midway(sim); }
            if (sim.Now >= def.Windup) closest = Mathf.Min(closest, Vector3.Distance(sim.GetUnit("d").Position, sim.GetUnit("e").Position));
        });
        if (after != null) after(sim);
        gap = closest; hit = DamageTo(sim, "e"); splash = DamageTo(sim, "x");
        return def.Id + ": closest " + gap.ToString("0.0") + " m, hit " + hit.ToString("0") + ", beside it " + splash.ToString("0");
    }

    static void RoundCGTests()
    {
        Console.WriteLine("\nRound CG: dashes up to an enemy get there; the cost of a fork");
        foreach (var make in new Func<ActionDefinition>[] { LeadLike, OverloadLike })
        {
            var def = make(); bool wave = def.Id == "overload"; float gap, hit, splash;
            float r = def.Range;
            string s = DashOnce(def, r - 2f, null, null, null, out gap, out hit, out splash);
            Check(gap < 1.5f && hit > 0f && (!wave || splash > 0f), "In the open, " + s);
            s = DashOnce(def, r - 0.1f, null, new Vector3(0, 0, r + 12f), null, out gap, out hit, out splash);
            Check(gap < 2f && hit > 0f, "At the end of its range, the target walking away, " + s);
            s = DashOnce(def, 8f, new PillarPaths(new Vector3(0, 0, 4f), 1f), null, null, out gap, out hit, out splash);
            Check(gap < 1.5f && hit > 0f && (!wave || splash > 0f), "Cover in between, " + s);
            if (!wave)
            {
            s = DashOnce(def, 8f, null, null, sim => sim.ApplyStatus(sim.GetUnit("d"), new StatusSpec { Id = StatusIds.Immobilized, Duration = 5f, Flags = StatusFlags.Rooted }.Create(sim.Now, "e", null), sim.GetUnit("e")), out gap, out hit, out splash);
            Check(gap > 5f && hit == 0f && splash == 0f, "IMMOBILIZED in the windup: no dash and no hit from afar, " + s);
            }
        }
        // The Duelist's other dashes up to an enemy follow one that walks out of range too. (Follow is A Duet's dash: it inherits it.)
        foreach (string id in new[] { "duet", "summation", "opening_theorem", "contempt" })
        {
            var def = Ability(id, id, TargetType.Enemy, 12f, 0.6f, 0.2f);
            def.Damage = 14f; def.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Crippled, Duration = 3f });
            bool marked = false; float gap, hit, splash;
            string s = DashOnce(def, 11.9f, null, new Vector3(0, 0, 24f), null, out gap, out hit, out splash, sim => marked = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Crippled));
            Check(gap < 2f && marked, "The target walking out of range, " + s);
            // IMMOBILIZED in the windup: nothing from afar, but it still lands on one at arm's length.
            foreach (float metres in new[] { 8f, 1.2f })
            {
                marked = false;
                s = DashOnce(def, metres, null, null, sim => sim.ApplyStatus(sim.GetUnit("d"), new StatusSpec { Id = StatusIds.Immobilized, Duration = 5f, Flags = StatusFlags.Rooted }.Create(sim.Now, "e", null), sim.GetUnit("e")), out gap, out hit, out splash,
                             sim => marked = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Crippled));
                bool near = metres < 2f;
                Check(marked == near && (near || hit == 0f) && Mathf.Abs(gap - metres) < 0.1f, "IMMOBILIZED in the windup " + metres + " m away: " + (near ? "lands" : "nothing") + ", " + s);
            }
        }
        ForkCostTests();
    }

    static BattleSimulation LongBattle(int seed, float seconds)
    {
        var sim = AISim(seed, new[] { squad.Sharpshooter, squad.Paradigm, squad.Tank, squad.Duelist }.Select((d, i) => { var u = U(d, "P_" + i, Team.Player, -6 + 4 * i, -9); u.MaxHealth = u.Health = 50000f; return u; })
            .Concat(new[] { enemies.Caster, enemies.Brutebeast, enemies.Assassin, enemies.Sniper }.Select((d, i) => { var u = U(d, "E_" + i, Team.Enemy, -6 + 4 * i, 9); u.MaxHealth = u.Health = 50000f; return u; })).ToArray());
        var pick = new System.Random(seed * 31); var log = new List<Action<BattleSimulation>>();
        PlayOn(sim, seconds, pick, log);
        return sim;
    }

    static void PlayOn(BattleSimulation sim, float until, System.Random pick, List<Action<BattleSimulation>> log)
    {
        for (int guard = 0; guard < 20000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; guard++)
        {
            var seg = sim.RunUntilDecision(until - sim.Now + 0.001f);
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
        }
    }

    /// <summary>A fork is the battle played again from its journal, now and as both go on; and it leaves the battle alone.</summary>
    static void ForkCostTests()
    {
        int same = 0, stillSame = 0, untouched = 0, battles = 0; string diff = null;
        var kits = new[]
        {
            new[] { squad.Sharpshooter, squad.Paradigm, squad.Tank, squad.Duelist }, new[] { squad.Melee, squad.Strategist, squad.Forsaken, squad.Tank },
        };
        var foes = new[]
        {
            new[] { enemies.Caster, enemies.Brutebeast, enemies.Assassin, enemies.Sniper }, new[] { enemies.Skirmisher, enemies.Healer, enemies.Howler, enemies.Howler },
            new[] { enemies.Monarch, enemies.Matriarch, enemies.Obliterator }, new[] { enemies.Deliverance, enemies.Brutebeast },
        };
        for (int seed = 1; seed <= 8; seed++)
        {
            var sim = AISim(seed, kits[seed % 2].Select((d, i) => U(d, "P_" + i, Team.Player, -6 + 4 * i, -8))
                .Concat(foes[seed % 4].Select((d, i) => U(d, "E_" + i, Team.Enemy, -6 + 4 * i, 8))).ToArray());
            sim.Temperance.Start(40f);
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 6f);
            var pick = new System.Random(seed * 31); var log = new List<Action<BattleSimulation>>();
            for (float at = 2.3f; at < 21f && sim.Outcome == BattleOutcome.InProgress; at += 3.1f)
            {
                PlayOn(sim, at, pick, log);
                battles++;
                var played = sim.PlayAgain(); var fork = sim.Fork();
                if (Digest(played.Timeline).SequenceEqual(Digest(fork.Timeline)) && StateOf(played) == StateOf(fork)) same++;
                else diff = diff ?? "seed " + seed + " at " + at;
                string was = StateOf(sim); var before = Digest(sim.Timeline);
                PlayOn(played, at + 6f, new System.Random(seed), log); PlayOn(fork, at + 6f, new System.Random(seed), log);
                var a = Digest(played.Timeline); var b = Digest(fork.Timeline);
                if (a.SequenceEqual(b) && StateOf(played) == StateOf(fork)) stillSame++;
                else diff = diff ?? "seed " + seed + " from " + at + " going on" + FirstDiff(a, b);
                if (was == StateOf(sim) && before.SequenceEqual(Digest(sim.Timeline))) untouched++;
            }
        }
        Check(same == battles && stillSame == battles && untouched == battles,
            "Fork: the battle played again from its journal (" + same + "/" + battles + "), still so 6s on (" + stillSame + "), and the battle untouched (" + untouched + ")" + (diff != null ? "\n        " + diff : ""));

        var ms = new List<double>();
        foreach (float seconds in new[] { 10f, 10f, 60f, 180f })
        {
            var sim = LongBattle(3, seconds);
            sim.Fork();
            var w = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) sim.Fork();
            ms.Add(w.Elapsed.TotalMilliseconds / 20);
            Console.WriteLine("  fork at " + sim.Now.ToString("0") + "s (" + sim.Timeline.Events.Count + " events): " + ms.Last().ToString("0.0") + " ms");
        }
        Check(ms.Last() < 20.0, "Fork: quick however long the battle has gone on (" + ms.Last().ToString("0.0") + " ms three minutes in)");
    }
}
