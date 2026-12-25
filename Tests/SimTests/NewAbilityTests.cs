using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A stand-still target that can't dodge (so hit rolls are the only chance involved).</summary>
    static Unit Dummy(string id, Team team, float x, float z, float hp = 300f)
    {
        var u = U(gunner, id, team, x, z); u.BaseDodge = 0f; u.MaxHealth = u.Health = hp; return u;
    }

    /// <summary>Runs seeds until 'ok' holds for one (hit rolls aside), returning that sim (or the last one).</summary>
    static BattleSimulation FirstSeed(Func<int, BattleSimulation> make, Func<BattleSimulation, bool> ok, int tries = 12)
    {
        BattleSimulation sim = null;
        for (int s = 0; s < tries; s++) { sim = make(300 + s); if (ok(sim)) return sim; }
        return sim;
    }

    /// <summary>Total strain a unit gained (StrainChanged increases).</summary>
    static float Gained(BattleSimulation sim, string id) { return Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == id && ((StrainInfo)x.Payload).Amount > 0f).Sum(x => ((StrainInfo)x.Payload).Amount); }

    static void NewAbilityTests()
    {
        Console.WriteLine("\nNew abilities: Brace, Wrath, Fatebreak, Subjugate, Torrent of Strife, Second Mind, Wrinkles, Amblivate");

        // --- Brace: stun immune while braced.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0);
            var zap = Fake.Make<ActionDefinition>();
            zap.Id = "zap"; zap.Range = 50f; zap.Windup = 0.6f; zap.Recovery = 9f; zap.Damage = 5f; zap.BaseAccuracy = 1f; zap.StunDuration = 2f;
            var e = U(gunner, "e", Team.Enemy, 0, 10);
            var st = new BattleState(); st.Units.AddRange(new[] { t, e });
            bool shot = false;
            var sim = new BattleSimulation(st, 41, enemyAI: new FuncAI((s, u) => { if (!shot) { shot = true; return UnitCommand.UseAction(u.Id, zap, "t"); } return UnitCommand.Wait(u.Id, 9f); }));
            sim.GetUnit("t").BaseDodge = 0f;
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "brace"), u.Id) : UnitCommand.Wait(u.Id, 5f), 4);
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "t" && ((DamageInfo)x.Payload).ActionId == "zap");
            Check(hit && !Ev(sim, EventType.Stun).Any(x => x.TargetId == "t"), "Brace: hit while braced, not stunned");
        }

        // --- Wrath: free strain, more damage, no Block or Trance; Trance forbids Wrath.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var e = Dummy("e", Team.Enemy, 0, 1.5f);
            var st = new BattleState(); st.Units.AddRange(new[] { f, e });
            var sim = new BattleSimulation(st, 42, enemyAI: new WaitAI());
            var fu = sim.GetUnit("f");
            string why;
            Check(sim.CanAfford(fu, A(fu, "battle_trance"), out why) && !sim.CanAfford(fu, A(fu, "fatebreak"), out why) && why == "needs trance or wrath", "Fatebreak needs Trance or Wrath (" + why + ")");
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "wrath"), u.Id) : null, 3);
            Check(fu.HasStatus(StatusIds.Wrath), "Wrath: the status is on");
            Check(sim.StrainCostOf(fu, A(fu, "rapid_slices")) == 0f && sim.StrainCostOf(fu, A(fu, "dash"), null, true) == 0f, "Wrath: abilities (and Transcends) cost no strain");
            Check(!sim.CanAfford(fu, A(fu, "block"), out why) && why == "not during wrath", "Wrath: can't Block (" + why + ")");
            Check(!sim.CanAfford(fu, A(fu, "battle_trance"), out why) && why == "not during wrath", "Wrath: can't enter Trance (" + why + ")");
            Check(sim.CanAfford(fu, A(fu, "fatebreak"), out why), "Wrath: Fatebreak is open");
            int slashes = 0;   // until one lands (90% to hit)
            Run(sim, u => u.Id == "f" && slashes++ < 6 && !Ev(sim, EventType.Damage).Any(x => x.ActorId == "f") ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e") : UnitCommand.Wait(u.Id, 5f), 8);
            var slash = Ev(sim, EventType.Damage).FirstOrDefault(x => x.ActorId == "f" && ((DamageInfo)x.Payload).ActionId == "slash");
            Check(slash.Type == EventType.Damage && Math.Abs(((DamageInfo)slash.Payload).Amount - 8f * 1.4f) < 0.01f, "Wrath: Slash hits for 8 x 1.4 (" + (slash.Type == EventType.Damage ? ((DamageInfo)slash.Payload).Amount.ToString("0.0") : "missed") + ")");

            var f2 = U(squad.Melee, "f", Team.Player, 0, 0);
            var st2 = new BattleState(); st2.Units.AddRange(new[] { f2, Dummy("e", Team.Enemy, 0, 6) });
            var sim2 = new BattleSimulation(st2, 43, enemyAI: new WaitAI());
            int m = 0;
            Run(sim2, u => m++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "battle_trance"), u.Id) : null, 3);
            var t2 = sim2.GetUnit("f");
            Check(t2.HasStatus(StatusIds.Trance) && !sim2.CanAfford(t2, A(t2, "wrath"), out why) && why == "not during trance", "Trance: can't enter Wrath (" + why + ")");
        }

        // --- Fatebreak in Wrath: the target is slowed only while it winds up; a huge hit (with Wrath's bonus) and knockback; Wrath ends.
        {
            var sim = FirstSeed(seed =>
            {
                var f = U(squad.Melee, "f", Team.Player, 0, 0);
                var e = Dummy("e", Team.Enemy, 0, 1.5f, 500f);
                var st = new BattleState(); st.Units.AddRange(new[] { f, e });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "wrath"), u.Id) : n == 2 ? UnitCommand.UseAction(u.Id, A(u, "fatebreak"), "e") : UnitCommand.Wait(u.Id, 5f), 6);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => ((DamageInfo)x.Payload).ActionId == "fatebreak"));
            var fated = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Fated);
            var unfated = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "e" && (string)x.Payload == StatusIds.Fated);
            var started = Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "fatebreak");
            var hit = Ev(sim, EventType.Damage).First(x => ((DamageInfo)x.Payload).ActionId == "fatebreak");
            var speed = Ev(sim, EventType.SpeedChanged).FirstOrDefault(x => x.ActorId == "e" && x.SimTime >= started.SimTime - 1e-4f);
            Check(fated.Type == EventType.StatusApplied && Math.Abs(fated.SimTime - started.SimTime) < 1e-3f && unfated.Type == EventType.StatusExpired && Math.Abs(unfated.SimTime - hit.SimTime) < 1e-3f,
                "Fatebreak: the target is fated from windup start to the blow");
            Check(speed.Type == EventType.SpeedChanged && Math.Abs(((SpeedInfo)speed.Payload).ActionSpeed - 0.35f) < 0.01f, "Fatebreak: fated = action speed x0.35");
            Check(Math.Abs(((DamageInfo)hit.Payload).Amount - 50f * 1.4f) < 0.01f, "Fatebreak: 50 x 1.4 in Wrath (" + ((DamageInfo)hit.Payload).Amount.ToString("0") + ")");
            var push = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "e" && x.SimTime >= hit.SimTime - 1e-4f);
            Check(push.Type == EventType.Dash && Vector3.Distance(((DashInfo)push.Payload).From, ((DashInfo)push.Payload).To) > 5.5f, "Fatebreak: knocks the target ~6m back");
            Check(!sim.GetUnit("f").HasStatus(StatusIds.Wrath), "Fatebreak: ends Wrath");
        }

        // --- Subjugate: grab, carry, a headbutt every 0.5s with a decision after each, then the throw.
        {
            int decisions = 0;
            var sim = FirstSeed(seed =>
            {
                decisions = 0;
                var t = U(squad.Tank, "t", Team.Player, 0, 0);
                var e = Dummy("e", Team.Enemy, 0, 1.6f, 500f);
                var st = new BattleState(); st.Units.AddRange(new[] { t, e });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u =>
                {
                    if (n++ == 0) return UnitCommand.UseAction(u.Id, A(u, "subjugate"), "e");
                    if (u.Grapple != null) { decisions++; return decisions == 1 ? UnitCommand.MoveTo(u.Id, new Vector3(4f, 0f, 0f)) : UnitCommand.HoldGrapple(u.Id); }
                    return UnitCommand.Wait(u.Id, 5f);
                }, 30);
                return s;
            }, s => Ev(s, EventType.Carry).Any());
            var carry = Ev(sim, EventType.Carry).First();
            var butts = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "subjugate_headbutt").ToList();
            var thrown = Ev(sim, EventType.Damage).FirstOrDefault(x => ((DamageInfo)x.Payload).ActionId == "subjugate" && ((DamageInfo)x.Payload).Amount > 0f);
            Check(((CarryInfo)carry.Payload).Carrying && carry.ActorId == "t" && carry.TargetId == "e", "Subjugate: grabs and carries the target");
            Check(butts.Count == 4 && butts.Zip(butts.Skip(1), (a, b) => b.SimTime - a.SimTime).All(dt => Math.Abs(dt - 0.5f) < 0.03f), "Subjugate: 4 headbutts, 0.5s apart, over the 2.5s stun (" + butts.Count + ")");
            Check(butts.All(b => Math.Abs(((DamageInfo)b.Payload).Amount - 10f) < 0.01f), "Subjugate: headbutts deal 10");
            Check(decisions >= 3, "Subjugate: asked for orders after headbutts (" + decisions + ")");
            Check(thrown.Type == EventType.Damage && Math.Abs(((DamageInfo)thrown.Payload).Amount - 15f) < 0.01f && thrown.SimTime - carry.SimTime > 2.5f && thrown.SimTime - carry.SimTime < 3f,
                "Subjugate: the throw lands for 15 just after the stun (" + (thrown.Type == EventType.Damage ? (thrown.SimTime - carry.SimTime).ToString("0.00") + "s" : "none") + ")");
            var walk = Ev(sim, EventType.MoveEnded).Where(x => x.ActorId == "t").Select(x => ((MoveEndedInfo)x.Payload).Position).FirstOrDefault();
            var flung = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "e" && x.SimTime >= thrown.SimTime - 1e-4f);
            Check(walk.x > 3f, "Subjugate: the grappler can walk while holding (to x=" + walk.x.ToString("0.0") + ")");
            Check(flung.Type == EventType.Dash && Vector3.Distance(((DashInfo)flung.Payload).From, walk) < 1.6f && Vector3.Distance(((DashInfo)flung.Payload).From, ((DashInfo)flung.Payload).To) > 3.5f,
                "Subjugate: the target was carried along and is thrown ~4m");
            var tank = sim.GetUnit("t");
            Check(tank.Grapple == null && !tank.HasStatus(StatusIds.Grappling) && !sim.GetUnit("e").HasStatus(StatusIds.Grappled) && sim.GetUnit("e").HeldById == null, "Subjugate: everything is let go after the throw");
        }

        // --- Subjugate: letting go early throws right away; the grappler is stun immune while it holds.
        {
            var zap = Fake.Make<ActionDefinition>();
            zap.Id = "zap"; zap.Range = 50f; zap.Windup = 0.3f; zap.Recovery = 0.2f; zap.Damage = 1f; zap.BaseAccuracy = 1f; zap.StunDuration = 1f;
            var sim = FirstSeed(seed =>
            {
                var t = U(squad.Tank, "t", Team.Player, 0, 0); t.BaseDodge = 0f;
                var e = Dummy("e", Team.Enemy, 0, 1.6f, 500f);
                var z = U(gunner, "z", Team.Enemy, 8, 0);
                var st = new BattleState(); st.Units.AddRange(new[] { t, e, z });
                var s = new BattleSimulation(st, seed, enemyAI: new FuncAI((ss, u) => u.Id == "z" ? UnitCommand.UseAction(u.Id, zap, "t") : UnitCommand.Wait(u.Id, 5f)));
                s.Rules.AlertAiTargets = false;
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "subjugate"), "e") : u.Grapple != null ? UnitCommand.ReleaseGrapple(u.Id) : UnitCommand.Wait(u.Id, 5f), 12);
                return s;
            }, s => Ev(s, EventType.Carry).Any());
            var carry = Ev(sim, EventType.Carry).First();
            var thrown = Ev(sim, EventType.Damage).FirstOrDefault(x => ((DamageInfo)x.Payload).ActionId == "subjugate" && ((DamageInfo)x.Payload).Amount > 0f);
            Check(thrown.Type == EventType.Damage && thrown.SimTime - carry.SimTime < 1.0f, "Subjugate: let go after the first headbutt, thrown early (" + (thrown.SimTime - carry.SimTime).ToString("0.00") + "s)");
            var zapsOnTank = Ev(sim, EventType.Damage).Where(x => x.TargetId == "t" && ((DamageInfo)x.Payload).ActionId == "zap" && x.SimTime > carry.SimTime && x.SimTime < thrown.SimTime).Count();
            var stunsOnTank = Ev(sim, EventType.Stun).Count(x => x.TargetId == "t" && x.SimTime < thrown.SimTime);
            Check(stunsOnTank == 0, "Subjugate: not stunned while grabbing and holding (" + zapsOnTank + " zaps during the hold)");
        }

        // --- Torrent of Strife: +40 strain to everyone in the wave, no damage.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0);
            var a = Dummy("a", Team.Enemy, -0.8f, 2f); var b = Dummy("b", Team.Enemy, 0.8f, 3f); var c = Dummy("c", Team.Enemy, 0f, 7f);
            var st = new BattleState(); st.Units.AddRange(new[] { t, a, b, c });
            var sim = FirstSeed(seed =>
            {
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                foreach (var u in s.State.Units) { u.StrainRecoveryPerSecond = 0f; }
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "torrent_of_strife"), new Vector3(0, 0, 4)) : UnitCommand.Wait(u.Id, 5f), 3);
                return s;
            }, s => Gained(s, "a") > 1f && Gained(s, "b") > 1f);
            Check(Math.Abs(Gained(sim, "a") - 40f) < 0.01f && Math.Abs(Gained(sim, "b") - 40f) < 0.01f && Gained(sim, "c") < 0.01f,
                "Torrent: +40 strain in the wave, none beyond its 4m (" + Gained(sim, "a") + ", " + Gained(sim, "b") + ", " + Gained(sim, "c") + ")");
            Check(sim.GetUnit("a").Health == sim.GetUnit("a").MaxHealth, "Torrent: no damage");
        }

        // --- Second Mind: an ally is quickened, an enemy slowed; not on yourself.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
            var ally = U(squad.Tank, "al", Team.Player, 3, 0);
            var e = Dummy("e", Team.Enemy, 0, 12);
            var st = new BattleState(); st.Units.AddRange(new[] { p, ally, e });
            var sim = new BattleSimulation(st, 44, enemyAI: new WaitAI());
            string why;
            Check(!sim.CanUse(sim.GetUnit("p"), A(p, "second_mind"), sim.GetUnit("p"), out why) && why == "can't target yourself", "Second Mind: not on yourself (" + why + ")");
            int n = 0;
            Run(sim, u => u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "second_mind"), "al") : UnitCommand.Wait(u.Id, 0.5f), 4);
            var al = sim.GetUnit("al");
            Check(al.HasStatus(StatusIds.Quickened) && Math.Abs(al.EffectiveActionSpeed() - 1.5f) < 0.01f, "Second Mind on an ally: actions x1.5 (" + al.EffectiveActionSpeed() + ")");
            var sim2 = new BattleSimulation(st, 45, enemyAI: new WaitAI());
            int m = 0;
            Run(sim2, u => u.Id == "p" && m++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "second_mind"), "e") : UnitCommand.Wait(u.Id, 0.5f), 4);
            var en = sim2.GetUnit("e");
            Check(en.HasStatus(StatusIds.Fated) && Math.Abs(en.EffectiveActionSpeed() - 1f / 1.5f) < 0.01f && !en.HasStatus(StatusIds.Quickened), "Second Mind on an enemy: actions / 1.5 (" + en.EffectiveActionSpeed().ToString("0.00") + ")");
        }

        // --- Wrinkles of Reality: teleport an enemy (through a wall), yourself; a point too far from the target is refused.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
            var e = Dummy("e", Team.Enemy, 0, 10);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 46, null, new CrossWall(5f), new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionOn(u.Id, A(u, "wrinkles_of_reality"), "e", new Vector3(3, 0, 2)) : null, 3);
            var tp = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "e" && ((DashInfo)x.Payload).Teleport);
            Check(tp.Type == EventType.Dash && Vector3.Distance(sim.GetUnit("e").Position, new Vector3(3, 0, 2)) < 0.05f, "Wrinkles: the enemy is teleported to the point, across the wall (" + sim.GetUnit("e").Position + ")");
            var self = sim.GetUnit("p");
            sim.GetUnit("p").CooldownReadyAt.Clear();
            sim.SubmitCommand(UnitCommand.UseActionOn("p", A(self, "wrinkles_of_reality"), "p", new Vector3(-6, 0, 0)));
            Run(sim, u => null, 3);
            Check(Vector3.Distance(self.Position, new Vector3(-6, 0, 0)) < 0.05f, "Wrinkles: on yourself (" + self.Position + ")");
            self.CooldownReadyAt.Clear();
            Vector3 stood = sim.GetUnit("e").Position;
            sim.SubmitCommand(UnitCommand.UseActionOn("p", A(self, "wrinkles_of_reality"), "e", stood + new Vector3(0, 0, 14f)));
            Run(sim, u => null, 3);
            float sent = (sim.GetUnit("e").Position - stood).magnitude;
            Check(sent > 9.5f && sent <= 10.01f, "Wrinkles: aimed 14m from the target, it is sent the 10m it can be (" + sent.ToString("0.00") + ")");
        }

        // --- Amblivate: lifted 7m and held for the stun, then dropped for fall damage.
        {
            var sim = FirstSeed(seed =>
            {
                var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
                var e = Dummy("e", Team.Enemy, 0, 8);
                var st = new BattleState(); st.Units.AddRange(new[] { p, e });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "amblivate"), "e") : UnitCommand.Wait(u.Id, 5f), 4);
                return s;
            }, s => Ev(s, EventType.Lift).Any());
            var lift = Ev(sim, EventType.Lift).First();
            var info = (LiftInfo)lift.Payload;
            var fall = Ev(sim, EventType.Fall).FirstOrDefault(x => x.TargetId == "e");
            var landed = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall");
            Check(Math.Abs(info.To.y - info.From.y - 7f) < 0.01f, "Amblivate: lifted 7m");
            Check(fall.Type == EventType.Fall && Math.Abs(fall.SimTime - lift.SimTime - 1.5f) < 0.05f && Math.Abs(((FallInfo)fall.Payload).Height - 7f) < 0.05f, "Amblivate: dropped from 7m when the 1.5s stun ends");
            float want = sim.Rules.FallDamageBase + sim.Rules.FallDamagePerMeter * 7f;
            Check(landed.Type == EventType.Damage && Math.Abs(((DamageInfo)landed.Payload).Amount - want) < 0.2f && landed.ActorId == "p", "Amblivate: fall damage " + want + " credited to the caster");
            Check(Math.Abs(sim.GetUnit("e").Position.y) < 0.01f, "Amblivate: back on the ground");
        }
    }
}
