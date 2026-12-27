using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>Which unit summoned this one (a Makina's Strategist), set as it enters the field (BattleSimulation.AddSpawns).</summary>
    public class SummonedState : ControlState
    {
        public string SummonerId;
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// FORCE (StatusIds.Force): every percentage boost to the damage a unit deals is one, a status of its own with a
    /// StatId.DamageDealt multiplier. One per source, and they multiply (StacksAcrossAbilities). A status that boosts damage
    /// gives it through its Force (StatusSpec.Force: Wrath, Madness, Desecrated): BattleSimulation.ApplyStatus puts on a
    /// FORCE tied to it, which lasts exactly as long as it does (TiedTo, DropUntied).
    /// Conscience Flows Into A Shell (StrategistPassives.ConscienceFlows): a Strategist's FORCE is its Makina's too, for as long as it has it
    /// (ShareWithSummons, each tick).
    /// </summary>
    public static class ForceSystem
    {
        /// <summary>A FORCE of 'force' (0.3: +30% damage dealt) from 'origin' (refreshing its own, multiplying with others').</summary>
        public static StatusEffect Make(string sourceId, object origin, float force, float expiresAt)
        {
            return new StatusEffect
            {
                Id = StatusIds.Force, SourceId = sourceId, Origin = origin, ExpiresAt = expiresAt,
                Modifiers = new List<Modifier> { Modifier.Mult(StatId.DamageDealt, Mathf.Max(0f, 1f + force)) },
            };
        }

        /// <summary>The FORCE 'parent' gives (its Force), lasting as long as it does.</summary>
        public static StatusEffect TiedTo(StatusEffect parent)
        {
            var f = Make(parent.SourceId, OriginOf(parent), parent.Force, parent.ExpiresAt);
            f.TiedTo = parent.Id;
            return f;
        }

        /// <summary>How much FORCE 'u' has in all (0.3: +30% damage dealt), for display.</summary>
        public static float Total(Unit u)
        {
            float mult = 1f;
            foreach (var s in u.Statuses) if (s.Id == StatusIds.Force && s.Modifiers != null) { var f = StatFold.Start; f.Take(s.Modifiers, StatId.DamageDealt); mult *= f.MultProduct; }
            return mult - 1f;
        }

        private static object OriginOf(StatusEffect s) { return s.Origin ?? s.Id; }   // one put on by code has no spec: its id tells them apart

        /// <summary>Statuses tied to another (TiedTo) whose holder no longer has it go; the rest keep its timer.</summary>
        public static void DropUntied(BattleSimulation sim, Unit u)
        {
            bool any = false;
            foreach (var s in u.Statuses) if (s.TiedTo != null) { any = true; break; }
            if (!any) return;
            foreach (var s in u.Statuses.ToArray())
            {
                if (s.TiedTo == null || !u.Statuses.Contains(s)) continue;
                StatusEffect parent = null;
                foreach (var p in u.Statuses)
                    if (p != s && p.Id == s.TiedTo && Equals(OriginOf(p), s.Origin) && (parent == null || p.ExpiresAt > parent.ExpiresAt)) parent = p;
                if (parent == null) sim.RemoveStatus(u, s);
                else s.ExpiresAt = parent.ExpiresAt;
            }
        }

        /// <summary>The FORCE a Makina holds because its Strategist does (Conscience Flows Into A Shell): Source is the Strategist's.</summary>
        private class Shared
        {
            public StatusEffect Source;
        }

        /// <summary>
        /// Conscience Flows Into A Shell, each tick: each summon whose summoner has the passive holds a copy of every FORCE the summoner has
        /// (gained before or after it was summoned), for as long as the summoner has it. Copies of ones it lost go.
        /// </summary>
        public static void ShareWithSummons(BattleSimulation sim)
        {
            foreach (var m in sim.State.Units)
            {
                if (!m.IsAlive) continue;
                var summoned = m.GetState<SummonedState>();
                if (summoned == null) continue;
                var summoner = sim.GetUnit(summoned.SummonerId);
                bool shares = summoner != null && summoner.IsAlive && summoner.Passives.Contains(StrategistPassives.ConscienceFlows);
                // Copies whose source is gone (or no longer shared) go; the rest follow it.
                foreach (var s in m.Statuses.ToArray())
                {
                    var shared = s.Origin as Shared;
                    if (shared == null || s.SourceId != summoned.SummonerId) continue;
                    if (!shares || !summoner.Statuses.Contains(shared.Source)) { sim.RemoveStatus(m, s); continue; }
                    s.ExpiresAt = shared.Source.ExpiresAt;
                    s.Modifiers = shared.Source.Modifiers != null ? new List<Modifier>(shared.Source.Modifiers) : null;
                }
                if (!shares) continue;
                foreach (var f in summoner.Statuses.ToArray())
                {
                    if (f.Id != StatusIds.Force || f.Origin is Shared) continue;
                    bool held = false;
                    foreach (var s in m.Statuses) { var sh = s.Origin as Shared; if (sh != null && sh.Source == f) { held = true; break; } }
                    if (held) continue;
                    sim.ApplyStatus(m, new StatusEffect
                    {
                        Id = StatusIds.Force, SourceId = summoner.Id, Origin = new Shared { Source = f }, ExpiresAt = f.ExpiresAt,
                        Modifiers = f.Modifiers != null ? new List<Modifier>(f.Modifiers) : null,
                    }, summoner);
                }
            }
        }
    }
}
