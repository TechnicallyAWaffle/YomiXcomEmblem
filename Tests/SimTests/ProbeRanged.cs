using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Ranged enemies: the enemy types whose basic attack (or any enemy-targeted ability) is ranged.</summary>
    static List<UnitDefinition> RangedEnemyTypes()
    {
        var all = new[] { enemies.Sniper, enemies.Skirmisher, enemies.Healer, enemies.Caster, enemies.Monarch, enemies.Zola, enemies.Primavaeran, enemies.Exemplar, enemies.Matriarch, enemies.Wraith };
        return all.Where(d => d != null && d.BasicAttack != null && d.BasicAttack.IsRanged).ToList();
    }

    class RangedStats
    {
        public float FirstAttack = -1f, Walked, MoveOrders, Attacks, Seconds, NearestSum, NearestSamples, InRangeSamples, OutOfRangeIdle;
        public int Battles;
    }

    /// <summary>
    /// One battle: two of 'type' (the real enemy AI) against a Fighter, a Tank and a Sharpshooter (a simple squad AI that walks
    /// at the nearest enemy and attacks), 'seconds' long. What the ranged ones did: when they first attacked, attacks, metres
    /// walked, how far the nearest squad member was, how often someone was in their range.
    /// </summary>
    static void RangedBattle(UnitDefinition type, int seed, float seconds, RangedStats s, bool terrain)
    {
        var st = new BattleState();
        st.Units.Add(U(type, "E_a", Team.Enemy, -3f, 22f));
        st.Units.Add(U(type, "E_b", Team.Enemy, 3f, 23f));
        st.Units.Add(U(squad.Melee, "P_f", Team.Player, -3f, -20f));
        st.Units.Add(U(squad.Tank, "P_t", Team.Player, 3f, -20f));
        st.Units.Add(U(squad.Sharpshooter, "P_s", Team.Player, 0f, -23f));
        foreach (var u in st.Units) if (u.Team == Team.Player) { u.MaxHealth = u.Health = 4000f; }
        if (terrain) st.Terrain = ArenaTerrain();
        var sim = new BattleSimulation(st, seed);
        var brain = new BasicEnemyAI();
        Func<Unit, UnitCommand> squadAI = u => brain.Decide(sim, u);
        var last = new Dictionary<string, Vector3>();
        foreach (var u in sim.State.Units) last[u.Id] = u.Position;
        for (int i = 0; i < 4000 && sim.Now < seconds && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(0.25f);
            if (i < 3 && Environment.GetEnvironmentVariable("RDEBUG") != null) Console.WriteLine("seg " + seg.End + " now " + sim.Now + " outcome " + sim.Outcome + " decisions " + (seg.Decisions != null ? seg.Decisions.Count : -1));
            foreach (var u in sim.State.Units.Where(x => x.Team == Team.Enemy && x.IsAlive))
            {
                Vector3 was; if (last.TryGetValue(u.Id, out was)) s.Walked += Vector3.Distance(Flat0(was), Flat0(u.Position));
                last[u.Id] = u.Position;
                float near = sim.EnemiesOf(u).Select(e => Flat0(e.Position - u.Position).magnitude).DefaultIfEmpty(99f).Min();
                s.NearestSum += near; s.NearestSamples++;
                bool inRange = sim.EnemiesOf(u).Any(e => u.Actions.Any(a => a.Targeting == TargetType.Enemy && a.IsRanged && sim.InReach(u, a, e)));
                if (inRange) s.InRangeSamples++;
            }
            if (seg.End == SegmentEnd.BattleOver) break;
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var unit = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(unit)); continue; }
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(unit.Id, 0); continue; }
                sim.SubmitCommand(squadAI(unit) ?? UnitCommand.Wait(unit.Id, 0.5f));
            }
        }
        foreach (var e in sim.Timeline.Events.Where(x => x.ActorId != null && x.ActorId.StartsWith("E_")))
        {
            if (e.Type == EventType.ActionStarted)
            {
                var id = ((ActionStartedInfo)e.Payload).ActionId;
                if (id == "block" || id == "dash") continue;
                s.Attacks++;
                if (s.FirstAttack < 0f || e.SimTime < s.FirstAttack) s.FirstAttack = s.FirstAttack < 0f ? e.SimTime : Mathf.Min(s.FirstAttack, e.SimTime);
            }
            if (e.Type == EventType.MoveStarted) s.MoveOrders++;
        }
        s.Seconds += sim.Now; s.Battles++;
    }

    static Vector3 Flat0(Vector3 v) { v.y = 0f; return v; }

    static void ProbeRanged()
    {
        foreach (var type in RangedEnemyTypes())
        {
            var s = new RangedStats();
            float firstSum = 0f; int firstN = 0;
            for (int seed = 0; seed < 6; seed++)
            {
                var one = new RangedStats();
                RangedBattle(type, 100 + seed, 30f, one, seed % 2 == 1);
                if (one.FirstAttack >= 0f) { firstSum += one.FirstAttack; firstN++; }
                s.Walked += one.Walked; s.MoveOrders += one.MoveOrders; s.Attacks += one.Attacks; s.Seconds += one.Seconds;
                s.NearestSum += one.NearestSum; s.NearestSamples += one.NearestSamples; s.InRangeSamples += one.InRangeSamples; s.Battles++;
            }
            float range = type.BasicAttack.Range;
            Console.WriteLine(string.Format("RANGED {0,-12} range {1,4:0}  first attack {2,5}  attacks/min {3,5:0.0}  walked m/min {4,5:0}  moves/min {5,5:0.0}  nearest foe {6,5:0.0}m  someone in range {7,4:0}%",
                type.DisplayName, range, firstN > 0 ? (firstSum / firstN).ToString("0.0") + "s" : "never",
                s.Attacks / (s.Seconds / 60f), s.Walked / (s.Seconds / 60f), s.MoveOrders / (s.Seconds / 60f),
                s.NearestSum / Mathf.Max(1f, s.NearestSamples), 100f * s.InRangeSamples / Mathf.Max(1f, s.NearestSamples)));
        }
    }
}
