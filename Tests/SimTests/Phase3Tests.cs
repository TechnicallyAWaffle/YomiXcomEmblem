using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A made-up state, to show a new kind plugs in without touching the simulation: up in the air, can't be teleported.</summary>
    class FloatingState : ControlState
    {
        public bool Died;
        public override AirState Air { get { return AirState.Suspended; } }
        public override bool BlocksTeleport { get { return true; } }
        public override void OnDeath(BattleSimulation sim) { Died = true; Unit.RemoveState(this); }
    }

    /// <summary>Paired states agree with each other and with the unit's phase. Null if fine, else what is wrong.</summary>
    static string StateProblem(BattleSimulation sim)
    {
        foreach (var u in sim.State.Units)
        {
            var g = u.Grapple;
            if (g != null) { var h = sim.GetUnit(g.TargetId); if (h == null || h.HeldById != u.Id) return u.Id + " holds " + g.TargetId + " who isn't held by it"; }
            if (u.HeldById != null) { var h = sim.GetUnit(u.HeldById); if (h == null || h.Grapple == null || h.Grapple.TargetId != u.Id) return u.Id + " is held by " + u.HeldById + " who doesn't hold it"; }
            if ((u.Channel != null) != (u.Phase == UnitPhase.Channeling) && u.IsAlive) return u.Id + " channel state vs phase " + u.Phase;
            if (u.States.Count(s => s is LiftState) > 1) return u.Id + " has two lifts";
            if (u.IsAlive && u.Slam != null && sim.GetUnit(u.Slam.HeldId).SlammedById != u.Id) return u.Id + " slams someone not carried by it";
            if (u.Phase == UnitPhase.Dead && u.States.Any(s => !(s is AerialSlamState || s is SlamCarriedState))) return u.Id + " died still in " + string.Join(",", u.States.Select(s => s.GetType().Name));
        }
        return null;
    }

    static void Phase3Tests()
    {
        Console.WriteLine("\nPhase 3: hit pipeline, control states");

        // --- A hit rule changes every hit at its stage, with no case in the hit code.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 500f) });
            var sim = FirstSeed(seed =>
            {
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                s.AddHitRule(HitStage.Damage, (sm, hit) => { if (hit.Target.HasStatus(StatusIds.Marked)) hit.DamageMultiplier *= 2f; });
                s.ApplyStatus(s.GetUnit("e"), new StatusSpec { Id = StatusIds.Marked, Duration = 30f }.Create(0f, "f"), s.GetUnit("f"));
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e") : UnitCommand.Wait(u.Id, 5f), 6);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => ((DamageInfo)x.Payload).ActionId == "slash"));
            var hit = Ev(sim, EventType.Damage).First(x => ((DamageInfo)x.Payload).ActionId == "slash");
            Check(Math.Abs(((DamageInfo)hit.Payload).Amount - squad.Melee.BasicAttack.Damage * 2f) < 1e-3f, "Hit rules: a rule doubles damage on Marked targets (" + ((DamageInfo)hit.Payload).Amount.ToString("0") + ")");
        }

        // --- A new kind of state: its rules apply everywhere the simulation asks.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(gunner, "p", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 1, enemyAI: new WaitAI());
            var p = sim.GetUnit("p");
            var floating = p.AddState(new FloatingState());
            Vector3 before = p.Position;
            sim.TeleportUnit(p, new Vector3(5f, 0f, 0f), p);
            sim.SubmitCommand(UnitCommand.MoveTo("p", new Vector3(0f, 0f, 5f)));
            sim.RunUntilDecision(1f);
            bool refused = !Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "p");
            bool lifted = p.IsHeldAloft, stayed = (p.Position - before).sqrMagnitude < 1e-4f;
            sim.SubmitCommand(UnitCommand.Wait("p", 1f));   // the sim asks ready units first: give it an order so a tick runs
            p.Health = 0f;
            sim.RunUntilDecision(0.1f);
            Check(lifted && stayed && refused && floating.Died && !p.States.Contains(floating),
                "States: a made-up airborne state blocks teleport and walking, and is told of the death" + " (lifted " + lifted + ", stayed " + stayed + ", refused " + refused + ", died " + floating.Died + ")");
        }

        // --- Unit.Air: one kind at a time, what holds the unit up first; who comes down by itself.
        {
            var u = U(gunner, "a", Team.Player, 0, 0);
            var seen = new List<string>();
            Action<string> note = what => seen.Add(what + ":" + u.Air + (u.IsHeldAloft ? "+held" : "") + (u.WillComeDown ? "+down" : ""));
            note("stands");
            u.JumpEnd = 1f; note("jumps");
            u.FallLandAt = 1f; note("falls");
            u.AddState(new HoverState()); note("hovers");
            u.RemoveState<LiftState>(); u.AddState(new LiftState()); note("lifted");
            u.RemoveState<LiftState>(); u.AddState(new DropState()); note("drops");
            u.RemoveState<LiftState>(); u.AddState(new TranscendedFlightState()); note("leaps");
            u.RemoveState<LiftState>(); u.AddState(new SlamCarriedState()); note("slammed");
            u.RemoveState<SlamCarriedState>(); u.JumpEnd = u.FallLandAt = -1f; u.AddState(new FlightOverrideState { Flies = true }); note("flies");
            u.AddState(new LiftState()); note("flyer lifted");
            string got = string.Join(" ", seen);
            Check(got == "stands:Grounded jumps:Jumping+down falls:Falling+down hovers:Hovering+held+down lifted:Suspended+held+down drops:Dropping+held+down "
                       + "leaps:Leaping+held+down slammed:Slammed+held+down flies:Flying flyer lifted:Suspended+held+down", "Air: each way of being off the ground is told apart (" + got + ")");
        }

        // --- Paired states stay consistent through real battles (grabs, lifts, hovers, slams, channels, deaths).
        {
            string problem = null;
            int checks = 0;
            for (int seed = 0; seed < 40 && problem == null; seed++)
            {
                var st = new BattleState();
                st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
                st.Units.Add(U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f));
                st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
                st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
                st.Units.Add(U(enemies.Brutebeast, "E_b", Team.Enemy, -2, 8));
                st.Units.Add(U(enemies.Assassin, "E_a", Team.Enemy, 2, 8));
                st.Units.Add(U(squad.Tank, "E_t", Team.Enemy, 0, 10));
                var playerAI = new RandomAI(seed * 7 + 3);
                var sim = new BattleSimulation(st, 7000 + seed, null, enemyAI: new RandomAI(seed * 11 + 2));
                for (int i = 0; i < 2000 && problem == null; i++)
                {
                    var seg = sim.RunUntilDecision(30f);
                    problem = StateProblem(sim); checks++;
                    if (seg.End == SegmentEnd.BattleOver || seg.End == SegmentEnd.TimedOut) break;
                    foreach (var d in seg.Decisions)
                    {
                        if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                        var unit = sim.GetUnit(d.UnitId);
                        if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(unit.Id, 0); continue; }
                        sim.SubmitCommand(playerAI.Decide(sim, unit) ?? UnitCommand.Wait(unit.Id, 0.5f));
                    }
                }
            }
            Check(problem == null, "States: grips, lifts, channels and slams stay paired up in 40 random battles (" + checks + " checks)" + (problem != null ? ": " + problem : ""));
        }
    }
}
