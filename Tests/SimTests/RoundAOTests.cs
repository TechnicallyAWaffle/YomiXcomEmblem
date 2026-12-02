using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static DamageInfo StrikeFrom(BattleSimulation sim, string attacker, string target, ActionDefinition def)
    {
        sim.StrikeNow(new AttackEffect { Source = sim.GetUnit(attacker), TargetId = target, Definition = def, Unerring = true, IgnoreRange = true });
        return (DamageInfo)EvAF(sim, EventType.Damage).Last(x => x.TargetId == target).Payload;
    }

    static void RoundAOTests()
    {
        Console.WriteLine("\nRound AO: weakpoints");

        // --- An ability's weakpoint opens on the side away from its user and lasts 1.5s.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            RunTo(sim, 0.45f, Script(UnitCommand.UseAction("f", A(f, "swift_engagement"), "e")));
            bool one = e.Weakpoints.Count == 1;
            Vector3 side = one ? sim.Weakpoints.Side(e, e.Weakpoints[0]) : Vector3.zero;
            var info = EvAF(sim, EventType.Weakpoints).Where(x => x.ActorId == "e").Select(x => (WeakpointsInfo)x.Payload).FirstOrDefault();
            Check(one && side.z > 0.95f && info.Directions != null && info.Directions.Length == 1, "Swift Engagement: 1 weakpoint on its target, on the far side from the Fighter");
            RunTo(sim, 2.3f, u => UnitCommand.Wait(u.Id, 0.3f));
            Check(e.Weakpoints.Count == 0, "It closes by itself after 1.5s");
        }

        // --- A hit from its side breaks it for +30% damage and stun; from another side it does nothing.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), U(squad.Melee, "g", Team.Player, 0, 4f), Dummy("e", Team.Enemy, 0, 2f, 5000f));
            var e = sim.GetUnit("e"); var slash = A(sim.GetUnit("f"), "slash");
            var plain = StrikeFrom(sim, "f", "e", slash);
            sim.Weakpoints.Add(e, 1, Vector3.forward, 5f);   // on its north side: g's
            var wrong = StrikeFrom(sim, "f", "e", slash);
            bool kept = e.Weakpoints.Count == 1;
            var right = StrikeFrom(sim, "g", "e", slash);
            Check(kept && wrong.WeakpointsBroken == 0 && Mathf.Abs(wrong.Amount - plain.Amount) < 0.01f, "A hit from the wrong side leaves the weakpoint and lands as usual");
            Check(e.Weakpoints.Count == 0 && right.WeakpointsBroken == 1 && Mathf.Abs((right.Amount + right.BlockedAmount) / (plain.Amount + plain.BlockedAmount) - 1.3f) < 0.01f,
                "A hit from its side breaks it: x" + ((right.Amount + right.BlockedAmount) / (plain.Amount + plain.BlockedAmount)).ToString("0.00") + " damage");
        }

        // --- Up to four, each on its own side; a fifth doesn't fit.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3f, 5000f));
            var e = sim.GetUnit("e");
            int a = sim.Weakpoints.Add(e, 3, Vector3.right, 5f), b = sim.Weakpoints.Add(e, 3, Vector3.forward, 5f);
            var sides = e.Weakpoints.Select(w => sim.Weakpoints.Side(e, w)).ToList();
            bool apart = sides.Count == 4 && sides.All(s => sides.Count(o => Vector3.Dot(s, o) > 0.9f) == 1);
            Check(a == 3 && b == 1 && apart && Vector3.Dot(sim.Weakpoints.Side(e, e.Weakpoints[0]), Vector3.right) > 0.99f, "Four at most, a quarter turn apart, the first where it was aimed");
        }

        // --- Area hits break none, unless the ability says how many.
        {
            var sim = DSim(U(squad.Paradigm, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3f, 5000f));
            var e = sim.GetUnit("e"); var p = sim.GetUnit("p");
            var area = p.Actions.First(x => x != null && x.Shape != AreaShape.None && x.Damage > 0f);
            sim.Weakpoints.Add(e, 4, Vector3.back, 5f);
            var none = StrikeFrom(sim, "p", "e", area);
            int left = e.Weakpoints.Count;
            area.BreaksWeakpoints = 2;
            var two = StrikeFrom(sim, "p", "e", area);
            area.BreaksWeakpoints = 0;
            Check(left == 4 && none.WeakpointsBroken == 0 && two.WeakpointsBroken == 2 && e.Weakpoints.Count == 2, area.DisplayName + " (area): breaks none by default, 2 when it says 2");
        }

        // --- The last one breaking interrupts, through an Unstoppable the unit gave itself; not one an ally gave it.
        {
            Func<string, string> interrupted = giver =>
            {
                var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), U(enemies.Brutebeast, "b", Team.Enemy, 0, 1.7f), U(enemies.Caster, "c", Team.Enemy, 8, 8));
                var b = sim.GetUnit("b");
                int n = 0;
                var slow = b.Actions.First(x => x != null && x.Id == b.BasicAttackId);
                ((ScriptAI)sim.EnemyAI).F = u => u.Id == "b" && n++ == 0 ? UnitCommand.UseAction("b", slow, "f") : UnitCommand.Wait(u.Id, 0.4f);
                for (int k = 0; k < 20 && b.Phase != UnitPhase.Windup; k++) sim.RunUntilDecision(0.05f);
                if (b.Phase != UnitPhase.Windup) return "never wound up (" + slow.Id + ")";
                sim.ApplyStatus(b, new StatusEffect { Id = StatusIds.Unstoppable, SourceId = giver, ExpiresAt = 99f, Flags = StatusFlags.Unstoppable }, sim.GetUnit(giver));
                b.Weakpoints.Clear();
                sim.Weakpoints.Add(b, 1, sim.GetUnit("f").Position - b.Position, 5f);
                StrikeFrom(sim, "f", "b", A(sim.GetUnit("f"), "slash"));
                return b.Phase != UnitPhase.Windup && EvAF(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "b" && ((InterruptInfo)x.Payload).Reason == "weakpoints broken") ? "interrupted" : b.Phase == UnitPhase.Windup ? "held" : "other: " + b.Phase + " wp=" + b.Weakpoints.Count;
            };
            string own = interrupted("b"), ally = interrupted("c");
            Check(own == "interrupted", "Last weakpoint broken: its windup is interrupted through its own Unstoppable (" + own + ")");
            Check(ally == "held", "An Unstoppable an ally gave it still holds (" + ally + ")");
        }

        // --- Weakpoints on the user while it winds up: behind it, gone when the windup is over.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 5000f));
            var t = sim.GetUnit("t");
            RunTo(sim, 0.3f, Script(UnitCommand.UseAction("t", A(t, "subjugate"), "e")));
            bool during = t.Phase == UnitPhase.Windup && t.Weakpoints.Count == 2 && sim.Weakpoints.Side(t, t.Weakpoints[0]).z < -0.95f;
            RunTo(sim, 1.4f, u => UnitCommand.Wait(u.Id, 0.2f));
            Check(during && t.Weakpoints.Count == 0, "Subjugate: 2 weakpoints on the Tank through its windup, the first behind it; gone after");
        }

        // --- A status spell opens them on whoever it is used on.
        {
            var sim = DSim(U(squad.Paradigm, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            RunTo(sim, 0.7f, Script(UnitCommand.UseAction("p", A(sim.GetUnit("p"), "madness"), "e")));
            Check(sim.GetUnit("e").Weakpoints.Count == 3, "Madness: 3 weakpoints on its target");
        }

        // --- The AI dashes round to a weakpoint before it strikes.
        {
            int flanked = 0, tries = 0;
            for (int seed = 0; seed < 4; seed++)
            {
                var st = new BattleState();
                var tough = U(squad.Tank, "f", Team.Player, 0, 0); tough.MaxHealth = tough.Health = 5000f; tough.BaseDodge = 0f; st.Units.Add(tough); st.Units.Add(U(enemies.Skirmisher, "s", Team.Enemy, 0, 2.2f));   // no dodge on the Tank: no dash of its own turning it round meanwhile
                var sim = new BattleSimulation(st, 300 + seed);
                var f = sim.GetUnit("f"); var s = sim.GetUnit("s");
                sim.Weakpoints.Add(f, 1, Vector3.back, 30f);   // on the far side from the Skirmisher
                bool was = sim.Weakpoints.Facing(f, s.Position) == null;
                Run(sim, u => UnitCommand.Wait(u.Id, 0.2f), 25);   // the real AI plays the Skirmisher
                tries++;
                bool dashed = EvAF(sim, EventType.Dash).Any(x => x.ActorId == "s" && !((DashInfo)x.Payload).Forced && !((DashInfo)x.Payload).Step);
                bool broke = EvAF(sim, EventType.Damage).Any(x => x.ActorId == "s" && ((DamageInfo)x.Payload).WeakpointsBroken > 0);
                if (was && dashed && broke) flanked++; else Console.WriteLine("    seed " + seed + ": was=" + was + " dashed=" + dashed + " broke=" + broke + " acts=" + string.Join(",", EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == "s").Select(x => ((ActionStartedInfo)x.Payload).ActionId).Take(8)) + " wp=" + f.Weakpoints.Count + " strain=" + s.Strain.ToString("0") + " dist=" + FlatD(s.Position, f.Position).ToString("0.0"));
            }
            Check(flanked == tries, "Enemy AI: dashed round to the weakpoint and broke it in " + flanked + " of " + tries + " battles");
        }
    }
}
