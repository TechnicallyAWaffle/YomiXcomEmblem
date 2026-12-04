using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundXTests()
    {
        Console.WriteLine("\nRound X: Recollections of Self, Unmake The Harm, Soulseeker, Refraction Cloak, Destiny Closes In");
        var para = squad.Paradigm; var ss = squad.Sharpshooter;

        // --- Recollections of Self: two Wraiths on the caster's side, beside it, as the 1.5s windup ends.
        {
            var p = U(para, "p", Team.Player, 0, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "recollections_of_self"), u.Id) : UnitCommand.Wait(u.Id, 0.5f), 10);
            var wraiths = Ev(sim, EventType.UnitSpawned).Select(x => sim.GetUnit(x.TargetId)).Where(u => u != null && u.DisplayName == enemies.Wraith.DisplayName).ToList();
            var at = Ev(sim, EventType.UnitSpawned).Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            Check(wraiths.Count == 2 && wraiths.All(w => w.Team == Team.Player) && Ev(sim, EventType.UnitSpawned).All(x => Flat(((SpawnInfo)x.Payload).Unit.Position, Vector3.zero) < 4f)   /* where they appeared: they walk off to fight */ && Math.Abs(at - 1.5f) < 0.05f,
                "Recollections of Self: " + wraiths.Count + " Wraiths on the squad's side at " + at.ToString("0.00") + "s, beside the caster");
        }

        // --- Unmake The Harm: 2s after it lands, 15 + 30% of the missing health then; it can target the caster.
        foreach (bool self in new[] { false, true })
        {
            var p = U(para, "p", Team.Player, 0, 0); p.Health = p.MaxHealth * 0.4f;
            var f = U(squad.Melee, "f", Team.Player, 3, 0); f.Health = 50f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, f, Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var who = self ? p : f;
            float missing = who.MaxHealth - who.Health;
            int n = 0;
            Run(sim, u => u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "unmake_the_harm"), who.Id) : UnitCommand.Wait(u.Id, 0.5f), 12);
            var heal = Ev(sim, EventType.Heal).FirstOrDefault(x => x.TargetId == who.Id);
            float amount = heal.Type == EventType.Heal ? Convert.ToSingle(heal.Payload) : 0f;
            Check(Math.Abs(heal.SimTime - 2.2f) < 0.05f && Math.Abs(amount - (15f + 0.3f * (missing - 15f * 0f))) < 0.6f,
                "Unmake The Harm on " + (self ? "itself" : "an ally") + ": heals " + amount.ToString("0.0") + " (15 + 30% of " + missing.ToString("0") + " missing) at " + heal.SimTime.ToString("0.00") + "s");
        }

        // --- Refraction Cloak: Hidden for 5s, so enemies can't target it.
        {
            var s = U(ss, "s", Team.Player, 0, 0);
            var e = U(enemies.Wraith, "w", Team.Enemy, 0, 6);
            var st = new BattleState(); st.Units.AddRange(new[] { s, e });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0; bool hiddenMid = false;
            Run(sim, u =>
            {
                if (sim.Now > 2f && sim.Now < 3f) hiddenMid = !sim.IsTargetableBy(sim.GetUnit("s"), sim.GetUnit("w"));
                return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "refraction_cloak"), u.Id) : UnitCommand.Wait(u.Id, 0.5f);
            }, 20);
            var on = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => (x.TargetId ?? x.ActorId) == "s" && (string)x.Payload == StatusIds.Hidden);
            var off = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => (x.TargetId ?? x.ActorId) == "s" && (string)x.Payload == StatusIds.Hidden);
            Check(hiddenMid && Math.Abs(off.SimTime - on.SimTime - 5f) < 0.05f, "Refraction Cloak: untargetable mid-way, Hidden for " + (off.SimTime - on.SimTime).ToString("0.00") + "s");
        }

        // --- Soulseeker: the shot, then four redirects the player picks (never the one just hit), 0.25s apart, then it ends.
        {
            var s = U(ss, "s", Team.Player, 0, 0);
            var t1 = Dummy("a", Team.Enemy, -3, 12); var t2 = Dummy("b", Team.Enemy, 3, 12); var t3 = Dummy("c", Team.Enemy, 0, 16);
            foreach (var t in new[] { t1, t2, t3 }) t.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { s, t1, t2, t3 });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int asked = 0; bool refusedSame = false; string lastHit = "a";
            bool cast = false;
            for (int i = 0; i < 60; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) break;
                foreach (var d in seg.Decisions)
                {
                    var u = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.Redirect)
                    {
                        asked++;
                        string why;
                        if (sim.CanRedirect(u, sim.GetUnit(lastHit), out why)) refusedSame = false; else refusedSame = true;
                        // Cycle a -> b -> c -> a -> b.
                        string next = lastHit == "a" ? "b" : lastHit == "b" ? "c" : "a";
                        sim.SubmitCommand(UnitCommand.Redirect(u.Id, next));
                        lastHit = next;
                        continue;
                    }
                    if (!cast) { cast = true; sim.SubmitCommand(UnitCommand.UseAction(u.Id, A(u, "soulseeker"), "a")); }
                    else sim.SubmitCommand(UnitCommand.Wait(u.Id, 1f));
                }
                if (sim.Now > 8f) break;
            }
            var hits = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "soulseeker").ToList();
            var order = string.Join(" ", hits.Select(h => h.TargetId));
            var gaps = hits.Zip(hits.Skip(1), (x, y) => y.SimTime - x.SimTime).ToList();
            bool ended = Ev(sim, EventType.ChannelEnded).Any(x => x.ActorId == "s");
            Check(asked == 4 && refusedSame && order == "a b c a b" && gaps.All(g => Math.Abs(g - 0.25f) < 0.03f) && ended,
                "Soulseeker: hits " + order + " (" + asked + " redirects asked, the one just hit refused), " + string.Join("/", gaps.Select(g => g.ToString("0.00"))) + "s apart, then the channel ends");
        }

        // --- Soulseeker on auto (an AI's or auto-play's pick): nearest enemy the bullet can reach.
        {
            var s = U(ss, "s", Team.Player, 0, 0);
            var t1 = Dummy("a", Team.Enemy, 0, 12); var t2 = Dummy("b", Team.Enemy, 2, 13); var far = Dummy("far", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { s, t1, t2, far });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            bool cast = false;
            for (int i = 0; i < 60 && sim.Now < 8f; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) break;
                foreach (var d in seg.Decisions)
                {
                    var u = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(u)); continue; }
                    sim.SubmitCommand(!cast ? UnitCommand.UseAction(u.Id, A(u, "soulseeker"), "a") : UnitCommand.Wait(u.Id, 1f));
                    cast = true;
                }
            }
            var order = string.Join(" ", Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "soulseeker").Select(h => h.TargetId));
            Check(order == "a b a b a" && DamageTo(sim, "far", "soulseeker") == 0f, "Soulseeker on auto: " + order + " (the one 28m away never)");
        }

        // --- Destiny Closes In -> Fate Encumbers Its Prey -> Witness To The End, all from the air, then back down.
        {
            var s = U(ss, "s", Team.Player, 0, 0);
            var t = Dummy("t", Team.Enemy, 0, 10f); t.BaseDodge = 0f;
            var other = Dummy("o", Team.Enemy, 4, 10f); other.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { s, t, other });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            Check(s.Actions.Any(a => a.Id == "fate_encumbers_its_prey") && s.Actions.Any(a => a.Id == "witness_to_the_end"), "Destiny Closes In brings its two linked abilities");
            int step = 0; float yFate = -1f, yWitness = -1f, missingBefore = 0f; bool otherAllowed = false;
            Run(sim, u =>
            {
                string why;
                switch (step)
                {
                    case 0: step++; return UnitCommand.UseAction(u.Id, A(u, "destiny_closes_in"), "t");
                    case 1:
                        otherAllowed = sim.CanUse(u, A(u, "fate_encumbers_its_prey"), other, out why);
                        if (!sim.CanUse(u, A(u, "fate_encumbers_its_prey"), t, out why)) return UnitCommand.Wait(u.Id, 0.1f);
                        step++; yFate = u.Position.y; return UnitCommand.UseAction(u.Id, A(u, "fate_encumbers_its_prey"), "t");
                    case 2:
                        if (!sim.CanUse(u, A(u, "witness_to_the_end"), t, out why)) return UnitCommand.Wait(u.Id, 0.1f);
                        step++; yWitness = u.Position.y; missingBefore = sim.GetUnit("t").MaxHealth - sim.GetUnit("t").Health; return UnitCommand.UseAction(u.Id, A(u, "witness_to_the_end"), "t");
                }
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 40);
            float witness = DamageTo(sim, "t", "witness_to_the_end");
            bool fated = Ev(sim, EventType.StatusApplied).Any(x => (x.TargetId ?? x.ActorId) == "t" && (string)x.Payload == StatusIds.Fated);
            bool marked = Ev(sim, EventType.StatusApplied).Any(x => (x.TargetId ?? x.ActorId) == "t" && (string)x.Payload == StatusIds.Marked);
            Check(step == 3 && marked && fated && otherAllowed, "Chain: Destiny marks, Fate makes it FATED, Witness follows; linked, Fate could go at another target too");
            Check(yFate > 4.5f && yWitness > 4.5f, "Chain: still " + yFate.ToString("0.0") + "m / " + yWitness.ToString("0.0") + "m up for the follow-ups");
            Check(Math.Abs(witness - (30f + 0.2f * missingBefore)) < 0.6f, "Witness To The End: " + witness.ToString("0.0") + " = 30 + 20% of " + missingBefore.ToString("0") + " missing");
            Check(s.Position.y < 0.2f && !s.Hovering, "Chain: back on the ground after Witness (" + s.Position.y.ToString("0.0") + "m)");
        }

        // --- Destiny dodged: linked all the same (it was used), and it comes down after its recovery.
        {
            var s = U(ss, "s", Team.Player, 0, 0);
            var t = Dummy("t", Team.Enemy, 0, 10f); t.BaseDodge = 1f;
            var st = new BattleState(); st.Units.AddRange(new[] { s, t });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            bool fateOpen = false; int n = 0;
            Run(sim, u =>
            {
                string why;
                if (n > 0 && sim.CanUse(u, A(u, "fate_encumbers_its_prey"), t, out why)) fateOpen = true;
                return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "destiny_closes_in"), "t") : UnitCommand.Wait(u.Id, 0.2f);
            }, 30);
            var land = sim.Timeline.Events.Where(x => x.ActorId == "s" && x.Type == EventType.Dash && ((DashInfo)x.Payload).Fall).Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            Check(fateOpen && land > 0f, "Destiny dodged: Fate is linked all the same, and it comes down (at " + land.ToString("0.00") + "s; the dodge doesn't stop the hit any more)");
        }
    }
}
