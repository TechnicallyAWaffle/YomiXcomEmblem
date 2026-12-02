using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A room too small to dash 20m across in most directions.</summary>
    class RoomPaths : IPathService
    {
        const float Half = 12f;
        static Vector3 In(Vector3 p) { return new Vector3(Mathf.Clamp(p.x, -Half, Half), p.y, Mathf.Clamp(p.z, -Half, Half)); }
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path) { path.Clear(); path.Add(In(from)); path.Add(In(to)); return true; }
        public Vector3 ClampDash(Vector3 from, Vector3 desired) { return In(desired); }
    }

    static void ForceSplit(BattleSimulation sim)
    {
        var d = sim.GetUnit("d");
        sim.ForceAction(d, A(d, "split_the_minds"), "d");
        RunTo(sim, 2.6f, u => UnitCommand.Wait(u.Id, 0.2f));
    }

    static void RoundAITests()
    {
        Console.WriteLine("\nRound AI: the parts dash different ways, Split The Minds' pulse and push, Wild Swing");

        // --- Wherever it splits, the four parts' dashes point different ways.
        foreach (var spot in new[] { new Vector3(0, 0, 0), new Vector3(8, 0, 0), new Vector3(-9, 0, 9), new Vector3(0, 0, -11) })
        {
            var st = new BattleState();
            st.Units.Add(U(enemies.Deliverance, "d", Team.Rogue, spot.x, spot.z));
            st.Units.Add(U(squad.Melee, "f", Team.Player, 0, 11.5f));
            var sim = new BattleSimulation(st, 11, null, new RoomPaths(), enemyAI: new ScriptAI());
            ForceSplit(sim);
            var angles = EvAF(sim, EventType.Dash).Where(x => x.ActorId.Contains("_summon_"))
                .Select(x => { var to = ((DashInfo)x.Payload).To - spot; return Mathf.Atan2(to.z, to.x) * Mathf.Rad2Deg; }).ToList();
            float closest = 360f;
            for (int i = 0; i < angles.Count; i++)
                for (int j = i + 1; j < angles.Count; j++)
                    closest = Mathf.Min(closest, Mathf.Abs(Mathf.DeltaAngle(angles[i], angles[j])));
            Check(angles.Count == 4 && closest >= 30f, "Split at (" + spot.x + ", " + spot.z + ") in a small room: " + angles.Count + " parts dash, the closest two " + closest.ToString("0") + " degrees apart");
        }

        // --- The pulse: 75% of maximum health to the enemies, nothing to the squad; everyone is pushed 9m straight away.
        {
            var e2 = Dummy("e2", Team.Enemy, -12, 0, 100f); e2.Health = 50f;
            var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, 5), Dummy("e1", Team.Enemy, 12, 0, 300f), e2);
            float squadHealth = sim.GetUnit("f").Health;
            ForceSplit(sim);
            var e1 = sim.GetUnit("e1"); var f = sim.GetUnit("f");
            Check(Mathf.Abs(e1.Health - 75f) < 0.01f && e1.IsAlive, "Split The Minds: an enemy at full health loses 75% of its maximum (300 -> " + e1.Health + ") and lives");
            Check(!sim.GetUnit("e2").IsAlive, "Split The Minds: an enemy with less than 75% left dies");
            Check(Mathf.Abs(f.Health - squadHealth) < 0.01f, "Split The Minds: the squad takes no damage from the pulse");
            float fMoved = f.Position.z - 5f, eMoved = e1.Position.x - 12f;
            Check(Mathf.Abs(fMoved - 9f) < 0.3f && Mathf.Abs(f.Position.x) < 0.3f && Mathf.Abs(eMoved - 9f) < 0.3f, "Split The Minds: everyone is shoved straight away from it (squad " + fMoved.ToString("0.0") + "m, enemy " + eMoved.ToString("0.0") + "m)");
            Check(EvAF(sim, EventType.Dash).Where(x => x.ActorId == "f").All(x => ((DashInfo)x.Payload).Forced), "Split The Minds: the push is a forced move");
        }

        // --- Madness on a unit with no basic attack: Wild Swing at the nearest enemy, only while it lasts.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
            var sim = DSim(p, U(enemies.Alio, "a", Team.Rogue, 0, 6), Dummy("t", Team.Enemy, 0, 30));
            p = sim.GetUnit("p");
            var madness = A(p, "madness");
            var swing = madness.LinkedAction;
            var slash = A(U(squad.Melee, "x", Team.Player, 0, 0), "slash");
            Check(swing != null && swing.Id == "wild_swing" && swing.DisplayName == "Wild Swing" && !swing.IsRanged && swing.Damage < slash.Damage && swing.BaseAccuracy < 1f,
                "Wild Swing: melee, weaker than Slash (" + (swing != null ? swing.Damage : 0f) + " vs " + slash.Damage + "), inaccurate (" + (swing != null ? swing.BaseAccuracy : 0f) + ")");
            bool away = false; float z0 = sim.GetUnit("a").Position.z, lastZ = z0;
            RunTo(sim, 9f, u =>
            {
                if (u.Id == "p" && sim.CanUse(u, madness, sim.GetUnit("a"), out _) && !EvAF(sim, EventType.StatusApplied).Any(x => (string)x.Payload == StatusIds.Madness)) return UnitCommand.UseAction("p", madness, "a");
                return UnitCommand.Wait(u.Id, 0.2f);
            });
            var starts = EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == "a" && ((ActionStartedInfo)x.Payload).ActionId == "wild_swing").ToList();
            var applied = EvAF(sim, EventType.StatusApplied).First(x => x.TargetId == "a" && (string)x.Payload == StatusIds.Madness).SimTime;
            lastZ = sim.GetUnit("a").Position.z;
            away = lastZ > z0 + 0.5f;
            Check(starts.Count >= 2 && !away, "Madness without a basic attack: " + starts.Count + " Wild Swings, walking in to the nearest enemy rather than fleeing");
            Check(starts.All(x => x.SimTime >= applied && x.SimTime <= applied + 3.05f), "Wild Swing: only while MADNESS lasts");
            Check(!sim.GetUnit("a").Actions.Exists(x => x != null && x.Id == "wild_swing"), "Wild Swing: never joins the unit's own loadout, so nothing can copy it or keep it");
            var hits = EvAF(sim, EventType.Damage).Count(x => x.ActorId == "a" && ((DamageInfo)x.Payload).ActionId == "wild_swing") + EvAF(sim, EventType.Miss).Count(x => x.ActorId == "a");
            Check(hits > 0, "Wild Swing: it lands or misses like any attack (" + hits + " resolved)");
        }
    }
}
