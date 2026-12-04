using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundHTests()
    {
        Console.WriteLine("\nRound H: Flickershots, Skyward Demise, Etching of Voracity, Praa's Truth, Behemoth's Arrival");
        string why = null;

        // --- Flickershots: two follow-ups on the same target through the cooldown, then it's spent.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8, 1000f), Dummy("f", Team.Enemy, 3, 8, 1000f) });
            var sim = new BattleSimulation(st, 90, enemyAI: new WaitAI());
            var s = sim.GetUnit("s");
            var fl = A(s, "flickershots");
            var log = new List<string>();
            int n = 0;
            Run(sim, u =>
            {
                n++;
                if (n <= 3) { log.Add(sim.CanAfford(u, fl, out why, "e") ? "ok" : why); return UnitCommand.UseAction(u.Id, fl, "e"); }
                if (n == 4) { log.Add((sim.CanAfford(u, fl, out why, "e") ? "ok" : why) + "/" + (sim.CanAfford(u, fl, out why, "f") ? "ok" : why)); }
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 6);
            int shots = Starts(sim, "s").Count(i => i.ActionId == "flickershots");
            Check(shots == 3 && log[0] == "ok" && log[1] == "ok" && log[2] == "ok" && log[3] == "cooldown/cooldown",
                "Flickershots: 3 shots in a row on one target, then on cooldown (" + string.Join(", ", log) + ")");
        }

        // --- Etching of Voracity: 25 health for 35 strain; not with 25 health or less.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 20) });
            var sim = new BattleSimulation(st, 91, enemyAI: new WaitAI());
            var f = sim.GetUnit("f"); f.Strain = 60f;
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "etching_of_voracity"), u.Id) : UnitCommand.Wait(u.Id, 0.2f), 2);
            bool paid = Math.Abs(f.Health - (f.MaxHealth - 25f)) < 0.01f;
            bool shed = Ev(sim, EventType.StrainChanged).Any(x => x.ActorId == "f" && Math.Abs(((StrainInfo)x.Payload).Amount + 35f) < 0.01f);
            f.Health = 25f;
            Check(paid && shed && !sim.CanAfford(f, A(f, "etching_of_voracity"), out why) && why == "not enough health",
                "Etching of Voracity: -25 health, -35 strain, refused at 25 health (" + why + ")");
        }

        // --- Praa's Truth: 30 strain; Transcended no windup for 60; past max strain it lands, then the Fighter Unravels.
        {
            Func<float, bool, BattleSimulation> praa = (strain, transcend) =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 1000f) });
                var s = new BattleSimulation(st, 92, enemyAI: new WaitAI());
                s.GetUnit("f").Strain = strain;
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "praas_truth"), "e").Transcended(transcend) : UnitCommand.Wait(u.Id, 0.5f), 4);
                return s;
            };
            var plain = praa(0f, false);
            var start = Starts(plain, "f").First(i => i.ActionId == "praas_truth");
            float gained = Ev(plain, EventType.StrainChanged).Where(x => x.ActorId == "f").Select(x => ((StrainInfo)x.Payload).Amount).FirstOrDefault();
            Check(Math.Abs(start.Windup - 0.7f) < 0.01f && Math.Abs(gained - 30f) < 0.01f && !Ev(plain, EventType.Unravel).Any(), "Praa's Truth: 0.7s windup, 30 strain, no Unravel under max");
            var tr = praa(0f, true);
            var tStart = Starts(tr, "f").First(i => i.ActionId == "praas_truth");
            float tGained = Ev(tr, EventType.StrainChanged).Where(x => x.ActorId == "f").Select(x => ((StrainInfo)x.Payload).Amount).FirstOrDefault();
            Check(tStart.Transcended && tStart.Windup < 1e-3f && Math.Abs(tGained - 60f) < 0.01f, "Praa's Truth Transcended: no windup, 60 strain");

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 1000f) });
            var probe = new BattleSimulation(st2, 93, enemyAI: new WaitAI());
            var pf = probe.GetUnit("f"); pf.Strain = pf.MaxStrain - 10f;
            bool allowed = probe.CanAfford(pf, A(pf, "praas_truth"), out why);
            var over = praa(pf.MaxStrain - 10f, false);
            var unravel = Ev(over, EventType.Unravel).FirstOrDefault(x => x.TargetId == "f");
            var hit = Ev(over, EventType.Damage).FirstOrDefault(x => x.ActorId == "f" && x.TargetId == "e");
            var stun = Ev(over, EventType.Stun).FirstOrDefault(x => x.TargetId == "f");
            Check(allowed && unravel.Type == EventType.Unravel && hit.Type == EventType.Damage && unravel.SimTime >= hit.SimTime - 1e-4f &&
                  stun.Type == EventType.Stun && ((StunInfo)stun.Payload).Duration > 3.9f && over.GetUnit("f").Strain < 1f,
                "Praa's Truth past max strain: allowed, lands, then the Fighter Unravels (4s stun, strain reset)");
        }

        // --- Skyward Demise: leap up, hover with a damage boost; a shot from the air hits 1.5x and ends the hover.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 22, 2000f) });
            var sim = new BattleSimulation(st, 94, enemyAI: new WaitAI());
            var s = sim.GetUnit("s");
            int n = 0;
            float heightAtShot = 0f, plainShot = 0f;
            string moveWhy = null;
            Run(sim, u =>
            {
                n++;
                if (n == 1) return UnitCommand.UseActionAt(u.Id, A(u, "skyward_demise"), new Vector3(0, 0, 12));
                if (n == 2) { heightAtShot = u.Position.y; return UnitCommand.Wait(u.Id, 0.4f); }   // let the rise finish
                if (n == 3) return UnitCommand.MoveTo(u.Id, new Vector3(3, 0, 12));   // refused up there: it is asked again
                if (n == 4) { heightAtShot = u.Position.y; return UnitCommand.UseAction(u.Id, A(u, "rifle_shot"), "e"); }
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 10);
            var hits = Ev(sim, EventType.Damage).Where(x => x.ActorId == "s").Select(x => (DamageInfo)x.Payload).ToList();
            plainShot = rifle.Damage;
            var lift = Ev(sim, EventType.Lift).FirstOrDefault(x => x.TargetId == "s");
            var li = lift.Type == EventType.Lift ? (LiftInfo)lift.Payload : default(LiftInfo);
            moveWhy = Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "s") ? "accepted" : "refused";
            bool down = !s.Hovering && !s.IsLifted && s.Position.y < 0.1f && !s.HasStatus(StatusIds.Skyward);
            Check(li.Hover && Math.Abs(li.To.z - 12f) < 0.5f && Math.Abs(li.To.y - 8f) < 0.1f, "Skyward Demise: leaps 12m out and 8m up (" + li.To + ")");
            Check(heightAtShot > 7.9f && moveWhy == "refused", "Skyward Demise: hovering at " + heightAtShot.ToString("0.0") + "m; a move order up there is " + moveWhy);
            Check(hits.Count == 1 && Math.Abs(hits[0].Amount - plainShot * 1.5f) < 0.1f && down && !Ev(sim, EventType.Fall).Any(x => x.TargetId == "s"),
                "Skyward Demise: the shot from the air hits for " + (hits.Count > 0 ? hits[0].Amount.ToString("0.0") : "-") + " (1.5x), then it glides down, boost gone, no fall");
        }

        // --- Skyward Demise: damage knocks the hovering unit down with fall damage; left alone it comes down after 2.5s.
        {
            var zap = Fake.Make<ActionDefinition>();
            zap.Id = "zap_air"; zap.Range = 50f; zap.Windup = 0.1f; zap.Recovery = 5f; zap.Damage = 5f; zap.BaseAccuracy = 5f; zap.PiercesTerrain = true;
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Sharpshooter, "s", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 0, 20) });
            bool fired = false;
            var sim = new BattleSimulation(st, 95, enemyAI: new FuncAI((sm, u) =>
            {
                var s0 = sm.GetUnit("s");
                if (!fired && s0.Hovering && sm.Now > s0.Lift.RiseEnd) { fired = true; return UnitCommand.UseAction(u.Id, zap, "s"); }
                return UnitCommand.Wait(u.Id, 0.2f);
            }));
            sim.GetUnit("s").BaseDodge = 0f;
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "skyward_demise"), new Vector3(0, 0, 10)) : UnitCommand.Wait(u.Id, 0.3f), 30);
            var fall = Ev(sim, EventType.Fall).FirstOrDefault(x => x.TargetId == "s");
            var fallHit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "s" && ((DamageInfo)x.Payload).ActionId == "fall");
            Check(fall.Type == EventType.Fall && fallHit.Type == EventType.Damage && Math.Abs(((DamageInfo)fallHit.Payload).Amount - (sim.Rules.FallDamageBase + sim.Rules.FallDamagePerMeter * 8f)) < 0.5f,
                "Skyward Demise: hit in the air, it falls and takes " + (fallHit.Type == EventType.Damage ? ((DamageInfo)fallHit.Payload).Amount.ToString("0") : "-") + " fall damage");

            var st2 = new BattleState(); st2.Units.AddRange(new[] { U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 40) });
            var calm = new BattleSimulation(st2, 96, enemyAI: new WaitAI());
            n = 0;
            Run(calm, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "skyward_demise"), new Vector3(0, 0, 10)) : UnitCommand.Wait(u.Id, 0.5f), 20);
            var up = Ev(calm, EventType.Lift).First(x => x.TargetId == "s");
            var descent = Ev(calm, EventType.Dash).FirstOrDefault(x => x.ActorId == "s" && ((DashInfo)x.Payload).Fall);
            var applied = Ev(calm, EventType.StatusApplied).First(x => x.TargetId == "s" && (string)x.Payload == StatusIds.Skyward);
            Check(descent.Type == EventType.Dash && Math.Abs(descent.SimTime - applied.SimTime - 2.5f) < 0.06f && !Ev(calm, EventType.Fall).Any() &&
                  !Ev(calm, EventType.Damage).Any(x => x.TargetId == "s") && !Ev(calm, EventType.Stun).Any(x => x.TargetId == "s"),
                "Skyward Demise: untouched, it glides down after 2.5s (" + (descent.SimTime - applied.SimTime).ToString("0.00") + "s), no damage or stun");
        }

        // --- Behemoth's Arrival: blink, then everyone within 3m is hit (15 heavy), stunned, lifted 3m and dropped.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), Dummy("a", Team.Enemy, 0, 10), Dummy("b", Team.Enemy, 2, 8), Dummy("far", Team.Enemy, 6, 8) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "behemoths_arrival"), new Vector3(0, 0, 8)) : UnitCommand.Wait(u.Id, 1f), 6);
                return s;
            }, s => Ev(s, EventType.Damage).Count(x => x.ActorId == "t" && ((DamageInfo)x.Payload).ActionId == "behemoths_arrival") == 2);
            var t = sim.GetUnit("t");
            var blink = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "t" && ((DashInfo)x.Payload).Blink);
            var hits = Ev(sim, EventType.Damage).Where(x => x.ActorId == "t" && ((DamageInfo)x.Payload).ActionId == "behemoths_arrival").ToList();
            var lifts = Ev(sim, EventType.Lift).Where(x => x.ActorId == "t").Select(x => (LiftInfo)x.Payload).ToList();
            var falls = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "fall").Select(x => x.TargetId).ToList();
            Check(blink.Type == EventType.Dash && Vector3.Distance(((DashInfo)blink.Payload).To, new Vector3(0, 0, 8)) < 1.5f, "Behemoth's Arrival: blinks to the point");
            Check(hits.Select(x => x.TargetId).OrderBy(x => x).SequenceEqual(new[] { "a", "b" }) && hits.All(x => ((DamageInfo)x.Payload).Impact == ImpactType.Heavy && Math.Abs(((DamageInfo)x.Payload).Amount - 15f) < 0.5f),
                "Behemoth's Arrival: 15 heavy damage to the two within 3m, not the one 6m off");
            Check(lifts.Count == 2 && lifts.All(l => Math.Abs(l.To.y - l.From.y - 3f) < 0.05f) && falls.Count == 2, "Behemoth's Arrival: both lifted 3m and dropped (fall damage)");
        }
    }
}
