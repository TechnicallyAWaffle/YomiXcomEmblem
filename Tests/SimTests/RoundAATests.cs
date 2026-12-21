using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAATests()
    {
        Console.WriteLine("\nRound AA: Desecrate's damage surge, Unstoppable vs displacement, You., Savior");

        // --- Desecrate Your Being: +50% damage for as long as the Unravel stun would have lasted (copies multiply; Untethered shortens it).
        {
            Func<string[], (float mult, float secs)> surge = picks =>
            {
                var u = Etched(squad.Melee, "u", Team.Player, 0, 0, picks);
                var st = new BattleState(); st.Units.AddRange(new[] { u, Dummy("e", Team.Enemy, 0, 20) });
                var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
                u = sim.GetUnit("u");
                sim.UnravelUnit(u, null);
                var s = u.GetStatus(EtchingTraits.DesecratedStatus);
                return (u.DamageDealtMult(), s != null ? s.ExpiresAt - sim.Now : 0f);
            };
            var one = surge(new[] { "desecrate_your_being" });
            var two = surge(new[] { "desecrate_your_being", "desecrate_your_being" });
            var tethered = surge(new[] { "desecrate_your_being", "untethered_to_sanity" });
            Check(Math.Abs(one.mult - 1.5f) < 1e-3f && Math.Abs(one.secs - 4f) < 1e-3f && Math.Abs(two.mult - 2.25f) < 1e-3f && Math.Abs(tethered.secs - 1f) < 1e-3f,
                "Desecrate Your Being: x" + one.mult.ToString("0.##") + " damage for " + one.secs.ToString("0.#") + "s; two copies x" + two.mult.ToString("0.##") + "; with Untethered " + tethered.secs.ToString("0.#") + "s");
        }

        // --- Unstoppable: nothing else moves it (push, knockback, teleport, lift); it still moves itself.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            sim.ApplyStatus(f, new StatusEffect { Id = StatusIds.Unstoppable, SourceId = f.Id, ExpiresAt = 100f, Flags = StatusFlags.Unstoppable }, f);
            sim.PushUnit(f, new Vector3(4, 0, 0), 0.2f, e);
            sim.TeleportUnit(f, new Vector3(-6, 0, 0), e);
            var bash = Fake.Make<ActionDefinition>(); bash.Id = "shove"; bash.Displace = DisplaceMode.AwayFromSource; bash.DisplaceDistance = 4f;
            sim.DisplaceUnit(f, e, bash);
            sim.RunUntilDecision(0.5f);
            bool stayed = Flat(f.Position, Vector3.zero) < 0.01f;
            sim.DashUnitTo(f, new Vector3(-3, 0, 0));
            for (int i = 0; i < 3; i++) { var seg = sim.RunUntilDecision(0.5f); foreach (var d in seg.Decisions) sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.3f)); }
            bool dashed = f.Position.x < -1f;
            // And without it, the same shove does move it.
            sim.RemoveStatus(f, StatusIds.Unstoppable);
            Vector3 before = f.Position;
            sim.PushUnit(f, before + new Vector3(0, 0, -3), 0.2f, e);
            for (int i = 0; i < 3; i++) { var seg = sim.RunUntilDecision(0.5f); foreach (var d in seg.Decisions) sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.3f)); }
            bool movedAfter = Flat(f.Position, before) > 1f;
            Check(stayed && dashed && movedAfter, "Unstoppable: a push, a teleport and a knockback by an enemy don't move it; its own dash does; without it the push lands");
        }

        // --- You.: the chain holds; pulled past 5m it snaps after 0.1s: yanked back, 6 damage, 0.3s stun, chain spent.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3) });
            var sim = new BattleSimulation(st, 3, enemyAI: new IdleAI { Seconds = 0.1f });   // short idles: a stun keeps the longer of itself and the recovery under way
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            var you = A(f, "you");
            int n = 0;
            float chainedAt = -1f;
            Run(sim, u =>
            {
                if (e.Tether != null && chainedAt < 0f) chainedAt = sim.Now;
                if (n == 0) { n++; return UnitCommand.UseAction(u.Id, you, "e"); }
                if (n == 1 && e.Tether != null) { n++; return UnitCommand.MoveTo(u.Id, new Vector3(0, 0, -6)); }   // walk away: the chain goes taut
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 30);
            var hits = Ev(sim, EventType.Damage).Where(x => x.ActorId == "f" && x.TargetId == "e").Select(x => new { t = x.SimTime, a = ((DamageInfo)x.Payload).Amount }).ToList();
            var stun = Ev(sim, EventType.Stun).Where(x => x.TargetId == "e").Select(x => ((StunInfo)x.Payload).Duration).FirstOrDefault();
            var yank = Ev(sim, EventType.Dash).Where(x => x.ActorId == "e").Select(x => (DashInfo)x.Payload).FirstOrDefault();
            float strainPaid = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "f").Select(x => ((StrainInfo)x.Payload).Amount).FirstOrDefault(a => a > 0f);
            bool snapped = hits.Count == 1 && Math.Abs(hits[0].a - 6f) < 0.01f && Math.Abs(stun - 0.3f) < 0.01f && yank.Forced;
            Check(chainedAt >= 0f && snapped && e.Tether == null && !e.HasStatus(StatusIds.Chained) && Math.Abs(strainPaid - 20f) < 0.01f,
                "You.: chained at " + chainedAt.ToString("0.00") + "s (+" + strainPaid.ToString("0") + " strain); walked off, it snapped: " + (hits.Count > 0 ? hits[0].a.ToString("0") : "-") + " damage, " + stun.ToString("0.0") + "s stun, yanked "
                + (yank.Forced ? Flat(yank.From, yank.To).ToString("0.0") + "m" : "-") + "; chain spent");

            // A chain never pulled taut does nothing and drops off after 3s.
            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3) });
            var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
            int m = 0;
            Run(sim2, u => m++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "you"), "e") : UnitCommand.Wait(u.Id, 0.5f), 14);
            var on = Ev(sim2, EventType.AbilityFx).Where(x => ((FxInfo)x.Payload).Kind == "chain_on").Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            var off = Ev(sim2, EventType.AbilityFx).Where(x => ((FxInfo)x.Payload).Kind == "chain_off").Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            bool noHit = !Ev(sim2, EventType.Damage).Any(x => x.TargetId == "e");
            Check(on >= 0f && Math.Abs(off - on - 3f) < 0.05f && noHit, "You.: left slack, the chain does nothing and comes off after " + (off - on).ToString("0.00") + "s");
        }

        // --- Savior: dash to an ally, who is granted 50% Block (no Block of its own); the stomp hits and knocks back every enemy within 7m.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0);
            var ally = U(squad.Sharpshooter, "s", Team.Player, 6, 0);
            var near1 = Dummy("n1", Team.Enemy, 8, 3); var near2 = Dummy("n2", Team.Enemy, 8, -3); var far = Dummy("far", Team.Enemy, 25, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { t, ally, near1, near2, far });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var savior = A(sim.GetUnit("t"), "savior");
            bool blocked = false; float guardBlock = -1f;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx => { if (ctx.Subject.Id == "s" && ctx.Action.BehaviorId == "block") blocked = true; if (ctx.Subject.Id == "t" && guardBlock < 0f) { var g = sim.Guards.Of(sim.GetUnit("s")); if (g != null && g.StatusId == StatusIds.SaviorsGuard && sim.Guards.Covers(sim.GetUnit("s"), near1.Position)) guardBlock = g.Block; } });
            int n = 0;
            Run(sim, u => u.Id == "t" && n++ == 0 ? UnitCommand.UseAction(u.Id, savior, "s") : UnitCommand.Wait(u.Id, 0.5f), 10);
            var tank = sim.GetUnit("t");
            float gap = Flat(tank.Position, sim.GetUnit("s").Position) - tank.BodyRadius - sim.GetUnit("s").BodyRadius;
            bool besideAlly = gap < 1f;   // started 6m off
            var dmg = Ev(sim, EventType.Damage).Where(x => x.ActorId == "t").ToList();
            float d1 = dmg.Where(x => x.TargetId == "n1").Sum(x => ((DamageInfo)x.Payload).Amount), d2 = dmg.Where(x => x.TargetId == "n2").Sum(x => ((DamageInfo)x.Payload).Amount);
            bool pushed = new[] { "n1", "n2" }.All(id => Ev(sim, EventType.Dash).Any(x => x.ActorId == id && ((DashInfo)x.Payload).Forced && Flat(((DashInfo)x.Payload).To, ((DashInfo)x.Payload).From) > 3f));
            bool farUntouched = !dmg.Any(x => x.TargetId == "far");
            Check(!blocked && Math.Abs(guardBlock - 0.5f) < 1e-3f && besideAlly, "Savior: dashed to " + gap.ToString("0.0") + "m from the ally (from 6m), granting it +" + (guardBlock * 100f).ToString("0") + "% Block, no Block of its own");
            Check(Math.Abs(d1 - 12f) < 0.01f && Math.Abs(d2 - 12f) < 0.01f && pushed && farUntouched,
                "Savior: the stomp hits both enemies within 7m for " + d1.ToString("0") + "/" + d2.ToString("0") + " and knocks them back; the far one untouched");
        }
    }
}
