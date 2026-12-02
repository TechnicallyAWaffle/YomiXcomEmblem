using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static BattleSimulation Versus(Unit enemy, params Unit[] players)
    {
        var st = new BattleState(); st.Units.Add(enemy); st.Units.AddRange(players);
        return new BattleSimulation(st, 5, enemyAI: new FuncAI((s, u) => UnitCommand.Idle(u.Id, 0.5f)));
    }

    static float DamageTo(BattleSimulation sim, string id, string actionId = null)
    {
        return Ev(sim, EventType.Damage).Where(x => x.TargetId == id && (actionId == null || ((DamageInfo)x.Payload).ActionId == actionId)).Sum(x => ((DamageInfo)x.Payload).Amount);
    }

    /// <summary>Order 'unit' to use 'cmd' once (the first time it is asked), then idle; everyone else idles.</summary>
    static void Once(BattleSimulation sim, string unitId, Func<Unit, UnitCommand> cmd, int segments = 30, float until = 30f)
    {
        bool done = false;
        sim.EnemyAI = new FuncAI((s, u) => { if (u.Id == unitId && !done) { done = true; return cmd(u); } return UnitCommand.Idle(u.Id, 0.5f); });
        Run(sim, u => { if (u.Id == unitId && !done) { done = true; return cmd(u); } return UnitCommand.Idle(u.Id, 0.5f); }, segments);
    }

    static void RoundQTests()
    {
        Console.WriteLine("\nRound Q: Mantra x0.5, the unmaking shot's look, Wraith, Monarch, Zola, Primavaeran");

        // --- Mantra of Focus is now x0.5 a copy: 0.75s with one, 0.375s with two.
        foreach (int copies in new[] { 1, 2 })
        {
            var g = new UnitGrowth();
            for (int i = 0; i < copies; i++) g.UnitModifiers.Add(Modifier.Mult(StatId.FocusDelay, 0.5f));
            var m = Unit.FromDefinition(gunner, "m", Team.Player, Vector3.zero, null, g);
            var st = new BattleState(); st.Units.AddRange(new[] { m, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            Run(sim, u => UnitCommand.Wait(u.Id, 0.1f), 12);
            var cm = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "m" && (string)x.Payload == StatusIds.ClearMind);
            float want = 1.5f * Mathf.Pow(0.5f, copies);
            Check(Math.Abs(cm.SimTime - want) < 0.03f, "Mantra of Focus x" + copies + ": Clear Mind at " + cm.SimTime.ToString("0.000") + "s (" + want + ")");
        }

        // --- Mark of the Unmaker: the shot at a 3-stack target asks for its own look.
        {
            var ss = squad.Sharpshooter;
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(ss, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8, 1000f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                Run(s, u => UnitCommand.UseAction(u.Id, A(u, "mark_of_the_unmaker"), "e"), 12);
                return s;
            }, s => Ev(s, EventType.Unravel).Any(x => x.TargetId == "e"), 30);
            var fx = Ev(sim, EventType.AbilityFx).Where(x => ((FxInfo)x.Payload).Kind == "unmade").ToList();
            var fated = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Fated);
            Check(fx.Count >= 1 && Math.Abs(fx[0].SimTime - fated.SimTime) < 1e-3f, "Mark of the Unmaker: the unmaking shot has its own effect (" + fx.Count + "), as it Fates the target");
        }

        // --- Wraith: runs at the nearest enemy and rends it.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Wraith, "w", Team.Enemy, 0, 12), Dummy("p", Team.Player, 0, 0), Dummy("far", Team.Player, 20, 20) });
            var sim = new BattleSimulation(st, 3);
            Run(sim, u => UnitCommand.Idle(u.Id, 0.5f), 40);
            var rends = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "w" && ((ActionStartedInfo)x.Payload).ActionId == "rend").ToList();
            Check(rends.Count >= 2 && rends.All(x => x.TargetId == "p"), "Wraith: ran in and rended the nearest enemy " + rends.Count + " times");
        }

        // --- Monarch: Horde of Memories flies up 5m, brings 4 Wraiths, comes back down.
        {
            var sim = Versus(U(enemies.Monarch, "m", Team.Enemy, 0, 10), Dummy("p", Team.Player, 0, 0));
            Once(sim, "m", u => UnitCommand.UseAction(u.Id, A(u, "horde_of_memories"), u.Id), 12);
            int spawned = Ev(sim, EventType.UnitSpawned).Count(x => x.ActorId == "m");
            int wraiths = sim.State.Units.Count(u => u.Team == Team.Enemy && u.Id.StartsWith("Wraith") && u.IsAlive);
            var lift = Ev(sim, EventType.Lift).FirstOrDefault(x => x.ActorId == "m");
            var m = sim.GetUnit("m");
            Check(spawned == 4 && wraiths == 4 && lift.Payload != null && Math.Abs(((LiftInfo)lift.Payload).To.y - 5f) < 0.1f && m.Position.y < 0.1f && !m.Hovering,
                "Horde of Memories: flew to " + (lift.Payload != null ? ((LiftInfo)lift.Payload).To.y.ToString("0") : "-") + "m, " + spawned + " Wraiths summoned (" + wraiths + " in the battle), landed again");
        }

        // --- Monarch: Incineration flies up and in to beam range, beams 3s for about 45, comes back down.
        {
            var sim = Versus(U(enemies.Monarch, "m", Team.Enemy, 0, 22), Dummy("p", Team.Player, 0, 0, 1000f));
            Once(sim, "m", u => UnitCommand.UseAction(u.Id, A(u, "incineration"), "p"), 20);
            float dealt = DamageTo(sim, "p", "incineration");
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "p" && ((DamageInfo)x.Payload).ActionId == "incineration");
            var lift = Ev(sim, EventType.Lift).Where(x => x.ActorId == "m").Select(x => (LiftInfo)x.Payload).FirstOrDefault();
            float reach = Vector3.Distance(lift.To, Vector3.zero);
            var m = sim.GetUnit("m");
            Check(hits >= 10 && dealt > 30f && reach <= 12.5f && Math.Abs(lift.To.y - 7f) < 0.1f && m.Position.y < 0.1f,
                "Incineration: flew in to " + reach.ToString("0.0") + "m (7m up), beamed " + hits + " hits for " + dealt.ToString("0") + ", landed");
        }

        // --- Monarch's Ascension: below 30% it is Unstoppable, 8m up for good, and hits don't knock it down.
        {
            var gun = U(gunner, "p", Team.Player, 0, 0);
            var sim = Versus(U(enemies.Monarch, "m", Team.Enemy, 0, 8), gun);
            var m = sim.GetUnit("m");
            sim.StunUnit(m, 3f, sim.GetUnit("p"));
            sim.DealTickDamage(sim.GetUnit("p"), m, m.MaxHealth * 0.75f, null);
            Run(sim, u => u.Id == "p" ? UnitCommand.UseAction(u.Id, u.Actions[0], "m") : UnitCommand.Idle(u.Id, 0.5f), 3);
            bool hit = Ev(sim, EventType.Damage).Count(x => x.TargetId == "m") >= 2;
            Check(m.HasStatus(StatusIds.Ascended) && m.IsUnstoppable && m.Hovering && Math.Abs(m.Position.y - 8f) < 0.1f && m.Phase != UnitPhase.Stunned && hit,
                "Monarch's Ascension: stun shaken off, Unstoppable, still " + m.Position.y.ToString("0.0") + "m up after being shot");
        }

        // --- Zola: Wasteful Thought strains enemies within 7m (5/s); Stomp hits, stuns and flings; Mental Overload reaches 15m.
        {
            var near = Dummy("near", Team.Player, 0, 5); near.StrainRecoveryPerSecond = 0f;
            var far = Dummy("far", Team.Player, 0, 12); far.StrainRecoveryPerSecond = 0f;
            var sim = Versus(U(enemies.Zola, "z", Team.Enemy, 0, 0), near, far);
            Run(sim, u => UnitCommand.Idle(u.Id, 0.5f), 4);
            sim.EnemyAI = new FuncAI((s, u) => UnitCommand.Idle(u.Id, 0.5f));
            float t = sim.Now;
            Check(Math.Abs(sim.GetUnit("near").Strain - 5f * t) < 1.5f && sim.GetUnit("far").Strain < 0.01f, "Wasteful Thought: " + sim.GetUnit("near").Strain.ToString("0.0") + " strain in " + t.ToString("0.0") + "s at 5m, none at 12m");

            var sim2 = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Zola, "z", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 5) });
                var s = new BattleSimulation(st, seed);
                Once(s, "z", u => UnitCommand.UseAction(u.Id, A(u, "stomp"), u.Id), 6);
                return s;
            }, s => Ev(s, EventType.Lift).Any(x => x.TargetId == "p"));
            var lift = Ev(sim2, EventType.Lift).Where(x => x.TargetId == "p").Select(x => (LiftInfo)x.Payload).FirstOrDefault();
            Check(Math.Abs(DamageTo(sim2, "p", "stomp") - 21f) < 0.01f && Math.Abs(lift.To.y - lift.From.y - 2f) < 0.05f, "Stomp: 21 damage, flung 2m up");

            var sim3 = FirstSeed(seed =>
            {
                var p = Dummy("p", Team.Player, 0, 12); p.StrainRecoveryPerSecond = 0f;
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Zola, "z", Team.Enemy, 0, 0), p });
                var s = new BattleSimulation(st, seed);
                Once(s, "z", u => UnitCommand.UseAction(u.Id, A(u, "mental_overload"), u.Id), 8);
                return s;
            }, s => DamageTo(s, "p", "mental_overload") > 0f);
            bool unstoppable = Ev(sim3, EventType.StatusApplied).Any(x => x.TargetId == "z" && (string)x.Payload == StatusIds.Unstoppable);
            Check(unstoppable && Math.Abs(DamageTo(sim3, "p", "mental_overload") - 30f) < 0.01f && sim3.GetUnit("p").Strain >= 30f - 0.01f,
                "Mental Overload: Unstoppable in the windup; 30 damage and 30 strain at 12m");
        }

        // --- Primavaeran: Abstract Decay zone, Recurrent Repel, Distortion's rift, Tear Apart Reality.
        {
            var sim = Versus(U(enemies.Primavaeran, "v", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 10));
            Once(sim, "v", u => UnitCommand.UseActionAt(u.Id, A(u, "abstract_decay"), new Vector3(0, 0, 10)), 16);
            float decay = DamageTo(sim, "p", "abstract_decay");
            bool slowed = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "p" && (string)x.Payload == StatusIds.Decayed);
            Check(Math.Abs(decay - 36f) < 2.5f && slowed && !sim.GetUnit("p").HasStatus(StatusIds.Decayed), "Abstract Decay: " + decay.ToString("0") + " damage over 4s (9/s), slowed while inside, the slow gone with the zone");

            var sim2 = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Primavaeran, "v", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 3) });
                var s = new BattleSimulation(st, seed);
                Once(s, "v", u => UnitCommand.UseAction(u.Id, A(u, "recurrent_repel"), u.Id), 6);
                return s;
            }, s => DamageTo(s, "p", "recurrent_repel") > 0f);
            Check(sim2.GetUnit("p").Position.z > 10f, "Recurrent Repel: hit and pushed from 3m out to " + sim2.GetUnit("p").Position.z.ToString("0.0") + "m");

            var sim3 = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(enemies.Primavaeran, "v", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 3) });
                var s = new BattleSimulation(st, seed);
                Once(s, "v", u => UnitCommand.UseActionAt(u.Id, A(u, "distortion"), new Vector3(15, 0, 0)), 6);
                return s;
            }, s => DamageTo(s, "p", "distortion") > 0f);
            var v = sim3.GetUnit("v"); var pv = sim3.GetUnit("p");
            bool rift = Ev(sim3, EventType.AbilityFx).Any(x => ((FxInfo)x.Payload).Kind == "rift");
            Check(Math.Abs(v.Position.x - 15f) < 1f && pv.Position.z < 1.5f && rift, "Distortion: teleported to x = " + v.Position.x.ToString("0") + "; the rift hit and pulled the enemy from 3m to " + pv.Position.z.ToString("0.0") + "m");

            var st4 = new BattleState();
            st4.Units.Add(U(enemies.Primavaeran, "v", Team.Enemy, 0, -25));
            for (int i = 0; i < 4; i++) st4.Units.Add(Dummy("p" + i, Team.Player, -6 + 4 * i, 0, 2000f));
            var sim4 = new BattleSimulation(st4, 7);
            var tear = A(sim4.GetUnit("v"), "tear_apart_reality");
            string why; bool readyAtStart = sim4.CanAfford(sim4.GetUnit("v"), tear, out why);
            sim4.GetUnit("v").CooldownReadyAt.Clear();
            Once(sim4, "v", u => UnitCommand.UseActionAt(u.Id, tear, Vector3.zero), 30);
            var pending = Ev(sim4, EventType.BlastPending).Select(x => (BlastInfo)x.Payload).ToList();
            int booms = Ev(sim4, EventType.BlastDetonated).Count();
            float minGap = float.MaxValue;
            for (int i = 0; i < pending.Count; i++) for (int j = i + 1; j < pending.Count; j++) minGap = Mathf.Min(minGap, Vector3.Distance(pending[i].Center, pending[j].Center));
            bool inside = pending.All(b => new Vector2(b.Center.x, b.Center.z).magnitude <= 20.01f);
            float hurt = Enumerable.Range(0, 4).Sum(i => DamageTo(sim4, "p" + i, "tear_apart_reality"));
            Check(!readyAtStart && pending.Count == 10 && booms == 10 && inside && minGap > 3f,
                "Tear Apart Reality: starts on cooldown (" + why + "); 10 explosions within 20m, at least " + minGap.ToString("0.0") + "m apart, " + hurt.ToString("0") + " damage dealt");
        }

        // --- The four styles hold up in whole battles (no exceptions, every battle ends).
        {
            int done = 0, errors = 0, summons = 0, stuck = 0, kiting = 0;
            for (int seed = 0; seed < 16; seed++)
            {
                try
                {
                    var st = new BattleState();
                    st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
                    st.Units.Add(U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f));
                    st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
                    st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
                    st.Units.Add(U(enemies.Monarch, "E_mo", Team.Enemy, -5, 12));
                    st.Units.Add(U(enemies.Zola, "E_zo", Team.Enemy, 3, 9));
                    st.Units.Add(U(enemies.Primavaeran, "E_pr", Team.Enemy, 6, 14));
                    st.Units.Add(U(enemies.Wraith, "E_wr", Team.Enemy, -1, 9));
                    var sim = new BattleSimulation(st, seed);
                    var playerAI = new AIRouter();
                    Run(sim, u => playerAI.Decide(sim, u), 3000);
                    if (sim.Outcome != BattleOutcome.InProgress) done++;
                    else if (sim.State.Units.Any(x => x.IsAlive && x.Team == Team.Player && (x.RedirectPending || (x.Hovering && !x.Hover.OutlastsActions) || x.Phase == UnitPhase.Channeling)   /* the Monarch's Ascension hovers for good */)) stuck++;   // a mechanic that never let go
                    else kiting++;   // an AI chase that never closes (a lone ranged unit dashing away for ever)
                    summons += Ev(sim, EventType.UnitSpawned).Count();
                }
                catch (Exception ex) { errors++; if (errors == 1) Console.WriteLine("    " + ex); }
            }
            Check(errors == 0 && stuck == 0 && done >= 13, "Squad vs Monarch, Zola, Primavaeran and a Wraith: 16 battles, " + done + " finished, " + kiting + " endless AI chases, " + stuck + " stuck, " + errors + " errors, " + summons + " units summoned");
        }
    }
}
