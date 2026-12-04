using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundPTests()
    {
        Console.WriteLine("\nRound P: Sharpshooter's Flurry, Pierce The Wound, Extricate, Mark of the Unmaker");
        var ss = squad.Sharpshooter;
        Check(new[] { "flurry", "pierce_the_wound", "extricate", "mark_of_the_unmaker" }.All(id => ss.Actions.Any(a => a != null && a.Id == id)), "The four new abilities are on the Sharpshooter");

        // --- Flurry: basic attack only, 2.5x action speed, +50% dodge.
        {
            var p = U(ss, "p", Team.Player, 0, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 8) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float dodge = p.UnstunnedDodge(), flurryDodge = 0f;
            string why = null; bool snipe = true, rifle = false, during = false;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                if (ctx.Subject.Id != "p" || ctx.Action != ss.BasicAttack || during) return;   // the first rifle shot, mid-Flurry
                var q = ctx.Subject;
                during = q.HasStatus(StatusIds.Flurry); flurryDodge = q.UnstunnedDodge();
                snipe = sim.CanAfford(q, A(q, "snipe"), out why);
                rifle = q.StatusForbidding(ss.BasicAttack.Id) == null;
            });
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "flurry"), u.Id) : UnitCommand.UseAction(u.Id, ss.BasicAttack, "e"), 3);
            var shot = Starts(sim, "p").FirstOrDefault(s => s.ActionId == ss.BasicAttack.Id);
            Check(during && !snipe && rifle && Math.Abs(shot.Windup - ss.BasicAttack.Windup / 2.5f) < 0.01f && Math.Abs(flurryDodge - dodge - 0.5f) < 1e-3f,
                "Flurry: Snipe locked (" + why + "), the rifle shot winds up " + shot.Windup.ToString("0.00") + "s (/2.5), dodge +50%");
        }

        // --- Pierce The Wound: double damage on a stunned target.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(ss, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                s.StunUnit(s.GetUnit("e"), 3f, s.GetUnit("p"));
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "pierce_the_wound"), "e") : UnitCommand.Wait(u.Id, 0.5f), 3);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.TargetId == "e"));
            float dealt = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e").Select(x => ((DamageInfo)x.Payload).Amount).FirstOrDefault();
            Check(Math.Abs(dealt - 24f) < 0.01f, "Pierce The Wound: " + dealt.ToString("0") + " damage to a stunned target (12 x2)");
        }

        // --- Extricate: the shooter is blasted 5m back from the target.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(ss, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "extricate"), "e") : UnitCommand.Wait(u.Id, 0.5f), 4);
            var pos = sim.GetUnit("p").Position;
            Check(Math.Abs(pos.z + 5f) < 0.3f && Math.Abs(pos.x) < 0.3f, "Extricate: blasted back to z = " + pos.z.ToString("0.0") + " (-5)");
        }

        // --- Mark of the Unmaker: three stacks, then the fourth shot Fates the target for 1s and Unravels it at low strain.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(ss, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8, 1000f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                Run(s, u => UnitCommand.UseAction(u.Id, A(u, "mark_of_the_unmaker"), "e"), 12);
                return s;
            }, s => Ev(s, EventType.Unravel).Any(x => x.TargetId == "e"), 30);
            var hits = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e").Select(x => x.SimTime).ToList();
            var fated = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Fated);
            var unravel = Ev(sim, EventType.Unravel).FirstOrDefault(x => x.TargetId == "e");
            int maxStacks = Ev(sim, EventType.StatusStacks).Where(x => x.ActorId == "e").Select(x => ((StatusStacksInfo)x.Payload).Stacks).DefaultIfEmpty(0).Max();
            Check(maxStacks == 3 && hits.Count >= 4 && Math.Abs(fated.SimTime - hits[3]) < 1e-3f && Math.Abs(unravel.SimTime - fated.SimTime - 1f) < 0.03f,
                "Mark of the Unmaker: stacks to " + maxStacks + "; the 4th hit Fates at " + fated.SimTime.ToString("0.0") + "s, Unravel " + (unravel.SimTime - fated.SimTime).ToString("0.00") + "s later");

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(ss, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8) });
            var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
            bool hiddenInWindup = false;
            sim2.Triggers.Subscribe(TriggerType.ActionStarted, ctx => { if (ctx.Subject.Id == "p") hiddenInWindup = ctx.Subject.HasStatus(StatusIds.Hidden); });
            int k = 0;
            Run(sim2, u => k++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "mark_of_the_unmaker"), "e").Transcended(true) : UnitCommand.Wait(u.Id, 0.5f), 3);
            bool gone = !sim2.GetUnit("p").HasStatus(StatusIds.Hidden);
            Check(hiddenInWindup && gone, "Mark of the Unmaker, Transcended: hidden through the windup, seen again once it fires");
        }
    }
}
