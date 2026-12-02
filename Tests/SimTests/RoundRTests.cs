using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static UnitGrowth Grow(Action<UnitGrowth> fill) { var g = new UnitGrowth(); fill(g); return g; }
    static UnitTrait Trait(string id, params BehaviorParam[] ps) { return new UnitTrait { Id = id, Params = ps.ToList() }; }

    static void RoundRTests()
    {
        Console.WriteLine("\nRound R: Etchings per mission, Suffer's ratio, Stutter's guard break, straight lines, ten new Etchings");
        var fighter = squad.Melee; var ss = squad.Sharpshooter; var para = squad.Paradigm;
        var defaults = ProgressionConfig.DefaultEtchings();
        Func<string, EtchingDefinition> E = id => defaults.First(e => e.Id == id);


        // --- Suffer Beyond Your Limits: 60% of the cost in health; two copies 40%.
        foreach (int copies in new[] { 1, 2 })
        {
            var g = Grow(x => { for (int i = 0; i < copies; i++) x.Traits.Add(Trait(EtchingTraits.SufferBeyond, new BehaviorParam("health_share", 0.6f), new BehaviorParam("per_copy", 0.2f))); });
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g); p.Strain = p.MaxStrain;
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 1.5f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "swift_engagement"), "e") : UnitCommand.Wait(u.Id, 0.5f), 2);
            float lost = DamageTo(sim, "p", "swift_engagement");
            float want = 15f * (copies == 1 ? 0.6f : 0.4f);
            Check(Math.Abs(lost - want) < 0.01f, "Suffer Beyond Your Limits x" + copies + ": " + lost.ToString("0.0") + " health for 15 strain (" + want + ")");
        }

        // --- Stutter: the target's guard comes down, and Block stays down for 2s.
        {
            var p = U(para, "p", Team.Player, 0, 0);
            var e = U(fighter, "e", Team.Enemy, 0, 6);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            bool blocked = false;
            var sim = new BattleSimulation(st, 3, enemyAI: new FuncAI((s, u) => { if (!blocked) { blocked = true; return UnitCommand.UseAction(u.Id, A(u, "block"), u.Id); } return UnitCommand.Idle(u.Id, 0.5f); }));
            Run(sim, u => UnitCommand.UseAction(u.Id, A(u, "stutter"), "e"), 2);
            var eu = sim.GetUnit("e");
            string why; bool canBlock = sim.CanAfford(eu, A(eu, "block"), out why);
            float landed = Ev(sim, EventType.ActionResolved).Where(x => x.ActorId == "p").Select(x => x.SimTime).First();
            float readyIn = eu.CooldownReadyAt[A(eu, "block").Id] - landed;
            Check(!eu.HasStatus(StatusIds.Blocking) && !canBlock && Math.Abs(readyIn - 2f) < 0.01f && eu.HasStatus(StatusIds.GuardBroken), "Stutter: the guard came down; Block down for " + readyIn.ToString("0.00") + "s from when it landed (" + why + ")");
        }

        // --- Lines are straight: aimed 2m up at 10m, the line is 4m up at 20m.
        Check(Math.Abs(BattleSimulation.LineHeightAt(Vector3.zero, new Vector3(10, 2, 0), 20f) - 4f) < 1e-4f && Math.Abs(BattleSimulation.LineHeightAt(Vector3.zero, new Vector3(10, 2, 0), 5f) - 1f) < 1e-4f,
            "Line attacks: a straight line through the aimed point, no bend at its elevation");

        // --- Cannibalize Cognition: a kill sheds 40 strain.
        {
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Grow(x => x.Traits.Add(Trait(EtchingTraits.CannibalizeCognition, new BehaviorParam("relief", 40f))))); p.Strain = 60f; p.StrainRecoveryPerSecond = 0f;
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { p.Snapshot(), Dummy("e", Team.Enemy, 0, 1.5f, 1f), Dummy("f", Team.Enemy, 0, 30f) });
                st.Units[0].Strain = 60f; st.Units[0].StrainRecoveryPerSecond = 0f; st.Units[0].Traits = p.Traits;
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, fighter.BasicAttack, "e") : UnitCommand.Idle(u.Id, 0.5f), 2);
                return s;
            }, s => !s.GetUnit("e").IsAlive);
            var killer = sim.GetUnit("p");
            float gain = sim.GetUnit("p").Strain;
            Check(!sim.GetUnit("e").IsAlive && gain < 60f - 39f + fighter.BasicAttack.StrainOnSelf + 0.01f, "Cannibalize Cognition: the kill took strain from 60 (+ the slash's cost) down to " + gain.ToString("0"));
        }

        // --- Despair and Panic: 25% more strain on whoever its hits land on.
        {
            var sim = FirstSeed(seed =>
            {
                var p = Unit.FromDefinition(squad.Tank, "p", Team.Player, Vector3.zero, null, Grow(x => x.UnitModifiers.Add(Modifier.Mult(StatId.StrainDealt, 1.25f))));
                var e = Dummy("e", Team.Enemy, 0, 2); e.StrainRecoveryPerSecond = 0f;
                var st = new BattleState(); st.Units.AddRange(new[] { p, e });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "torrent_of_strife"), new Vector3(0, 0, 3)) : UnitCommand.Idle(u.Id, 0.5f), 2);
                return s;
            }, s => s.GetUnit("e").Strain > 0f);
            Check(Math.Abs(sim.GetUnit("e").Strain - 50f) < 0.01f, "Despair and Panic: Torrent of Strife's 40 strain lands as " + sim.GetUnit("e").Strain.ToString("0"));
        }

        // --- Imperceptible Steps: a dodge (chance 1 here) breaks a ranged windup at the unit.
        {
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Grow(x => x.Traits.Add(Trait(EtchingTraits.ImperceptibleSteps, new BehaviorParam("chance", 1f)))));
            var st = new BattleState(); st.Units.AddRange(new[] { p, U(ss, "e", Team.Enemy, 0, 15) });
            bool aimed = false;
            var sim = new BattleSimulation(st, 3, enemyAI: new FuncAI((s, u) => { if (!aimed) { aimed = true; return UnitCommand.UseAction(u.Id, A(u, "snipe"), "p"); } return UnitCommand.Idle(u.Id, 0.5f); }));
            sim.RunUntilDecision();
            sim.SubmitCommand(UnitCommand.Idle("p", 2f));
            sim.RunUntilDecision(0.2f);
            bool winding = sim.GetUnit("e").Phase == UnitPhase.Windup;
            sim.Triggers.Fire(new TriggerContext { Type = TriggerType.Dodged, Sim = sim, Subject = sim.GetUnit("p"), Other = sim.GetUnit("e") });
            Check(winding && sim.GetUnit("e").Phase != UnitPhase.Windup && Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "e"), "Imperceptible Steps: the dodge broke the Snipe winding up at it");
        }

        // --- Granted Transcends: Body On Strings (Unstoppable windup, +10), Uncloud The Mind (no recovery), Echo (no cooldown).
        {
            var steady = fighter.Actions.First(a => a.Id == "evasive_strike");   // no Transcend of its own
            Func<TranscendGrant, float, Unit> make = (k, s) => Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Grow(x => x.Transcends[steady.Id] = new GrantedTranscend { Kind = k, Strain = s }));
            foreach (var kind in new[] { TranscendGrant.UnstoppableWindup, TranscendGrant.NoRecovery, TranscendGrant.NoCooldown })
            {
                var p = make(kind, 10f); p.StrainRecoveryPerSecond = 0f;
                var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 1.5f, 1000f) });
                var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
                bool unstoppable = false; float startedAt = -1f;
                sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx => { if (ctx.Action == steady) { unstoppable = ctx.Subject.IsUnstoppable; startedAt = sim.Now; } });
                int n = 0; float readyAt = -1f;
                Run(sim, u => { if (n++ == 0) return UnitCommand.UseAction(u.Id, steady, "e").Transcended(true); if (readyAt < 0f) readyAt = sim.Now; return UnitCommand.Idle(u.Id, 0.5f); }, 3);
                var pu = sim.GetUnit("p");
                float strain = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "p").Select(x => ((StrainInfo)x.Payload).Amount).FirstOrDefault();
                bool can = pu.CanTranscend(steady);
                if (kind == TranscendGrant.UnstoppableWindup)
                    Check(can && unstoppable && Math.Abs(strain - (steady.StrainOnSelf + 10f)) < 0.01f, "Body On Strings: Transcendable, Unstoppable through the windup, +10 strain (" + strain.ToString("0") + ")");
                else if (kind == TranscendGrant.NoRecovery)
                    Check(Math.Abs(readyAt - (startedAt + steady.Windup)) < 0.03f, "Uncloud The Mind: ready again the moment it lands (" + readyAt.ToString("0.00") + "s, no " + steady.Recovery + "s recovery)");
                else
                    Check(!pu.CooldownReadyAt.ContainsKey(steady.Id) || pu.CooldownReadyAt[steady.Id] <= sim.Now, "Echo: no cooldown after the Transcended use");
            }
            var block = fighter.Universal;
            Check(!E("body_on_strings").CanEtch(block) && E("body_on_strings").CanEtch(steady) && !E("echo").CanEtch(fighter.BasicAttack),
                "Transcend Etchings: not on Block (it has its own Transcend), not Echo on a basic attack with no cooldown");
        }

        // --- Repetition Is Strength: speed builds while walking; Unstoppable after 2s.
        {
            var p = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, Grow(x => x.Traits.Add(Trait(EtchingTraits.RepetitionIsStrength))));
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 60) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float at1 = -1f, at3 = -1f; bool unstoppableEarly = false, unstoppableLate = false;
            sim.SubmitCommand(UnitCommand.MoveTo("p", new Vector3(0, 0, 40)));
            for (int i = 0; i < 4 * 40 && sim.Now < 3.1f; i++)
            {
                sim.RunUntilDecision(0.025f);
                var u = sim.GetUnit("p");
                if (at1 < 0f && sim.Now >= 1f) { at1 = u.EffectiveMoveSpeed(); unstoppableEarly = u.IsUnstoppable; }
                if (at3 < 0f && sim.Now >= 3f) { at3 = u.EffectiveMoveSpeed(); unstoppableLate = u.IsUnstoppable; }
            }
            Check(at3 > at1 + 0.4f && !unstoppableEarly && unstoppableLate, "Repetition Is Strength: " + at1.ToString("0.00") + " m/s at 1s, " + at3.ToString("0.00") + " m/s and Unstoppable at 3s");
        }

        // --- Imprinted Memory: 40% off a strain cost; an ability with none sheds 7 instead.
        {
            var im = E("imprinted_memory");
            var swift = fighter.Actions.First(a => a.Id == "swift_engagement");
            var slash = fighter.BasicAttack;
            var g = Grow(x =>
            {
                foreach (var am in im.ModifiersFor(swift)) x.ActionModifiers.Add(new ActionModifier(swift.Id, am.Stat, am.Op, am.Value));
                foreach (var am in im.ModifiersFor(slash)) x.ActionModifiers.Add(new ActionModifier(slash.Id, am.Stat, am.Op, am.Value));
            });
            var u = Unit.FromDefinition(fighter, "p", Team.Player, Vector3.zero, null, g);
            Check(Math.Abs(u.ActionStat(swift, ActionStat.StrainOnSelf) - swift.StrainOnSelf * 0.6f) < 1e-3f && Math.Abs(u.ActionStat(slash, ActionStat.StrainOnSelf) - (slash.StrainOnSelf - 7f)) < 1e-3f && im.CanEtch(slash),
                "Imprinted Memory: Swift Engagement " + swift.StrainOnSelf + " -> " + u.ActionStat(swift, ActionStat.StrainOnSelf).ToString("0") + " strain; Slash (no cost) sheds 7");
        }

        // --- Witless and Dance Between Their Rage: health or dodge, for Block or Dash.
        {
            var w = Unit.FromDefinition(fighter, "w", Team.Player, Vector3.zero, null, Grow(x => { x.UnitModifiers.AddRange(E("witless").UnitModifiers); x.RemovedBehaviors.AddRange(E("witless").RemovesBehaviors); }));
            var d = Unit.FromDefinition(fighter, "d", Team.Player, Vector3.zero, null, Grow(x => { x.UnitModifiers.AddRange(E("dance_between_their_rage").UnitModifiers); x.RemovedBehaviors.AddRange(E("dance_between_their_rage").RemovesBehaviors); }));
            var plain = U(fighter, "q", Team.Player, 0, 0);
            Check(Math.Abs(w.MaxHealth - plain.MaxHealth * 1.4f) < 0.01f && !w.Actions.Any(a => a.BehaviorId == "block") && w.Actions.Any(a => a.BehaviorId == "dash")
                  && Math.Abs(d.UnstunnedDodge() - plain.UnstunnedDodge() - 0.35f) < 1e-3f && !d.Actions.Any(a => a.BehaviorId == "dash") && d.Actions.Any(a => a.BehaviorId == "block"),
                "Witless: " + w.MaxHealth.ToString("0") + " health, no Block; Dance Between Their Rage: +35% dodge, no Dash");
        }
    }
}
