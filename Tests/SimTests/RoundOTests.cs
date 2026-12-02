using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundOTests()
    {
        Console.WriteLine("\nRound O: new abilities (Tank, Fighter, Paradigm), new Etchings, Dash range");
        var tank = squad.Tank; var fighter = squad.Melee; var para = squad.Paradigm;
        Func<UnitDefinition, string, bool> has = (d, id) => d.Actions.Any(a => a != null && a.Id == id);
        Check(has(tank, "cognitive_burden") && has(tank, "banishment") && has(tank, "death_sentence") && has(fighter, "a_million_cuts") && has(fighter, "fighter_polystep")
              && has(fighter, "the_endless_hunt") && has(para, "regeneration_seal") && has(para, "true_inversion"), "The eight new abilities are on their classes");

        // --- Banishment: a hit that lifts the target 9m; it falls and takes 3 + 3 x 9 = 30 fall damage.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(tank, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "banishment"), "e") : UnitCommand.Wait(u.Id, 0.5f), 14);
                return s;
            }, s => Ev(s, EventType.Lift).Any(x => x.TargetId == "e"));
            var lift = Ev(sim, EventType.Lift).Where(x => x.TargetId == "e").Select(x => (LiftInfo)x.Payload).FirstOrDefault();
            float fall = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall").Sum(x => ((DamageInfo)x.Payload).Amount);
            Check(Math.Abs(lift.To.y - lift.From.y - 9f) < 0.05f && Math.Abs(fall - 30f) < 0.5f, "Banishment: lifted " + (lift.To.y - lift.From.y).ToString("0.0") + "m, fall damage " + fall.ToString("0.0") + " (30)");
        }

        // --- Death Sentence: pulls a grounded target in at 4 m/s; an airborne one is slammed down 4x as fast for double fall damage.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(tank, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "death_sentence"), "e") : UnitCommand.Wait(u.Id, 0.5f), 12);
            var e = sim.GetUnit("e");
            float dist = Vector3.Distance(Flat(e.Position), Vector3.zero);
            var ended = Ev(sim, EventType.ChannelEnded).Where(x => x.ActorId == "p").Select(x => (ChannelInfo)x.Payload).FirstOrDefault();
            Check(dist < 1.6f && ended.ActionId == "death_sentence" && !ended.Broken, "Death Sentence: dragged from 10m to " + dist.ToString("0.0") + "m, channel ran its course");

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(tank, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8) });
            var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
            var p2 = sim2.GetUnit("p"); var e2 = sim2.GetUnit("e");
            sim2.StunUnit(e2, 4f, p2);
            sim2.LiftUnit(e2, 6f, p2);
            int m = 0;
            Run(sim2, u => u.Id == "p" && m++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "death_sentence"), "e") : UnitCommand.Wait(u.Id, 0.5f), 12);
            var fallEv = Ev(sim2, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall");
            float dealt = fallEv.Payload != null ? ((DamageInfo)fallEv.Payload).Amount : 0f;
            Check(Math.Abs(dealt - 2f * (3f + 3f * 6f)) < 0.6f && fallEv.SimTime < 1.0f, "Death Sentence on an airborne target: slammed down at " + fallEv.SimTime.ToString("0.00") + "s for " + dealt.ToString("0.0") + " (42)");
        }

        // --- Cognitive Burden: 50 of the ally's 60 strain onto the Tank; the enemy's hit hands it to the enemy.
        {
            var sim = FirstSeed(seed =>
            {
                var p = U(tank, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f;
                var q = U(fighter, "q", Team.Player, 3, 0); q.Strain = 60f; q.StrainRecoveryPerSecond = 0f;
                var e = U(gunner, "e", Team.Enemy, 0, 8);
                var st = new BattleState(); st.Units.AddRange(new[] { p, q, e });
                bool shot = false;
                var s = new BattleSimulation(st, seed, enemyAI: new FuncAI((bs, u) => { if (!shot && bs.Now >= 0.6f) { shot = true; return UnitCommand.UseAction(u.Id, u.Actions[0], "p"); } return UnitCommand.Wait(u.Id, 0.3f); }));
                int n = 0;
                Run(s, u => u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "cognitive_burden"), "q") : UnitCommand.Idle(u.Id, 0.5f), 20);   // Idle: no Clear Mind draining strain
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.TargetId == "p" && x.ActorId == "e"));
            var q2 = sim.GetUnit("q");
            float toEnemy = Gained(sim, "e");
            bool burdenedOff = !sim.GetUnit("p").HasStatus(StatusIds.Burdened);
            Check(Math.Abs(q2.Strain - 10f) < 0.5f && toEnemy >= 49f && burdenedOff, "Cognitive Burden: ally 60 -> " + q2.Strain.ToString("0") + " strain; the enemy's hit took " + toEnemy.ToString("0") + " back to them, Burdened ended");
        }

        // --- A Million Cuts: dash in, then 15 strikes in the channel.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(fighter, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5, 1000f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "a_million_cuts"), "e") : UnitCommand.Wait(u.Id, 0.5f), 12);
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "a_million_cuts");
            int misses = Ev(sim, EventType.Miss).Count(x => x.ActorId == "p");
            float gap = Vector3.Distance(Flat(sim.GetUnit("p").Position), Flat(sim.GetUnit("e").Position));
            Check(hits + misses == 15 && hits >= 9 && gap < 2f, "A Million Cuts: dashed in (" + gap.ToString("0.0") + "m), " + hits + " hits + " + misses + " misses = 15 strikes");
            int blinks = Ev(sim, EventType.Dash).Count(x => x.ActorId == "p" && ((DashInfo)x.Payload).Blink);
            Check(blinks == 14, "A Million Cuts: blinked to a random spot around the target before each cut after the first (" + blinks + " blinks)");
        }

        // --- The Endless Hunt: Fated on the target through the windup, then a blink beside it from 30m away.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(fighter, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "the_endless_hunt"), "e") : UnitCommand.Wait(u.Id, 0.5f), 6);
            bool fated = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Fated);
            float gap = Vector3.Distance(Flat(sim.GetUnit("p").Position), Flat(sim.GetUnit("e").Position));
            Check(fated && gap < 1.6f, "The Endless Hunt: target Fated, blinked to " + gap.ToString("0.0") + "m from it");
        }

        // --- Regeneration Seal: +50 over 4s; a hit breaks it and stuns the attacker 1s.
        {
            var p = U(para, "p", Team.Player, 0, 0);
            var q = U(fighter, "q", Team.Player, 3, 0); q.Health = 40f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, q, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "regeneration_seal"), "q") : UnitCommand.Wait(u.Id, 0.5f), 20);
            Check(Math.Abs(sim.GetUnit("q").Health - 90f) < 0.6f, "Regeneration Seal: 40 -> " + sim.GetUnit("q").Health.ToString("0.0") + " health (+50 over 4s)");

            var sim2 = FirstSeed(seed =>
            {
                var p2 = U(para, "p", Team.Player, 0, 0);
                var q2 = U(fighter, "q", Team.Player, 3, 0); q2.Health = 40f; q2.BaseDodge = 0f;
                var e2 = U(gunner, "e", Team.Enemy, 3, 9);
                var st2 = new BattleState(); st2.Units.AddRange(new[] { p2, q2, e2 });
                bool shot = false;
                var s = new BattleSimulation(st2, seed, enemyAI: new FuncAI((bs, u) => { if (!shot && bs.Now >= 0.8f) { shot = true; return UnitCommand.UseAction(u.Id, u.Actions[0], "q"); } return UnitCommand.Wait(u.Id, 0.3f); }));
                int k = 0;
                Run(s, u => u.Id == "p" && k++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "regeneration_seal"), "q") : UnitCommand.Wait(u.Id, 0.5f), 20);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.TargetId == "q" && x.ActorId == "e"));
            bool expiredEarly = Ev(sim2, EventType.StatusExpired).Any(x => x.ActorId == "q" && (string)x.Payload == StatusIds.RegenerationSeal && x.SimTime < 4f);
            var stun = Ev(sim2, EventType.Stun).FirstOrDefault(x => x.TargetId == "e");
            Check(expiredEarly && stun.Payload != null && Math.Abs(((StunInfo)stun.Payload).Duration - 1f) < 0.05f, "Regeneration Seal: broken by the hit, the attacker stunned " + (stun.Payload != null ? ((StunInfo)stun.Payload).Duration.ToString("0.00") : "-") + "s");
        }

        // --- True Inversion: the ally's Block (20 strain) takes 20 off instead while the channel lasts.
        {
            var p = U(para, "p", Team.Player, 0, 0);
            var q = U(fighter, "q", Team.Player, 3, 0); q.Strain = 50f; q.StrainRecoveryPerSecond = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, q, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0, m = 0;
            Run(sim, u =>
            {
                if (u.Id == "p") return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "true_inversion"), "q") : UnitCommand.Wait(u.Id, 0.5f);
                return m++ == 1 ? UnitCommand.UseAction(u.Id, A(u, "block"), u.Id) : UnitCommand.Wait(u.Id, 0.5f);
            }, 8);
            var blockStrain = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "q" && x.SimTime > 0.4f && x.SimTime < 0.6f).Select(x => ((StrainInfo)x.Payload).Amount).ToList();
            bool off = !sim.GetUnit("q").HasStatus(StatusIds.TrueInversion);
            Check(blockStrain.Count > 0 && Math.Abs(blockStrain[0] + 20f) < 0.5f && off, "True Inversion: Block's 20 strain became " + (blockStrain.Count > 0 ? blockStrain[0].ToString("0") : "-") + "; the status left with the channel");
        }

        // --- Etchings
        var slash = fighter.BasicAttack;
        {   // Revenge Maxim: a Transcended Block, then the next ability winds up 75% faster.
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Growth(EtchingTraits.RevengeMaxim));
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 1.5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "block"), u.Id).Transcended(true) : UnitCommand.UseAction(u.Id, slash, "e"), 6);
            var starts = Starts(sim, "p").Where(s => s.ActionId == slash.Id).ToList();
            bool revenge = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "p" && (string)x.Payload == StatusIds.Revenge);
            Check(revenge && starts.Count >= 2 && Math.Abs(starts[0].Windup - slash.Windup * 0.25f) < 0.01f && Math.Abs(starts[1].Windup - slash.Windup) < 0.01f,
                "Revenge Maxim: after a Transcended Block the next slash winds up " + (starts.Count > 0 ? starts[0].Windup.ToString("0.000") : "-") + "s (x0.25), the one after normally");
        }
        {   // Suffer Beyond Your Limits: at max strain an ability still goes, for half its strain cost in health.
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Growth(EtchingTraits.SufferBeyond)); p.Strain = p.MaxStrain;
            var plain = U(fighter, "q", Team.Player, 3, 0); plain.Strain = plain.MaxStrain;
            var st = new BattleState(); st.Units.AddRange(new[] { p, plain, Dummy("e", Team.Enemy, 0, 1.5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var swift = A(p, "swift_engagement");
            string why1, why2;
            bool canP = sim.CanAfford(p, swift, out why1), canQ = sim.CanAfford(plain, swift, out why2);
            int n = 0;
            Run(sim, u => u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, swift, "e") : UnitCommand.Wait(u.Id, 0.5f), 2);
            float lost = Ev(sim, EventType.Damage).Where(x => x.TargetId == "p" && ((DamageInfo)x.Payload).ActionId == swift.Id).Sum(x => ((DamageInfo)x.Payload).Amount);
            Check(canP && !canQ && Math.Abs(lost - swift.StrainOnSelf * 0.6f) < 0.01f, "Suffer Beyond Your Limits: usable at max strain (without it: " + why2 + "), cost " + lost.ToString("0.0") + " health (60% of " + swift.StrainOnSelf + ")");
        }
        {   // Perception for Violence: 30% faster against a stunned enemy.
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Growth(EtchingTraits.PerceptionForViolence));
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 1.5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            sim.StunUnit(sim.GetUnit("e"), 3f, p);
            Run(sim, u => UnitCommand.UseAction(u.Id, slash, "e"), 2);
            var start = Starts(sim, "p").FirstOrDefault(s => s.ActionId == slash.Id);
            Check(Math.Abs(start.Windup - slash.Windup * 0.7f) < 0.01f, "Perception for Violence: slash at a stunned enemy winds up " + start.Windup.ToString("0.000") + "s (x0.7)");
        }
        {   // Burst of Cognition / Processing Proxies are plain ability multipliers; the Etching list has all five.
            var defaults = ProgressionConfig.DefaultEtchings();
            bool all = new[] { "burst_of_cognition", "processing_proxies", "revenge_maxim", "suffer_beyond_your_limits", "perception_for_violence" }.All(id => defaults.Any(e => e.Id == id));
            var burst = defaults.First(e => e.Id == "burst_of_cognition");
            var g = new UnitGrowth(); g.ActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Windup, ModOp.Multiply, 0.7f)); g.ActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Recovery, ModOp.Multiply, 0.7f));
            var u = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g);
            Check(all && burst.CanEtch(slash) && Math.Abs(u.ActionStat(slash, ActionStat.Windup) - slash.Windup * 0.7f) < 1e-4f && Math.Abs(u.ActionStat(slash, ActionStat.Recovery) - slash.Recovery * 0.7f) < 1e-4f,
                "Burst of Cognition / Processing Proxies: windup and recovery x0.7 on the etched ability; all five new Etchings in the pool");
        }
        {   // Dash range: Range modifiers on the Dash now scale its real reach (its dash distance), not the 1000m placeholder.
            var g = new UnitGrowth(); g.ActionModifiers.Add(new ActionModifier("", ActionStat.Range, ModOp.Multiply, 1.3f));
            var u = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g);
            var plain = U(fighter, "q", Team.Player, 3, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { u, plain });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            Check(Math.Abs(sim.DashReach(u) - plain.DashDistance * 1.3f) < 1e-3f && Math.Abs(sim.DashReach(plain) - plain.DashDistance) < 1e-3f,
                "Dash: The Mind's Reach's +30% range takes the dash from " + sim.DashReach(plain).ToString("0.0") + "m to " + sim.DashReach(u).ToString("0.00") + "m");
        }
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
