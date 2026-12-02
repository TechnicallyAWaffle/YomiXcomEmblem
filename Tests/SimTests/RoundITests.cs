using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundITests()
    {
        Console.WriteLine("\nRound I: aimed Subjugate throws, Block cooldown status, fall damage");

        // --- Subjugate: let go early with an aimed throw: the target flies that way.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u =>
                {
                    if (n++ == 0) return UnitCommand.UseAction(u.Id, A(u, "subjugate"), "e");
                    if (u.Grapple != null) return UnitCommand.ReleaseGrapple(u.Id, new Vector3(-10f, 0f, 0f));   // throw to the west
                    return UnitCommand.Wait(u.Id, 5f);
                }, 20);
                return s;
            }, s => Ev(s, EventType.Carry).Any());
            var thrown = Ev(sim, EventType.Damage).FirstOrDefault(x => ((DamageInfo)x.Payload).ActionId == "subjugate" && ((DamageInfo)x.Payload).Amount > 0f);
            var flung = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "e" && x.SimTime >= thrown.SimTime - 1e-4f && ((DashInfo)x.Payload).Forced);
            var to = flung.Type == EventType.Dash ? ((DashInfo)flung.Payload).To : Vector3.zero;
            Check(thrown.Type == EventType.Damage && to.x < -3.5f && Mathf.Abs(to.z) < 1f, "Subjugate: an aimed throw goes that way (landed at " + to + ")");
        }

        // --- Subjugate: when a player's grab runs out it is asked which way, then throws there.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u =>
                {
                    if (n++ == 0) return UnitCommand.UseAction(u.Id, A(u, "subjugate"), "e");
                    if (s.Grapples.AwaitingThrow(u)) return UnitCommand.ReleaseGrapple(u.Id, new Vector3(10f, 0f, 0f));   // asked: throw east
                    if (u.Grapple != null) return UnitCommand.HoldGrapple(u.Id);
                    return UnitCommand.Wait(u.Id, 5f);
                }, 30);
                return s;
            }, s => Ev(s, EventType.Carry).Any());
            var carry = Ev(sim, EventType.Carry).First();
            var thrown = Ev(sim, EventType.Damage).FirstOrDefault(x => ((DamageInfo)x.Payload).ActionId == "subjugate" && ((DamageInfo)x.Payload).Amount > 0f);
            var flung = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "e" && x.SimTime >= thrown.SimTime - 1e-4f && ((DashInfo)x.Payload).Forced);
            var to = flung.Type == EventType.Dash ? ((DashInfo)flung.Payload).To : Vector3.zero;
            Check(thrown.Type == EventType.Damage && to.x > 3.5f && thrown.SimTime - carry.SimTime > 2.5f && thrown.SimTime - carry.SimTime < 3.1f,
                "Subjugate: at the end of the grab it asks for the direction and throws there (landed at " + to + ", " + (thrown.SimTime - carry.SimTime).ToString("0.00") + "s)");
        }

        // --- Block: a heavy hit on the guard puts it on cooldown, shown by the guard_broken status until it is back.
        {
            var heavyHit = Fake.Make<ActionDefinition>();
            heavyHit.Id = "big_blow"; heavyHit.Range = 30f; heavyHit.Windup = 0.6f; heavyHit.Recovery = 5f; heavyHit.Damage = 10f; heavyHit.BaseAccuracy = 5f; heavyHit.Impact = ImpactType.Heavy;
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 0, 5) });
            bool shot = false;
            var sim = new BattleSimulation(st, 97, enemyAI: new FuncAI((s, u) => { if (!shot) { shot = true; return UnitCommand.UseAction(u.Id, heavyHit, "t"); } return UnitCommand.Wait(u.Id, 5f); }));
            sim.GetUnit("t").BaseDodge = 0f;
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.Wait(u.Id, 0.3f) : n == 2 ? UnitCommand.UseAction(u.Id, A(u, "block"), u.Id) : UnitCommand.Wait(u.Id, 0.5f), 8);
            var on = Ev(sim, EventType.StatusApplied).FirstOrDefault(x => x.TargetId == "t" && (string)x.Payload == StatusIds.GuardBroken);
            var off = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "t" && (string)x.Payload == StatusIds.GuardBroken);
            Check(on.Type == EventType.StatusApplied && off.Type == EventType.StatusExpired && Math.Abs(off.SimTime - on.SimTime - sim.Rules.HeavyBlockCooldown) < 0.06f,
                "Block: a heavy hit on the guard shows guard_broken for the " + sim.Rules.HeavyBlockCooldown.ToString("0.0") + "s cooldown");
        }

        // --- Fall damage: base + per metre (now 3 per metre).
        {
            var sim = new BattleSimulation(new BattleState(), 1);
            Check(Math.Abs(sim.Rules.FallDamagePerMeter - 3f) < 1e-4f, "Fall damage: " + sim.Rules.FallDamageBase + " + " + sim.Rules.FallDamagePerMeter + " per metre");
        }
    }
}
