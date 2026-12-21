using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static void TranscendTests()
    {
        Console.WriteLine("\nFocus / Transcend tests");

        // --- Every squad class gets Block and Dash.
        foreach (var def in new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm })
        {
            var u = U(def, "x", Team.Player, 0, 0);
            Check(u.Actions.Any(a => a.BehaviorId == "block") && u.Actions.Any(a => a.BehaviorId == "dash"), def.DisplayName + " has Block and Dash");
        }

        // --- Focus: back-to-back waits; strain only drains fast once FocusDelay of unbroken focus has passed.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f; p.Strain = 60f;
            var e = U(gunner, "e", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 71, enemyAI: new WaitAI());
            float strainAtDelay = -1f;
            Run(sim, u =>
            {
                if (sim.Now <= sim.Rules.FocusDelay - 0.2f) strainAtDelay = u.Strain;
                return sim.Now < 3f ? UnitCommand.Wait(u.Id, 0.25f) : UnitCommand.Wait(u.Id, 10f);
            }, 20);
            var focused = Ev(sim, EventType.StatusApplied).Where(x => x.TargetId == "p" && (string)x.Payload == StatusIds.ClearMind).Select(x => x.SimTime).ToList();
            Check(Math.Abs(strainAtDelay - 60f) < 0.01f, "no fast drain before FocusDelay (" + strainAtDelay + ")");
            Check(focused.Count == 1 && Math.Abs(focused[0] - sim.Rules.FocusDelay) < 0.03f, "Focused after " + (focused.Count > 0 ? focused[0].ToString("0.00") : "-") + "s of back-to-back Focus");
            Check(sim.GetUnit("p").Strain < 0.01f, "strain drained to 0 (" + sim.GetUnit("p").Strain.ToString("0.0") + ")");
        }

        // --- Focus broken by any other order never gets there.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f; p.Strain = 60f;
            var e = U(gunner, "e", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 72, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => sim.Now > 4f ? UnitCommand.Wait(u.Id, 10f) : n++ % 2 == 0 ? UnitCommand.Wait(u.Id, 0.6f) : UnitCommand.MoveTo(u.Id, u.Position + new Vector3(n % 4 == 1 ? 0.5f : -0.5f, 0, 0)), 40);
            Check(!Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "p" && (string)x.Payload == StatusIds.ClearMind && x.SimTime < 4f), "0.6s focuses split by moves never focus");
        }

        // --- A hit while focusing restarts the count.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f; p.Strain = 60f; p.BaseDodge = 0f;
            var e = U(gunner, "e", Team.Enemy, 0, 8);
            var zap = Fake.Make<ActionDefinition>();
            zap.Id = "zap"; zap.Range = 50f; zap.Windup = 0.5f; zap.Recovery = 9f; zap.Damage = 1f; zap.BaseAccuracy = 1f; zap.StunDuration = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            bool shot = false;
            var sim = new BattleSimulation(st, 73, enemyAI: new FuncAI((s, u) => { if (!shot) { shot = true; return UnitCommand.UseAction(u.Id, zap, "p"); } return UnitCommand.Wait(u.Id, 9f); }));
            Run(sim, u => sim.Now < 3f ? UnitCommand.Wait(u.Id, 0.25f) : UnitCommand.Wait(u.Id, 10f), 20);
            var focused = Ev(sim, EventType.StatusApplied).Where(x => x.TargetId == "p" && (string)x.Payload == StatusIds.ClearMind).Select(x => x.SimTime).FirstOrDefault();
            Check(Math.Abs(focused - (0.5f + sim.Rules.FocusDelay)) < 0.05f, "hit at 0.5s: Focused at " + focused.ToString("0.00") + "s instead of " + sim.Rules.FocusDelay + "s");
        }

        // --- Block: a heavy hit on a plain guard puts Block on cooldown; a Transcended guard takes no damage and stays ready.
        foreach (bool transcend in new[] { false, true })
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 0f; f.StrainRecoveryPerSecond = 0f;
            var b = U(brawler, "b", Team.Enemy, 0, 1.3f);
            var st = new BattleState(); st.Units.AddRange(new[] { f, b });
            bool swung = false;
            var sim = new BattleSimulation(st, 74, enemyAI: new FuncAI((s, u) => { if (!swung) { swung = true; return UnitCommand.UseAction(u.Id, heavy, "f"); } return UnitCommand.Wait(u.Id, 9f); }));
            var block = A(f, "block");
            int n = 0; bool afterHitUsable = true; float afterHitAt = -1f;
            Run(sim, u =>
            {
                if (n++ == 0) return UnitCommand.UseAction(u.Id, block, u.Id).Transcended(transcend);
                if (afterHitAt < 0f) { string why; afterHitAt = sim.Now; afterHitUsable = sim.CanAfford(u, block, out why); }
                return UnitCommand.Wait(u.Id, 5f);
            }, 8);
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "f");
            var dmg = hit.Payload is DamageInfo di ? di : default(DamageInfo);
            string tag = transcend ? "Transcended Block: " : "Block: ";
            Check(hit.Type == EventType.Damage && Math.Abs(hit.SimTime - 0.9f) < 0.03f, tag + "the heavy strike lands on the guard at " + hit.SimTime.ToString("0.00") + "s");
            // A plain guard takes half the strike's stun first (Round V); a Transcended one is stun immune.
            float back = transcend ? 0f : 0.5f * heavy.StunDuration;
            Check(Math.Abs(afterHitAt - (hit.SimTime + back)) < 0.03f, tag + (transcend ? "the hit hands the turn straight back" : "the turn comes back once the halved stun ends"));
            if (!transcend)
            {
                Check(dmg.Amount > 0f, "Block: some damage still gets through (" + dmg.Amount.ToString("0.0") + ")");
                Check(!afterHitUsable, "Block: on cooldown right after a heavy hit");
                float ready; sim.GetUnit("f").CooldownReadyAt.TryGetValue("block", out ready);
                Check(Math.Abs(ready - (hit.SimTime + sim.Rules.HeavyBlockCooldown)) < 0.03f, "Block: for HeavyBlockCooldown (" + (ready - hit.SimTime).ToString("0.00") + "s)");
            }
            else
            {
                Check(dmg.Amount == 0f && dmg.BlockedAmount > 0f, "Transcended Block: all damage blocked (" + dmg.Amount + " dealt, " + dmg.BlockedAmount + " blocked)");
                Check(afterHitUsable, "Transcended Block: not on cooldown");
                Check(((ActionStartedInfo)Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "f").Payload).Transcended, "Transcended Block: the event says so");
            }
        }

        // --- Dash: Transcended goes TranscendDashDistanceMult as far in TranscendDashSeconds.
        foreach (bool transcend in new[] { false, true })
        {
            var p = U(squad.Sharpshooter, "p", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 75, enemyAI: new WaitAI());
            var dash = A(p, "dash");
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, dash, new Vector3(50, 0, 0)).Transcended(transcend) : UnitCommand.Wait(u.Id, 5f), 4);
            var d = Ev(sim, EventType.Dash).Where(x => x.ActorId == "p").Select(x => (DashInfo)x.Payload).FirstOrDefault();
            float want = p.DashDistance * (transcend ? sim.Rules.TranscendDashDistanceMult : 1f);
            float secs = transcend ? sim.Rules.TranscendDashSeconds : BattleSimulation.DashDuration;
            Check(Math.Abs(Vector3.Distance(d.From, d.To) - want) < 0.01f && Math.Abs(d.Duration - secs) < 0.001f,
                (transcend ? "Transcended " : "") + "Dash: " + Vector3.Distance(d.From, d.To).ToString("0.00") + "m in " + d.Duration + "s");
        }

        // --- AI: high strain and safe: Focus until rested. High strain in a shooter's sight: move out of it first.
        {
            var p = U(brawler, "p", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 30); e.Strain = 80f; e.StrainRecoveryPerSecond = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 76);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 12);
            var es = sim.GetUnit("e");
            Check(es.Strain <= new BasicEnemyAI().Defaults.RestedStrain * es.MaxStrain + 0.01f, "a strained gunner far from danger Focuses its strain down (" + es.Strain.ToString("0") + ")");
            Check(Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.ClearMind), "it got Focused");
        }
        {
            var g = U(gunner, "g", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 10); e.Strain = 80f;
            var st = new BattleState(); st.Units.AddRange(new[] { g, e });
            st.Occluders.Add(new Occluder { Id = "rock", Position = new Vector3(0f, 0f, 12f), Radius = 1f, Height = 3f });
            var sim = new BattleSimulation(st, 77);
            var cmd = new BasicEnemyAI().Decide(sim, sim.GetUnit("e"));
            Check(cmd.Type == CommandType.Move, "a strained gunner in a shooter's sight moves first (" + cmd.Type + ")");
            if (cmd.Type == CommandType.Move)
            {
                var ghost = sim.GetUnit("e").Snapshot(); ghost.Position = cmd.TargetPos;
                Check(!sim.Visibility.HasLineOfSight(sim.GetUnit("g"), ghost), "to cover (" + cmd.TargetPos + ")");
            }
        }
    }
}
