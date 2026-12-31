using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// Round CH (ONLY=ch): statuses shared by many abilities. One name per effect, one copy per ability; several sources of
/// HASTE multiply with diminishing returns; an ability that ends takes off its own copy and no other's.
/// </summary>
static partial class Program
{
    static StatusEffect Hasted(string origin, float speed) { return new StatusEffect { Id = StatusIds.Haste, SourceId = "f", Origin = origin, ExpiresAt = 99f, Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, speed) } }; }
    static bool Near(float a, float b) { return Mathf.Abs(a - b) < 1e-3f; }

    static void RoundCHTests()
    {
        Console.WriteLine("\nRound CH: shared statuses, HASTE with diminishing returns");

        // --- HASTE: the strongest in full, the next at half, the next at a quarter, whatever order they came in.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f, 5000f));
            var f = sim.GetUnit("f"); float act = f.EffectiveActionSpeed(), walk = f.EffectiveMoveSpeed();
            sim.ApplyStatus(f, Hasted("gift", 1.5f), f);
            bool one = Near(f.EffectiveActionSpeed() / act, 1.5f);
            sim.ApplyStatus(f, Hasted("dictation", 2.5f), f);
            float two = f.EffectiveActionSpeed() / act, twoWalk = f.EffectiveMoveSpeed() / walk;
            sim.ApplyStatus(f, Hasted("third", 2f), f);
            float three = f.EffectiveActionSpeed() / act;
            Check(one && Near(two, 3.125f) && Near(twoWalk, 3.125f), "HASTE x1.5 and x2.5 make x" + two + " (walking too: x" + twoWalk + ")");
            Check(Near(three, 2.5f * 1.5f * 1.125f), "HASTE x2.5, x2 and x1.5 make x" + three);
            sim.ApplyStatus(f, new StatusEffect { Id = StatusIds.Fated, SourceId = "e", ExpiresAt = 99f, Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, 0.5f) } }, f);
            Check(Near(f.EffectiveActionSpeed() / act, three * 0.5f), "FATED halves what HASTE gives, in full");
            sim.ApplyStatus(f, Hasted("gift", 1.5f), f);
            Check(f.Statuses.Count(s => s.Id == StatusIds.Haste) == 3, "the same ability's HASTE again refreshes its own");
            var fork = sim.Fork();
            Check(Near(fork.GetUnit("f").EffectiveActionSpeed(), f.EffectiveActionSpeed()), "a fork folds HASTE alike");
        }
        {
            var rules = new BattleRules { HasteFalloff = 1f };
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f) });
            var sim = new BattleSimulation(st, 1, rules: rules); var f = sim.GetUnit("f"); float act = f.EffectiveActionSpeed();
            sim.ApplyStatus(f, Hasted("a", 1.5f), f); sim.ApplyStatus(f, Hasted("b", 2f), f);
            Check(Near(f.EffectiveActionSpeed() / act, 3f), "BattleRules.HasteFalloff 1: they multiply in full");
        }

        // --- HASTE on one ability (an Etching's) is one more source beside the unit's.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f, 5000f));
            var f = sim.GetUnit("f"); var slash = A(f, "slash"); float plain = f.ActionStat(slash, ActionStat.Windup) / f.EffectiveActionSpeed();
            f.GrowthActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Haste, ModOp.Add, 0.5f));
            float etched = plain / (f.ActionStat(slash, ActionStat.Windup) / f.EffectiveActionSpeed());
            sim.ApplyStatus(f, Hasted("m", 2f), f);
            float both = plain / (f.ActionStat(slash, ActionStat.Windup) / f.EffectiveActionSpeed());
            f.GrowthActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Haste, ModOp.Add, 0.5f));
            float all = plain / (f.ActionStat(slash, ActionStat.Windup) / f.EffectiveActionSpeed());
            Check(Near(etched, 1.5f) && Near(both, 2.5f) && Near(all, 2f * 1.25f * 1.125f), "HASTE on an ability: x" + etched + " alone, x" + both + " with x2 on the unit, x" + all + " with a second Etching");
        }

        // --- One copy per ability: a short IMMOBILIZED can't cut a long one short.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f, 5000f));
            var e = sim.GetUnit("e"); var f = sim.GetUnit("f");
            var slow = new StatusSpec { Id = StatusIds.Immobilized, Duration = 3f }.With(StatusFlags.Rooted); var quick = new StatusSpec { Id = StatusIds.Immobilized, Duration = 0.75f }.With(StatusFlags.Rooted);
            sim.ApplyStatus(e, slow.Create(sim.Now, "f"), f); sim.ApplyStatus(e, quick.Create(sim.Now, "f"), f);
            RunTo(sim, 2f, u => UnitCommand.Idle(u.Id, 0.2f)); bool still = e.IsRooted;
            RunTo(sim, 3.3f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(still && !e.IsRooted, "IMMOBILIZED for 3s, then for 0.75s by another ability: the 3s one runs its course");
        }

        // --- Brace: GUARDED and UNSTOPPABLE, so nothing shoves it.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 3f, 5000f));
            var t = sim.GetUnit("t"); float block = t.EffectiveBlock();
            RunTo(sim, 0.5f, Once("t", UnitCommand.UseAction("t", A(t, "brace"), "t")));
            Check(t.HasStatus(StatusIds.Guarded) && t.HasStatus(StatusIds.Unstoppable) && Near(t.EffectiveBlock(), Mathf.Min(1f, block + 0.5f)) && !sim.CanDisplace(t, sim.GetUnit("e")) && sim.CanDisplace(t, t),
                "Brace: GUARDED (+50% Block) and UNSTOPPABLE, and an enemy can't shove it");
        }

        // --- A shield held (Savior's GUARDED) is its own: another ability's GUARDED coming and going leaves it up.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 5f, 5000f));
            var f = sim.GetUnit("f");
            var shield = new StatusEffect { Id = StatusIds.Guarded, SourceId = "f", Origin = "savior", ExpiresAt = 1f, Modifiers = new List<Modifier> { Modifier.Add(StatId.Block, 0.5f) } };
            sim.ApplyStatus(f, shield, f); sim.Guards.Raise(f, shield, Vector3.forward);
            var zone = new StatusEffect { Id = StatusIds.Guarded, SourceId = "f", Origin = "zone", ExpiresAt = 5f, Modifiers = new List<Modifier> { Modifier.Add(StatId.Block, 1f) } };
            sim.ApplyStatus(f, zone, f);
            bool both = sim.Guards.Of(f) != null && Near(f.EffectiveBlock(), 1f);
            RunTo(sim, 1.3f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(both && sim.Guards.Of(f) == null && Near(f.EffectiveBlock(), 1f), "GUARDED from two abilities: the shield is over with its own, the other's stays");
        }

        // --- Madness Spills Forth ends its own HASTE, not an ally's.
        {
            var ally = U(gunner, "ally", Team.Player, 0f, 6f); ally.MaxHealth = ally.Health = 5000f;
            var sim = DSim(Fk("f", 0, 0, "madness_spills_forth"), ally, Dummy("e", Team.Enemy, 0f, -12f, 5000f));
            var f = sim.GetUnit("f"); Diverge(sim, f);
            sim.ApplyStatus(f, Hasted("gift", 1.5f), f);
            float t0 = sim.Now; int most = 0;
            RunTo(sim, t0 + 4f, Once("f", UnitCommand.UseAction("f", A(f, "madness_spills_forth"), "f")), () => most = Mathf.Max(most, f.Statuses.Count(s => s.Id == StatusIds.Haste)));
            var left = f.Statuses.Where(s => s.Id == StatusIds.Haste).ToList();
            Check(most == 2 && left.Count == 1 && Equals(left[0].Origin, "gift"), "Madness Spills Forth: its HASTE beside an ally's (" + most + "), and only its own ends (" + left.Count + " left)");
        }

        // --- What used to be one status is two: Mental Currents is EVASIVE and SWIFTNESS.
        {
            var sim = DSim(U(enemies.Skirmisher, "k", Team.Enemy, 0, 0), Dummy("p", Team.Player, 0, 30f, 5000f));
            var k = sim.GetUnit("k"); float walk = k.EffectiveMoveSpeed(), dodge = k.EffectiveDodge();
            foreach (var spec in A(k, "mental_currents").SelfStatuses) sim.ApplyStatus(k, spec.Create(sim.Now, "k"), k);
            Check(k.HasStatus(StatusIds.Evasive) && k.HasStatus(StatusIds.Swiftness) && Near(k.EffectiveMoveSpeed() / walk, 1.4f) && Near(k.EffectiveDodge(), dodge + 0.5f), "Mental Currents: EVASIVE (+50% dodge) and SWIFTNESS (x1.4)");
        }
    }
}
