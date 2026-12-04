using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Growth with modifiers only (what an Etching gives a unit), for the modifier tests. 'id' names it for reading.</summary>
    static UnitGrowth Upgrade(string id) { return new UnitGrowth(); }

    static void Phase1Tests()
    {
        Console.WriteLine("\nPhase 1: stats, modifiers, growth");

        // --- Every squad status that used to hold a bonus still gives it (spot checks against the old numbers).
        {
            var retaliate = squad.Sharpshooter.Actions.First(a => a.Id == "retaliate").SelfStatuses[0];
            var trance = squad.Melee.Actions.First(a => a.Id == "battle_trance").SelfStatuses[0];
            var brace = squad.Tank.Actions.First(a => a.Id == "brace").SelfStatuses[0];
            Check(Math.Abs(retaliate.Total(StatId.Dodge, false) - 0.3f) < 1e-5f && Math.Abs(retaliate.Total(StatId.DashDistance, false) - 2f) < 1e-5f
                  && Math.Abs(trance.Total(StatId.ActionSpeed, true) - 1.2f) < 1e-5f && trance.ForbidsActions.Contains("wrath")
                  && Math.Abs(brace.Total(StatId.Block, false) - 0.5f) < 1e-5f && brace.Has(StatusFlags.KeepsBlock | StatusFlags.StunImmune),
                "Squad statuses: Retaliate, Battle Trance and Brace keep their numbers as modifiers");
        }

        // --- Stat folding: (base + adds) x mults, statuses and growth together; action speed statuses scale walking.
        {
            var up = Upgrade("swift"); up.UnitModifiers.Add(Modifier.Add(StatId.Dodge, 0.1f)); up.UnitModifiers.Add(Modifier.Mult(StatId.MoveSpeed, 1.25f));
            var u = Unit.FromDefinition(gunner, "u", Team.Player, Vector3.zero, null, up);
            u.Statuses.Add(new StatusSpec { Id = "buff", Duration = 5f }.Add(StatId.Dodge, 0.2f).Mult(StatId.ActionSpeed, 2f).Create(0f, "u"));
            Check(Math.Abs(u.UnstunnedDodge() - (gunner.BaseDodge + 0.3f)) < 1e-5f && Math.Abs(u.EffectiveActionSpeed() - 2f) < 1e-5f
                  && Math.Abs(u.EffectiveMoveSpeed() - gunner.MoveSpeed * 1.25f * 2f) < 1e-4f,
                "Stats: dodge " + u.UnstunnedDodge().ToString("0.00") + ", action speed x2, walking x1.25 (growth) x2 (status)");
        }

        // --- Growth: fixed stats baked in, ability numbers changed for that unit only; the asset untouched.
        {
            var slash = squad.Melee.BasicAttack;
            float baseDamage = slash.Damage, baseWindup = slash.Windup;
            var up = Upgrade("edge");
            up.UnitModifiers.Add(Modifier.Add(StatId.MaxHealth, 20f));
            up.ActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Damage, ModOp.Multiply, 2f));
            up.ActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Windup, ModOp.Add, -0.15f));
            up.ActionModifiers.Add(new ActionModifier("", ActionStat.Cooldown, ModOp.Multiply, 0.5f));
            var st = new BattleState(); st.Units.AddRange(new[] { Unit.FromDefinition(squad.Melee, "f", Team.Player, Vector3.zero, null, up), Dummy("e", Team.Enemy, 0, 1.4f, 500f) });
            var sim = FirstSeed(seed =>
            {
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e") : UnitCommand.Wait(u.Id, 5f), 6);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => ((DamageInfo)x.Payload).ActionId == "slash"));
            var f = sim.GetUnit("f");
            var start = Ev(sim, EventType.ActionStarted).First(x => ((ActionStartedInfo)x.Payload).ActionId == "slash");
            var hit = Ev(sim, EventType.Damage).First(x => ((DamageInfo)x.Payload).ActionId == "slash");
            var fe = squad.Melee.Actions.First(a => a.Id == "fatebreak");
            Check(Math.Abs(f.MaxHealth - (squad.Melee.MaxHealth + 20f)) < 1e-4f && f.Health == f.MaxHealth,
                "Growth: +20 max health baked in");
            Check(Math.Abs(((DamageInfo)hit.Payload).Amount - baseDamage * 2f) < 1e-3f && Math.Abs(((ActionStartedInfo)start.Payload).Windup - (baseWindup - 0.15f)) < 1e-3f
                  && Math.Abs(f.ActionStat(fe, ActionStat.Cooldown) - fe.Cooldown * 0.5f) < 1e-4f && Math.Abs(f.ActionStat(fe, ActionStat.Damage) - fe.Damage) < 1e-4f,
                "Growth: Slash hits for x2 (" + ((DamageInfo)hit.Payload).Amount.ToString("0") + ") 0.15s faster; every cooldown halved; others' damage untouched");
            Check(slash.Damage == baseDamage && slash.Windup == baseWindup, "Growth: the Slash asset itself is unchanged");
            var plain = Unit.FromDefinition(squad.Melee, "g", Team.Player, Vector3.zero);
            Check(Math.Abs(plain.ActionStat(slash, ActionStat.Damage) - baseDamage) < 1e-4f, "Growth: another Fighter without it is unaffected");
        }

        // --- A status can change ability numbers too (ActionModifiers), only while it lasts.
        {
            var u = Unit.FromDefinition(squad.Melee, "u", Team.Player, Vector3.zero);
            var steady = u.Actions.First(a => a.Id == "steady_strikes");
            float before = u.ActionStat(steady, ActionStat.Range);
            var spec = new StatusSpec { Id = "reach", Duration = 3f };
            spec.ActionModifiers.Add(new ActionModifier("steady_strikes", ActionStat.Range, ModOp.Add, 1f));
            u.Statuses.Add(spec.Create(0f, "u"));
            float during = u.ActionStat(steady, ActionStat.Range);
            u.Statuses.Clear();
            Check(Math.Abs(during - before - 1f) < 1e-5f && Math.Abs(u.ActionStat(steady, ActionStat.Range) - before) < 1e-5f, "Status ability modifiers: +1m reach while it lasts");
        }

        // --- Loadout: only the chosen class abilities, plus the basic attack, Block and Dash.
        {
            var pick = squad.Tank.Actions.Where(a => a.Id == "bash" || a.Id == "brace").ToList();
            var u = Unit.FromDefinition(squad.Tank, "t", Team.Player, Vector3.zero, pick);
            Check(u.Actions.Count == 5 && u.Actions.Contains(squad.Tank.BasicAttack) && u.Actions.Any(a => a.BehaviorId == "block") && u.Actions.Any(a => a.BehaviorId == "dash"),
                "Loadout: 2 chosen abilities + basic attack, Block and Dash (" + string.Join(", ", u.Actions.Select(a => a.Id)) + ")");
        }

        // --- Block from growth and from a status add up (hits no longer wear either down: RoundAW).
        {
            var up = Upgrade("plate"); up.UnitModifiers.Add(Modifier.Add(StatId.Block, 0.2f));
            var u = Unit.FromDefinition(gunner, "u", Team.Player, Vector3.zero, null, up);
            u.Statuses.Add(new StatusSpec { Id = "shield", Duration = 5f }.Add(StatId.Block, 0.3f).Create(0f, "u"));
            Check(Math.Abs(u.EffectiveBlock() - 0.5f) < 1e-5f, "Block: growth's 0.2 and the status's 0.3 add up");
        }
    }
}
