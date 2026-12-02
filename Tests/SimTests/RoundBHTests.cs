using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A Forsaken driven to max Entropy and run until NEUROSIS lands: Diverged.</summary>
    static BattleSimulation DivergedSim(out Unit f, params Unit[] others)
    {
        var sim = DSim(new[] { U(squad.Forsaken, "f", Team.Player, 0, 0) }.Concat(others).ToArray());
        f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f;
        f.Strain = f.MaxStrain;
        RunTo(sim, 1.7f, u => UnitCommand.Idle(u.Id, 0.1f));
        return sim;
    }

    static void RoundBHTests()
    {
        Console.WriteLine("\nRound BH: the Forsaken (forms, Entropy, NEUROSIS / REGRESSION, HYSTERIA, its abilities)");
        var fd = squad.Forsaken;
        Check(fd.MaxHealth == 120f && fd.MaxStrain == 100f && fd.MoveSpeed == 5f && fd.DashDistance == 3f && fd.BaseDodge == 0f && string.IsNullOrEmpty(fd.StrainName)
              && fd.BasicAttack.Id == "divulge" && fd.Actions.Take(3).All(a => a.DivergedVersion != null),
            "Forsaken: 120 health, 100 strain, 5 m/s, 3m dash, no dodge; Divulge and its first three abilities, each with a Diverged form");

        // --- NEUROSIS at max Entropy: it interrupts the windup under way, is UNSTOPPABLE for 1.5s, then Diverged.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 12f, 5000f));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f;
            RunTo(sim, 0.1f, ThenIdle(UnitCommand.UseAction("f", A(f, "divulge"), "e")));
            bool winding = f.Phase == UnitPhase.Windup;
            f.Strain = f.MaxStrain;
            RunTo(sim, 0.2f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool interrupted = Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "f");
            bool neurosis = f.ActiveAction != null && f.ActiveAction.Definition.Id == "neurosis" && f.IsUnstoppable;
            float moveBefore = f.EffectiveMoveSpeed();
            RunTo(sim, 1.8f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool diverged = f.HasStatus(StatusIds.Diverged);
            Check(winding && interrupted && neurosis && diverged, "NEUROSIS: max Entropy interrupted Divulge's windup, UNSTOPPABLE through it, Diverged after 1.5s");
            Check(Mathf.Abs(f.EffectiveMoveSpeed() - moveBefore - 5f) < 0.01f && f.EffectiveBlock() >= 0.3f - 1e-3f, "Diverged: +5 m/s (" + f.EffectiveMoveSpeed().ToString("0.0") + ") and +30% Block (" + f.EffectiveBlock().ToString("0.00") + ")");
            var ids = f.Actions.Select(a => a.Id).ToList();
            Check(ids.Contains("devour") && ids.Contains("repress") && ids.Contains("unleash") && ids.Contains("rampage") && !ids.Contains("divulge") && f.BasicAttackId == "devour",
                "Diverged: its abilities are Devour, Repress, Unleash, Rampage (" + string.Join(",", ids) + ")");
            string why = "";
            var block = f.Actions.FirstOrDefault(a => a.BehaviorId == "block"); var dash = f.Actions.FirstOrDefault(a => a.BehaviorId == "dash");
            f.Strain = 50f;   // fresh out of NEUROSIS it is at max Entropy: room for Block's cost
            bool canBlock = block != null && sim.CanUse(f, block, f, out why);
            string blockWhy = why;
            var tryStart = typeof(BattleSimulation).GetMethod("TryStartCommand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var args = new object[] { f, UnitCommand.UseActionAt("f", dash, new Vector3(3, 0, 0)), null };
            bool canDash = dash != null && !f.HasFlag(StatusFlags.NoDash) && (bool)tryStart.Invoke(sim, args);
            Check(canBlock && canDash, "Diverged: it can still Block and Dash (" + blockWhy + ")");
        }

        // --- Diverged: Entropy drains 15/s, HYSTERIA a stack a second; at 20, 30/s and INSANITY; at 0, REGRESSION back to Composed.
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 40f, 5000f));
            float e0 = f.Strain; float t0 = sim.Now;
            RunTo(sim, t0 + 2f, u => UnitCommand.Idle(u.Id, 0.1f));
            float rate = (e0 - f.Strain) / (sim.Now - t0);
            var h = f.GetStatus(StatusIds.Hysteria);
            Check(Mathf.Abs(rate - 15f) < 0.6f && h != null && h.Stacks == 2, "Diverged: Entropy drains " + rate.ToString("0.0") + "/s; HYSTERIA " + (h != null ? h.Stacks : 0) + " after 2s");
            f.MaxHealth = f.Health = 5000f;   // HYSTERIA's damage aside
            ForsakenRules.AddHysteria(sim, f, 18);   // to 20
            RunTo(sim, sim.Now + 1f, u => UnitCommand.Idle(u.Id, 0.1f));   // SHATTERED MIND, then INSANE
            bool mad = f.HasFlag(StatusFlags.Maddened) && f.HasStatus(StatusIds.Insanity) && f.Team == Team.Rogue && f.HomeTeam == Team.Player;
            e0 = f.Strain; t0 = sim.Now;
            RunTo(sim, t0 + 0.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            rate = (e0 - f.Strain) / (sim.Now - t0);
            Check(mad && Mathf.Abs(rate - 30f) < 1.5f, "HYSTERIA 20: INSANE (on no side, out of control), and Entropy drains " + rate.ToString("0.0") + "/s");
            RunTo(sim, sim.Now + 6f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool regressed = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "regression");
            Check(regressed && f.Team == Team.Player && !f.HomeTeam.HasValue && !f.HasStatus(StatusIds.Diverged) && !f.HasStatus(StatusIds.Hysteria) && !f.HasFlag(StatusFlags.Maddened) && f.BasicAttackId == "divulge" && f.Actions.Any(a => a.Id == "overcompute"),
                "REGRESSION at 0 Entropy: Composed again, HYSTERIA and INSANITY gone, back on its side, its Composed abilities back");
        }

        // --- Never Unravels: a heavy hit at max Entropy stuns as usual but doesn't Unravel.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            f.Strain = f.MaxStrain;
            sim.StrikeNow(new AttackEffect { Source = e, TargetId = "f", Definition = heavy, Unerring = true, IgnoreRange = true });
            bool unravel = Ev(sim, EventType.Damage).Any(x => x.TargetId == "f" && ((DamageInfo)x.Payload).CausedUnravel);
            Check(!unravel, "Entropy Beast: a heavy hit at max Entropy doesn't Unravel");
        }

        // --- Divulge: one straight projectile at the target. Overcompute: five, locked on the target.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f), Dummy("e2", Team.Enemy, 2f, 3f, 5000f));
            var f = sim.GetUnit("f");
            RunTo(sim, 2.5f, ThenIdle(UnitCommand.UseAction("f", A(f, "divulge"), "e")));
            var hit = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "divulge").ToList();
            Check(hit.Count == 1 && hit[0].TargetId == "e" && hit[0].SimTime > 1.2f, "Divulge: one shot at 10 m/s, hit its target 10m off at " + (hit.Count > 0 ? hit[0].SimTime.ToString("0.00") : "-") + "s");

            var sim2 = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f), Dummy("e2", Team.Enemy, -3f, 4f, 5000f));
            var f2 = sim2.GetUnit("f");
            RunTo(sim2, 4f, ThenIdle(UnitCommand.UseAction("f", A(f2, "overcompute"), "e")));
            var barbs = Ev(sim2, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "overcompute").ToList();
            Check(barbs.Count >= 4 && barbs.All(x => x.TargetId == "e"), "Overcompute: " + barbs.Count + " barbs, all on the chosen target, none on the nearer enemy");
        }

        // --- Measurement: MARKED and slowed 75% for 2s.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            float speed = e.EffectiveMoveSpeed();
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("f", A(f, "measurement"), "e")));
            Check(e.HasStatus(StatusIds.Marked) && Mathf.Abs(e.EffectiveMoveSpeed() - speed * 0.25f) < 0.01f, "Measurement: MARKED, and moving at 25% speed");
        }

        // --- Fray The Mind: a shot toward the point, and the Forsaken knocked 5m the other way; +20 Entropy.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f;
            RunTo(sim, 2f, ThenIdle(UnitCommand.UseActionAt("f", A(f, "fray_the_mind"), new Vector3(0, 0, 6f))));
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fray_the_mind");
            Check(hit && f.Position.z < -4.5f && Mathf.Abs(f.Strain - 20f) < 1f, "Fray The Mind: hit the enemy ahead, knocked back to z=" + f.Position.z.ToString("0.0") + ", Entropy " + f.Strain.ToString("0"));
        }

        // --- Diverged abilities: Repress (cone + knockback), Unleash (stun, strain, -30 Entropy), Rampage (5m wide, HYSTERIA per hit), Devour.
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("front", Team.Enemy, 0.5f, 4f, 5000f), Dummy("behind", Team.Enemy, 0, -4f, 5000f));
            var front = sim.GetUnit("front");
            RunTo(sim, sim.Now + 0.6f, ThenIdle(UnitCommand.UseActionAt("f", A(f, "repress"), new Vector3(0, 0, 6f))));
            var hits = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "repress").Select(x => x.TargetId).ToList();
            RunTo(sim, sim.Now + 0.6f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(hits.Contains("front") && !hits.Contains("behind") && front.Position.z > 7f, "Repress: the enemy in the 90-degree cone is hit and knocked back (to z=" + front.Position.z.ToString("0.0") + "), the one behind isn't");
        }
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("a", Team.Enemy, 3f, 3f, 5000f), Dummy("far", Team.Enemy, 0, 15f, 5000f));
            var a = sim.GetUnit("a");
            float e0 = f.Strain, as0 = a.Strain;
            RunTo(sim, sim.Now + 0.65f, ThenIdle(UnitCommand.UseAction("f", A(f, "unleash"), "f")));
            bool stunned = Ev(sim, EventType.Stun).Any(x => x.TargetId == "a");
            bool farHit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "far" && ((DamageInfo)x.Payload).ActionId == "unleash");
            Check(stunned && !farHit && a.Strain - as0 > 25f && e0 - f.Strain > 30f, "Unleash: stunned the enemy within 9m (+" + (a.Strain - as0).ToString("0") + " strain), not the one 15m off; Entropy -" + (e0 - f.Strain).ToString("0") + " (30 and the drain)");
        }
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("a", Team.Enemy, 2f, 3f, 5000f), Dummy("b", Team.Enemy, -2f, 4.5f, 5000f), Dummy("far", Team.Enemy, 6f, 3f, 5000f));
            int h0 = f.GetStatus(StatusIds.Hysteria) != null ? f.GetStatus(StatusIds.Hysteria).Stacks : 0;
            float t0 = sim.Now;
            RunTo(sim, sim.Now + 0.5f, ThenIdle(UnitCommand.UseActionAt("f", A(f, "rampage"), new Vector3(0, 0, 6f))));
            var hit = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "rampage").Select(x => x.TargetId).ToList();
            int h1 = f.GetStatus(StatusIds.Hysteria).Stacks;
            int fromTime = Mathf.FloorToInt((sim.Now - t0) + 0.2f);
            Check(hit.Contains("a") && hit.Contains("b") && !hit.Contains("far") && h1 - h0 >= 2 && f.Position.z > 4f, "Rampage: dashed 6m and struck both enemies on the 5m-wide line, not the one off it; HYSTERIA +" + (h1 - h0));
        }

        // --- Divulge aimed as a direction: the shot flies along it and hits the first enemy in its path, not one off to the side.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("ahead", Team.Enemy, 8f, 0f, 5000f), Dummy("side", Team.Enemy, 0f, 6f, 5000f));
            var f = sim.GetUnit("f");
            RunTo(sim, 2.5f, ThenIdle(UnitCommand.UseActionAt("f", A(f, "divulge"), new Vector3(3f, 0f, 0f))));
            var hit = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "divulge").Select(x => x.TargetId).ToList();
            Check(A(f, "divulge").Targeting == TargetType.Position && A(f, "divulge").Shape == AreaShape.Line && hit.Count == 1 && hit[0] == "ahead",
                "Divulge: aimed by direction (a line, as Pierce The Veil), it hit the enemy along it and not the one to the side");
        }

        // --- INSANITY: the Forsaken strikes the nearest unit, its ally here, and the enemy can hit it.
        {
            Unit f;
            var sim = DivergedSim(out f, U(squad.Melee, "ally", Team.Player, 1.4f, 0f), Dummy("foe", Team.Enemy, 0f, 9f, 5000f));
            sim.GetUnit("ally").MaxHealth = sim.GetUnit("ally").Health = 5000f;
            ForsakenRules.AddHysteria(sim, f, 20);
            RunTo(sim, sim.Now + 2.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool hitAlly = Ev(sim, EventType.Damage).Any(x => x.ActorId == "f" && x.TargetId == "ally");
            var foe = sim.GetUnit("foe");
            bool foeSees = sim.EnemiesOf(foe).Contains(f);
            Check(f.HasStatus(StatusIds.Insanity) && hitAlly && foeSees, "INSANITY: it attacked its nearest ally, and the enemy counts it as a target");
        }

        // --- The AI can play the Forsaken with its direction-aimed abilities.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0f, 9f, 5000f));
            var ai = new BasicEnemyAI();
            RunTo(sim, 6f, u => u.Id == "f" ? ai.Decide(sim, u) : UnitCommand.Idle(u.Id, 0.2f));
            var by = Ev(sim, EventType.Damage).Where(x => x.ActorId == "f" && x.TargetId == "e").Select(x => ((DamageInfo)x.Payload).ActionId).Distinct().ToList();
            Check(by.Count > 0, "AI: the Forsaken hits its target with " + string.Join(", ", by));
        }

        // --- An Etching on an ability carries to its other form; and the three Unravel / past-max Etchings are never offered.
        {
            var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
            var m = new RosterMember { Class = "Forsaken" };
            bool none = new[] { "suffer_beyond_your_limits", "untethered_to_sanity", "desecrate_your_being" }.All(id => { var e = config.Etching(id); return e != null && !Progression.CanBeEtched(m, fd, e); });
            Check(none, "Etchings: Suffer Beyond Your Limits, Untethered To Sanity and Desecrate Your Being aren't offered to the Forsaken");
            var growth = new UnitGrowth();
            growth.ActionModifiers.Add(new ActionModifier("divulge", ActionStat.Damage, ModOp.Multiply, 1.3f));
            var u = Unit.FromDefinition(fd, "f", Team.Player, Vector3.zero, null, growth);
            var devour = fd.BasicAttack.DivergedVersion;
            Check(Mathf.Abs(u.ActionStat(devour, ActionStat.Damage) - 19f * 1.3f) < 0.01f, "Etchings: one on Divulge also makes Devour hit x1.3");
        }
    }
}
